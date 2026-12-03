// Chạy Windows OCR trên một thư mục ảnh (ảnh agent đã chụp, giải mã bằng VTQTActivity.exe --dump)
// và đo tỷ lệ đọc được mã PO/NMP. Mục tiêu giai đoạn A: ≥ 9/10 ảnh D365 mẫu.
//
//   OcrTest <thư_mục_ảnh> [--truth dapan.csv] [--show-text]
//
// dapan.csv: mỗi dòng "tên_ảnh.jpg,PO00008914" (mã đúng phải đọc được trên ảnh đó).
// Không có --truth: in số ảnh đọc được ít nhất một mã.

using System.Diagnostics;
using System.Text;
using VTQTActivity;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

Console.OutputEncoding = Encoding.UTF8;
if (args.Length == 0 || !Directory.Exists(args[0]))
{
    Console.WriteLine("Cách dùng: OcrTest <thư_mục_ảnh> [--truth dapan.csv] [--show-text]");
    return 2;
}
string folder = args[0];
string? truthPath = args.SkipWhile(a => a != "--truth").Skip(1).FirstOrDefault();
bool showText = args.Contains("--show-text");

// 1. Ngôn ngữ OCR có sẵn trên máy
var available = OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToList();
Console.WriteLine("Ngôn ngữ OCR có sẵn: " + (available.Count == 0 ? "(không có)" : string.Join(", ", available)));
var engines = new List<(string Tag, OcrEngine Engine)>();
foreach (var want in new[] { "vi", "en" })
{
    string? tag = available.FirstOrDefault(t => t.Equals(want, StringComparison.OrdinalIgnoreCase) || t.StartsWith(want + "-", StringComparison.OrdinalIgnoreCase));
    var e = tag == null ? null : OcrEngine.TryCreateFromLanguage(new Language(tag));
    if (e != null) engines.Add((tag!, e));
    else Console.WriteLine($"THIẾU gói OCR '{want}': Settings > Time & Language > Language > thêm ngôn ngữ, bật 'Optical character recognition' (hoặc Add-WindowsCapability -Online -Name 'Language.OCR~~~{(want == "vi" ? "vi-VN" : "en-US")}~0.0.1.0' với quyền admin).");
}
if (engines.Count == 0) { Console.WriteLine("Không có bộ OCR nào dùng được."); return 1; }
Console.WriteLine($"Dùng: {string.Join(", ", engines.Select(e => e.Tag))}; kích thước ảnh tối đa {OcrEngine.MaxImageDimension}px");

// 2. Đáp án (nếu có)
var truth = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
if (truthPath != null)
    foreach (var line in File.ReadAllLines(truthPath))
    {
        var p = line.Split(',', 2, StringSplitOptions.TrimEntries);
        if (p.Length == 2 && p[1].Length > 0) truth[p[0]] = p[1];
    }

// 3. OCR từng ảnh
var files = Directory.EnumerateFiles(folder)
    .Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
    .OrderBy(f => f, StringComparer.Ordinal).ToList();
int withCode = 0, truthTotal = 0, truthHit = 0, upscaled = 0;
var totalMs = Stopwatch.StartNew();
foreach (var f in files)
{
    var sw = Stopwatch.StartNew();
    string name = Path.GetFileName(f);
    var (codes, text, scale) = await Recognize(f, engines);
    if (scale > 1) upscaled++;
    if (codes.Count > 0) withCode++;
    string verdict = "";
    if (truth.TryGetValue(name, out var expected))
    {
        truthTotal++;
        bool hit = codes.Contains(expected);
        if (hit) truthHit++;
        verdict = hit ? "  ĐÚNG" : $"  SAI (cần {expected})";
    }
    Console.WriteLine($"{name,-22} {sw.ElapsedMilliseconds,5} ms  x{scale}  {(codes.Count == 0 ? "-" : string.Join(" ", codes))}{verdict}");
    if (showText) Console.WriteLine("    " + text.Replace("\n", "\n    "));
}

Console.WriteLine();
Console.WriteLine($"{files.Count} ảnh, {totalMs.Elapsed.TotalSeconds:F1} s ({(files.Count > 0 ? totalMs.ElapsedMilliseconds / files.Count : 0)} ms/ảnh), {upscaled} ảnh phải phóng to x2");
Console.WriteLine($"Đọc được ít nhất 1 mã PO/NMP: {withCode}/{files.Count}");
if (truthTotal > 0)
{
    Console.WriteLine($"Tỷ lệ đọc đúng theo đáp án: {truthHit}/{truthTotal} = {100.0 * truthHit / truthTotal:F0}% (mục tiêu ≥ 90%)");
    return truthHit * 10 >= truthTotal * 9 ? 0 : 1;
}
return 0;

// Chạy mọi bộ OCR ở cỡ gốc; không ra mã nào thì phóng to x2 (chữ nhỏ trên màn hình 100% scale) rồi thử lại.
static async Task<(List<string> Codes, string Text, int Scale)> Recognize(string path, List<(string Tag, OcrEngine Engine)> engines)
{
    List<string> codes = new();
    string allText = "";
    foreach (int scale in new[] { 1, 2 })
    {
        using var bmp = await Load(path, scale);
        if (bmp == null) break;
        foreach (var (_, engine) in engines)
        {
            var result = await engine.RecognizeAsync(bmp);
            string text = string.Join("\n", result.Lines.Select(l => l.Text));
            allText += text + "\n";
            foreach (var c in Extract.Codes(text, ocr: true)) if (!codes.Contains(c)) codes.Add(c);
        }
        if (codes.Count > 0) return (codes, allText, scale);
    }
    return (codes, allText, 1);
}

static async Task<SoftwareBitmap?> Load(string path, int scale)
{
    using var fs = File.OpenRead(path);
    using var stream = fs.AsRandomAccessStream();
    var decoder = await BitmapDecoder.CreateAsync(stream);
    uint w = decoder.PixelWidth * (uint)scale, h = decoder.PixelHeight * (uint)scale;
    if (Math.Max(w, h) > OcrEngine.MaxImageDimension) return null;
    var transform = new BitmapTransform { ScaledWidth = w, ScaledHeight = h, InterpolationMode = BitmapInterpolationMode.Fant };
    return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
        ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
}
