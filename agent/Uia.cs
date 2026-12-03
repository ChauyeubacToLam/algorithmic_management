using System.Diagnostics;
using System.Runtime.InteropServices;

namespace VTQTActivity;

// Khai báo tay giao diện COM UIA3 (UIAutomationClient.h). dotnet build không hỗ trợ <COMReference>
// (MSB4803), nên chỉ khai báo đúng thứ tự vtable tới phương thức cuối cùng dùng tới;
// các phương thức không dùng giữ chỗ bằng tên bắt đầu "_".
[ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomation
{
    void _CompareElements(); void _CompareRuntimeIds(); void _GetRootElement();
    IUIAutomationElement ElementFromHandle(IntPtr hwnd);
    void _ElementFromPoint(); void _GetFocusedElement(); void _GetRootElementBuildCache();
    void _ElementFromHandleBuildCache(); void _ElementFromPointBuildCache(); void _GetFocusedElementBuildCache();
    void _CreateTreeWalker(); void _ControlViewWalker(); void _ContentViewWalker(); void _RawViewWalker();
    void _RawViewCondition(); void _ControlViewCondition(); void _ContentViewCondition();
    IUIAutomationCacheRequest CreateCacheRequest();
    void _CreateTrueCondition(); void _CreateFalseCondition();
    IUIAutomationCondition CreatePropertyCondition(int propertyId, [MarshalAs(UnmanagedType.Struct)] object value);
    void _CreatePropertyConditionEx(); void _CreateAndCondition(); void _CreateAndConditionFromArray(); void _CreateAndConditionFromNativeArray();
    IUIAutomationCondition CreateOrCondition(IUIAutomationCondition c1, IUIAutomationCondition c2);
}

[ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationElement
{
    void _SetFocus(); void _GetRuntimeId(); void _FindFirst(); void _FindAll();
    IUIAutomationElement? FindFirstBuildCache(int scope, IUIAutomationCondition condition, IUIAutomationCacheRequest cache);
    IUIAutomationElementArray? FindAllBuildCache(int scope, IUIAutomationCondition condition, IUIAutomationCacheRequest cache);
    void _BuildUpdatedCache(); void _GetCurrentPropertyValue(); void _GetCurrentPropertyValueEx();
    [return: MarshalAs(UnmanagedType.Struct)] object? GetCachedPropertyValue(int propertyId);
}

[ComImport, Guid("B32A92B5-BC25-4078-9C08-D7EE95C48E03"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationCacheRequest
{
    void AddProperty(int propertyId);
}

[ComImport, Guid("14314595-B4BC-4055-95F2-58F2E42C9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationElementArray
{
    int get_Length();
    IUIAutomationElement GetElement(int index);
}

[ComImport, Guid("352FFBA8-0973-437C-A61F-F64CAFD81DF9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationCondition { }

sealed class UiaResult
{
    public string? Url;                 // đã chuẩn hóa; null nếu không đọc được
    public List<string> Codes = new();  // PO/NMP thấy trong các ô
    public string? PrimaryPo;           // PO trong ô có nhãn "Purchase order" (form chi tiết)
    public string? Vendor;
    public List<string> MailDomains = new();
    public int Elements;
    public bool Deep;
}

/// <summary>
/// Đọc UI Automation (COM IUIAutomation + CacheRequest). Chỉ dùng trên một luồng MTA riêng (Engine giữ),
/// mỗi lời gọi bị giới hạn thời gian ở phía Engine.
/// </summary>
sealed class UiaReader
{
    const int Descendants = 4;
    const int PName = 30005, PValue = 30045, PControlType = 30003;
    const int CtEdit = 50004, CtHyperlink = 50005, CtText = 50020, CtDocument = 50030;
    const int MaxElements = 3000;

    readonly IUIAutomation _a;
    readonly IUIAutomationCacheRequest _cache;
    readonly IUIAutomationCondition _edit, _doc, _fields, _mail;

    public UiaReader()
    {
        var t = Type.GetTypeFromCLSID(new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"), true)!; // CUIAutomation
        _a = (IUIAutomation)Activator.CreateInstance(t)!;
        _cache = _a.CreateCacheRequest();
        _cache.AddProperty(PName);
        _cache.AddProperty(PValue);
        _cache.AddProperty(PControlType);
        _edit = Ct(CtEdit);
        _doc = Ct(CtDocument);
        _fields = _a.CreateOrCondition(_edit, Ct(CtHyperlink));
        _mail = _a.CreateOrCondition(_fields, Ct(CtText));
    }

    IUIAutomationCondition Ct(int controlType) => _a.CreatePropertyCondition(PControlType, controlType);

    /// <summary>
    /// Edge/Chrome: URL trên thanh địa chỉ (ô Edit đầu tiên của khung trình duyệt).
    /// Nếu deepIf(url) = true: quét các ô trong trang (D365) lấy mã PO, PO chính, Vendor.
    /// </summary>
    public UiaResult ReadBrowser(IntPtr hwnd, Func<string?, bool> deepIf, Allowlist rules)
    {
        var r = new UiaResult();
        var root = _a.ElementFromHandle(hwnd);
        try
        {
            var edit = root.FindFirstBuildCache(Descendants, _edit, _cache)
                ?? throw new UiaMiss("no_address_bar");
            r.Url = Rules.NormalizeOmnibox(edit.GetCachedPropertyValue(PValue) as string);
            Marshal.ReleaseComObject(edit);
            if (!deepIf(r.Url)) return r;

            r.Deep = true;
            var doc = root.FindFirstBuildCache(Descendants, _doc, _cache);
            if (doc == null) return r;
            try
            {
                foreach (var (name, value) in Scan(doc, _fields, r))
                {
                    var codes = Extract.Codes(value);
                    foreach (var c in codes.Concat(Extract.Codes(name))) if (!r.Codes.Contains(c)) r.Codes.Add(c); // link: mã nằm ở Name
                    if (name == null) continue;
                    if (r.PrimaryPo == null && codes.Count > 0 && rules.PoLabels.Any(l => name.Equals(l, StringComparison.OrdinalIgnoreCase)))
                        r.PrimaryPo = codes[0];
                    if (r.Vendor == null && !string.IsNullOrWhiteSpace(value) && rules.VendorLabels.Any(l => name.Equals(l, StringComparison.OrdinalIgnoreCase)))
                        r.Vendor = value.Length > 80 ? value[..80] : value;
                }
            }
            finally { Marshal.ReleaseComObject(doc); }
            return r;
        }
        finally { Marshal.ReleaseComObject(root); }
    }

    /// <summary>Outlook bản cũ và New Outlook (olk.exe): tên miền email và mã PO thấy trên cửa sổ. Không giữ nội dung thư.</summary>
    public UiaResult ReadMail(IntPtr hwnd)
    {
        var r = new UiaResult { Deep = true };
        var root = _a.ElementFromHandle(hwnd);
        try
        {
            foreach (var (name, value) in Scan(root, _mail, r))
                foreach (var text in new[] { name, value })
                {
                    foreach (var c in Extract.Codes(text)) if (!r.Codes.Contains(c)) r.Codes.Add(c);
                    foreach (var d in Rules.EmailDomains(text))
                        if (!r.MailDomains.Contains(d) && r.MailDomains.Count < 20) r.MailDomains.Add(d);
                }
        }
        finally { Marshal.ReleaseComObject(root); }
        return r;
    }

    IEnumerable<(string? Name, string? Value)> Scan(IUIAutomationElement under, IUIAutomationCondition cond, UiaResult r)
    {
        var arr = under.FindAllBuildCache(Descendants, cond, _cache);
        if (arr == null) yield break;
        try
        {
            int n = Math.Min(arr.get_Length(), MaxElements);
            r.Elements += n;
            for (int i = 0; i < n; i++)
            {
                var e = arr.GetElement(i);
                string? name = e.GetCachedPropertyValue(PName) as string, value = e.GetCachedPropertyValue(PValue) as string;
                Marshal.ReleaseComObject(e);
                yield return (name, value);
            }
        }
        finally { Marshal.ReleaseComObject(arr); }
    }
}

/// <summary>UIA không tìm thấy phần tử cần (vd thanh địa chỉ) – báo lỗi bộ thu với lý do này.</summary>
sealed class UiaMiss(string reason) : Exception(reason);
