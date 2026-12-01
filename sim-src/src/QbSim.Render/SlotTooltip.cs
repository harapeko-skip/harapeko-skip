namespace QbSim.Render;

/// <summary>保存枠のツールチップ(吹き出し)の位置・大きさ・図形。Python版 app.py の _show_slot_tooltip と assets_gen.generate_tooltip_bubble の移植。</summary>
public static class SlotTooltip
{
    public const int PadX = 16, PadY = 9, TailW = 16, TailH = 9, Radius = 12, Margin = 20, GapToButton = 12, BorderW = 2, Pad = BorderW + 1;
    public const uint Fill = 0x73339C, Border = 0xFF86CF;

    /// <summary>吹き出し(画像)を置く位置と大きさ。popX/popYは画面(ウィンドウ)左上からの座標。</summary>
    public sealed record Geometry(int PopX, int PopY, int PopW, int PopH, int BoxW, int BoxH, double TailCx);

    /// <summary>
    /// 枠番号によって吹き出しの向きを変える: 1〜3=左下部(長い名前は右へ伸びる)、4〜5=中央(左右対称)、6〜7=右下部(左へ伸びる)。
    /// <paramref name="screenW"/> より外へはみ出す場合は内側へ寄せ、しっぽがボタンの真上を指し続けるよう補正する。
    /// </summary>
    public static Geometry Compute(int idx, int textW, int textH, int btnX, int btnY, int btnW, int screenW)
    {
        int boxW = Math.Max(64, textW + PadX * 2), boxH = textH + PadY * 2;
        double anchorX = btnX + btnW / 2.0, tailCx, leftX;
        if (idx <= 3) { tailCx = Margin; leftX = anchorX - Margin; }
        else if (idx <= 5) { tailCx = boxW / 2.0; leftX = anchorX - boxW / 2.0; }
        else { tailCx = boxW - Margin; leftX = anchorX - (boxW - Margin); }

        double clampedX = Math.Min(Math.Max(leftX, 0), screenW - boxW);
        if (clampedX != leftX)
        {
            tailCx += leftX - clampedX;
            tailCx = Math.Min(Math.Max(tailCx, Radius + TailW / 2.0), boxW - Radius - TailW / 2.0);
            leftX = clampedX;
        }
        double totalH = boxH + TailH;
        // 位置は四捨五入(Pythonのround=銀行丸め)、幅・高さは切り上げ(枠線や尖った先端が1px欠けないように)
        int popW = (int)Math.Ceiling(boxW + Pad * 2.0), popH = (int)Math.Ceiling(totalH + Pad * 2.0);
        int popX = (int)Math.Round(leftX - Pad, MidpointRounding.ToEven);
        int popY = (int)Math.Round(btnY - GapToButton - totalH - Pad, MidpointRounding.ToEven);
        return new Geometry(popX, popY, popW, popH, boxW, boxH, tailCx);
    }

    /// <summary>
    /// 吹き出しの画像(角丸の本体+下向きの三角のしっぽ+縁)。枠の外は透明。
    /// Python版は4倍の大きさで描いて縮小し二値化していた。ここでは4×4の細かい点で面積の半分以上を覆うかで同じ二値にする。
    /// 縁は、本体を縦横2px(BorderW)ふくらませた輪(Python版のMaxFilterと同じ)。
    /// </summary>
    public static Bitmap Build(int width, int boxH, double tailCx)
    {
        const int ss = 4;
        int contentH = boxH + TailH, outW = width + Pad * 2, outH = contentH + Pad * 2;
        var shape = new bool[outW * outH];
        double ox = Pad * ss, oy = Pad * ss;
        double rx0 = ox, ry0 = oy, rx1 = ox + width * ss, ry1 = oy + boxH * ss, r = Radius * ss;
        double tcx = ox + tailCx * ss, tw = TailW * ss;
        double overlap = Math.Max(1, (int)(Radius * ss * 0.2));
        double ty0 = oy + boxH * ss - overlap, apexY = oy + contentH * ss - 1;

        bool InRoundRect(double x, double y)
        {
            if (x < rx0 || x > rx1 || y < ry0 || y > ry1) return false;
            double cx = x < rx0 + r ? rx0 + r : x > rx1 - r ? rx1 - r : x;
            double cy = y < ry0 + r ? ry0 + r : y > ry1 - r ? ry1 - r : y;
            return (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r;
        }
        bool InTail(double x, double y)
        {
            if (y < ty0 || y > apexY) return false;
            double t = (y - ty0) / (apexY - ty0);          // 0=付け根 1=先端
            double half = tw / 2 * (1 - t);
            return x >= tcx - half && x <= tcx + half;
        }
        for (int py = 0; py < outH; py++)
            for (int px = 0; px < outW; px++)
            {
                int hit = 0;
                for (int sy = 0; sy < ss; sy++)
                    for (int sx = 0; sx < ss; sx++)
                    {
                        double x = px * ss + sx + 0.5, y = py * ss + sy + 0.5;
                        if (InRoundRect(x, y) || InTail(x, y)) hit++;
                    }
                shape[py * outW + px] = hit * 2 >= ss * ss;
            }

        var bmp = new Bitmap(outW, outH);
        int k = BorderW;
        for (int py = 0; py < outH; py++)
            for (int px = 0; px < outW; px++)
            {
                bool inside = shape[py * outW + px], ring = false;
                if (!inside)
                    for (int dy = -k; dy <= k && !ring; dy++)
                        for (int dx = -k; dx <= k; dx++)
                        {
                            int qx = px + dx, qy = py + dy;
                            if (qx >= 0 && qy >= 0 && qx < outW && qy < outH && shape[qy * outW + qx]) { ring = true; break; }
                        }
                if (!inside && !ring) continue;
                uint c = inside ? Fill : Border;
                int o = (py * outW + px) * 4;
                bmp.Px[o] = (byte)c; bmp.Px[o + 1] = (byte)(c >> 8); bmp.Px[o + 2] = (byte)(c >> 16); bmp.Px[o + 3] = 255;   // BGRA
            }
        return bmp;
    }
}
