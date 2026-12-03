using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VTQTActivity;

/// <summary>Trạng thái từng bộ thu: "ok" / "failed:&lt;lý do&gt;" / "disabled:&lt;lý do&gt;" (nguyên tắc 4: lỗi phải báo ra).</summary>
sealed class Collectors
{
    readonly object _l = new();
    readonly SortedDictionary<string, string> _st = new(StringComparer.Ordinal);
    readonly SortedDictionary<string, (int Ok, int Err, double Ms, string? LastErr)> _stats = new(StringComparer.Ordinal);
    int _changes;
    public int Changes { get { lock (_l) return _changes; } }

    public void Set(string name, string status)
    {
        lock (_l) if (_st.GetValueOrDefault(name) != status) { _st[name] = status; _changes++; }
    }

    /// <summary>Đếm số lần gọi thành công/lỗi và thời gian (ms) trong khoảng giữa hai lần ghi trạng thái.</summary>
    public void Count(string name, bool ok, double ms = 0, string? err = null)
    {
        lock (_l)
        {
            var s = _stats.GetValueOrDefault(name);
            _stats[name] = (s.Ok + (ok ? 1 : 0), s.Err + (ok ? 0 : 1), s.Ms + ms, err ?? s.LastErr);
        }
    }

    public JsonObject Snapshot()
    {
        lock (_l) { var o = new JsonObject(); foreach (var (k, v) in _st) o[k] = v; return o; }
    }

    public JsonObject TakeStats()
    {
        lock (_l)
        {
            var o = new JsonObject();
            foreach (var (k, v) in _stats)
            {
                var s = new JsonObject { ["ok"] = v.Ok, ["err"] = v.Err, ["ms"] = Math.Round(v.Ms) };
                if (v.LastErr != null) s["last_err"] = v.LastErr;
                o[k] = s;
            }
            _stats.Clear();
            return o;
        }
    }

    public List<string> Failed() { lock (_l) return _st.Where(kv => kv.Value.StartsWith("failed")).Select(kv => $"{kv.Key} ({kv.Value})").ToList(); }
}

/// <summary>Kết quả UIA/COM mới nhất của cửa sổ đang dùng. Lượt đọc lỗi giữ nguyên giá trị cũ.</summary>
sealed class Rich
{
    public string? Url;
    public UiaResult? Uia;
    public ExcelInfo? Excel;
    public OutlookInfo? Outlook;
    public readonly HashSet<string> Src = new();
}

/// <summary>Một đoạn liên tục trên một cửa sổ (kind = "window").</summary>
sealed class Segment
{
    public required string Key;
    public DateTimeOffset T0, NextShot;
    public Cls Cls;
    public bool ReadingOk;
    public IntPtr Hwnd;
    public string Proc = "", Title = "";
    public string? Url, Host, PrimaryPo, Vendor, Form, Workbook, Sheet, Cell, Subject, SenderDomain;
    public double Active, Reading, Idle;
    public readonly SortedSet<string> Src = new(StringComparer.Ordinal);
    public readonly List<string> Codes = new(), MailDomains = new(), Shots = new();
    public int Same;
    public ulong? LastHash;
}

/// <summary>
/// Vòng lặp chính, chạy trên một luồng riêng, mỗi giây một nhịp (hoặc ngay khi đổi cửa sổ).
/// Mọi trạng thái chỉ được sửa trên luồng này; các luồng khác gửi lệnh qua hàng đợi.
/// </summary>
sealed class Engine
{
    public const string AgentVersion = "0.1.0";
    static readonly JsonSerializerOptions JsonOpts = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    const double RefreshMinS = 2, ShotDelayS = 1.5, ShotEveryS = 60;
    const int CallTimeoutMs = 2000;

    readonly Allowlist _rules;
    readonly EventBuffer _buf;
    readonly string _device = Environment.MachineName;
    readonly ConcurrentQueue<Action<DateTimeOffset>> _cmds = new();
    readonly AutoResetEvent _wake = new(false);
    readonly Thread _thread;
    volatile bool _stop, _paused;
    bool _locked, _asleep;
    public readonly Collectors St = new();
    public bool Paused => _paused;

    Native.WinEventProc? _hookProc;
    IntPtr _hook;

    IntPtr _fgHwnd = -1;
    string _fgTitle = "", _fgProc = "";
    DateTimeOffset? _pendingSince;
    Rich? _rich;
    bool _richNew;
    DateTimeOffset _richLast = DateTimeOffset.MinValue, _richDue;
    Segment? _seg;
    (DateTimeOffset T0, DateTimeOffset LastInput)? _idle;
    Activity _act;
    DateTimeOffset _lastTick;

    readonly Worker _uiaW = new("uia", ApartmentState.MTA);
    readonly Worker _excelW = new("excel-com", ApartmentState.STA);
    readonly Worker _outlookW = new("outlook-com", ApartmentState.STA);
    UiaReader? _uia;
    bool _excelOn, _outlookOn;
    readonly List<FileSystemWatcher> _watchers = new();
    readonly Dictionary<string, DateTimeOffset> _fileDebounce = new();
    readonly Dictionary<uint, string> _procCache = new();

    DateTimeOffset _nextPerf, _nextHeartbeat, _nextEvict, _lastStatusEmit;
    int _statusChangesEmitted = -1, _shotsSaved, _shotsSame, _evicted;
    long _shotBytes;
    TimeSpan _cpuLast;
    DateTimeOffset _cpuLastAt;
    double _peakWsMb, _peakPrivWsMb;
    bool _bufWriteFailed;

    public Engine(Allowlist rules, EventBuffer buf)
    {
        _rules = rules;
        _buf = buf;
        _thread = new Thread(Loop) { Name = "engine", IsBackground = true };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    // ---------------- Điều khiển (gọi từ luồng giao diện) ----------------

    /// <summary>Phải gọi trên luồng có vòng lặp thông điệp (luồng khay) vì SetWinEventHook OUTOFCONTEXT cần message loop.</summary>
    public void Start()
    {
        _hookProc = (_, _, _, _, _, _, _) => _wake.Set();
        _hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _hookProc, 0, 0,
            Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
        St.Set("foreground", _hook != IntPtr.Zero ? "ok" : "failed:hook_not_installed_poll_only");
        _thread.Start();
    }

    public void Stop()
    {
        if (_stop) return;
        _stop = true;
        _wake.Set();
        _thread.Join(8000);
        if (_hook != IntPtr.Zero) Native.UnhookWinEvent(_hook);
        foreach (var w in _watchers) w.Dispose();
    }

    void Enqueue(Action<DateTimeOffset> a)
    {
        var t = DateTimeOffset.Now; // giữ đúng thời điểm xảy ra, kể cả khi luồng chính xử lý muộn (vd sau khi máy thức dậy)
        _cmds.Enqueue(_ => a(t));
        _wake.Set();
    }

    public void SetPaused(bool p) => Enqueue(t =>
    {
        if (_paused == p) return;
        if (p) { CloseAll(t); Emit("pause", t, t); }
        else { Emit("resume", t, t); ResetFg(); }
        _paused = p;
    });

    /// <summary>kind: lock / unlock / sleep / wake.</summary>
    public void Session(string kind) => Enqueue(t =>
    {
        switch (kind)
        {
            case "lock": if (_locked) return; CloseAll(t); _locked = true; break;
            case "unlock": if (!_locked) return; _locked = false; ResetFg(); break;
            case "sleep": if (_asleep) return; CloseAll(t); _asleep = true; break;
            case "wake": if (!_asleep) return; _asleep = false; ResetFg(); break;
        }
        Emit(kind, t, t);
    });

    // ---------------- Vòng lặp ----------------

    void Loop()
    {
        _lastTick = DateTimeOffset.Now;
        try { InitCollectors(_lastTick); EmitStatus(_lastTick, "start"); }
        catch (Exception e) { St.Set("engine", "failed:init:" + Worker.Describe(e)); Program.Log(e); }
        while (!_stop)
        {
            _wake.WaitOne(1000);
            if (_stop) break;
            try { Tick(DateTimeOffset.Now); St.Set("engine", "ok"); }
            catch (Exception e) { St.Set("engine", "failed:" + Worker.Describe(e)); Program.Log(e); }
        }
        var now = DateTimeOffset.Now;
        try
        {
            while (_cmds.TryDequeue(out var c)) c(now);
            CloseAll(now);
            EmitStatus(now, "stop");
        }
        catch (Exception e) { Program.Log(e); }
    }

    void InitCollectors(DateTimeOffset now)
    {
        St.Set("idle", Native.IdleSeconds() >= 0 ? "ok" : "failed:GetLastInputInfo");
        var u = _uiaW.Run(() => new UiaReader(), 5000);
        _uia = u.Value;
        St.Set("uia", u.Ok ? "ok" : "failed:init:" + u.Error);
        _excelOn = OfficeCom.Installed("Excel.Application");
        St.Set("excel_com", _excelOn ? "ok" : "disabled:not_installed");
        _outlookOn = OfficeCom.Installed("Outlook.Application"); // chỉ có khi cài Outlook bản cũ
        St.Set("outlook_com", _outlookOn ? "ok" : "disabled:not_installed");
        St.Set("capture", "ok");
        St.Set("buffer", "ok");
        StartWatchers();
        _cpuLast = Process.GetCurrentProcess().TotalProcessorTime;
        _cpuLastAt = now;
        _nextPerf = now;
        _nextEvict = now;
        _nextHeartbeat = now.AddMinutes(10);
    }

    void Tick(DateTimeOffset now)
    {
        while (_cmds.TryDequeue(out var c)) c(now);

        double dt = (now - _lastTick).TotalSeconds;
        if (dt > 15) // máy ngủ/treo mà không nhận được sự kiện: không tính khoảng trống là thời gian làm việc
        {
            CloseAll(_lastTick);
            ResetFg();
            St.Count("engine", false, 0, $"time_gap_{(int)dt}s");
        }
        _lastTick = now;
        dt = Math.Clamp(dt, 0, 2);
        Periodic(now);
        if (_paused || _locked || _asleep) return;

        // Cắt đoạn tại ranh giới giờ để khớp gói giờ (mục 3.8).
        var hour = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Offset);
        if (_seg != null && _seg.T0 < hour) { CloseSeg(hour); _pendingSince = hour; }
        if (_idle is { } idl && idl.T0 < hour) { CloseIdle(hour); _idle = (hour, idl.LastInput); }

        double idleS = Native.IdleSeconds();
        if (idleS < 0) { St.Set("idle", "failed:GetLastInputInfo"); idleS = 0; }

        // Cửa sổ đang dùng: hook báo ngay khi đổi, còn nhịp 1 giây là quét dự phòng và để bắt đổi tiêu đề.
        IntPtr hwnd = Native.GetForegroundWindow();
        string title = Native.WindowTitle(hwnd);
        if (hwnd != _fgHwnd || title != _fgTitle)
        {
            _fgHwnd = hwnd;
            _fgTitle = title;
            _fgProc = ProcOf(hwnd);
            _rich = null;
            _pendingSince ??= now;
            var earliest = _richLast.AddSeconds(RefreshMinS);
            _richDue = earliest > now ? earliest : now;
        }

        bool richApp = NeedsRich(_fgProc);
        if (richApp && now >= _richDue) RefreshRich(now);

        // Ứng dụng cần UIA/COM để phân loại: chờ lượt đọc đầu (tối đa 2 giây) rồi mới mở đoạn mới.
        if (!(richApp && _rich == null))
        {
            var (cls, host, readingOk) = _rules.Classify(_fgProc, _rich?.Url);
            string key = KeyOf(cls, host);
            if (_seg == null || _seg.Key != key)
            {
                var t0 = _pendingSince ?? now;
                if (_seg != null && t0 < _seg.T0) t0 = now;
                CloseSeg(t0);
                OpenSeg(key, cls, host, readingOk, t0);
                _richNew = true;
            }
            _pendingSince = null;
            if (_richNew && _rich != null && _seg!.Cls == Cls.Work) MergeRich(_seg, _rich);
            _richNew = false;
        }

        Accumulate(now, dt, idleS);
        MaybeCapture(now);
    }

    // ---------------- Cửa sổ và đoạn ----------------

    string ProcOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return "";
        Native.GetWindowThreadProcessId(hwnd, out uint pid);
        if (!_procCache.TryGetValue(pid, out var name))
        {
            if (_procCache.Count > 500) _procCache.Clear();
            _procCache[pid] = name = Native.ProcessExe(pid);
        }
        return name;
    }

    bool NeedsRich(string proc) =>
        _rules.Browsers.Contains(proc) || proc is "outlook.exe" or "olk.exe" or "excel.exe";

    string KeyOf(Cls cls, string? host) => cls switch
    {
        // Đổi trang (URL), đổi PO trên form D365, đổi sheet Excel hoặc đổi thư Outlook = đoạn mới.
        Cls.Work => string.Join("|", _fgProc, _fgHwnd, _fgTitle, _rich?.Url, _rich?.Uia?.PrimaryPo, _rich?.Excel?.Sheet, _rich?.Outlook?.Subject),
        Cls.Web => "web|" + host,
        _ => "other",
    };

    void RefreshRich(DateTimeOffset now)
    {
        var r = _rich ?? new Rich();
        IntPtr hwnd = _fgHwnd;
        string proc = _fgProc;
        bool browser = _rules.Browsers.Contains(proc);

        if ((browser || proc is "outlook.exe" or "olk.exe") && _uia is { } uia)
        {
            var sw = Stopwatch.StartNew();
            var res = browser
                ? _uiaW.Run(() => uia.ReadBrowser(hwnd, u => _rules.Classify(proc, u).Cls == Cls.Work, _rules), CallTimeoutMs)
                : _uiaW.Run(() => uia.ReadMail(hwnd), CallTimeoutMs);
            St.Count("uia", res.Ok, sw.Elapsed.TotalMilliseconds, res.Error);
            if (res.Ok)
            {
                r.Uia = res.Value;
                if (browser) r.Url = res.Value!.Url;
                r.Src.Add("uia");
                St.Set("uia", "ok");
            }
            else St.Set("uia", $"failed:{proc}:{res.Error}");
        }

        if (proc == "excel.exe" && _excelOn)
        {
            var sw = Stopwatch.StartNew();
            var res = _excelW.Run(OfficeCom.ReadExcel, CallTimeoutMs);
            St.Count("excel_com", res.Ok, sw.Elapsed.TotalMilliseconds, res.Error);
            if (res.Ok) { r.Excel = res.Value; r.Src.Add("com"); St.Set("excel_com", "ok"); }
            else if (res.Ex is not ComSkip && res.Error != "busy") St.Set("excel_com", "failed:" + res.Error);
        }

        if (proc == "outlook.exe" && _outlookOn)
        {
            var sw = Stopwatch.StartNew();
            var res = _outlookW.Run(OfficeCom.ReadOutlook, CallTimeoutMs);
            St.Count("outlook_com", res.Ok, sw.Elapsed.TotalMilliseconds, res.Error);
            if (res.Ok) { r.Outlook = res.Value; if (res.Value != null) r.Src.Add("com"); St.Set("outlook_com", "ok"); }
            else if (res.Error is not ("busy" or "not_in_rot"))
            {
                // Hết giờ = thường là Outlook đang hiện hộp thoại cảnh báo bảo mật. Tắt hẳn, dùng UIA thay (mục 14, rủi ro 5).
                _outlookOn = false;
                St.Set("outlook_com", "disabled:" + (res.Error == "timeout" ? "timeout_security_prompt" : res.Error));
            }
        }

        _rich = r;
        _richNew = true;
        _richLast = now;
        bool workWeb = browser && _rules.Classify(proc, r.Url).Cls == Cls.Work;
        _richDue = now.AddSeconds(proc == "excel.exe" || workWeb ? 5 : 15);
    }

    void OpenSeg(string key, Cls cls, string? host, bool readingOk, DateTimeOffset t0)
    {
        var s = new Segment { Key = key, T0 = t0, Cls = cls, ReadingOk = readingOk, Hwnd = _fgHwnd };
        if (cls == Cls.Work)
        {
            s.Proc = _fgProc;
            s.Title = _fgTitle;
            s.Url = _rich?.Url;
            s.Form = Rules.QueryParam(s.Url, "mi");
            s.Src.Add("title");
            AddCodes(s, Extract.Codes(_fgTitle));
            AddCodes(s, Extract.Codes(s.Url));
            s.NextShot = t0.AddSeconds(ShotDelayS); // chờ 1,5 giây cho trang tải xong
        }
        else if (cls == Cls.Web) s.Host = host;
        _seg = s;
    }

    static void MergeRich(Segment s, Rich r)
    {
        foreach (var src in r.Src) s.Src.Add(src);
        if (r.Uia is { } u)
        {
            AddCodes(s, u.Codes);
            s.PrimaryPo ??= u.PrimaryPo;
            s.Vendor = u.Vendor ?? s.Vendor;
            foreach (var d in u.MailDomains) if (!s.MailDomains.Contains(d)) s.MailDomains.Add(d);
        }
        if (r.Excel is { } x)
        {
            (s.Workbook, s.Sheet, s.Cell) = (x.Workbook, x.Sheet, x.Cell);
            AddCodes(s, Extract.Codes(x.Workbook));
            AddCodes(s, Extract.Codes(x.Sheet));
        }
        if (r.Outlook is { } o)
        {
            s.Subject = o.Subject;
            s.SenderDomain = o.SenderDomain ?? s.SenderDomain;
            foreach (var d in o.RecipientDomains) if (!s.MailDomains.Contains(d)) s.MailDomains.Add(d);
            AddCodes(s, Extract.Codes(o.Subject));
        }
    }

    static void AddCodes(Segment s, IEnumerable<string> codes)
    {
        foreach (var c in codes) if (s.Codes.Count < 50 && !s.Codes.Contains(c)) s.Codes.Add(c);
    }

    void Accumulate(DateTimeOffset now, double dt, double idleS)
    {
        _act = Rules.ClassifyActivity(idleS, _seg?.ReadingOk ?? false);
        if (_seg != null)
            switch (_act)
            {
                case Activity.Active: _seg.Active += dt; break;
                case Activity.Reading: _seg.Reading += dt; break;
                default: _seg.Idle += dt; break;
            }
        if (_act == Activity.Idle) _idle ??= (now, now.AddSeconds(-idleS));
        else if (_idle != null) CloseIdle(now);
    }

    void MaybeCapture(DateTimeOffset now)
    {
        var s = _seg;
        // Không chụp khi rời máy, khi cửa sổ thuộc nhóm "khác"/web chưa phân loại, hoặc khi cửa sổ vừa đổi mà chưa phân loại xong.
        if (s == null || s.Cls != Cls.Work || _act == Activity.Idle || now < s.NextShot || _fgHwnd != s.Hwnd) return;
        s.NextShot = now.AddSeconds(ShotEveryS);
        var sw = Stopwatch.StartNew();
        try
        {
            var img = Capture.Grab(s.Hwnd, out _);
            ulong h = Capture.DHash(img);
            if (Capture.IsDuplicate(s.LastHash, h)) { s.Same++; _shotsSame++; }
            else
            {
                byte[] jpg = Capture.Jpeg(img);
                s.Shots.Add(_buf.SaveShot(now, jpg));
                s.LastHash = h;
                _shotsSaved++;
                _shotBytes += jpg.Length;
            }
            St.Count("capture", true, sw.Elapsed.TotalMilliseconds);
            St.Set("capture", "ok");
        }
        catch (CaptureSkip) { }
        catch (Exception e)
        {
            St.Count("capture", false, sw.Elapsed.TotalMilliseconds, Worker.Describe(e));
            St.Set("capture", "failed:" + Worker.Describe(e));
        }
    }

    void ResetFg()
    {
        _fgHwnd = -1;
        _fgTitle = "";
        _rich = null;
        _pendingSince = null;
    }

    void CloseAll(DateTimeOffset t) { CloseSeg(t); CloseIdle(t); }

    void CloseIdle(DateTimeOffset t1)
    {
        if (_idle is not { } i) return;
        _idle = null;
        if (t1 > i.T0) Emit("idle", i.T0, t1, new JsonObject { ["last_input"] = Ts(i.LastInput) });
    }

    void CloseSeg(DateTimeOffset t1)
    {
        var s = _seg;
        _seg = null;
        if (s == null) return;
        if (t1 < s.T0) t1 = s.T0;
        if ((t1 - s.T0).TotalSeconds < 1 && s.Shots.Count == 0) return;

        var o = new JsonObject();
        switch (s.Cls)
        {
            case Cls.Work:
                o["proc"] = s.Proc;
                o["cls"] = "work";
                o["title"] = s.Title;
                if (s.Url != null) o["url"] = s.Url;
                o["src"] = Arr(s.Src);
                var f = new JsonObject();
                var pos = s.Codes.Where(c => c.StartsWith("PO")).ToList();
                var nmps = s.Codes.Where(c => c.StartsWith("NMP")).ToList();
                Put(f, "po", s.PrimaryPo ?? pos.FirstOrDefault());
                if (pos.Count > 1) f["pos"] = Arr(pos);
                Put(f, "nmp", nmps.FirstOrDefault());
                if (nmps.Count > 1) f["nmps"] = Arr(nmps);
                Put(f, "vendor", s.Vendor);
                Put(f, "form", s.Form);
                Put(f, "workbook", s.Workbook);
                Put(f, "sheet", s.Sheet);
                Put(f, "cell", s.Cell);
                Put(f, "subject", s.Subject);
                Put(f, "sender_domain", s.SenderDomain);
                if (s.MailDomains.Count > 0) f["mail_domains"] = Arr(s.MailDomains);
                if (f.Count > 0) o["fields"] = f;
                break;
            case Cls.Web:
                o["cls"] = "web"; // web chưa phân loại: chỉ tên miền + thời lượng
                if (s.Host != null) o["domain"] = s.Host;
                break;
            default:
                o["cls"] = "khác"; // không ghi tên tiến trình, tiêu đề, không chụp
                break;
        }
        o["active_s"] = (int)Math.Round(s.Active);
        o["reading_s"] = (int)Math.Round(s.Reading);
        o["idle_s"] = (int)Math.Round(s.Idle);
        if (s.Shots.Count > 0) o["shots"] = Arr(s.Shots);
        if (s.Same > 0) o["same_shots"] = s.Same;
        Emit("window", s.T0, t1, o);
    }

    // ---------------- File ----------------

    void StartWatchers()
    {
        var bad = new List<string>();
        foreach (var (label, raw) in _rules.WatchFolders)
        {
            string path = Environment.ExpandEnvironmentVariables(raw);
            if (path.IndexOfAny(['%', '<', '>']) >= 0 || !Directory.Exists(path)) { bad.Add("missing:" + label); continue; }
            try
            {
                var w = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                    InternalBufferSize = 64 * 1024,
                };
                w.Created += (_, e) => OnFile(label, path, "created", e.FullPath, null);
                w.Changed += (_, e) => OnFile(label, path, "changed", e.FullPath, null);
                w.Deleted += (_, e) => OnFile(label, path, "deleted", e.FullPath, null);
                w.Renamed += (_, e) => OnFile(label, path, "renamed", e.FullPath, e.OldFullPath);
                w.Error += (_, e) =>
                {
                    St.Count("file_watch", false, 0, label + ":" + e.GetException().GetType().Name);
                    St.Set("file_watch", "failed:" + label + ":" + e.GetException().GetType().Name);
                };
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception e) { bad.Add(label + ":" + e.GetType().Name); }
        }
        St.Set("file_watch", bad.Count > 0 ? "failed:" + string.Join(",", bad) : _watchers.Count > 0 ? "ok" : "disabled:no_folders");
    }

    /// <summary>Chỉ ghi tên file và thao tác, không mở file.</summary>
    void OnFile(string label, string root, string action, string full, string? oldFull)
    {
        string name = Path.GetFileName(full);
        if (name.StartsWith("~$") || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return; // file tạm của Office
        var t = DateTimeOffset.Now;
        string rel = Path.GetRelativePath(root, full);
        lock (_fileDebounce)
        {
            string k = action + "|" + rel;
            if (_fileDebounce.TryGetValue(k, out var last) && (t - last).TotalSeconds < 2) return; // "changed" bắn nhiều lần mỗi lần lưu
            if (_fileDebounce.Count > 1000) _fileDebounce.Clear();
            _fileDebounce[k] = t;
        }
        _cmds.Enqueue(_ =>
        {
            if (_paused) return;
            var o = new JsonObject { ["action"] = action, ["folder"] = label, ["name"] = name, ["rel"] = rel };
            if (oldFull != null) o["old_name"] = Path.GetFileName(oldFull);
            var codes = Extract.Codes(rel);
            if (codes.Count > 0) o["fields"] = new JsonObject { ["codes"] = Arr(codes) };
            Emit("file", t, t, o);
            St.Count("file_watch", true);
        });
    }

    // ---------------- Trạng thái, hiệu năng, bộ đệm ----------------

    void Periodic(DateTimeOffset now)
    {
        if (now >= _nextPerf)
        {
            _nextPerf = now.AddSeconds(60);
            using var p = Process.GetCurrentProcess();
            _peakWsMb = Math.Max(_peakWsMb, p.WorkingSet64 / 1048576.0);
            _peakPrivWsMb = Math.Max(_peakPrivWsMb, Native.PrivateWorkingSetMb());
        }
        if (now >= _nextEvict)
        {
            _nextEvict = now.AddMinutes(5);
            try { _evicted += _buf.Enforce(); }
            catch (Exception e) { St.Set("buffer", "failed:evict:" + Worker.Describe(e)); }
        }
        if (_bufWriteFailed && _buf.LastError == null) { _bufWriteFailed = false; St.Set("buffer", "ok"); }
        if (now >= _nextHeartbeat)
        {
            _nextHeartbeat = now.AddMinutes(10);
            _procCache.Clear();
            EmitStatus(now, "heartbeat");
        }
        else if (St.Changes != _statusChangesEmitted && (now - _lastStatusEmit).TotalSeconds >= 60)
            EmitStatus(now, "change");
    }

    void EmitStatus(DateTimeOffset now, string reason)
    {
        int changes = St.Changes;
        using var p = Process.GetCurrentProcess();
        double ws = p.WorkingSet64 / 1048576.0;
        _peakWsMb = Math.Max(_peakWsMb, ws);
        var cpu = p.TotalProcessorTime;
        double wall = (now - _cpuLastAt).TotalSeconds;
        double cpuPct = wall > 0 ? (cpu - _cpuLast).TotalSeconds / wall / Environment.ProcessorCount * 100 : 0;
        double bufferMb = -1;
        try { bufferMb = Math.Round(_buf.TotalBytes() / 1048576.0, 1); } catch (Exception e) { St.Set("buffer", "failed:size:" + Worker.Describe(e)); }

        var o = new JsonObject
        {
            ["reason"] = reason,
            ["agent_version"] = AgentVersion,
            ["allowlist_version"] = _rules.Version,
            ["paused"] = _paused,
            ["collectors"] = St.Snapshot(),
            ["stats"] = St.TakeStats(),
            ["perf"] = new JsonObject
            {
                ["cpu_pct"] = Math.Round(cpuPct, 3),          // % của toàn máy (mọi lõi), trung bình từ lần ghi trước
                ["interval_s"] = (int)wall,
                ["cores"] = Environment.ProcessorCount,
                ["ws_mb"] = Math.Round(ws, 1),
                ["peak_ws_mb"] = Math.Round(_peakWsMb, 1),
                ["private_ws_mb"] = Math.Round(Native.PrivateWorkingSetMb(), 1), // số Task Manager hiển thị
                ["peak_private_ws_mb"] = Math.Round(Math.Max(_peakPrivWsMb, Native.PrivateWorkingSetMb()), 1),
                ["private_mb"] = Math.Round(p.PrivateMemorySize64 / 1048576.0, 1), // commit
            },
            ["shots_saved"] = _shotsSaved,
            ["shots_same"] = _shotsSame,
            ["shot_kb_avg"] = _shotsSaved > 0 ? _shotBytes / _shotsSaved / 1024 : 0,
            ["evicted_shots"] = _evicted,
            ["buffer_mb"] = bufferMb,
        };
        if (_buf.Dropped > 0) o["dropped_events"] = _buf.Dropped;
        _cpuLast = cpu;
        _cpuLastAt = now;
        _peakWsMb = ws;
        _peakPrivWsMb = 0;
        _shotsSaved = _shotsSame = _evicted = 0;
        _shotBytes = 0;
        _statusChangesEmitted = changes;
        _lastStatusEmit = now;
        Emit("collector_status", now, now, o);
    }

    void Emit(string kind, DateTimeOffset t0, DateTimeOffset t1, JsonObject? extra = null)
    {
        var o = new JsonObject
        {
            ["v"] = 1,
            ["id"] = Guid.NewGuid().ToString("N"),
            ["kind"] = kind,
            ["device"] = _device,
            ["t0"] = Ts(t0),
            ["t1"] = Ts(t1),
        };
        if (extra != null)
            foreach (var k in extra.Select(kv => kv.Key).ToList())
            {
                var v = extra[k];
                extra.Remove(k);
                o[k] = v;
            }
        if (!_buf.Append(t0, o.ToJsonString(JsonOpts))) { _bufWriteFailed = true; St.Set("buffer", "failed:write:" + _buf.LastError); }
    }

    public static string Ts(DateTimeOffset t) => t.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
    static JsonArray Arr(IEnumerable<string> xs) => new(xs.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
    static void Put(JsonObject o, string k, string? v) { if (!string.IsNullOrEmpty(v)) o[k] = v; }
}
