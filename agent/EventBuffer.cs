using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VTQTActivity;

/// <summary>
/// Bộ đệm trên máy (mục 3.8): mỗi ngày một thư mục
///   buffer\2026-12-02\events.jsonl.dpapi   mỗi dòng = base64(DPAPI(một sự kiện JSON))
///   buffer\2026-12-02\shots\091205_01.jpg.dpapi
/// DPAPI phạm vi CurrentUser: chỉ chính tài khoản Windows đó giải mã được.
/// </summary>
sealed class EventBuffer
{
    public const string EventsFile = "events.jsonl.dpapi", ShotExt = ".jpg.dpapi";
    public const long CapBytes = 2L * 1024 * 1024 * 1024; // 2 GB (mục 3.1)
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VTQTActivity.buffer.v1");

    public readonly string Root;
    readonly object _lock = new();
    readonly List<(DateTimeOffset T, string Json)> _pending = new(); // chưa ghi được xuống đĩa
    readonly Dictionary<string, int> _shotSeq = new();
    public string? LastError { get; private set; }
    public int Dropped { get; private set; }

    public EventBuffer(string root) { Root = root; Directory.CreateDirectory(root); }

    string DayDir(DateTimeOffset t) => Path.Combine(Root, t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    public static byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
    public static byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);

    /// <summary>Ghi một sự kiện. Lỗi đĩa: giữ trong bộ nhớ (tối đa 20.000 dòng) và ghi lại ở lần sau. Trả false nếu đang lỗi.</summary>
    public bool Append(DateTimeOffset t, string json)
    {
        lock (_lock)
        {
            _pending.Add((t, json));
            if (_pending.Count > 20000) { _pending.RemoveAt(0); Dropped++; }
            try
            {
                while (_pending.Count > 0)
                {
                    var (pt, pj) = _pending[0];
                    string dir = DayDir(pt);
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir, EventsFile),
                        Convert.ToBase64String(Protect(Encoding.UTF8.GetBytes(pj))) + "\n");
                    _pending.RemoveAt(0);
                }
                LastError = null;
                return true;
            }
            catch (Exception e) { LastError = e.GetType().Name + ": " + e.Message; return false; }
        }
    }

    /// <summary>Lưu ảnh đã mã hóa, trả về tên ghi trong sự kiện (vd "091205_01.jpg").</summary>
    public string SaveShot(DateTimeOffset t, byte[] jpeg)
    {
        string dir = Path.Combine(DayDir(t), "shots");
        Directory.CreateDirectory(dir);
        lock (_lock)
        {
            string day = t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            int seq = _shotSeq.GetValueOrDefault(day);
            string name;
            do name = $"{t:HHmmss}_{++seq:D2}.jpg";
            while (File.Exists(Path.Combine(dir, name + ".dpapi")));
            _shotSeq[day] = seq;
            File.WriteAllBytes(Path.Combine(dir, name + ".dpapi"), Protect(jpeg));
            return name;
        }
    }

    public long TotalBytes() =>
        Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);

    /// <summary>Vượt 2 GB thì xóa ảnh cũ nhất trước, giữ lại sự kiện. Trả về số ảnh đã xóa.</summary>
    public int Enforce(long cap = CapBytes)
    {
        var files = Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Select(f => new FileInfo(f)).ToList();
        long total = files.Sum(f => f.Length);
        int n = 0;
        // Đường dẫn ...\2026-12-02\shots\091205_01.jpg.dpapi: sắp theo tên = theo thời gian.
        foreach (var f in files.Where(f => f.Name.EndsWith(ShotExt)).OrderBy(f => f.FullName, StringComparer.Ordinal))
        {
            if (total <= cap) break;
            total -= f.Length;
            f.Delete();
            n++;
        }
        return n;
    }

    /// <summary>Lệnh phát triển: giải mã một ngày ra thư mục outDir (events.jsonl + *.jpg). Phải chạy bằng đúng tài khoản Windows đã ghi.</summary>
    public static int Dump(string root, string day, string outDir)
    {
        string dir = Path.Combine(root, day);
        if (!Directory.Exists(dir)) { Console.Error.WriteLine($"Không có dữ liệu ngày {day} trong {root}"); return 1; }
        Directory.CreateDirectory(outDir);
        var kinds = new SortedDictionary<string, int>();
        int lines = 0, bad = 0;
        string evPath = Path.Combine(dir, EventsFile);
        if (File.Exists(evPath))
        {
            using var w = new StreamWriter(Path.Combine(outDir, "events.jsonl"), false, new UTF8Encoding(false));
            foreach (var line in File.ReadLines(evPath))
            {
                if (line.Length == 0) continue;
                lines++;
                try
                {
                    string json = Encoding.UTF8.GetString(Unprotect(Convert.FromBase64String(line)));
                    using var doc = JsonDocument.Parse(json); // kiểm tra JSON hợp lệ
                    string kind = doc.RootElement.GetProperty("kind").GetString() ?? "?";
                    kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
                    w.WriteLine(json);
                }
                catch (Exception e) { bad++; Console.Error.WriteLine($"Dòng {lines} hỏng: {e.Message}"); }
            }
        }
        int shots = 0; long shotBytes = 0;
        string shotDir = Path.Combine(dir, "shots");
        if (Directory.Exists(shotDir))
            foreach (var f in Directory.EnumerateFiles(shotDir, "*" + ShotExt))
            {
                byte[] jpg = Unprotect(File.ReadAllBytes(f));
                File.WriteAllBytes(Path.Combine(outDir, Path.GetFileName(f)[..^".dpapi".Length]), jpg);
                shots++; shotBytes += jpg.Length;
            }
        Console.WriteLine($"Ngày {day}: {lines} sự kiện ({bad} hỏng), {shots} ảnh ({shotBytes / 1024} KB, trung bình {(shots > 0 ? shotBytes / shots / 1024 : 0)} KB/ảnh)");
        foreach (var (k, n) in kinds) Console.WriteLine($"  {k,-17} {n}");
        Console.WriteLine($"Đã giải mã vào: {outDir}");
        return bad == 0 ? 0 : 3;
    }
}
