using static Droner.Platform.Native;

namespace Droner.Platform;

public sealed class Gray(int w, int h, byte[] p)
{
    public int W { get; } = w;
    public int H { get; } = h;
    public byte[] P { get; } = p;
    public byte this[int x, int y] => P[y * W + x];
}

/// <summary>Screen capture and a small grayscale template matcher (used to find a recorded spot again).</summary>
public static class Pixels
{
    public const int Snip = 40;

    public static Gray Capture(int x, int y, int w, int h)
    {
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var bmp = CreateCompatibleBitmap(screen, w, h);
        var old = SelectObject(dc, bmp);
        BitBlt(dc, 0, 0, w, h, screen, x, y, 0x00CC0020 | 0x40000000 /* SRCCOPY | CAPTUREBLT */);
        SelectObject(dc, old);
        var bi = new BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var bgra = new byte[w * h * 4];
        GetDIBits(dc, bmp, 0, (uint)h, bgra, ref bi, 0);
        DeleteObject(bmp); DeleteDC(dc); ReleaseDC(IntPtr.Zero, screen);
        var g = new byte[w * h];
        for (int i = 0, j = 0; i < g.Length; i++, j += 4) g[i] = (byte)((bgra[j] * 29 + bgra[j + 1] * 150 + bgra[j + 2] * 77) >> 8);
        return new Gray(w, h, g);
    }

    public static string Encode(Gray g) => $"{g.W}x{g.H}:{Convert.ToBase64String(g.P)}";

    public static Gray? Decode(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        try
        {
            int c = s.IndexOf(':'), x = s.IndexOf('x');
            int w = int.Parse(s.AsSpan(0, x)), h = int.Parse(s.AsSpan(x + 1, c - x - 1));
            var p = Convert.FromBase64String(s[(c + 1)..]);
            return p.Length == w * h ? new Gray(w, h, p) : null;
        }
        catch { return null; }
    }

    /// <summary>Flat areas (plain background) match anywhere, so they're useless as a clue.</summary>
    public static bool HasDetail(Gray g)
    {
        double sum = 0, sq = 0;
        foreach (var b in g.P) { sum += b; sq += b * b; }
        double mean = sum / g.P.Length;
        return sq / g.P.Length - mean * mean > 120;
    }

    /// <summary>Mean absolute difference of the needle placed at (x, y) in the hay; lower is better.</summary>
    public static double Score(Gray hay, Gray n, int x, int y, int sample = 1, double stopAbove = double.MaxValue)
    {
        long sum = 0; int count = 0;
        long limit = stopAbove == double.MaxValue ? long.MaxValue : (long)(stopAbove * (n.W / sample + 1) * (n.H / sample + 1));
        ReadOnlySpan<byte> h = hay.P, nd = n.P;
        for (int j = 0; j < n.H; j += sample)
        {
            var hr = h.Slice((y + j) * hay.W + x, n.W);
            var nr = nd.Slice(j * n.W, n.W);
            for (int i = 0; i < hr.Length; i += sample) sum += Math.Abs(hr[i] - nr[i]);
            count += (n.W + sample - 1) / sample;
            if (sum > limit) return double.MaxValue;
        }
        return (double)sum / count;
    }

    /// <summary>
    /// Best place for the needle inside the hay: its top-left corner and score (MaxValue = nothing close).
    /// Coarse pass on every other pixel, giving up early on hopeless spots; then refines the best few at full detail.
    /// </summary>
    public static (int X, int Y, double Score) Find(Gray hay, Gray n, int stride)
    {
        if (hay.W < n.W || hay.H < n.H) return (0, 0, double.MaxValue);
        var top = new List<(int x, int y, double s)>();
        // Spots scoring worse than this can't become a match (accepted at 20), even when a stride of 2 lands 1 px off
        double worstKept = stride > 1 ? 60 : 40;
        for (int y = 0; y <= hay.H - n.H; y += stride)
            for (int x = 0; x <= hay.W - n.W; x += stride)
            {
                double s = Score(hay, n, x, y, 2, worstKept);
                if (s == double.MaxValue) continue;
                top.Add((x, y, s));
                if (top.Count > 6) { top.Sort((a, b) => a.s.CompareTo(b.s)); top.RemoveAt(top.Count - 1); worstKept = top[^1].s; }
            }
        var best = (X: 0, Y: 0, Score: double.MaxValue);
        foreach (var (cx, cy, _) in top) // refine around each coarse candidate at full detail
            for (int y = Math.Max(0, cy - stride); y <= Math.Min(hay.H - n.H, cy + stride); y++)
                for (int x = Math.Max(0, cx - stride); x <= Math.Min(hay.W - n.W, cx + stride); x++)
                {
                    double s = Score(hay, n, x, y, 1, best.Score);
                    if (s < best.Score) best = (x, y, s);
                }
        return best;
    }
}
