using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using Microsoft.Win32;

namespace VTQTActivity;

static class Program
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunValue = "VTQTActivity";
    const string MutexName = @"Local\VTQTActivity.Agent", StopEventName = @"Local\VTQTActivity.Stop";

    public static readonly string BaseDir = Path.Combine(
        Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } l ? l : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "VTQTActivity");
    public static string BufferDir => Path.Combine(BaseDir, "buffer");

    [STAThread]
    static int Main(string[] args)
    {
        string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        try
        {
            switch (cmd)
            {
                case "": return RunAgent(null);
                case "--rules" when args.Length > 1: return RunAgent(args[1]); // chỉ dùng khi phát triển
                case "--selfcheck": Cli(); return SelfCheck.Run();
                case "--dump": Cli(); return Dump(args);
                case "--install": Cli(); return Install();
                case "--uninstall": Cli(); return Uninstall();
                case "--stop": Cli(); Console.WriteLine(StopRunning() ? "Đã dừng agent." : "Không có agent nào đang chạy."); return 0;
                default:
                    Cli();
                    Console.WriteLine("""
                        VTQTActivity.exe                 chạy agent (biểu tượng ở khay hệ thống)
                        VTQTActivity.exe --install       chép vào %LOCALAPPDATA%\VTQTActivity, bật tự khởi động, chạy
                        VTQTActivity.exe --uninstall     dừng agent, tắt tự khởi động, xóa exe (giữ dữ liệu)
                        VTQTActivity.exe --stop          dừng agent đang chạy
                        VTQTActivity.exe --dump [yyyy-MM-dd] [thư_mục_ra]   giải mã một ngày (chỉ dùng khi kiểm tra)
                        VTQTActivity.exe --selfcheck     tự kiểm tra các hàm xử lý
                        """);
                    return 2;
            }
        }
        catch (Exception e)
        {
            Log(e);
            if (cmd != "") Console.Error.WriteLine(e);
            return 99;
        }
    }

    // ---------------- Agent ----------------

    static int RunAgent(string? rulesPath)
    {
        using var mutex = new Mutex(true, MutexName, out bool first);
        if (!first) return 1; // đã có một agent đang chạy trong phiên này
        using var stop = new EventWaitHandle(false, EventResetMode.AutoReset, StopEventName);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var engine = new Engine(Allowlist.Load(rulesPath), new EventBuffer(BufferDir));

        SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason == SessionSwitchReason.SessionLock) engine.Session("lock");
            else if (e.Reason == SessionSwitchReason.SessionUnlock) engine.Session("unlock");
        };
        SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode == PowerModes.Suspend) engine.Session("sleep");
            else if (e.Mode == PowerModes.Resume) engine.Session("wake");
        };
        SystemEvents.SessionEnding += (_, _) => engine.Stop();
        engine.St.Set("session", "ok");
        engine.Start();

        using var tray = new Tray(engine);
        using var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (_, _) =>
        {
            tray.Refresh();
            if (stop.WaitOne(0)) Application.ExitThread();
        };
        timer.Start();
        Application.Run();
        timer.Stop();
        engine.Stop();
        return 0;
    }

    /// <summary>Báo agent đang chạy tự thoát (ghi nốt đoạn đang mở) và chờ tối đa 15 giây.</summary>
    static bool StopRunning()
    {
        if (!EventWaitHandle.TryOpenExisting(StopEventName, out var ev)) return false;
        using (ev) ev.Set();
        for (int i = 0; i < 150; i++)
        {
            if (!Mutex.TryOpenExisting(MutexName, out var m)) return true;
            m.Dispose();
            Thread.Sleep(100);
        }
        throw new TimeoutException("Agent không dừng sau 15 giây");
    }

    // ---------------- Cài / gỡ ----------------

    static int Install()
    {
        Directory.CreateDirectory(BaseDir);
        string dst = Path.Combine(BaseDir, "VTQTActivity.exe");
        string src = Environment.ProcessPath!;
        if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
        {
            StopRunning();
            File.Copy(src, dst, true);
        }
        using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue(RunValue, $"\"{dst}\"");
        Process.Start(new ProcessStartInfo(dst) { UseShellExecute = true });
        Console.WriteLine($"Đã cài: {dst}");
        Console.WriteLine($"Tự khởi động: HKCU\\{RunKey}\\{RunValue}");
        Console.WriteLine($"Dữ liệu ghi vào: {BufferDir}");
        return 0;
    }

    static int Uninstall()
    {
        bool stopped = StopRunning();
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) k?.DeleteValue(RunValue, false);
        string exe = Path.Combine(BaseDir, "VTQTActivity.exe");
        if (File.Exists(exe))
        {
            if (string.Equals(Path.GetFullPath(Environment.ProcessPath!), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 >nul & del \"{exe}\"") { CreateNoWindow = true, UseShellExecute = false });
            else File.Delete(exe);
        }
        Console.WriteLine((stopped ? "Đã dừng agent. " : "") + "Đã tắt tự khởi động và xóa VTQTActivity.exe.");
        Console.WriteLine($"Dữ liệu chưa gửi vẫn ở: {BufferDir} (xóa tay nếu không cần).");
        return 0;
    }

    // ---------------- Lệnh phát triển ----------------

    static int Dump(string[] args)
    {
        string day = args.Length > 1 ? args[1] : DateTime.Now.ToString("yyyy-MM-dd");
        string outDir = args.Length > 2 ? args[2] : Path.Combine(Environment.CurrentDirectory, "dump-" + day);
        return EventBuffer.Dump(BufferDir, day, outDir);
    }

    /// <summary>Exe là WinExe: gắn vào console của cửa sổ dòng lệnh đã gọi (nếu không bị chuyển hướng).</summary>
    static void Cli()
    {
        if (Native.GetStdHandle(-11) != IntPtr.Zero)
        {
            // Bị chuyển hướng (| Out-Host, > file): ghi UTF-8 thẳng vào luồng.
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
            return;
        }
        Native.AttachConsole(-1);
        try { Console.OutputEncoding = Encoding.UTF8; } catch (IOException) { }
    }

    public static void Log(Exception e)
    {
        try
        {
            Directory.CreateDirectory(BaseDir);
            File.AppendAllText(Path.Combine(BaseDir, "agent-error.log"), $"{Engine.Ts(DateTimeOffset.Now)} {e}\n");
        }
        catch { /* ổ đĩa lỗi: không còn chỗ nào để báo; trạng thái bộ thu đã ghi "failed" */ }
    }
}

/// <summary>Biểu tượng khay: xanh = đang ghi, vàng = tạm dừng, đỏ = có bộ thu lỗi.</summary>
sealed class Tray : IDisposable
{
    readonly Engine _e;
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _status, _pause;
    readonly Icon _rec = Dot(Color.FromArgb(0x2E, 0x9E, 0x44)), _paused = Dot(Color.Goldenrod), _err = Dot(Color.Firebrick);

    public Tray(Engine e)
    {
        _e = e;
        _status = new ToolStripMenuItem("Đang khởi động…") { Enabled = false };
        _pause = new ToolStripMenuItem("Tạm dừng ghi", null, (_, _) => _e.SetPaused(!_e.Paused));
        var open = new ToolStripMenuItem("Mở thư mục dữ liệu", null, (_, _) =>
        {
            Directory.CreateDirectory(Program.BufferDir);
            Process.Start("explorer.exe", Program.BufferDir);
        });
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([_status, new ToolStripSeparator(), _pause, open]);
        _icon = new NotifyIcon { Icon = _rec, Text = "VTQT Activity", ContextMenuStrip = menu, Visible = true };
    }

    public void Refresh()
    {
        var failed = _e.St.Failed();
        string text;
        Icon ic;
        if (_e.Paused) { text = "Tạm dừng"; ic = _paused; }
        else if (failed.Count > 0) { text = "Đang ghi – lỗi bộ thu: " + string.Join(", ", failed); ic = _err; }
        else { text = "Đang ghi"; ic = _rec; }
        _status.Text = text.Length > 150 ? text[..150] + "…" : text;
        _pause.Text = _e.Paused ? "Tiếp tục ghi" : "Tạm dừng ghi";
        if (_icon.Icon != ic) _icon.Icon = ic;
        string tip = "VTQT Activity – " + text;
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;
    }

    static Icon Dot(Color c)
    {
        using var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(c);
            g.FillEllipse(b, 2, 2, 12, 12);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
