using System.Runtime.InteropServices;

namespace QbSim.Render;

/// <summary>
/// 32bit BGRA(ストレートアルファ)のメモリ上の画像。画面全体をこの上に合成し、WPFには
/// 完成した1枚の画像として渡す。UIフレームワークに依存しないため、Linuxでも描画結果を画像に書き出して確認できる。
/// </summary>
public sealed class Bitmap
{
    public int W { get; }
    public int H { get; }
    public byte[] Px { get; }

    public Bitmap(int w, int h) { W = w; H = h; Px = new byte[w * h * 4]; }
    public Bitmap(int w, int h, byte[] px) { W = w; H = h; Px = px; }

    public Bitmap Clone() => new(W, H, (byte[])Px.Clone());
    public void CopyFrom(Bitmap o) => Buffer.BlockCopy(o.Px, 0, Px, 0, Px.Length);

    public void Fill(byte b, byte g, byte r, byte a)
    {
        // 1ピクセル=BGRAの4バイト(リトルエンディアンの32bit値では A<<24 | R<<16 | G<<8 | B)。まとめて塗る
        MemoryMarshal.Cast<byte, uint>(Px.AsSpan()).Fill(((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b);
    }

    public void FillRect(int x0, int y0, int x1, int y1, byte r, byte g, byte b, byte a = 255)
    {
        x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(W, x1); y1 = Math.Min(H, y1);
        if (x0 >= x1 || y0 >= y1 || a == 0) return;
        if (a == 255)
        {
            // 不透明は、1行ずつまとめて塗る
            var d32 = MemoryMarshal.Cast<byte, uint>(Px.AsSpan());
            uint v = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
            for (int y = y0; y < y1; y++) d32.Slice(y * W + x0, x1 - x0).Fill(v);
            return;
        }
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++) BlendPixel((y * W + x) * 4, b, g, r, a);
    }

    private void BlendPixel(int di, byte sb, byte sg, byte sr, int sa)
    {
        if (sa == 0) return;
        var d = Px;
        if (sa == 255) { d[di] = sb; d[di + 1] = sg; d[di + 2] = sr; d[di + 3] = 255; return; }
        int da = d[di + 3];
        if (da == 255)
        {
            int ia = 255 - sa;
            d[di] = (byte)((sb * sa + d[di] * ia + 127) / 255);
            d[di + 1] = (byte)((sg * sa + d[di + 1] * ia + 127) / 255);
            d[di + 2] = (byte)((sr * sa + d[di + 2] * ia + 127) / 255);
            return;
        }
        int oa = sa + da * (255 - sa) / 255;
        if (oa == 0) return;
        int dw = da * (255 - sa) / 255;
        d[di] = (byte)((sb * sa + d[di] * dw) / oa);
        d[di + 1] = (byte)((sg * sa + d[di + 1] * dw) / oa);
        d[di + 2] = (byte)((sr * sa + d[di + 2] * dw) / oa);
        d[di + 3] = (byte)oa;
    }

    /// <summary>src を (dx,dy) を左上として重ねる。clip は描画を許す範囲(X: clipX0..clipX1)。</summary>
    public void Blit(Bitmap src, int dx, int dy, int clipX0 = int.MinValue, int clipX1 = int.MaxValue)
    {
        int sx0 = 0, sy0 = 0, sx1 = src.W, sy1 = src.H;
        int cx0 = Math.Max(0, clipX0), cx1 = Math.Min(W, clipX1);
        if (dx < cx0) sx0 = cx0 - dx;
        if (dx + src.W > cx1) sx1 = cx1 - dx;
        if (dy < 0) sy0 = -dy;
        if (dy + src.H > H) sy1 = H - dy;
        if (sx0 >= sx1 || sy0 >= sy1) return;
        // 32bit値(A<<24|R<<16|G<<8|B)で読み書きし、透明は飛ばし、不透明はそのままコピーする(半透明だけ混ぜ合わせる)
        var s32 = MemoryMarshal.Cast<byte, uint>(src.Px.AsSpan());
        var d32 = MemoryMarshal.Cast<byte, uint>(Px.AsSpan());
        for (int sy = sy0; sy < sy1; sy++)
        {
            int si = sy * src.W + sx0;
            int di = (dy + sy) * W + dx + sx0;
            for (int sx = sx0; sx < sx1; sx++, si++, di++)
            {
                uint v = s32[si];
                uint a = v >> 24;
                if (a == 0) continue;
                if (a == 255) d32[di] = v;
                else BlendPixel(di * 4, (byte)v, (byte)(v >> 8), (byte)(v >> 16), (int)a);
            }
        }
    }

    /// <summary>src の一部分(sx,sy,sw,sh)だけを (dx,dy) に重ねる(アニメの連番ストリップから1コマを描く用。コピーを作らない)。</summary>
    public void BlitRegion(Bitmap src, int sx, int sy, int sw, int sh, int dx, int dy)
    {
        int x0 = Math.Max(0, -dx), y0 = Math.Max(0, -dy), x1 = Math.Min(sw, W - dx), y1 = Math.Min(sh, H - dy);
        var s32 = MemoryMarshal.Cast<byte, uint>(src.Px.AsSpan());
        var d32 = MemoryMarshal.Cast<byte, uint>(Px.AsSpan());
        for (int y = y0; y < y1; y++)
        {
            int si = (sy + y) * src.W + sx + x0, di = (dy + y) * W + dx + x0;
            for (int x = x0; x < x1; x++, si++, di++)
            {
                uint v = s32[si];
                uint a = v >> 24;
                if (a == 0) continue;
                if (a == 255) d32[di] = v;
                else BlendPixel(di * 4, (byte)v, (byte)(v >> 8), (byte)(v >> 16), (int)a);
            }
        }
    }

    /// <summary>中心 (cx,cy) に重ねる。</summary>
    public void BlitCentered(Bitmap src, double cx, double cy, int clipX0 = int.MinValue, int clipX1 = int.MaxValue) =>
        Blit(src, (int)Math.Round(cx - src.W / 2.0), (int)Math.Round(cy - src.H / 2.0), clipX0, clipX1);

    public Bitmap Crop(int x, int y, int w, int h)
    {
        var o = new Bitmap(w, h);
        for (int yy = 0; yy < h; yy++)
        {
            int sy = y + yy;
            if (sy < 0 || sy >= H) continue;
            int sx0 = Math.Max(0, x), sx1 = Math.Min(W, x + w);
            if (sx0 >= sx1) continue;
            Buffer.BlockCopy(Px, (sy * W + sx0) * 4, o.Px, (yy * w + (sx0 - x)) * 4, (sx1 - sx0) * 4);
        }
        return o;
    }

    /// <summary>整数倍の最近傍拡大(ドット絵用)。</summary>
    public Bitmap ScaleNearest(int k)
    {
        var o = new Bitmap(W * k, H * k);
        for (int y = 0; y < o.H; y++)
            for (int x = 0; x < o.W; x++)
                Buffer.BlockCopy(Px, ((y / k) * W + x / k) * 4, o.Px, (y * o.W + x) * 4, 4);
        return o;
    }

    /// <summary>面積平均による縮小/拡大(顔アイコン等の滑らかな縮小用)。</summary>
    public Bitmap ResizeBox(int nw, int nh)
    {
        var o = new Bitmap(nw, nh);
        double sx = (double)W / nw, sy = (double)H / nh;
        for (int y = 0; y < nh; y++)
            for (int x = 0; x < nw; x++)
            {
                double fx0 = x * sx, fx1 = (x + 1) * sx, fy0 = y * sy, fy1 = (y + 1) * sy;
                double sr = 0, sg = 0, sb = 0, sa = 0, wsum = 0;
                for (int yy = (int)fy0; yy < Math.Min(H, (int)Math.Ceiling(fy1)); yy++)
                {
                    double wy = Math.Min(fy1, yy + 1) - Math.Max(fy0, yy);
                    for (int xx = (int)fx0; xx < Math.Min(W, (int)Math.Ceiling(fx1)); xx++)
                    {
                        double w = wy * (Math.Min(fx1, xx + 1) - Math.Max(fx0, xx));
                        int i = (yy * W + xx) * 4;
                        double a = Px[i + 3] * w; // アルファ加重平均(縁の色にじみ防止)
                        sb += Px[i] * a; sg += Px[i + 1] * a; sr += Px[i + 2] * a; sa += a; wsum += w;
                    }
                }
                int o4 = (y * nw + x) * 4;
                if (sa > 0 && wsum > 0)
                {
                    o.Px[o4] = (byte)Math.Round(sb / sa); o.Px[o4 + 1] = (byte)Math.Round(sg / sa);
                    o.Px[o4 + 2] = (byte)Math.Round(sr / sa); o.Px[o4 + 3] = (byte)Math.Round(sa / wsum);
                }
            }
        return o;
    }

    public Bitmap Darken(double factor)
    {
        var o = Clone();
        for (int i = 0; i < o.Px.Length; i += 4)
        {
            o.Px[i] = (byte)(o.Px[i] * factor); o.Px[i + 1] = (byte)(o.Px[i + 1] * factor); o.Px[i + 2] = (byte)(o.Px[i + 2] * factor);
        }
        return o;
    }
}

public static class BitmapExtensions
{
    private static void Stamp(Bitmap b, int x, int y, int w, byte r, byte g, byte bl) =>
        b.FillRect(x - w / 2, y - w / 2, x - w / 2 + w, y - w / 2 + w, r, g, bl);

    /// <summary>太さwの線(Tkのcanvas線と同様に、アンチエイリアス無し)。dashOn/dashOffが正なら破線(始点から数えて 描く/描かない を繰り返す)。</summary>
    public static void DrawLine(this Bitmap b, double x0, double y0, double x1, double y1, int w, byte r, byte g, byte bl, int dashOn = 0, int dashOff = 0)
    {
        double len = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
        int n = Math.Max(1, (int)Math.Ceiling(len));
        for (int i = 0; i <= n; i++)
        {
            if (dashOn > 0 && i % (dashOn + dashOff) >= dashOn) continue;
            double t = i / (double)n;
            Stamp(b, (int)Math.Round(x0 + (x1 - x0) * t), (int)Math.Round(y0 + (y1 - y0) * t), w, r, g, bl);
        }
    }

    /// <summary>楕円(外接矩形 x0,y0,x1,y1)の弧。角度は3時方向を0度とする反時計回り(Tkのarcと同じ)。</summary>
    public static void DrawArc(this Bitmap b, double x0, double y0, double x1, double y1, double startDeg, double extentDeg, int w, byte r, byte g, byte bl)
    {
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, rx = (x1 - x0) / 2, ry = (y1 - y0) / 2;
        double step = 0.5 / Math.Max(1.0, Math.Max(rx, ry));
        for (double a = startDeg * Math.PI / 180; a <= (startDeg + extentDeg) * Math.PI / 180; a += step)
            Stamp(b, (int)Math.Round(cx + rx * Math.Cos(a)), (int)Math.Round(cy - ry * Math.Sin(a)), w, r, g, bl);
    }

    /// <summary>円の輪郭(太さw)。</summary>
    public static void DrawRing(this Bitmap b, double cx, double cy, double rad, int w, byte r, byte g, byte bl) =>
        b.DrawArc(cx - rad, cy - rad, cx + rad, cy + rad, 0, 360, w, r, g, bl);

    /// <summary>半透明の塗りつぶし円(爆発範囲の表示用)。</summary>
    public static void FillCircle(this Bitmap b, double cx, double cy, double r, byte red, byte green, byte blue, byte a)
    {
        int x0 = (int)Math.Floor(cx - r), x1 = (int)Math.Ceiling(cx + r), y0 = (int)Math.Floor(cy - r), y1 = (int)Math.Ceiling(cy + r);
        for (int y = Math.Max(0, y0); y < Math.Min(b.H, y1); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(b.W, x1); x++)
                if ((x + 0.5 - cx) * (x + 0.5 - cx) + (y + 0.5 - cy) * (y + 0.5 - cy) <= r * r)
                    b.FillRect(x, y, x + 1, y + 1, red, green, blue, a);
    }

    /// <summary>不透明ピクセルの外接矩形(画像の「中身」の範囲)。</summary>
    public static (int X0, int Y0, int X1, int Y1)? ContentBounds(this Bitmap b)
    {
        int x0 = b.W, y0 = b.H, x1 = -1, y1 = -1;
        for (int y = 0; y < b.H; y++)
            for (int x = 0; x < b.W; x++)
                if (b.Px[(y * b.W + x) * 4 + 3] != 0) { x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x + 1); y1 = Math.Max(y1, y + 1); }
        return x1 < 0 ? null : (x0, y0, x1, y1);
    }
}
