using System.IO;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VTQTActivity;

/// <summary>Ảnh thang xám 8 bit, mỗi dòng W byte.</summary>
public sealed record GrayImage(byte[] Px, int W, int H);

/// <summary>Chụp cửa sổ đang dùng bằng GDI (mục 3.2). Không dùng Windows.Graphics.Capture (viền vàng trên Win10).</summary>
static class Capture
{
    /// <summary>Chụp vùng cửa sổ trên màn hình bằng BitBlt; ảnh đen hoàn toàn thì thử PrintWindow(PW_RENDERFULLCONTENT).</summary>
    public static GrayImage Grab(IntPtr hwnd, out string method)
    {
        method = "bitblt";
        if (Native.IsIconic(hwnd)) throw new CaptureSkip("minimized");
        if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out var r, 16) != 0 && !Native.GetWindowRect(hwnd, out r))
            throw new InvalidOperationException("không lấy được vị trí cửa sổ");

        // Cắt theo màn hình ảo (tọa độ vật lý vì process khai báo PerMonitorV2).
        int vx = Native.GetSystemMetrics(76), vy = Native.GetSystemMetrics(77);
        int vw = Native.GetSystemMetrics(78), vh = Native.GetSystemMetrics(79);
        int x0 = Math.Max(r.Left, vx), y0 = Math.Max(r.Top, vy);
        int x1 = Math.Min(r.Right, vx + vw), y1 = Math.Min(r.Bottom, vy + vh);
        int w = x1 - x0, h = y1 - y0;
        if (w < 32 || h < 32) throw new CaptureSkip("too_small");

        var img = Blt(IntPtr.Zero, x0, y0, w, h, null);
        if (Mean(img) < 2)
        {
            Native.GetWindowRect(hwnd, out var wr);
            img = Blt(hwnd, 0, 0, wr.Right - wr.Left, wr.Bottom - wr.Top, hwnd);
            method = "printwindow";
        }
        return img;
    }

    // Dùng lại bộ đệm giữa các lần chụp (chỉ luồng engine gọi) để không tạo ~10 MB rác LOH mỗi phút.
    static byte[] _bgra = [];

    static GrayImage Blt(IntPtr dcOwner, int x, int y, int w, int h, IntPtr? printHwnd)
    {
        IntPtr src = Native.GetDC(dcOwner), mem = Native.CreateCompatibleDC(src), bmp = Native.CreateCompatibleBitmap(src, w, h);
        IntPtr old = Native.SelectObject(mem, bmp);
        try
        {
            bool ok = printHwnd is IntPtr hw
                ? Native.PrintWindow(hw, mem, Native.PW_RENDERFULLCONTENT)
                : Native.BitBlt(mem, 0, 0, w, h, src, x, y, Native.SRCCOPY);
            if (!ok) throw new InvalidOperationException(printHwnd != null ? "PrintWindow lỗi" : "BitBlt lỗi");
            Native.SelectObject(mem, old);
            if (_bgra.Length < w * h * 4) _bgra = new byte[w * h * 4];
            var bgra = _bgra;
            var bi = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            if (Native.GetDIBits(mem, bmp, 0, (uint)h, bgra, ref bi, 0) == 0) throw new InvalidOperationException("GetDIBits lỗi");
            var gray = new byte[w * h];
            for (int i = 0, j = 0; i < gray.Length; i++, j += 4)
                gray[i] = (byte)((bgra[j] * 29 + bgra[j + 1] * 150 + bgra[j + 2] * 77) >> 8);
            return new GrayImage(gray, w, h);
        }
        finally
        {
            Native.DeleteObject(bmp); Native.DeleteDC(mem); Native.ReleaseDC(dcOwner, src);
        }
    }

    static double Mean(GrayImage g)
    {
        long s = 0;
        for (int i = 0; i < g.Px.Length; i += 97) s += g.Px[i];
        return (double)s / (g.Px.Length / 97 + 1);
    }

    /// <summary>JPEG thang xám chất lượng 80 bằng JpegBitmapEncoder của WPF.</summary>
    public static byte[] Jpeg(GrayImage g)
    {
        var bs = BitmapSource.Create(g.W, g.H, 96, 96, PixelFormats.Gray8, null, g.Px, g.W);
        var enc = new JpegBitmapEncoder { QualityLevel = 80 };
        enc.Frames.Add(BitmapFrame.Create(bs));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>dHash 64 bit: thu nhỏ về 9x8 (trung bình khối), so sánh từng cặp điểm kề nhau theo hàng ngang.</summary>
    public static ulong DHash(GrayImage g)
    {
        Span<double> cell = stackalloc double[72];
        for (int gy = 0; gy < 8; gy++)
        {
            int ya = gy * g.H / 8, yb = Math.Max(ya + 1, (gy + 1) * g.H / 8);
            for (int gx = 0; gx < 9; gx++)
            {
                int xa = gx * g.W / 9, xb = Math.Max(xa + 1, (gx + 1) * g.W / 9);
                long s = 0;
                for (int y = ya; y < yb; y++)
                {
                    int row = y * g.W;
                    for (int x = xa; x < xb; x++) s += g.Px[row + x];
                }
                cell[gy * 9 + gx] = (double)s / ((yb - ya) * (xb - xa));
            }
        }
        ulong h = 0; int bit = 0;
        for (int gy = 0; gy < 8; gy++)
            for (int gx = 0; gx < 8; gx++, bit++)
                if (cell[gy * 9 + gx] > cell[gy * 9 + gx + 1]) h |= 1UL << bit;
        return h;
    }

    public static int Hamming(ulong a, ulong b) => BitOperations.PopCount(a ^ b);

    /// <summary>Mục 3.3: khoảng cách Hamming ≤ 4 so với ảnh trước thì coi là màn hình không đổi.</summary>
    public static bool IsDuplicate(ulong? previous, ulong current) => previous is ulong p && Hamming(p, current) <= 4;
}

/// <summary>Bỏ qua lượt chụp vì lý do bình thường (thu nhỏ, quá bé), không phải lỗi.</summary>
sealed class CaptureSkip(string reason) : Exception(reason);
