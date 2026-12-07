using QbSim.Core.Calc;
using QbSim.Core.Data;

namespace QbSim.Render;

/// <summary>
/// 武器計算機の画面(1320x880)。状態と表示内容は <see cref="CalcModel"/>、ここはその描画と入力(ドロップダウン・スロット・スクロール)。
/// 静的な装飾は Python版と同じ処理で作った背景画像(assets/calc/background.png)を使い、文字だけを <see cref="Texts"/> として返す。
/// 配置はPython版(Tkのpack)を実行して得た各部品の座標・寸法に合わせ、列の位置は文字幅(TtfFont)から決める。
/// </summary>
public sealed partial class CalcView
{
    public const int W = 1320, H = 880;

    private enum Dd { Weapon, WeaponLv, Quality, QualityLv, Tier, Prefix, PrefixLv }

    private sealed record Field(Dd Id, int X, int Y, int W, int H, bool Blue, int Pt, bool Bold, int TextX, int IconX, int ArrowX, int ArrowY, int ArrowW, int ArrowCharX, int ArrowCharY);

    private const string FieldBg = "3A3050";
    private static readonly Field[] Fields =
    {
        new(Dd.Weapon, 44, 42, 280, 42, false, 12, false, 92, 55, 287, 48, 32, 0, 0),
        new(Dd.WeaponLv, 334, 42, 76, 42, true, 12, true, 340, 0, 0, 0, 0, 396, 63),
        new(Dd.Quality, 44, 310, 280, 42, false, 12, false, 50, 0, 287, 316, 32, 0, 0),
        new(Dd.QualityLv, 334, 310, 76, 42, true, 12, true, 340, 0, 0, 0, 0, 396, 331),
        new(Dd.Tier, 44, 496, 128, 38, false, 11, false, 50, 0, 136, 500, 30, 0, 0),   // 幅118→128: 矢印(30px)が見切れないよう右へ広げた
        new(Dd.Prefix, 180, 496, 220, 38, false, 11, false, 186, 0, 363, 500, 32, 0, 0),
        new(Dd.PrefixLv, 408, 496, 76, 38, true, 11, true, 414, 0, 0, 0, 0, 470, 515),
    };

    private const int ItemH = 32, MaxVisible = 10, ScrollBtnW = 26;
    private const int BodyX = 640, BodyTop = 176, ViewTop = 172, ViewH = 660, ViewRight = 994;
    private const int ScrollStep = ViewH / 10; // Tkのcanvasの「1 unit」=表示窓の高さの1/10
    private const int SlotX0 = 894, SlotPitch = 25, SlotY = 130, SlotSize = 22;
    private static readonly (int X, int Y, int W, int H) EditBtn = (420, 42, 76, 42), BtnToggle = (26, 742, 150, 50), BtnReset = (196, 742, 150, 50), BtnSim = (26, 806, 320, 44),
        Minimize = (1225, 17, 32, 32), Close = (1267, 17, 32, 32), ChevDown = (1208, 130, 22, 22), ChevUp = (1234, 130, 22, 22);

    private readonly AssetStore _a;
    private readonly GameData _d;
    private readonly Bitmap _bg;
    private readonly TtfFont _reg, _bold, _maru;
    private readonly Bitmap?[] _icons;
    private readonly Bitmap _arrow, _reset, _chevUp, _chevDown;
    private readonly Bitmap[] _slotEmpty = new Bitmap[8], _slotFilled = new Bitmap[8];
    private readonly Dictionary<string, Bitmap?> _iconByName = new();

    public CalcModel Model { get; }
    public Bitmap Frame { get; } = new(W, H);
    public List<TextItem> Texts { get; } = new();

    // 画面側の状態
    private Dd? _open;
    private int _openScroll;
    private int _hoverRow = -1;
    private int _bodyScroll;
    private int _contentBottom;
    private (int X, int Y, int W, int H)? _popup;
    private string? _notice;
    private int _holdDir;           // 一覧の▲▼を押している間のスクロール方向
    private double _holdMs;
    private double _holdNext;

    public CalcView(AssetStore assets, GameData data, SlotStore store, string calcAssetsDir, string fontsDir)
    {
        _a = assets;
        _d = data;
        Model = new CalcModel(data, store);
        _bg = _a.Load(Path.Combine(calcAssetsDir, "background.png"));
        _reg = new TtfFont(Path.Combine(fontsDir, "MPLUSRounded1c-Regular.ttf"));
        _bold = new TtfFont(Path.Combine(fontsDir, "MPLUSRounded1c-Bold.ttf"));
        _maru = new TtfFont(Directory.EnumerateFiles(fontsDir, "Kosugi*Maru*.ttf").FirstOrDefault()
                            ?? Path.Combine(fontsDir, "MPLUSRounded1c-Bold.ttf"));
        _icons = new Bitmap?[data.WeaponOrder.Count];
        for (int i = 0; i < _icons.Length; i++)
        {
            string p = Path.Combine(calcAssetsDir, "icons", i + ".png");
            _icons[i] = File.Exists(p) ? _a.Load(p) : null;
            _iconByName[data.WeaponOrder[i]] = _icons[i];
        }
        _arrow = _a.Load(Path.Combine(calcAssetsDir, "arrow.png"));
        _reset = _a.Load(Path.Combine(calcAssetsDir, "reset_icon.png"));
        _chevUp = _a.Load(Path.Combine(calcAssetsDir, "chevron_up.png"));
        _chevDown = _a.Load(Path.Combine(calcAssetsDir, "chevron_down.png"));
        LoadDialogAssets(calcAssetsDir);
        for (int i = 1; i <= 7; i++)
        {
            _slotEmpty[i] = _a.Load(Path.Combine(calcAssetsDir, $"slot_empty_{i}.png"));
            _slotFilled[i] = _a.Load(Path.Combine(calcAssetsDir, $"slot_filled_{i}.png"));
        }
        Render();
    }

    // ================== 寸法の補助 ==================
    private static int Px(int pt) => (int)Math.Round(pt * 96 / 72.0);
    private double Width(string t, int pt, bool bold) => (bold ? _bold : _reg).Width(t, Px(pt));
    /// <summary>Tkのラベルの幅(文字幅+余白)。実測では 文字幅の切り上げ+1 に合う。</summary>
    private int LabelW(string t, int pt, bool bold) => (int)Math.Ceiling(Width(t, pt, bold)) + 1;

    private static uint Rgb(string hex) => Convert.ToUInt32(hex.TrimStart('#'), 16);

    private TextItem Txt(string text, double x, double cy, int pt, bool bold, string color, TextFont font = TextFont.Rounded,
        TextAnchor anchor = TextAnchor.Left, ClipRect? clip = null) =>
        new(text, x, cy, anchor, Px(pt), bold, Rgb(color), 1.0, null, font, clip);

    // ================== 値の取得 ==================
    private string ShownValue(Dd id) => id switch
    {
        Dd.Weapon => Model.Weapon,
        Dd.WeaponLv => $"Lv{Model.WeaponLv}",
        Dd.Quality => Model.Quality,
        Dd.QualityLv => $"Lv{Model.QualityLv}",
        Dd.Tier => Model.TierShown,
        Dd.Prefix => Model.PrefixShown,
        _ => Model.PrefixLvShown,
    };

    private IReadOnlyList<string> Values(Dd id) => id switch
    {
        Dd.Weapon => Model.WeaponValues,
        Dd.WeaponLv => new[] { "Lv0", "Lv1", "Lv2", "Lv3" },
        Dd.Quality => Model.QualityValues,
        Dd.QualityLv => new[] { "Lv0", "Lv1", "Lv2" },
        Dd.Tier => Model.TierValues,
        Dd.Prefix => Model.PrefixNames,
        _ => Model.PrefixLvs,
    };

    private void Pick(Dd id, string v)
    {
        switch (id)
        {
            case Dd.Weapon: Model.OnWeaponChange(v); break;
            case Dd.WeaponLv: Model.OnWeaponLvChange(int.Parse(v[2..])); break;
            case Dd.Quality: Model.OnQualityChange(v); break;
            case Dd.QualityLv: Model.OnQualityLvChange(int.Parse(v[2..])); break;
            case Dd.Tier: Model.OnTierChange(v); break;
            case Dd.Prefix: Model.OnPrefixChange(v); break;
            default: Model.OnPrefixLvChange(v); break;
        }
        _notice = Model.Notice; Model.Notice = null;
        _bodyScroll = 0;
        HandlePending();   // 「登録する(…)」を選んだときは、名前を入れるダイアログを開く
    }

    // ================== 入力 ==================
    private static bool In((int X, int Y, int W, int H) r, int x, int y) => x >= r.X && x < r.X + r.W && y >= r.Y && y < r.Y + r.H;

    public WindowAction MouseDown(int x, int y, bool right = false)
    {
        _dirty = true;
        _notice = null;
        // ダイアログが開いている間は、背景への操作をすべて受け止める(Python版と同じ疑似モーダル)
        if (_dlg != Dlg.None) { DialogMouseDown(x, y, right); return WindowAction.None; }
        // 開いている一覧が最優先
        if (_open is Dd openId && _popup is { } pr)
        {
            if (In(pr, x, y))
            {
                var vals = Values(openId);
                int visible = Math.Min(vals.Count, MaxVisible);
                bool hasScroll = HasArrowColumn(openId, vals.Count);
                int listW = pr.W - (hasScroll ? ScrollBtnW + 4 : 0);
                if (hasScroll && x >= pr.X + listW + 2)
                {
                    int row = (y - pr.Y - 1) / ItemH;
                    int dir = row == 0 ? -1 : row == visible - 1 ? 1 : 0;
                    // 項目が少なくて動かせないときは、押しても何も起きない(▲▼は薄く表示しているだけ)
                    if (dir != 0 && vals.Count > MaxVisible) { ScrollList(dir); _holdDir = dir; _holdMs = 0; _holdNext = 300; } // 押した瞬間に1回、0.3秒後から60msごと
                }
                else
                {
                    int row = (y - pr.Y - 1) / ItemH;
                    int idx = _openScroll + row;
                    if (y >= pr.Y + 1 && row >= 0 && row < visible && idx < vals.Count) { _open = null; Pick(openId, vals[idx]); }
                }
                return WindowAction.None;
            }
            // 一覧の外をクリック: 閉じる(同じ欄を押した場合は閉じるだけ)
            _open = null;
            var f0 = Fields.First(f => f.Id == openId);
            if (In((f0.X, f0.Y, f0.W, f0.H), x, y)) return WindowAction.None;
        }

        if (In(Close, x, y)) return WindowAction.Close;
        if (In(Minimize, x, y)) return WindowAction.Minimize;
        if (Model.IsEditWeapon && In(EditBtn, x, y)) { OpenEditDialog(); return WindowAction.None; }
        foreach (var f in Fields)
            if (In((f.X, f.Y, f.W, f.H), x, y)) { OpenList(f); return WindowAction.None; }
        if (In(BtnToggle, x, y)) { Model.ToggleMode(); _bodyScroll = 0; return WindowAction.None; }
        if (In(BtnReset, x, y)) { Model.Reset(); _bodyScroll = 0; return WindowAction.None; }
        if (In(BtnSim, x, y)) return WindowAction.Simulator;
        for (int i = 1; i <= 7; i++)
            if (In((SlotX0 + SlotPitch * (i - 1), SlotY, SlotSize, SlotSize), x, y))
            { TipClick(); if (right) Model.SlotRightClick(i); else Model.SlotClick(i); _bodyScroll = 0; return WindowAction.None; }
        if (In(ChevDown, x, y)) { ScrollBody(1); return WindowAction.None; }
        if (In(ChevUp, x, y)) { ScrollBody(-1); return WindowAction.None; }
        return WindowAction.Drag;
    }

    public void MouseUp() { _dirty = true; _holdDir = 0; if (_dlg != Dlg.None) DialogMouseUp(); }

    /// <summary>経過時間(ms)を渡す。一覧の▲▼の押しっぱなしスクロールに使う。</summary>
    public void Update(double dtMs)
    {
        if (_dlg != Dlg.None) { DialogUpdate(dtMs); return; }
        TipUpdate(dtMs);
        if (_holdDir == 0 || _open == null) { _holdDir = 0; return; }
        _holdMs += dtMs;
        while (_holdMs >= _holdNext) { ScrollList(_holdDir); _holdNext += 60; }
    }

    public void MouseMove(int x, int y)
    {
        _dirty = true;
        if (_dlg != Dlg.None) { DialogMouseMove(x, y); return; }
        TipMove(x, y);
        _hoverRow = -1;
        if (_open != null && _popup is { } pr && In(pr, x, y)) _hoverRow = (y - pr.Y - 1) / ItemH;
    }

    public void MouseWheel(int x, int y, int delta)
    {
        _dirty = true;
        if (_dlg != Dlg.None) return;
        int dir = delta > 0 ? -1 : 1;
        if (_open != null && _popup is { } pr && In(pr, x, y)) { ScrollList(dir); return; }
        if (_open == null && x >= 628 && x < 1272 && y >= 42) ScrollBody(dir);
    }

    private void OpenList(Field f)
    {
        var vals = Values(f.Id);
        if (vals.Count == 0) return;
        _open = f.Id;
        // 項目数が多い一覧は、Python版と同じく接頭語のみ1行ぶんずらして開く(選択位置には合わせない)
        _openScroll = f.Id == Dd.Prefix && vals.Count > MaxVisible ? 1 : 0;
    }

    /// <summary>一覧の右に▲▼の列を出すか。項目が多いとき(スクロールが要る)は常に。接頭語は、項目が少なくても出す(武器と同じ見た目にそろえる。動かせないときは薄く表示)。</summary>
    private static bool HasArrowColumn(Dd id, int count) => count > MaxVisible || id == Dd.Prefix;

    private void ScrollList(int dir)
    {
        if (_open is not Dd id) return;
        int max = Math.Max(0, Values(id).Count - MaxVisible);
        _openScroll = Math.Clamp(_openScroll + dir, 0, max);
    }

    private void ScrollBody(int dir) =>
        _bodyScroll = Math.Clamp(_bodyScroll + dir * ScrollStep, 0, Math.Max(0, _contentBottom - ViewTop - ViewH));

    // ================== 描画 ==================
    // 軽量化: 操作も時間経過による変化も無いフレームは、描き直さない(スマホの発熱・電池の節約)。
    // 画面が変わりうるのは、①入力(マウス・ホイール・入力欄)があったとき ②ダイアログが開いている間 ③▲▼の押しっぱなしの間 ④保存枠の吹き出しが出る頃(ホバー0.3秒)
    private bool _dirty = true;

    /// <summary>このフレームで描き直す必要があるか(呼ぶと、入力による「変わった」の印は消える)。</summary>
    public bool ConsumeRenderNeed()
    {
        bool need = _dirty || _dlg != Dlg.None || _holdDir != 0 || (_tipSlot > 0 && !_tipSuppressed && _tipMs < TipDelayMs + 150);
        _dirty = false;
        return need;
    }

    public void Render()
    {
        Frame.CopyFrom(_bg);
        Texts.Clear();
        DrawFields();
        DrawEditButton();
        DrawPreviews();
        DrawButtons();
        DrawResult();
        DrawPopup();
        DrawSlotTooltip();
        if (_notice != null) Texts.Add(Txt(_notice, 52, 730, 11, true, CalcEngine.Bad));
        DrawDialog();
    }

    private void DrawFields()
    {
        foreach (var f in Fields)
        {
            Frame.FillRect(f.X, f.Y, f.X + f.W, f.Y + f.H, f.Blue ? (byte)0x5A : (byte)0x3A, f.Blue ? (byte)0x6C : (byte)0x30, f.Blue ? (byte)0xFF : (byte)0x50);
            string shown = ShownValue(f.Id);
            int cy = f.Y + f.H / 2;
            if (f.Id == Dd.Weapon && IconOf(shown) is { } ic) Frame.Blit(ic, f.IconX, f.Y + (f.H - ic.H) / 2);
            Texts.Add(Txt(shown, f.TextX + 1, cy, f.Pt, f.Bold, "FFFFFF"));
            if (f.ArrowW > 0) Frame.Blit(_arrow, f.ArrowX, f.ArrowY, f.X, f.X + f.W - 6 > f.ArrowX + f.ArrowW ? f.ArrowX + f.ArrowW : f.X + f.W);
            else Texts.Add(Txt("▼", f.ArrowCharX, f.ArrowCharY, 9, false, "FFFFFF", TextFont.Rounded, TextAnchor.Center));
        }
    }

    /// <summary>武器のアイコン。登録した武器は、登録元の「登録する(…)」と同じ種別のアイコンを使う(Python版と同じ)。</summary>
    private Bitmap? IconOf(string name) =>
        _iconByName.TryGetValue(name, out var b) ? b
        : Model.TriggerOf(name) is { } t && _iconByName.TryGetValue(t, out var b2) ? b2 : null;

    private void DrawEditButton()
    {
        if (!Model.IsEditWeapon) return;
        Frame.FillRect(EditBtn.X, EditBtn.Y, EditBtn.X + EditBtn.W, EditBtn.Y + EditBtn.H, 0x5A, 0x6C, 0xFF);
        Texts.Add(Txt("Edit", EditBtn.X + EditBtn.W / 2, EditBtn.Y + EditBtn.H / 2, 12, true, "FFFFFF", TextFont.Rounded, TextAnchor.Center));
    }

    private void DrawPreviews()
    {
        // 武器: 情報列+効果の列(列の間隔16px)
        DrawPreview(Model.WeaponPreview, 52, 94, 16);
        DrawPreview(Model.QualityPreview, 52, 362, 20);
        DrawPreview(Model.PrefixPreview, 52, 546, 20, PrefixPanelRows);
    }

    /// <summary>接頭語の枠(下端y=722)に、項目(1行22px、先頭y=546)が収まる最大行数。これを超える項目は、右の列へ続ける。</summary>
    private const int PrefixPanelRows = 7;

    /// <param name="maxRows">1列に並べる項目の最大数。超えた分は、1列目の右に新しい列(同じ高さから)として続ける。</param>
    private void DrawPreview(PreviewBlock pv, int x, int y, int gap, int maxRows = int.MaxValue)
    {
        if (pv.Message != null)
        {
            Texts.Add(Txt(pv.Message.Text, x + 1, y + 11, pv.Message.Size, pv.Message.Bold, pv.Message.Color));
            return;
        }
        int cx = x;
        void Column(IEnumerable<StyledText> lines)
        {
            int w = 0, i = 0;
            foreach (var t in lines)
            {
                Texts.Add(Txt(t.Text, cx + 1, y + 22 * i + 11, t.Size, t.Bold, t.Color));
                w = Math.Max(w, LabelW(t.Text, t.Size, t.Bold));
                i++;
            }
            cx += w + gap;
        }
        Column(pv.Info);
        foreach (var c in pv.Columns)
        {
            if (c.Count <= maxRows) { Column(c); continue; }
            for (int s = 0; s < c.Count; s += maxRows) Column(c.Skip(s).Take(maxRows));
        }
    }

    private void DrawButtons()
    {
        // Python版は、背景の丸い形の上に四角いラベルを重ねている(表示切替・シミュレーターへ=四角、リセット=丸い形の中の白い面)
        Frame.FillRect(BtnToggle.X, BtnToggle.Y, BtnToggle.X + BtnToggle.W, BtnToggle.Y + BtnToggle.H, 0xFF, 0xC1, 0x5C);
        Frame.FillRect(BtnSim.X, BtnSim.Y, BtnSim.X + BtnSim.W, BtnSim.Y + BtnSim.H, 0x5A, 0x6C, 0xFF);
        Frame.FillRect(217, 756, 239, 778, 0xFD, 0xF2, 0xFF);   // リセットのアイコン側
        Frame.FillRect(245, 752, 325, 782, 0xFD, 0xF2, 0xFF);   // リセットの文字側
        Texts.Add(Txt("表示切替", BtnToggle.X + BtnToggle.W / 2, BtnToggle.Y + BtnToggle.H / 2, 13, true, "5C2A00", TextFont.Rounded, TextAnchor.Center));
        Frame.Blit(_reset, 218, 757);
        Texts.Add(Txt("リセット", 246, 767, 13, true, "8A5CB9"));
        Texts.Add(Txt("シミュレーターへ", BtnSim.X + BtnSim.W / 2, BtnSim.Y + BtnSim.H / 2, 13, true, "FFFFFF", TextFont.Rounded, TextAnchor.Center));
        Texts.Add(Txt($"表示: {(Model.GameMode ? "ゲーム表示" : "詳細表示")}", 363, 768, 10, false, "3A2A4D"));
    }

    private void DrawResult()
    {
        // 見出し(武器名)と、保存枠(1〜7)・スクロールボタン
        // 武器名: 右の枠に収まらず、接頭語があるときは、上下2行(1行目=接頭語、2行目=それ以外)。収まるときは従来どおり1行。
        // 太字は擬似太字で少し広がるため、幅は4%増しで見積もる。
        const int NameX = 645, NameRight = 1284;
        double nameW = _maru.WidthWithFallback(Model.Name, Px(22)) * 1.04;
        if (Model.NameHead.Length > 0 && nameW > NameRight - NameX)
        {
            Texts.Add(Txt(Model.NameHead, NameX, 56, 22, true, "FFFFFF", TextFont.Maru));
            Texts.Add(Txt(Model.NameTail, NameX, 92, 22, true, "FFFFFF", TextFont.Maru));
        }
        else
            Texts.Add(Txt(Model.Name, NameX, 74, 22, true, "FFFFFF", TextFont.Maru));
        Texts.Add(Txt("武器レベル + クオリティ + 接頭語", 645, 141, 10, false, CalcEngine.Sub));
        for (int i = 1; i <= 7; i++)
            Frame.Blit(Model.Slots.Get(i) != null ? _slotFilled[i] : _slotEmpty[i], SlotX0 + SlotPitch * (i - 1) + 1, SlotY + 1);
        Frame.Blit(_chevDown, ChevDown.X + 1, ChevDown.Y + 1);
        Frame.Blit(_chevUp, ChevUp.X + 1, ChevUp.Y + 1);
        Frame.FillRect(644, 162, 1256, 163, 0x40, 0x37, 0x58);

        // 本文(スクロール領域内だけ表示)
        var clip = new ClipRect(634, ViewTop, ViewRight, ViewTop + ViewH);
        int y = BodyTop - _bodyScroll;
        // 区切り線の長さ=本文の列の幅(基本ステータス行=項目欄160+値の幅、文字行=字下げ+文字の幅のうち最大。最低240)
        int colW = 240;
        foreach (var it in Model.Body)
        {
            if (it is BaseRow br) colW = Math.Max(colW, 160 + LabelW(br.Value, 11, true));
            else if (it is TextRow tr && tr.IndentX != 6) // 入手条件(字下げ6)は列の外にあるので含めない
                colW = Math.Max(colW, tr.IndentX + LabelW(tr.Text.Text, tr.Text.Size, tr.Text.Bold));
        }
        void Line(int top, int bottom)
        {
            if (bottom <= ViewTop || top >= ViewTop + ViewH) return;
            Frame.FillRect(BodyX, Math.Max(top, ViewTop), BodyX + colW, Math.Min(bottom, ViewTop + ViewH), 0x40, 0x37, 0x58);
        }
        foreach (var it in Model.Body)
        {
            switch (it)
            {
                case BaseRow r:
                    Texts.Add(Txt(r.Label + "：", BodyX + 1, y + 15, 11, true, CalcEngine.Neutral, TextFont.Rounded, TextAnchor.Left, clip));
                    Texts.Add(Txt(r.Value, BodyX + 161, y + 15, 11, true, "FFFFFF", TextFont.Rounded, TextAnchor.Left, clip));
                    y += 30;
                    break;
                case Separator s:
                    y += s.PadTop; Line(y, y + 1); y += 1 + s.PadBottom;
                    break;
                case TextRow t:
                    int h = t.Text.Size == 12 ? 28 : t.Text.Size == 11 ? (t.Text.Bold ? 26 : 22) : 24;
                    y += t.PadTop;
                    Texts.Add(Txt(t.Text.Text, BodyX + t.IndentX + 1, y + h / 2, t.Text.Size, t.Text.Bold, t.Text.Color, TextFont.Rounded, TextAnchor.Left, clip));
                    y += h + t.PadBottom;
                    break;
            }
        }
        _contentBottom = y + _bodyScroll;
        _bodyScroll = Math.Clamp(_bodyScroll, 0, Math.Max(0, _contentBottom - ViewTop - ViewH));
    }

    private void DrawPopup()
    {
        _popup = null;
        if (_open is not Dd id) return;
        var f = Fields.First(x => x.Id == id);
        var vals = Values(id);
        int visible = Math.Min(vals.Count, MaxVisible);
        bool hasScroll = HasArrowColumn(id, vals.Count);
        bool canScroll = vals.Count > MaxVisible;
        int listH = visible * ItemH, totalH = listH + 2;
        int totalW = f.W + (hasScroll ? 30 : 0);
        int px = f.X, py = f.Y + f.H;
        if (py + totalH > H) { int flipped = f.Y - totalH; py = flipped >= 0 ? flipped : Math.Max(H - totalH, 0); }
        if (px + totalW > W) px = Math.Max(W - totalW, 0);
        _popup = (px, py, totalW, totalH);

        // 一覧の下に隠れる文字(背景側)を取り除く
        Texts.RemoveAll(t =>
        {
            double w = (t.Bold ? _bold : _reg).Width(t.Text, t.SizePx);
            double x0 = t.Anchor == TextAnchor.Left ? t.X : t.Anchor == TextAnchor.Center ? t.X - w / 2 : t.X - w;
            return x0 < px + totalW && x0 + w > px && t.Y + t.SizePx / 2 > py && t.Y - t.SizePx / 2 < py + totalH;
        });

        const byte hr = 0xFF, hg = 0x86, hb = 0xCF;
        Frame.FillRect(px, py, px + totalW, py + totalH, hr, hg, hb);                       // 縁(ピンク)
        // 一覧の背景。▲▼ボタンの列(スクロールあり)も含めて塗る(Python版は縁の内側すべてが一覧の色で、ボタン以外はピンクにならない)
        Frame.FillRect(px + 1, py + 1, px + totalW - 1, py + 1 + listH, 0x2A, 0x2A, 0x3D);
        var clip = new ClipRect(px + 1, py + 1, px + f.W - 1, py + 1 + listH);
        string selected = ShownValue(id);
        for (int r = 0; r < visible; r++)
        {
            int idx = _openScroll + r;
            if (idx >= vals.Count) break;
            int ry = py + 1 + r * ItemH;
            if (r == _hoverRow) Frame.FillRect(px + 1, ry, px + f.W - 1, ry + ItemH, 0x43, 0x43, 0x5C);
            int tx = px + 1 + 2 + 1;
            if (id == Dd.Weapon && IconOf(vals[idx]) is { } ic)
            { Frame.Blit(ic, px + 1 + 8, ry + (ItemH - ic.H) / 2); tx = px + 1 + 8 + ic.W + 4 + 2 + 1; }
            Texts.Add(Txt(vals[idx], tx, ry + ItemH / 2, f.Pt, f.Bold, "FFFFFF", TextFont.Rounded, TextAnchor.Left, clip));
        }
        if (hasScroll)
        {
            int bx = px + f.W + 2;
            // Python版の実測: 上ボタンは一覧の1px下(32px高)、下ボタンは一覧の下端まで(31px高)。それ以外はピンクにしない
            // 動かせないとき(項目が少ない接頭語)は、ボタンを薄い色にして、矢印も淡くする
            byte br = canScroll ? hr : (byte)0x7A, bg = canScroll ? hg : (byte)0x4C, bb = canScroll ? hb : (byte)0x66;
            string arrowColor = canScroll ? "FFFFFF" : "B9A5C4";
            Frame.FillRect(bx, py + 2, bx + ScrollBtnW, py + 2 + ItemH, br, bg, bb);
            Frame.FillRect(bx, py + 2 + (visible - 1) * ItemH, bx + ScrollBtnW, py + 1 + visible * ItemH, br, bg, bb);
            Texts.Add(Txt("▲", bx + ScrollBtnW / 2, py + 1 + ItemH / 2, 10, true, arrowColor, TextFont.Rounded, TextAnchor.Center));
            Texts.Add(Txt("▼", bx + ScrollBtnW / 2, py + 1 + (visible - 1) * ItemH + ItemH / 2, 9, true, arrowColor, TextFont.Rounded, TextAnchor.Center));
        }
    }
}
