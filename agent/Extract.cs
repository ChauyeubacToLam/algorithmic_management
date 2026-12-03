using System.Text;
using System.Text.RegularExpressions;

namespace VTQTActivity;

/// <summary>Tách mã PO / NMP khỏi văn bản (mục 7.2). Dùng chung cho agent và tools/ocr-test.</summary>
public static class Extract
{
    static readonly Regex Po = new(@"(?<![A-Za-z0-9])PO\d{8}(?!\d)", RegexOptions.Compiled);
    static readonly Regex Nmp = new(@"(?<![A-Za-z0-9])NMP\d{5}(?!\d)", RegexOptions.Compiled);

    // OCR hay nhầm O<->0, I/l<->1, S<->5, B<->8 và chèn khoảng trắng sau tiền tố.
    static readonly Regex PoOcr = new(@"(?<![A-Za-z0-9])P[O0]\s?([0-9OoIlSB]{8})(?![0-9])", RegexOptions.Compiled);
    static readonly Regex NmpOcr = new(@"(?<![A-Za-z0-9])NMP\s?([0-9OoIlSB]{5})(?![0-9])", RegexOptions.Compiled);

    /// <summary>Danh sách mã (không trùng, theo thứ tự xuất hiện). ocr=true: chấp nhận lỗi nhận dạng ký tự hay gặp.</summary>
    public static List<string> Codes(string? text, bool ocr = false)
    {
        var res = new List<string>();
        if (string.IsNullOrEmpty(text)) return res;
        if (!ocr)
        {
            foreach (Match m in Po.Matches(text)) Add(res, m.Value);
            foreach (Match m in Nmp.Matches(text)) Add(res, m.Value);
            return res;
        }
        foreach (Match m in PoOcr.Matches(text)) AddOcr(res, "PO", m.Groups[1].Value);
        foreach (Match m in NmpOcr.Matches(text)) AddOcr(res, "NMP", m.Groups[1].Value);
        return res;
    }

    static void AddOcr(List<string> res, string prefix, string body)
    {
        // Ít nhất một nửa là chữ số thật, tránh bắt nhầm chữ thường (vd "POSSIBLES").
        if (body.Count(char.IsAsciiDigit) * 2 < body.Length) return;
        var sb = new StringBuilder(prefix);
        foreach (char c in body)
            sb.Append(c switch { 'O' or 'o' => '0', 'I' or 'l' => '1', 'S' => '5', 'B' => '8', _ => c });
        Add(res, sb.ToString());
    }

    static void Add(List<string> res, string code) { if (!res.Contains(code)) res.Add(code); }
}
