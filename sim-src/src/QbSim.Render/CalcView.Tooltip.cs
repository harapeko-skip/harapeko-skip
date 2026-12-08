namespace QbSim.Render;

/// <summary>保存枠のツールチップ: 記録済みの枠にマウスを0.3秒乗せると、その武器の表示名を下向きのしっぽ付きの吹き出しで出す(Python版と同じ)。</summary>
public sealed partial class CalcView
{
    private const double TipDelayMs = 300;
    private int _tipSlot;
    private double _tipMs;
    private bool _tipSuppressed;
    private readonly Dictionary<(int W, int H, double Tail), Bitmap> _tipCache = new();

    private int SlotAt(int x, int y)
    {
        for (int i = 1; i <= 7; i++)
            if (In((SlotX0 + SlotPitch * (i - 1), SlotY, SlotSize, SlotSize), x, y)) return i;
        return 0;
    }

    private void TipMove(int x, int y)
    {
        int s = SlotAt(x, y);
        if (s == _tipSlot) return;
        _tipSlot = s; _tipMs = 0; _tipSuppressed = false;   // 別の枠へ移る・枠から出る→最初から数え直す
    }

    /// <summary>枠をクリックしたら吹き出しは消え、その枠から出て入り直すまで出さない(Python版と同じ)。</summary>
    private void TipClick() { _tipSuppressed = true; }

    /// <summary>マウスがウィンドウの外へ出た。</summary>
    public void MouseLeave() { _dirty = true; _tipSlot = 0; _tipMs = 0; }

    private void TipUpdate(double dtMs)
    {
        if (_tipSlot > 0 && !_tipSuppressed) _tipMs += dtMs;
    }

    private void DrawSlotTooltip()
    {
        if (_tipSlot == 0 || _tipSuppressed || _tipMs < TipDelayMs || _open != null || _dlg != Dlg.None) return;
        string? name = Model.SlotTooltipName(_tipSlot);
        if (name == null) return;   // 記録のない枠には出す名前がない
        // 幅は実際に描く太字11ptの字幅から決める(同梱フォントに無い字は標準フォントで描かれるので1文字ぶんとして数える)。行の高さはTkの実測=22
        int textW = (int)Math.Ceiling(_bold.WidthWithFallback(name, Px(11)));
        var g = SlotTooltip.Compute(_tipSlot, textW, 22, SlotX0 + SlotPitch * (_tipSlot - 1), SlotY, SlotSize, W);
        var key = (g.BoxW, g.BoxH, g.TailCx);
        if (!_tipCache.TryGetValue(key, out var bmp)) _tipCache[key] = bmp = SlotTooltip.Build(g.BoxW, g.BoxH, g.TailCx);

        // 吹き出しと重なる文字(背景側)は、吹き出しの外側の部分だけを残す(上部の武器名などを丸ごと消さない)
        HideTextsUnder(g.PopX, g.PopY, g.PopW, g.PopH);
        Frame.Blit(bmp, g.PopX, g.PopY);
        Texts.Add(Txt(name, g.PopX + SlotTooltip.Pad + g.BoxW / 2.0, g.PopY + SlotTooltip.Pad + g.BoxH / 2.0, 11, true, "FFFFFF", TextFont.Rounded, TextAnchor.Center));
    }

    /// <summary>
    /// 指定の四角形の下に隠れる部分の文字だけを隠す。重なる文字は消さず、同じ位置のまま、四角形の外側(左・右・上・下の4枚の切り取り範囲)だけを描く。
    /// 範囲は互いに重ならないので、重なり部分が二重に濃くなることはない。もとの切り取り範囲(Clip)があれば、その内側に限る。
    /// </summary>
    private void HideTextsUnder(int rx, int ry, int rw, int rh)
    {
        double rx1 = rx + rw, ry1 = ry + rh;
        var result = new List<TextItem>(Texts.Count + 8);
        foreach (var t in Texts)
        {
            var font = t.Font == TextFont.Maru ? _maru : t.Bold ? _bold : _reg;
            double w = font.WidthWithFallback(t.Text, t.SizePx) * (t.Bold ? 1.04 : 1.0);
            double x0 = t.Anchor == TextAnchor.Left ? t.X : t.Anchor == TextAnchor.Center ? t.X - w / 2 : t.X - w;
            bool hit = x0 < rx1 && x0 + w > rx && t.Y + t.SizePx / 2 > ry && t.Y - t.SizePx / 2 < ry1;
            if (!hit) { result.Add(t); continue; }
            double big = 100000;
            var parts = new[]
            {
                new ClipRect(-big, -big, rx, big),        // 左
                new ClipRect(rx1, -big, big, big),        // 右
                new ClipRect(rx, -big, rx1, ry),          // 上
                new ClipRect(rx, ry1, rx1, big),          // 下
            };
            foreach (var part in parts)
            {
                var c = part;
                if (t.Clip is ClipRect old)
                {
                    c = new ClipRect(Math.Max(c.X0, old.X0), Math.Max(c.Y0, old.Y0), Math.Min(c.X1, old.X1), Math.Min(c.Y1, old.Y1));
                }
                if (c.X1 <= c.X0 || c.Y1 <= c.Y0) continue;
                result.Add(t with { Clip = c });
            }
        }
        Texts.Clear();
        Texts.AddRange(result);
    }
}
