using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

namespace VTQTActivity;

public enum Cls { Work, Web, Other }
public enum Activity { Active, Reading, Idle }

/// <summary>Danh sách cho phép (mục 3.4), đọc từ rules/allowlist.json.</summary>
public sealed class Allowlist
{
    public string Version = "";
    public readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, bool> WorkApps = new(StringComparer.OrdinalIgnoreCase); // proc -> được tính "đang đọc"
    public readonly List<(string Pattern, bool Reading)> WorkDomains = new();
    public readonly List<(Regex Url, bool Reading)> WorkUrls = new();
    public readonly List<string> PoLabels = new(), VendorLabels = new();
    public readonly List<(string Label, string Path)> WatchFolders = new();

    /// <summary>Nạp bản nhúng trong exe, hoặc file chỉ định (chỉ dùng khi phát triển: --rules).</summary>
    public static Allowlist Load(string? path)
    {
        if (path != null) return Parse(File.ReadAllText(path));
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("allowlist.json")
            ?? throw new InvalidOperationException("allowlist.json không có trong exe");
        return Parse(new StreamReader(s).ReadToEnd());
    }

    public static Allowlist Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var r = doc.RootElement;
        var a = new Allowlist { Version = r.GetProperty("version").GetString() ?? throw new InvalidDataException("thiếu version") };
        foreach (var b in r.GetProperty("browsers").EnumerateArray()) a.Browsers.Add(b.GetString()!);
        foreach (var w in r.GetProperty("work_apps").EnumerateArray())
            a.WorkApps[w.GetProperty("proc").GetString()!] = w.GetProperty("reading").GetBoolean();
        foreach (var w in r.GetProperty("work_web").EnumerateArray())
        {
            bool rd = w.GetProperty("reading").GetBoolean();
            if (w.TryGetProperty("domain", out var d)) a.WorkDomains.Add((d.GetString()!.ToLowerInvariant(), rd));
            else a.WorkUrls.Add((new Regex(w.GetProperty("url_regex").GetString()!, RegexOptions.IgnoreCase | RegexOptions.Compiled), rd));
        }
        foreach (var v in r.GetProperty("vendor_domains").EnumerateArray()) a.WorkDomains.Add((v.GetString()!.ToLowerInvariant(), false));
        var d365 = r.GetProperty("d365");
        foreach (var l in d365.GetProperty("po_labels").EnumerateArray()) a.PoLabels.Add(l.GetString()!);
        foreach (var l in d365.GetProperty("vendor_labels").EnumerateArray()) a.VendorLabels.Add(l.GetString()!);
        foreach (var f in r.GetProperty("watch_folders").EnumerateArray())
            a.WatchFolders.Add((f.GetProperty("label").GetString()!, f.GetProperty("path").GetString()!));
        return a;
    }

    /// <summary>
    /// Phân loại cửa sổ. Trình duyệt: theo URL (null = chưa đọc được URL → web chưa phân loại, không rõ tên miền).
    /// Trả về host chỉ để ghi tên miền cho web chưa phân loại.
    /// </summary>
    public (Cls Cls, string? Host, bool Reading) Classify(string proc, string? url)
    {
        if (Browsers.Contains(proc))
        {
            if (url == null) return (Cls.Web, null, false);
            string host = HostOf(url);
            foreach (var (re, rd) in WorkUrls) if (re.IsMatch(url)) return (Cls.Work, host, rd);
            foreach (var (p, rd) in WorkDomains) if (DomainMatch(host, p)) return (Cls.Work, host, rd);
            return (Cls.Web, host == "" ? null : host, false);
        }
        if (WorkApps.TryGetValue(proc, out bool r)) return (Cls.Work, null, r);
        return (Cls.Other, null, false);
    }

    public static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? (u.IsFile ? "file" : u.Host.ToLowerInvariant()) : "";

    /// <summary>"*.x.com" khớp x.com và mọi tên miền con; tên khác phải khớp đúng.</summary>
    public static bool DomainMatch(string host, string pattern) =>
        pattern.StartsWith("*.") ? host == pattern[2..] || host.EndsWith(pattern[1..], StringComparison.Ordinal) : host == pattern;
}

public static class Rules
{
    public const double ActiveLimitS = 180, ReadingLimitS = 600;

    /// <summary>Mục 3.5: &lt;3 phút = đang làm; 3–10 phút = đang đọc nếu cửa sổ là tài liệu/email/D365, ngược lại rời máy; &gt;10 phút = rời máy.</summary>
    public static Activity ClassifyActivity(double idleSeconds, bool readingCapable) =>
        idleSeconds < ActiveLimitS ? Activity.Active
        : idleSeconds <= ReadingLimitS && readingCapable ? Activity.Reading
        : Activity.Idle;

    /// <summary>Giá trị ô địa chỉ của trình duyệt thường bỏ "https://". Đưa về URL tuyệt đối; null nếu không phải URL.</summary>
    public static string? NormalizeOmnibox(string? v)
    {
        v = v?.Trim();
        if (string.IsNullOrEmpty(v) || v.Contains(' ')) return null;
        if (Regex.IsMatch(v, @"^[A-Za-z]:[\\/]")) v = "file:///" + v.Replace('\\', '/');
        else if (!v.Contains("://")) v = "https://" + v;
        return Uri.TryCreate(v, UriKind.Absolute, out var u) && (u.IsFile || u.Host.Contains('.') || u.Host == "localhost") ? v : null;
    }

    /// <summary>Form D365 = tham số mi= trên URL.</summary>
    public static string? QueryParam(string? url, string name)
    {
        if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        return HttpUtility.ParseQueryString(u.Query)[name];
    }

    static readonly Regex Email = new(@"[A-Za-z0-9._%+-]+@([A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+)", RegexOptions.Compiled);

    /// <summary>Chỉ lấy tên miền của địa chỉ email, không giữ phần tên.</summary>
    public static IEnumerable<string> EmailDomains(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        foreach (Match m in Email.Matches(text)) yield return m.Groups[1].Value.ToLowerInvariant();
    }
}
