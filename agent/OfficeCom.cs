using System.Runtime.InteropServices;

namespace VTQTActivity;

/// <summary>
/// Một luồng riêng chạy lần lượt các lời gọi COM/UIA, mỗi lời gọi chờ tối đa timeoutMs.
/// Lời gọi trước chưa xong (treo) thì lượt sau trả "busy" ngay, không chờ, không thử lại.
/// </summary>
sealed class Worker
{
    readonly System.Collections.Concurrent.BlockingCollection<Action> _q = new();
    volatile bool _busy;

    public Worker(string name, ApartmentState apartment)
    {
        var t = new Thread(() => { foreach (var a in _q.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = name };
        t.SetApartmentState(apartment);
        t.Start();
    }

    public (bool Ok, T? Value, string? Error, Exception? Ex) Run<T>(Func<T> f, int timeoutMs)
    {
        if (_busy) return (false, default, "busy", null);
        _busy = true;
        var done = new ManualResetEventSlim();
        T? v = default; Exception? ex = null;
        _q.Add(() =>
        {
            try { v = f(); } catch (Exception e) { ex = e; }
            finally { _busy = false; done.Set(); }
        });
        if (!done.Wait(timeoutMs)) return (false, default, "timeout", null);
        return ex == null ? (true, v, null, null) : (false, default, Describe(ex), ex);
    }

    public static string Describe(Exception e) => e switch
    {
        ComSkip s => s.Message,
        UiaMiss m => m.Message,
        COMException c => $"com_0x{c.HResult:X8}",
        InvalidCastException => "cast:" + e.Message,
        _ => e.GetType().Name + ":" + e.Message,
    };
}

/// <summary>Bỏ qua lượt đọc vì lý do bình thường (ứng dụng chưa sẵn sàng, chưa đăng ký ROT, đang bận).</summary>
sealed class ComSkip(string reason) : Exception(reason);

sealed record ExcelInfo(string? Workbook, string? Sheet, string? Cell);
sealed record OutlookInfo(string? Subject, string? SenderDomain, List<string> RecipientDomains);

/// <summary>Đọc Excel/Outlook đang chạy qua COM, chỉ đọc. Gọi trên luồng STA của Worker.</summary>
static class OfficeCom
{
    const int RPC_E_CALL_REJECTED = unchecked((int)0x80010001), MK_E_UNAVAILABLE = unchecked((int)0x800401E3);

    public static bool Installed(string progId) => Native.CLSIDFromProgID(progId, out _) == 0;

    /// <summary>oleaut32!GetActiveObject + CLSIDFromProgID (thay cho Marshal.GetActiveObject không có trong .NET 8).</summary>
    static object GetActive(string progId)
    {
        if (Native.CLSIDFromProgID(progId, out var clsid) != 0) throw new ComSkip("not_installed");
        int hr = Native.GetActiveObject(ref clsid, IntPtr.Zero, out var o);
        if (hr == MK_E_UNAVAILABLE || o == null) throw new ComSkip("not_in_rot");
        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
        return o;
    }

    static void Release(params object?[] objs)
    {
        foreach (var o in objs) if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
    }

    /// <summary>Ứng dụng đang bận (đang sửa ô, hộp thoại...) thì COM từ chối: coi là bỏ lượt.</summary>
    static T Guard<T>(Func<T> f)
    {
        try { return f(); }
        catch (COMException e) when (e.HResult == RPC_E_CALL_REJECTED) { throw new ComSkip("busy"); }
    }

    /// <summary>Tên file, tên sheet, ô đang chọn. Chỉ khi Application.Ready = true.</summary>
    public static ExcelInfo ReadExcel() => Guard(() =>
    {
        object app = GetActive("Excel.Application");
        object? wb = null, sh = null, cell = null;
        try
        {
            dynamic xl = app;
            if (!(bool)xl.Ready) throw new ComSkip("not_ready");
            wb = xl.ActiveWorkbook; sh = xl.ActiveSheet; cell = xl.ActiveCell;
            return new ExcelInfo(
                wb == null ? null : (string)((dynamic)wb).Name,
                sh == null ? null : (string)((dynamic)sh).Name,
                cell == null ? null : (string)((dynamic)cell).Address);
        }
        finally { Release(cell, sh, wb, app); }
    });

    /// <summary>
    /// Outlook bản cũ: subject + tên miền người gửi/người nhận của mục đang mở hoặc đang chọn.
    /// Người gửi/người nhận là thuộc tính được Outlook bảo vệ: nếu Outlook hiện cảnh báo bảo mật thì lời gọi
    /// treo (Worker hết 2 giây) hoặc lỗi; Engine sẽ tắt bộ thu này.
    /// </summary>
    public static OutlookInfo? ReadOutlook() => Guard(() =>
    {
        object app = GetActive("Outlook.Application");
        object? win = null, sel = null, item = null, recips = null;
        try
        {
            dynamic ol = app;
            win = ol.ActiveWindow();
            if (win == null) return null;
            int wcls = ((dynamic)win).Class;
            if (wcls == 35) item = ((dynamic)win).CurrentItem;            // olInspector
            else if (wcls == 34)                                            // olExplorer
            {
                sel = ((dynamic)win).Selection;
                if ((int)((dynamic)sel).Count > 0) item = ((dynamic)sel).Item(1);
            }
            if (item == null) return null;
            dynamic it = item;
            string? subject = (string?)it.Subject;
            var domains = new List<string>();
            string? sender = null;
            if ((int)it.Class == 43) // olMail
            {
                object? s = it.Sender;
                try { sender = s == null ? null : SmtpDomain(s, (string?)it.SenderEmailAddress); }
                finally { Release(s); }
            }
            recips = it.Recipients;
            int n = Math.Min((int)((dynamic)recips).Count, 20);
            for (int i = 1; i <= n; i++)
            {
                object r = ((dynamic)recips).Item(i);
                object? ae = null;
                try
                {
                    ae = ((dynamic)r).AddressEntry;
                    string? d = ae == null ? Domain((string?)((dynamic)r).Address) : SmtpDomain(ae, (string?)((dynamic)r).Address);
                    if (d != null && !domains.Contains(d)) domains.Add(d);
                }
                finally { Release(ae, r); }
            }
            if (subject?.Length > 200) subject = subject[..200];
            return new OutlookInfo(subject, sender, domains);
        }
        finally { Release(recips, item, sel, win, app); }
    });

    /// <summary>Địa chỉ Exchange dạng X500 thì đổi sang SMTP qua GetExchangeUser().PrimarySmtpAddress.</summary>
    static string? SmtpDomain(object addressEntry, string? address)
    {
        if (address?.Contains('@') == true) return Domain(address);
        object? eu = null;
        try
        {
            eu = ((dynamic)addressEntry).GetExchangeUser();
            return eu == null ? "exchange" : Domain((string?)((dynamic)eu).PrimarySmtpAddress) ?? "exchange";
        }
        finally { Release(eu); }
    }

    static string? Domain(string? address)
    {
        int at = address?.LastIndexOf('@') ?? -1;
        return at < 0 ? null : address![(at + 1)..].Trim().TrimEnd('>').ToLowerInvariant();
    }
}
