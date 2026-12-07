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

        // 吹き出しの下に隠れる文字(背景側)を取り除いてから重ねる
        Texts.RemoveAll(t =>
        {
            double w = (t.Bold ? _bold : _reg).Width(t.Text, t.SizePx);
            double x0 = t.Anchor == TextAnchor.Left ? t.X : t.Anchor == TextAnchor.Center ? t.X - w / 2 : t.X - w;
            return x0 < g.PopX + g.PopW && x0 + w > g.PopX && t.Y + t.SizePx / 2 > g.PopY && t.Y - t.SizePx / 2 < g.PopY + g.PopH;
        });
        Frame.Blit(bmp, g.PopX, g.PopY);
        Texts.Add(Txt(name, g.PopX + SlotTooltip.Pad + g.BoxW / 2.0, g.PopY + SlotTooltip.Pad + g.BoxH / 2.0, 11, true, "FFFFFF", TextFont.Rounded, TextAnchor.Center));
    }
}
