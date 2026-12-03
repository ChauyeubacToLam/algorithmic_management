using System.Text;

namespace VTQTActivity;

/// <summary>Tự kiểm tra các hàm xử lý thuần (không cần D365/Outlook): VTQTActivity.exe --selfcheck</summary>
static class SelfCheck
{
    static int _pass, _fail;

    static void Check(bool ok, string name)
    {
        if (ok) _pass++;
        else { _fail++; Console.WriteLine("LỖI  " + name); }
    }

    static bool Same(List<string> got, params string[] want) => got.SequenceEqual(want);

    public static int Run()
    {
        // 1. Tách mã PO / NMP
        Check(Same(Extract.Codes("Purchase order PO00008914 -- NMP12345"), "PO00008914", "NMP12345"), "regex: PO và NMP");
        Check(Same(Extract.Codes("PO00008914_ThepTam_Britestone_Kiet.xlsx"), "PO00008914"), "regex: tên file Bước 13");
        Check(Same(Extract.Codes("?mi=PurchTable&po=PO00008914#x"), "PO00008914"), "regex: trong URL");
        Check(Same(Extract.Codes("PO00008914 PO00008914 po00008915"), "PO00008914"), "regex: bỏ trùng, phân biệt hoa thường");
        Check(Extract.Codes("PO0000891 PO000089141 XPO00008914 NMP1234 NMP123456").Count == 0, "regex: sai số chữ số / dính chữ");
        Check(Same(Extract.Codes("P000008914", ocr: true), "PO00008914"), "ocr: O đọc thành 0");
        Check(Same(Extract.Codes("PO 0000B9I4 và NMP1234S", ocr: true), "PO00008914", "NMP12345"), "ocr: khoảng trắng, B/I/S");
        Check(Extract.Codes("POSSIBLES POOLSIDE", ocr: true).Count == 0, "ocr: không bắt nhầm chữ");

        // 2. dHash và bỏ ảnh trùng (Hamming ≤ 4)
        var a = Gradient(320, 200, invert: false);
        ulong ha = Capture.DHash(a);
        var noisy = new GrayImage((byte[])a.Px.Clone(), a.W, a.H);
        var rnd = new Random(1);
        for (int i = 0; i < noisy.Px.Length; i++) noisy.Px[i] = (byte)Math.Clamp(noisy.Px[i] + rnd.Next(-3, 4), 0, 255);
        ulong hn = Capture.DHash(noisy), hb = Capture.DHash(Gradient(320, 200, invert: true));
        Check(Capture.IsDuplicate(ha, ha), "dhash: ảnh giống hệt là trùng");
        Check(Capture.Hamming(ha, hn) <= 4 && Capture.IsDuplicate(ha, hn), $"dhash: nhiễu nhẹ vẫn là trùng (d={Capture.Hamming(ha, hn)})");
        Check(Capture.Hamming(ha, hb) > 4 && !Capture.IsDuplicate(ha, hb), $"dhash: ảnh khác thì lưu (d={Capture.Hamming(ha, hb)})");
        Check(!Capture.IsDuplicate(null, ha), "dhash: ảnh đầu tiên của đoạn luôn lưu");
        Check(Capture.Hamming(0b1011, 0b0001) == 2, "hamming");

        // 3. Đang làm / đang đọc / rời máy (mục 3.5)
        Check(Rules.ClassifyActivity(60, false) == Activity.Active, "idle: 1 phút = đang làm");
        Check(Rules.ClassifyActivity(179.9, false) == Activity.Active, "idle: dưới 3 phút = đang làm");
        Check(Rules.ClassifyActivity(200, true) == Activity.Reading, "idle: 3–10 phút trên tài liệu = đang đọc");
        Check(Rules.ClassifyActivity(600, true) == Activity.Reading, "idle: đúng 10 phút trên tài liệu = đang đọc");
        Check(Rules.ClassifyActivity(200, false) == Activity.Idle, "idle: 3–10 phút trên cửa sổ khác = rời máy");
        Check(Rules.ClassifyActivity(601, true) == Activity.Idle, "idle: trên 10 phút = rời máy");

        // 4. Danh sách cho phép (bản nhúng trong exe)
        var r = Allowlist.Load(null);
        Check(r.Version.Length > 0, "allowlist: có version");
        Check(r.Classify("msedge.exe", "https://tosy.operations.dynamics.com/?cmp=tsy&mi=PurchTable") == (Cls.Work, "tosy.operations.dynamics.com", true), "allowlist: D365");
        Check(r.Classify("chrome.exe", "https://www.facebook.com/abc") == (Cls.Web, "www.facebook.com", false), "allowlist: web khác chỉ giữ tên miền");
        Check(r.Classify("msedge.exe", "https://dynamics.com.evil.example/x").Cls == Cls.Web, "allowlist: không khớp đuôi giả mạo");
        Check(r.Classify("msedge.exe", "https://evildynamics.com/x").Cls == Cls.Web, "allowlist: không khớp tên miền dính chữ");
        Check(r.Classify("msedge.exe", "file:///C:/Users/a/Downloads/PO00008914.pdf") == (Cls.Work, "file", true), "allowlist: PDF trong Edge");
        Check(r.Classify("msedge.exe", null) == (Cls.Web, null, false), "allowlist: trình duyệt chưa đọc được URL");
        Check(r.Classify("EXCEL.EXE", null) == (Cls.Work, null, true), "allowlist: Excel (không phân biệt hoa thường)");
        Check(r.Classify("slack.exe", null) == (Cls.Work, null, false), "allowlist: Slack không tính đang đọc");
        Check(r.Classify("notepad.exe", null).Cls == Cls.Other, "allowlist: tiến trình khác");

        // 5. Ô địa chỉ, form D365, tên miền email
        Check(Rules.NormalizeOmnibox("tosy.operations.dynamics.com/?mi=PurchTable") == "https://tosy.operations.dynamics.com/?mi=PurchTable", "omnibox: thêm https://");
        Check(Rules.NormalizeOmnibox(@"C:\Users\a\x.pdf") == "file:///C:/Users/a/x.pdf", "omnibox: file cục bộ");
        Check(Rules.NormalizeOmnibox("tìm kiếm gì đó") == null, "omnibox: đang gõ tìm kiếm thì bỏ");
        Check(Rules.QueryParam("https://x.dynamics.com/?cmp=tsy&mi=PurchTable", "mi") == "PurchTable", "form D365 từ mi=");
        Check(Rules.EmailDomains("Nguyen A <a.b@Britestone.com.vn>; x@tosy.vn").SequenceEqual(["britestone.com.vn", "tosy.vn"]), "email: chỉ lấy tên miền");

        // 6. DPAPI
        var blob = EventBuffer.Protect(Encoding.UTF8.GetBytes("{\"kind\":\"x\"}"));
        Check(Encoding.UTF8.GetString(EventBuffer.Unprotect(blob)) == "{\"kind\":\"x\"}", "dpapi: mã hóa rồi giải mã lại được");

        Console.WriteLine($"Tự kiểm tra: {_pass} đạt, {_fail} lỗi");
        return _fail == 0 ? 0 : 1;
    }

    static GrayImage Gradient(int w, int h, bool invert)
    {
        var px = new byte[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int v = x * 255 / (w - 1);
                px[y * w + x] = (byte)(invert ? 255 - v : v);
            }
        return new GrayImage(px, w, h);
    }
}
