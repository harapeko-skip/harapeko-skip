using QbSim.Core.Battle;
using QbSim.Core.Characters;
using QbSim.Core.Combat;
using QbSim.Core.Common;
using QbSim.Core.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using QbSim.Core.Calc;

namespace QbSim.Render;

public enum TextAnchor { Left, Center, Right }

/// <summary>文字の書体。Pop=シミュレーター(けいなん丸ポップ体)、Rounded=計算機の本文(M+ Rounded 1c)、Maru=計算機の見出し(Kosugi Maru)。</summary>
public enum TextFont { Pop, Rounded, Maru }

/// <summary>文字の表示を切り取る範囲(スクロール領域の外へはみ出さないため)。</summary>
public readonly record struct ClipRect(double X0, double Y0, double X1, double Y1);

/// <summary>画像では描けない文字(数値・武器名・ダメージ数字)。ホスト側(WPF)が同じ座標に重ねて描く。</summary>
public sealed record TextItem(string Text, double X, double Y, TextAnchor Anchor, double SizePx, bool Bold, uint Rgb, double Opacity = 1.0, uint? OutlineRgb = null, TextFont Font = TextFont.Pop, ClipRect? Clip = null);

/// <summary>計算機で登録された武器1件(slots.json の1要素。Python版と同じ形式)。</summary>
public sealed record SlotEntry(string Weapon, int WeaponLv, string? Quality, int QualityLv, string? Prefix, int PrefixLv, JsonNode? EditData = null, GameData? Data = null);

/// <summary>マウス操作の結果、ウィンドウ側で行うべき操作。</summary>
public enum WindowAction { None, Close, Minimize, Drag, Calculator, Simulator }

/// <summary>
/// 模擬戦シミュレーターの画面全体(1320x880)。状態は Simulator(戦闘ロジック)と、画面の入力状態(選択キャラ・能力値など)。
/// ホストは ①Update(経過ms) ②Frame と Texts を表示 ③マウス/キー入力を渡す、だけでよい。
/// </summary>
public sealed class SimView
{
    public const int W = 1320, H = 880;

    // ---- 画面の配置(Python版 simulator_app.py の定数と同じ) ----
    private static readonly (string Stem, int Id)[] FaceOrder =
    {
        ("001_Madoka", 0), ("002_Homura", 3), ("003_Aosaya", 6), ("004_Mami", 9), ("005_Kyoko", 12), ("006_Madokami", 18),
        ("007_Megahomu", 21), ("008_Kurosaya", 30), ("009_Charlo", 24), ("010_Harapan", 27), ("011_Oriko", 33),
        ("012_Kirika", 36), ("013_Yuma", 39), ("014_Ribohomu", 42), ("015_Akuhomu", 45), ("016_Nagisa", 48), ("017_Iroha", 54),
    };
    private const int FaceIcon = 34, FaceColX0 = 288, FaceColPitch = 45;
    private static readonly int[] FaceRowY = { 126, 170 };

    private static readonly string[] StatKeys = { "lv", "magic", "speed", "mental", "love", "luck", "wave" };
    private static readonly Dictionary<string, (int Vx, int Vy, int Ux, int Uy, int Dx, int Dy)> StatLayout = new()
    {
        ["lv"] = (180, 341, 241, 335, 241, 358),
        ["magic"] = (310, 317, 366, 312, 366, 335),
        ["speed"] = (310, 370, 367, 360, 367, 383),
        ["mental"] = (438, 317, 494, 312, 494, 335),
        ["luck"] = (438, 370, 494, 361, 494, 384),
        ["love"] = (578, 315, 630, 310, 630, 333),
        ["wave"] = (578, 368, 630, 358, 630, 381),
    };
    private static readonly Dictionary<string, string> ArrowFile = new()
    {
        ["lv"] = "034_line_lv_yajirusi.png", ["magic"] = "035_line_magic_yajirusi.png", ["speed"] = "036_line_speed_yajirusi.png",
        ["mental"] = "037_line_mental_yajirusi.png", ["luck"] = "038_line_luck_yajirusi.png", ["love"] = "039_line_love_yajirusi.png",
        ["wave"] = "040_line_wave_yajirusi.png",
    };

    private static readonly string[] StaticLayers =
    {
        "000_top.png", "001_uewaku.png", "011_chara_sitasen.png", "045_chibi_utuwa.png", "018_buki_line_ue.png", "019_buki_line_sita.png",
        "020_line_lv.png", "021_line_magic.png", "022_line_speed.png", "023_line_luck.png", "024_line_mental.png", "025_line_love.png",
        "026_line_wave.png", "027_line_lv_moji.png", "028_line_mogic_moji.png", "029_line_speed_moji.png", "030_line_mental_moji.png",
        "031_line_love_moji.png", "032_line_luck_moji.png", "033_line_wave_moji.png", "041_vs.png", "002_sitawaku.png",
        "082_midoriwaku.png", "013_hukidasi_ue.png", "015_hukidasi_sita.png",
    };

    private const int SlotX0 = 437, SlotPitch = 18, SlotMainY = 244, SlotSubY = 289, SlotGlyphW = 18, SlotGlyphH = 19;
    private const int HpBarX = 667, HpBarY = 544, BarW = 148, BarH = 6, AmmoBarY = 559;
    private const int SpriteScale = 3;
    private const int StatMin = -300, StatMax = 300;

    private readonly AssetStore _a;
    private readonly GameData _data;
    private readonly IRng _rng;
    private readonly Bitmap _bg;
    private readonly Dictionary<int, Bitmap> _faces = new();
    private readonly Dictionary<int, string> _stemById = new();
    private readonly (int X, int Y, int W, int H) _hajiRect, _yameRect, _closeRect, _minRect, _calcRect;
    private readonly (Bitmap Base, int Cx, int Cy, Dictionary<string, Bitmap> Pressed) _pad;
    private readonly string[] _weaponNames;

    public Simulator Sim { get; private set; }
    /// <summary>マスコットの演出(確認ツール・テスト用に公開)。</summary>
    public MascotDirector Mascots => _mascots;
    public Bitmap Frame { get; } = new(W, H);
    public List<TextItem> Texts { get; } = new();

    // ---- 画面側の入力状態 ----
    public int SelectedCharId { get; private set; }
    private readonly Dictionary<string, int> _stat = new()
    { ["lv"] = 99, ["magic"] = 100, ["speed"] = 100, ["mental"] = 100, ["luck"] = 100, ["love"] = 10, ["wave"] = 1 };
    private int _mainWeapon = 0, _subWeapon = -1; // スロット未選択時の簡易選択(武器名の添字。-1=未選択)
    private readonly Dictionary<int, SlotEntry> _slots = new();
    private readonly SlotStore _store;
    private int? _mainSlot, _subSlot;              // 選択中のスロット番号(1〜7)
    private (bool Main, int Idx)? _hoverSlot;
    private readonly MascotDirector _mascots;
    private double _flashLeftMs;                  // 被弾時に戦闘画面を赤く染める残り時間
    private int _prevHoverChar = -1;
    private double _uiMs;                         // 画面側の時計(実時間の合計。演出用)
    private int? _chibiShownId;                   // 最後にスライド表示したキャラ
    private double _slideStartMs;
    private double _startShowUntilMs;             // 戦闘開始時の「START」表示の終了時刻
    private readonly WaveDisplay _wave;
    private const int ChibiClipRightX = 847, ChibiSlideStartDx = 220, ChibiSlideSteps = 10;
    private const double ChibiSlideStepMs = 20;   // 200ms ÷ 10段階
    private readonly Bitmap[] _slotGlyphOn = new Bitmap[8], _slotGlyphOff = new Bitmap[8];
    private readonly Bitmap _slotStar;
    /// <summary>文字より手前に重ねる画像(左上の座標)。毎フレームRenderで作り直す。</summary>
    public List<(Bitmap Img, double X, double Y)> Overlays { get; } = new();
    private int _hoverChar = -1;

    // ---- 演出 ----
    private double _acc;                 // 実時間の端数(固定刻みで戦闘を進めるため)
    private Direction _kbDir = Direction.None, _padDirHeld = Direction.None;
    private string? _padPressed;
    private double _swingStartMs = -1e9;
    private AttackType _swingType = AttackType.Ranged;
    private readonly List<(string Text, double X, double Y, double StartMs)> _popups = new();
    private readonly Bitmap[] _dmgGlyph = new Bitmap[10];
    private readonly Dictionary<string, Bitmap> _dmgImageCache = new();
    private const double DamagePopupMs = 400, DamagePopupRisePx = 15;
    /// <summary>攻撃の演出(AttackFx)。Px/Py=攻撃した瞬間のキャラの中心(画面)、WeaponId=その武器、Seed=爆発の形の種。</summary>
    private readonly List<(AttackRegion Region, Burst? Burst, AttackType Type, double StartMs, double Px, double Py, int WeaponId, int Seed)> _effects = new();
    private int _fxSeed;
    private int _dpsShown;
    private readonly Dictionary<int, Bitmap> _face36 = new();
    private readonly Dictionary<char, Bitmap> _waveGlyph = new();
    private readonly Dictionary<(string, char), Bitmap> _dpsGlyph = new();

    public SimView(string assetsRoot, string gameDataPath, IRng rng, string? slotsPath = null)
        : this(new AssetStore(assetsRoot), assetsRoot, GameData.Load(gameDataPath), Path.GetDirectoryName(Path.GetFullPath(gameDataPath)) ?? ".", rng, new SlotStore(slotsPath)) { }

    public SimView(AssetStore assets, string assetsRoot, GameData data, string dataDir, IRng rng, SlotStore store)
    {
        _a = assets;
        _store = store;
        _data = data;
        _rng = rng;
        _weaponNames = WeaponBuilder.NameToId.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToArray();
        foreach (var (stem, id) in FaceOrder) _stemById[id] = stem;
        StartupProfile.Lap("SimView: 名前表");

        (int, int, int, int) Rect(string name) { var l = _a.Layer(name); return (l.X, l.Y, l.Img.W, l.Img.H); }
        _hajiRect = Rect("005_hazimeru.png");
        _yameRect = Rect("006_yameru.png");
        _calcRect = Rect("081_keisanki.png");
        var tz = Rect("080_toziru.png");
        _closeRect = (tz.Item1, tz.Item2, tz.Item3, tz.Item4 / 2);
        _minRect = (tz.Item1, tz.Item2 + tz.Item4 / 2, tz.Item3, tz.Item4 - tz.Item4 / 2);
        StartupProfile.Lap("SimView: ボタン位置(画像4枚)");

        for (int i = 0; i < 10; i++) _dmgGlyph[i] = _a.Load(Path.Combine(_a.GuiDir, "font", "damage_digits", i + ".png"));
        StartupProfile.Lap("SimView: ダメージ数字");
        _wave = new WaveDisplay(_a, Path.Combine(_a.GuiDir, "font", "wave_tilted"));
        StartupProfile.Lap("SimView: WaveDisplay");
        _mascots = new MascotDirector(_a, Path.Combine(assetsRoot, "mascot"),
            Path.Combine(dataDir, "messages.json"), rng);
        StartupProfile.Lap("SimView: マスコット");
        ReloadSlots();
        StartupProfile.Lap("SimView: ReloadSlots");
        foreach (var (file, arr) in new[] { ("042_01234567_ue.png", _slotGlyphOn), ("044_01234567_sita.png", _slotGlyphOff) })
        {
            var sheet = _a.Load(Path.Combine(_a.GuiDir, file));
            for (int i = 1; i <= 7; i++) arr[i] = sheet.Crop((i - 1) * (sheet.W / 7), 0, sheet.W / 7, sheet.H);
        }
        _slotStar = _a.Load(Path.Combine(_a.GuiDir, "043_01234567_ue_hosi.png"));
        StartupProfile.Lap("SimView: スロット数字");
        _bg = BuildBackground();
        StartupProfile.Lap("SimView: BuildBackground");
        _pad = BuildPad();
        StartupProfile.Lap("SimView: BuildPad");
        SelectedCharId = 0;
        Sim = new Simulator(_data, rng, MakeLoadout());
        StartupProfile.Lap("SimView: Simulator");
        _mascots.OnStartup();
        Render();
        StartupProfile.Lap("SimView: 初回Render");
        _mascots.PreloadInBackground();
    }

    // ================== 静的な背景(起動時に1回だけ合成) ==================
    private Bitmap BuildBackground()
    {
        var bg = new Bitmap(W, H);
        bg.Fill(255, 255, 255, 255);
        // 緑の下敷きとクリーム色のフィールド(枠画像の穴から見える)
        var mw = _a.Layer("082_midoriwaku.png");
        bg.FillRect(mw.X + 62, mw.Y, mw.X + mw.Img.W - 62, mw.Y + mw.Img.H, 0x6b, 0xf3, 0x99);
        bg.FillRect(Arena.ViewportLeftPx, Arena.ViewportTopPx, Arena.ViewportRightPx, Arena.ViewportBottomPx, 0xfd, 0xf6, 0xd8);
        foreach (var name in StaticLayers)
        {
            if (!_a.HasLayer(name)) continue;
            var l = _a.Layer(name);
            bg.Blit(l.Img, l.X, l.Y);
        }
        StartupProfile.Lap("  背景: 枠・固定レイヤー");
        // 能力値の上下矢印(上半分/下半分)
        foreach (var (key, file) in ArrowFile)
        {
            if (!_a.HasLayer(file)) continue;
            var l = _a.Layer(file);
            bg.Blit(l.Img, l.X, l.Y);
        }
        StartupProfile.Lap("  背景: 矢印");
        // 顔アイコン
        for (int i = 0; i < FaceOrder.Length; i++)
        {
            int row = i < 10 ? 0 : 1, col = i < 10 ? i : i - 10;
            var face = _a.Face(FaceOrder[i].Stem);
            if (face == null) continue;
            StartupProfile.Lap("  背景: 顔の読み込み");
            var small = face.ResizeBox(FaceIcon, FaceIcon);
            StartupProfile.Lap("  背景: 顔の縮小");
            _faces[FaceOrder[i].Id] = small;
            bg.BlitCentered(small, FaceColX0 + col * FaceColPitch, FaceRowY[row]);
        }
        // ボタン類
        foreach (var n in new[] { "005_hazimeru.png", "006_yameru.png", "080_toziru.png", "081_keisanki.png" })
        { var l = _a.Layer(n); bg.Blit(l.Img, l.X, l.Y); }
        return bg;
    }

    private (Bitmap Base, int Cx, int Cy, Dictionary<string, Bitmap> Pressed) BuildPad()
    {
        string dir = Path.Combine(_a.GuiDir, "game", "gamepad");
        var baseImg = _a.Load(Path.Combine(dir, "gamepad_00.png"));
        var info = _a.Layer("004_contlo.png");
        var bb = baseImg.ContentBounds() ?? (0, 0, baseImg.W, baseImg.H);
        double contentCx = (bb.X0 + bb.X1) / 2.0, contentCy = (bb.Y0 + bb.Y1) / 2.0;
        double cx = info.X + info.Img.W / 2.0 + (baseImg.W / 2.0 - contentCx);
        double cy = info.Y + info.Img.H / 2.0 + (baseImg.H / 2.0 - contentCy);
        var pressed = new Dictionary<string, Bitmap>
        {
            ["left"] = _a.Load(Path.Combine(dir, "gamepad_01_left.png")), ["down"] = _a.Load(Path.Combine(dir, "gamepad_02_down.png")),
            ["right"] = _a.Load(Path.Combine(dir, "gamepad_03_right.png")), ["up"] = _a.Load(Path.Combine(dir, "gamepad_04_up.png")),
        };
        return (baseImg, (int)Math.Round(cx), (int)Math.Round(cy), pressed);
    }

    // ================== 武器スロット(slots.json) ==================
    /// <summary>計算機で記録した武器(slots.json)から、シミュレーターで使える保存枠を作り直す。計算機から戻るたびに呼ぶ。</summary>
    public void ReloadSlots()
    {
        // 古い記録(枠に「custom」が無い)のために、現在の登録も用意しておく。戦闘の抽選に使う _data には登録を足さない(抽選の乱数の順序を変えないため)
        var registryData = _data.CloneForCalc();
        registryData.ApplyRegistry(_store.Registry);
        _slots.Clear();
        for (int i = 1; i <= 7; i++)
        {
            if (_store.Get(i) is not JsonObject o) continue;
            string? Str(string n) => o[n] is JsonValue v && v.TryGetValue<string>(out var x) ? x : null;
            int Int(string n) => o[n] is JsonValue v && v.TryGetValue<int>(out var x) ? x : 0;
            string weapon = Str("weapon") ?? "";
            if (!TrySlotData(o, weapon, Str("prefix"), registryData, out var sd)) continue;   // 登録を復元できない枠は未登録扱い
            var e = new SlotEntry(weapon, Int("weapon_lv"), Str("quality"), Int("quality_lv"), Str("prefix"), Int("prefix_lv"), o["edit_data"]?.DeepClone(), sd);
            if (IsUsable(e)) _slots[i] = e; // 登録が失われた武器など、シミュレーターで扱えないものは未登録扱い
        }
        // 選択中の保存枠が消えた/使えなくなった場合は、簡易選択に戻す
        if (_mainSlot is int m && !_slots.ContainsKey(m)) _mainSlot = null;
        if (_subSlot is int sb && !_slots.ContainsKey(sb)) _subSlot = null;
        if (Sim != null) ApplyLoadout();
    }

    /// <summary>
    /// 枠の武器・接頭語を組み立てるデータを作る。登録した武器・接頭語(「登録する」)は、枠に残した「custom」「custom_prefix」から、この枠だけの複製に登録して作る。
    /// 登録は種類ごとに1つだけ上書きされるので、現在の登録(registry)には頼らない(2本目を登録しても、1本目の枠が使えなくならない)。
    /// 枠に「custom」が無い古い記録は、現在の登録に同じ名前があればそれを使う。登録武器・接頭語を使わない枠は data=null(=通常のデータ)。登録を復元できないときは false。
    /// </summary>
    private bool TrySlotData(JsonObject o, string weapon, string? prefix, GameData registryData, out GameData? data)
    {
        data = null;
        string? trigger = null, name = null, chosen = null, customPrefix = null;
        if (o["custom"] is JsonObject c)
        {
            trigger = c["trigger"] is JsonValue t && t.TryGetValue<string>(out var ts) ? ts : null;
            name = c["name"] is JsonValue n && n.TryGetValue<string>(out var ns) ? ns : null;
            chosen = c["weapon"] is JsonValue w && w.TryGetValue<string>(out var ws) ? ws : null;
            if (trigger == null || name == null || chosen == null) return false;
        }
        else if (registryData.CustomWeapons.TryGetValue(weapon, out var cw))
        {
            trigger = registryData.CustomByTrigger.FirstOrDefault(kv => kv.Value == weapon).Key;
            name = cw.Name; chosen = cw.Weapon;
            if (trigger == null) return false;
        }
        if (o["custom_prefix"] is JsonValue pv && pv.TryGetValue<string>(out var ps)) customPrefix = ps;
        else if (prefix != null && prefix == registryData.CustomPrefixName) customPrefix = prefix;
        if (trigger == null && customPrefix == null) return true;   // 登録を使わない枠

        var d = _data.CloneForCalc();
        if (trigger != null)
        {
            if (name != weapon || !d.RegisterWeaponLabels.ContainsKey(trigger) || !d.Edit.CategoryWeapons.TryGetValue(trigger, out var cat) || !cat.Contains(chosen!)) return false;
            if (d.CheckWeaponName(trigger, name!) != null) return false;
            d.RegisterCustomWeapon(trigger, name!, chosen!);
        }
        if (customPrefix != null)
        {
            if (d.CheckPrefixName(customPrefix) != null) return false;
            d.SetCustomPrefix(customPrefix);
        }
        data = d;
        return true;
    }

    private GameData DataOf(SlotEntry e) => e.Data ?? _data;

    /// <summary>登録した武器(エディット武器)なら、保存枠の edit_data から基本値・追加効果・見た目のIDを作る。通常の武器はnull。</summary>
    private WeaponOverride? OverrideOf(SlotEntry e)
    {
        var d = DataOf(e);
        if (!d.CustomWeapons.TryGetValue(e.Weapon, out var c)) return null;
        var st = EditState.FromJson(e.EditData, d.Edit, c.Template);
        return new WeaponOverride(st.ToWeaponBase(d.WeaponType(e.Weapon) == "explosive"), st.ToEffects(d.Edit, c.Template, e.WeaponLv), c.Id);
    }

    /// <summary>この武器の見た目・動作のID(0〜15)。登録した武器は、登録時に選んだ武器のID。通常の武器は名前から。</summary>
    private int WeaponIdOf(SlotEntry e) =>
        DataOf(e).CustomWeapons.TryGetValue(e.Weapon, out var c) ? c.Id : WeaponBuilder.NameToId[e.Weapon];

    private bool IsUsable(SlotEntry e)
    {
        var d = DataOf(e);
        if (!d.CustomWeapons.ContainsKey(e.Weapon) && !WeaponBuilder.NameToId.ContainsKey(e.Weapon)) return false;
        if (!d.WeaponLevels.TryGetValue(e.Weapon, out var wl) || e.WeaponLv < 0 || e.WeaponLv >= wl.Count || wl[e.WeaponLv] == null) return false;
        if (!d.WeaponsBase.ContainsKey(e.Weapon)) return false;
        if (e.Quality != null && (!d.Quality.TryGetValue(e.Quality, out var q) || e.QualityLv < 0 || e.QualityLv >= q.Levels.Count || q.Levels[e.QualityLv] == null)) return false;
        if (e.Prefix != null && !d.Prefixes.Any(x => x.Name == e.Prefix)) return false;
        return true;
    }

    // ================== 構成(Loadout) ==================
    /// <summary>選択中の武器(スロット優先。未選択なら簡易選択。簡易選択の既定はピストルLv0・クオリティ/接頭語なし)。</summary>
    private SlotEntry? EntryFor(bool main)
    {
        int? slot = main ? _mainSlot : _subSlot;
        if (slot is int s && _slots.TryGetValue(s, out var e)) return e;
        int idx = main ? _mainWeapon : _subWeapon;
        return idx < 0 ? null : new SlotEntry(_weaponNames[idx], 0, null, 0, null, 0);
    }

    private SimWeapon BuildWeapon(SlotEntry e) =>
        WeaponBuilder.Build(DataOf(e), e.Weapon, e.WeaponLv, e.Quality, e.QualityLv, e.Prefix, e.PrefixLv, OverrideOf(e));

    private WeaponBonus BonusOf(SlotEntry? e) =>
        e == null ? default : WeaponBuilder.BonusOf(DataOf(e), e.Weapon, e.WeaponLv, e.Quality, e.QualityLv, e.Prefix, e.PrefixLv, OverrideOf(e));

    private Loadout MakeLoadout()
    {
        var main = EntryFor(true)!;
        var sub = EntryFor(false);
        return new Loadout(
            SelectedCharId,
            new BaseStatus { Magic = _stat["magic"], Speed = _stat["speed"], Mental = _stat["mental"], Luck = _stat["luck"] },
            _stat["love"], _stat["lv"], _stat["wave"], BuildWeapon(main), BonusOf(main), BonusOf(sub),
            sub != null ? WeaponIdOf(sub) : null);
    }

    private EffectiveStatus? _eff;   // 画面に出す実効能力値(戦闘中は戦闘開始時の値のまま。Python版と同じ)

    private void ApplyLoadout() { if (!Sim.InBattle) { Sim.SetLoadout(MakeLoadout()); _eff = Sim.Status; } }

    private string LabelFor(SlotEntry? e, bool isDefaultPistol)
    {
        if (e == null) return "(未選択)";
        if (isDefaultPistol) return "ボンクラピストル"; // 何も選んでいないときの表示(Python版と同じ。実際の武器はクオリティ無しのピストル)
        return WeaponDrop.DisplayName(e.Weapon, e.Quality, e.Prefix, e.WeaponLv + e.QualityLv + e.PrefixLv);
    }

    private string MainLabel()
    {
        if (_hoverSlot is { Main: true } h && _slots.TryGetValue(h.Idx, out var he)) return LabelFor(he, false);
        bool slot = _mainSlot is int s && _slots.ContainsKey(s);
        return LabelFor(EntryFor(true), !slot && _mainWeapon == 0);
    }

    private string SubLabel()
    {
        if (_hoverSlot is { Main: false } h && _slots.TryGetValue(h.Idx, out var he)) return LabelFor(he, false);
        return LabelFor(EntryFor(false), false);
    }

    /// <summary>武器を選んだときの吹き出し(ダメージの範囲とクリティカル率)。</summary>
    private void ShowDamageBubble()
    {
        var w = Sim.Loadout.Main;
        var rng = new SystemRng(0);
        var samples = new List<int>();
        // 即死は「ダメージ」の表示に含めない。即死率が高い武器(例: エディット武器で即死率を100%近くにした場合)は、
        // 50回の見本がすべて即死になり、「ダメージ 0～0」と出ていた。即死の判定だけを外して、通常の命中のダメージで範囲を出す
        var normalHit = w.DeadRate > 0 ? w with { DeadRate = 0 } : w;
        for (int i = 0; i < 50; i++)
        {
            var r = Attack.Resolve(Sim.Character, normalHit, Sim.Status, Sim.Loadout.Love, 10, w.MaxAmmo, rng);
            if (!r.IsInstantKill) samples.Add(r.Damage);
        }
        int min = samples.Count > 0 ? samples.Min() : 0, max = samples.Count > 0 ? samples.Max() : 0;
        double crit = w.CritRate * Sim.Status.Luck / 100;
        _mascots.SayNow($"ダメージ {min}～{max}\nクリティカル {crit:F0}％だね。");
    }

    private void SelectSlot(bool main, int idx)
    {
        if (!_slots.ContainsKey(idx)) return;
        if (main) _mainSlot = idx; else _subSlot = idx;
        ApplyLoadout();
        if (main) ShowDamageBubble();
    }

    // ================== 入力 ==================
    public WindowAction MouseDown(int x, int y, bool right = false, bool shift = false)
    {
        bool In((int X, int Y, int W, int H) r) => x >= r.X && x < r.X + r.W && y >= r.Y && y < r.Y + r.H;
        if (In(_closeRect)) return WindowAction.Close;
        if (In(_minRect)) return WindowAction.Minimize;
        if (In(_calcRect)) return Sim.InBattle ? WindowAction.None : WindowAction.Calculator;
        if (In(_hajiRect)) { if (!Sim.InBattle) StartBattle(); return WindowAction.None; }
        if (In(_yameRect)) { if (Sim.InBattle) StopBattle(); return WindowAction.None; }

        // ゲームパッド
        if (PadHit(x, y, right)) return WindowAction.None;

        if (!Sim.InBattle)
        {
            // 顔アイコン
            foreach (var kv in _faces)
            {
                var (fx, fy) = FacePos(kv.Key);
                if (Math.Abs(x - fx) <= FaceIcon / 2 && Math.Abs(y - fy) <= FaceIcon / 2) { SelectedCharId = kv.Key; ApplyLoadout(); _mascots.OnFaceClick(); return WindowAction.None; }
            }
            // 能力値の矢印
            foreach (var key in StatKeys)
            {
                var l = StatLayout[key];
                var arrow = _a.Layer(ArrowFile[key]);
                int h = arrow.Img.H / 2;
                if (x >= arrow.X && x < arrow.X + arrow.Img.W)
                {
                    if (y >= arrow.Y && y < arrow.Y + h) { StartHold(key, shift ? 10 : 1); return WindowAction.None; }
                    if (y >= arrow.Y + h && y < arrow.Y + 2 * h) { StartHold(key, shift ? -10 : -1); return WindowAction.None; }
                }
            }
            // 武器スロット(1〜7)
            for (int i = 1; i <= 7; i++)
            {
                int cx = SlotX0 + (i - 1) * SlotPitch;
                if (Math.Abs(x - cx) > SlotGlyphW / 2) continue;
                if (Math.Abs(y - SlotMainY) <= SlotGlyphH / 2) { SelectSlot(true, i); return WindowAction.None; }
                if (Math.Abs(y - SlotSubY) <= SlotGlyphH / 2) { SelectSlot(false, i); return WindowAction.None; }
            }
        }
        return WindowAction.Drag;
    }

    public void MouseUp() { _padPressed = null; _padDirHeld = Direction.None; _holdKey = null; }
    public void MouseMove(int x, int y)
    {
        int hv = -1;
        foreach (var kv in _faces) { var (fx, fy) = FacePos(kv.Key); if (Math.Abs(x - fx) <= FaceIcon / 2 && Math.Abs(y - fy) <= FaceIcon / 2) hv = kv.Key; }
        _hoverChar = Sim.InBattle ? -1 : hv;
        if (_hoverChar >= 0 && _hoverChar != _prevHoverChar) _mascots.OnFaceHover(); // アイコンに乗った瞬間だけ(確率10%)
        _prevHoverChar = _hoverChar;
        _hoverSlot = null;
        if (!Sim.InBattle)
            for (int i = 1; i <= 7 && _hoverSlot == null; i++)
            {
                if (!_slots.ContainsKey(i) || Math.Abs(x - (SlotX0 + (i - 1) * SlotPitch)) > SlotGlyphW / 2) continue;
                if (Math.Abs(y - SlotMainY) <= SlotGlyphH / 2) _hoverSlot = (true, i);
                else if (Math.Abs(y - SlotSubY) <= SlotGlyphH / 2) _hoverSlot = (false, i);
            }
    }

    private bool PadHit(int x, int y, bool right)
    {
        int lx = x - (_pad.Cx - 64), ly = y - (_pad.Cy - 64);
        if (lx < 0 || ly < 0 || lx >= 128 || ly >= 128) return false;
        bool In(int x0, int y0, int x1, int y1) => lx >= x0 && lx <= x1 && ly >= y0 && ly <= y1;
        Direction d = Direction.None; string? name = null;
        if (In(20, 62, 41, 78)) { d = Direction.Left; name = "left"; }
        else if (In(34, 51, 50, 69)) { d = Direction.Up; name = "up"; }
        else if (In(43, 62, 64, 78)) { d = Direction.Right; name = "right"; }
        else if (In(34, 71, 50, 90)) { d = Direction.Down; name = "down"; }
        if (d != Direction.None) { _padPressed = name; _padDirHeld = d; return true; }
        if ((lx - 79) * (lx - 79) + (ly - 62) * (ly - 62) <= 49) { Sim.Heal(); return true; }
        if ((lx - 97) * (lx - 97) + (ly - 81) * (ly - 81) <= 81) { Sim.ToggleAutoAttack(); return true; }
        return true;
    }

    /// <summary>キーボードで押されている方向(矢印キー)。ホストが毎フレーム渡す。</summary>
    public void SetKeyboardDirections(Direction d) => _kbDir = d;
    /// <summary>1歩だけ動く(Shift/Ctrlを押しながら矢印キーを押したとき。連続移動には乗せない)。</summary>
    public void StepOnce(Direction d) { if (d != Direction.None) Sim.Move(d); }
    public void PressNagisa() => Sim.ToggleNagisaTransform();
    public void PressInvincible() => Sim.ToggleInvincible();

    // 矢印の押しっぱなし: 押した瞬間に1回、HoldFirstMs後から HoldRepeatMs ごとに繰り返す(Python版のRepeatButtonと同じ)
    private const double HoldFirstMs = 300, HoldRepeatMs = 50;
    private string? _holdKey; private int _holdDelta; private double _holdNextMs;
    private void StartHold(string key, int delta) { Bump(key, delta); _holdKey = key; _holdDelta = delta; _holdNextMs = _uiMs + HoldFirstMs; }
    private void UpdateHold()
    {
        if (_holdKey == null) return;
        if (Sim.InBattle) { _holdKey = null; return; }
        for (int n = 0; _uiMs >= _holdNextMs && n < 20; n++) { Bump(_holdKey, _holdDelta); _holdNextMs += HoldRepeatMs; }
        if (_uiMs >= _holdNextMs) _holdNextMs = _uiMs + HoldRepeatMs;
    }

    private void Bump(string key, int delta)
    {
        (int lo, int hi) = key switch { "lv" => (1, 99), "love" => (1, 10), "wave" => (1, 150), _ => (StatMin, StatMax) };
        _stat[key] = Math.Clamp(_stat[key] + delta, lo, hi);
        ApplyLoadout();
    }

    private (int X, int Y) FacePos(int charId)
    {
        int i = Array.FindIndex(FaceOrder, f => f.Id == charId);
        int row = i < 10 ? 0 : 1, col = i < 10 ? i : i - 10;
        return (FaceColX0 + col * FaceColPitch, FaceRowY[row]);
    }

    public void StartBattle() { Sim.SetLoadout(MakeLoadout()); _eff = Sim.Status; Sim.StartBattle(); _popups.Clear(); _effects.Clear(); }
    public void StopBattle() { Sim.StopBattle(); }

    // ================== 更新 ==================
    public void Update(double realDtMs)
    {
        Perf.Begin();
        int simTicks = 0;
        realDtMs = Math.Min(Math.Max(0, realDtMs), Simulator.MaxTickMs);
        _uiMs += realDtMs;
        _mascots.Update(realDtMs);
        UpdateHold();
        if (Sim.InBattle && Sim.Waves != null) _wave.Tick(Sim.Waves.Wave, _uiMs / 1000.0);
        _flashLeftMs = Math.Max(0, _flashLeftMs - realDtMs);
        // 戦闘は、ゲームと同じ30FPS(1フレーム=33.3ms)の固定刻みで進める。十字キー押しっぱなしの移動も、1フレームに1歩
        // (1歩の長さは、敏捷100で毎秒60pxになる倍率)。実時間の端数は持ち越すので、描画が遅れても戦闘の進み方は変わらない
        _acc += realDtMs;
        while (_acc >= Simulator.GameFrameMs)
        {
            _acc -= Simulator.GameFrameMs;
            var held = _kbDir | _padDirHeld;
            if (held != Direction.None) Sim.Move(held, Simulator.HeldMoveStepScale);
            Sim.Tick(Simulator.GameFrameMs);
            foreach (var ev in Sim.DrainEvents()) Handle(ev);
            simTicks++;
        }
        Perf.Lap(0);
        Perf.SimTicks = simTicks;
        Perf.Enemies = Sim.Waves?.Enemies.Count ?? 0;
        Render();
    }

    private void Handle(BattleEvent ev)
    {
        double now = Sim.NowMs;
        switch (ev)
        {
            case WeaponSwing s: _swingStartMs = now; _swingType = s.Type; break;
            case AttackFired f:
                // 爆発は、命中したとき(Burstがあるとき)だけ演出を出す。近接・射撃は、当たらなくても出す
                if (f.Type != AttackType.Explosive || f.Burst != null)
                    _effects.Add((f.Region, f.Burst, f.Type, now, Arena.FieldXToPx(Sim.Player.FieldX), Sim.Player.Y, Sim.Loadout.Main.Id, ++_fxSeed));
                break;
            case DamageDealt d:
                _popups.Add((d.Amount.ToString(), d.Px, d.Py, now));
                break;
            case DpsUpdated u: _dpsShown = u.Value; break;
            case BattleStarted:
                _mascots.OnBattleStart();
                _wave.Reset(Sim.Waves?.Wave ?? 1);
                _startShowUntilMs = _uiMs + 2000;
                break;
            case BattleEnded:
                _dpsShown = 0;
                _mascots.OnBattleStop(() => Sim.RollWeaponDrop().DisplayName);
                break;
            case PlayerDamaged pd:
                _mascots.OnDamaged(pd.Hp, pd.MaxHp);
                _flashLeftMs = 120;
                break;
        }
    }

    // ================== 描画 ==================
    public void Render()
    {
        Perf.Begin();
        Texts.Clear();
        Overlays.Clear();

        // 軽量化: 「背景 → マスコット → スロットの数字 → ちび絵・名前・顔の星」は、見た目が変わったときだけ描き直し、
        // 変わらないフレームは、前に描いた結果(_staticCache)をそのままコピーする(描く順番は従来と同じ)
        int showId = _hoverChar >= 0 ? _hoverChar : SelectedCharId;
        string showStem = _stemById[showId];
        if (_chibiShownId != showId) { _chibiShownId = showId; _slideStartMs = _uiMs; } // 別のキャラに切り替わったらスライドイン
        int step = Math.Min(ChibiSlideSteps, (int)((_uiMs - _slideStartMs) / ChibiSlideStepMs));
        int slotMask = 0;
        for (int i = 1; i <= 7; i++) if (_slots.ContainsKey(i)) slotMask |= 1 << i;
        var staticKey = (_mascots.Yuyuma.Clip, _mascots.Yuyuma.FrameIndex, _mascots.Biibii.Clip, _mascots.Biibii.FrameIndex,
                   showId, SelectedCharId, _hoverChar >= 0 && _hoverChar != SelectedCharId ? _hoverChar : -1, step, slotMask);
        if (_staticKey is not { } sk || !sk.Equals(staticKey))
        {
            Frame.CopyFrom(_bg);
            _mascots.Draw(Frame);
            DrawSlotGlyphs();
            if (_a.Chibi(showStem) is { } chibi)
            {
                // 右の枠壁から左へ滑って登場(11段階・200ms)。枠壁(x=847)より右は見せない
                int dx = (int)(ChibiSlideStartDx * (1 - step / (double)ChibiSlideSteps));
                Frame.Blit(chibi.Img, chibi.X + dx, chibi.Y, int.MinValue, ChibiClipRightX);
            }
            if (_a.Name(showStem) is { } name) Frame.Blit(name.Img, name.X, name.Y);
            var star = _a.Layer("017_madoka_hosi.png").Img;
            var (sx, sy) = FacePos(SelectedCharId);
            Frame.BlitCentered(star, sx + FaceIcon * 0.32, sy - FaceIcon * 0.32);
            if (_hoverChar >= 0 && _hoverChar != SelectedCharId)
            { var (hx, hy) = FacePos(_hoverChar); Frame.BlitCentered(star, hx + FaceIcon * 0.32, hy - FaceIcon * 0.32); }
            _staticCache.CopyFrom(Frame);
            _staticKey = staticKey;
        }
        else Frame.CopyFrom(_staticCache);
        Perf.Lap(2);
        Perf.Lap(3);
        Texts.AddRange(_mascots.Texts());
        double now = Sim.NowMs;
        var p = Sim.Player;

        // 能力値・武器名
        var eff = _eff ?? Sim.Status;
        foreach (var key in StatKeys)
        {
            var l = StatLayout[key];
            // 魔力・速度・精神・幸運は、愛スキルと武器(メイン/サブ)の加算を含めた実効値を表示する(Python版と同じ)。入力値そのものではない
            int shown = key switch { "magic" => eff.Magic, "speed" => eff.Speed, "mental" => eff.Mental, "luck" => eff.Luck, _ => _stat[key] };
            Texts.Add(new TextItem(shown.ToString(), l.Vx, l.Vy, TextAnchor.Center, 21, true, 0x000000, 1.0, 0xFFFFFF));
        }
        Texts.Add(new TextItem(MainLabel(), 234, 226, TextAnchor.Left, 21, true, 0x000000, 1.0, 0xFFFFFF));
        Texts.Add(new TextItem(SubLabel(), 256, 271, TextAnchor.Left, 21, true, 0x000000, 1.0, 0xFFFFFF));
        AddSlotStars();

        Perf.Lap(4);
        DrawField(now);
        Perf.Lap(5);
        DrawBars();
        DrawPad();
        DrawDpsAndWave();
        DrawBattleBanner();
        Perf.Lap(6);
        DrawEffects(now);
        Perf.Lap(7);
        DrawPopups(now);
        if (_flashLeftMs > 0) // 被弾の赤フラッシュ: 表示窓(000_top_00.pngの紫の範囲)だけに半透明の赤を120ms
            Frame.FillRect(Arena.ViewportLeftPx, Arena.ViewportTopPx, Arena.ViewportRightPx + 1, Arena.ViewportBottomPx + 1, 255, 0, 0, 128);
        Perf.Lap(8);
    }

    /// <summary>描いた「背景〜顔の星」の使い回し用(Render の先頭を参照)。</summary>
    private readonly Bitmap _staticCache = new(W, H);
    private (string, int, string, int, int, int, int, int, int)? _staticKey;

    private void DrawSlotGlyphs()
    {
        for (int i = 1; i <= 7; i++)
        {
            int cx = SlotX0 + (i - 1) * SlotPitch;
            var g = _slots.ContainsKey(i) ? _slotGlyphOn[i] : _slotGlyphOff[i];
            Frame.BlitCentered(g, cx, SlotMainY);
            Frame.BlitCentered(g, cx, SlotSubY);
        }
    }

    private void AddSlotStars()
    {
        // 星: 選択中のスロットと、ホバー中のスロット(星は番号の右上の角に付く)
        // 星は文字(武器名)より手前に出したいので、画像には描かず Overlays に積む(ホストが文字の後に描く)
        void Star(int idx, int y) => Overlays.Add((_slotStar, SlotX0 + (idx - 1) * SlotPitch + SlotGlyphW / 2.0 - _slotStar.W / 2.0, y - SlotGlyphH / 2.0 - _slotStar.H / 2.0));
        if (_mainSlot is int m && _slots.ContainsKey(m)) Star(m, SlotMainY);
        if (_subSlot is int sb && _slots.ContainsKey(sb)) Star(sb, SlotSubY);
        if (_hoverSlot is { } h) Star(h.Idx, h.Main ? SlotMainY : SlotSubY);
    }

    private void DrawField(double now)
    {
        var p = Sim.Player;
        string spriteDir = _spriteDir ??= Path.Combine(_a.Root, "sprites");

        // 敵(窓の中だけ表示。窓の右端を通過する間は右側から消える)
        if (Sim.Waves is { } waves && Sim.InBattle)
        {
            bool qbA = (int)(waves.TotalElapsedMs / 200) % 2 == 0;
            var qb = qbA
                ? (_qbA ??= _a.Sprite(Path.Combine(spriteDir, "characters", "qb_a.png"), SpriteScale))
                : (_qbB ??= _a.Sprite(Path.Combine(spriteDir, "characters", "qb_b.png"), SpriteScale));
            foreach (var e in waves.Enemies)
            {
                int px = Arena.FieldXToPx(e.X), py = Arena.EnemyLaneY(e.Id);
                if (px < Arena.ViewportLeftPx) continue;
                Frame.BlitCentered(qb, px, py, int.MinValue, Arena.ViewportRightPx);
                if (px <= Arena.ViewportRightPx) // 頭上のHPバー: 常に表示。残りのHPが緑、減った分が赤
                {
                    int bw = 28, filled = e.Hp <= 0 ? 0 : Math.Min(bw, Math.Max(1, (int)Math.Round(bw * (double)e.Hp / e.MaxHp)));
                    Frame.FillRect(px - bw / 2, py - 30, px + bw / 2, py - 27, 0xd0, 0x30, 0x30);
                    if (filled > 0) Frame.FillRect(px - bw / 2, py - 30, px - bw / 2 + filled, py - 27, 0x40, 0xc0, 0x40);
                }
            }
        }

        // プレイヤー(戦闘不能中はソウルジェム、それ以外はキャラ+武器の合成画像)
        double ppx = Arena.FieldXToPx(p.FieldX), ppy = p.Y;
        bool moving = Sim.IsMoving;
        string variant = moving && ((int)(now / 150) % 2 == 1) ? "b" : "a";
        bool darken = Sim.IsPostRecoveryInvincible && ((int)(now / 133) % 2 == 1);
        if (p.Hp <= 0)
        {
            string key = WeaponMotion.CharSprite[SelectedCharId];
            string gem = Path.Combine(spriteDir, "misc", $"gem_{key}.png");
            if (_a.Exists(gem)) Frame.BlitCentered(_a.Sprite(gem, SpriteScale, false), ppx, ppy);
            return;
        }
        var w = Sim.Loadout.Main;
        int angle = WeaponMotion.Angle(_swingType, now - _swingStartMs);
        if (w.AttackType != AttackType.Melee) angle = angle == 5 ? 5 : 0;
        // 画像の特定(ファイル名の組み立て・存在確認)は、同じ条件なら毎フレームやり直さない
        Frame.BlitCentered(PlayerSprite(spriteDir, w.Id, angle, variant == "b", darken, p.NagisaTransformed), ppx, ppy);
    }

    private string? _spriteDir;
    private Bitmap? _qbA, _qbB, _hpBarImg, _ammoBarImg;
    private readonly Dictionary<(int Char, int Weapon, int Angle, bool B, bool Dark, bool Nagisa), Bitmap> _playerSprites = new();

    private Bitmap PlayerSprite(string spriteDir, int weaponId, int angle, bool walkB, bool darken, bool nagisa)
    {
        var k = (SelectedCharId, weaponId, angle, walkB, darken, nagisa);
        if (_playerSprites.TryGetValue(k, out var hit)) return hit;
        string variant = walkB ? "b" : "a";
        string? fn = WeaponMotion.FileName(SelectedCharId, weaponId, angle, variant);
        string? path = fn == null ? null : Path.Combine(spriteDir, "weapons_motion", fn);
        Bitmap bmp;
        if (path != null && _a.Exists(path))
            bmp = _a.Sprite(path, 1, darken);
        else
        {
            string key = WeaponMotion.CharSprite[SelectedCharId];
            string sk = SelectedCharId == 48 && nagisa ? "nagisa_bebe" : key;
            bmp = _a.Sprite(Path.Combine(spriteDir, "characters", $"{sk}_{variant}.png"), SpriteScale, darken);
        }
        return _playerSprites[k] = bmp;
    }

    private void DrawBars()
    {
        var p = Sim.Player;
        var hp = _hpBarImg ??= _a.Load(Path.Combine(_a.Root, "sprites", "hud", "hp_bar.png"));
        var ammo = _ammoBarImg ??= _a.Load(Path.Combine(_a.Root, "sprites", "hud", "ammo_bar.png"));
        int hw = Math.Max(0, (int)Math.Round(hp.W * Sim.HpBarRatio));
        int aw = Math.Max(0, (int)Math.Round(ammo.W * Sim.AmmoBarRatio));
        // 背景の溝(暗色)→ 色の付いた部分
        Frame.FillRect(HpBarX, HpBarY, HpBarX + BarW, HpBarY + BarH, 90, 90, 90, 120);
        Frame.FillRect(HpBarX, AmmoBarY, HpBarX + BarW, AmmoBarY + BarH, 90, 90, 90, 120);
        if (hw > 0) Frame.BlitRegion(hp, 0, 0, Math.Min(hw, hp.W), hp.H, HpBarX, HpBarY);       // 毎フレームCropで新しい画像を作らない
        if (aw > 0) Frame.BlitRegion(ammo, 0, 0, Math.Min(aw, ammo.W), ammo.H, HpBarX, AmmoBarY);
        if (!_face36.TryGetValue(SelectedCharId, out var f36) && _a.Face(_stemById[SelectedCharId]) is { } f)
            _face36[SelectedCharId] = f36 = f.ResizeBox(36, 36);
        if (f36 != null) Frame.Blit(f36, HpBarX - 20 - 36, HpBarY - 8);
        Texts.Add(new TextItem($"{p.Hp}/{p.MaxHp}", HpBarX + BarW - 4, HpBarY + BarH / 2.0, TextAnchor.Right, 15, false, 0x000000, 1.0, 0xFFFFFF));
        Texts.Add(new TextItem($"{p.Ammo}/{p.MaxAmmo}", HpBarX + BarW - 4, AmmoBarY + BarH / 2.0, TextAnchor.Right, 15, false, 0x000000, 1.0, 0xFFFFFF));
    }

    private void DrawPad()
    {
        var img = _padPressed != null && _pad.Pressed.TryGetValue(_padPressed, out var pr) ? pr : _pad.Base;
        Frame.BlitCentered(img, _pad.Cx, _pad.Cy);
    }

    private void DrawDpsAndWave()
    {
        // DPS(戦闘中のみ)
        if (Sim.InBattle)
        {
            var l = _a.Layer("083_DPS.png");
            Frame.Blit(l.Img, l.X, l.Y);
            string tier = _dpsShown >= 10000 ? "over10000" : _dpsShown >= 1000 ? "over1000" : "normal";
            string s = _dpsShown.ToString() + (_dpsShown >= 1000 ? "!" : "");
            int x = 556;
            foreach (char ch in s)
            {
                string fname = ch == '!' ? "excl" : ch.ToString();
                if (!_dpsGlyph.TryGetValue((tier, ch), out var gs))
                {
                    var g = _a.Load(Path.Combine(_a.GuiDir, "font", "dps_digits", tier, fname + ".png"));
                    _dpsGlyph[(tier, ch)] = gs = g.ResizeBox(Math.Max(1, (int)Math.Round(g.W * 19.0 / g.H)), 19);
                }
                Frame.Blit(gs, x, 589 - 19 / 2);
                x += gs.W + 1;
            }
        }
    }

    /// <summary>戦闘中だけ出るバナー(CHALLENGE)・開始直後2秒の START・Wave数字。</summary>
    private void DrawBattleBanner()
    {
        if (!Sim.InBattle) return;
        var banner = _a.Layer("007_charenge.png");
        Frame.Blit(banner.Img, banner.X, banner.Y);
        if (_uiMs < _startShowUntilMs) { var st = _a.Layer("003_start.png"); Frame.Blit(st.Img, st.X, st.Y); }
        _wave.Draw(Frame, 862, 550, _uiMs / 1000.0);
    }

    /// <summary>攻撃の演出(0.29〜。AttackFx): 近接=上から下へ振り下ろす白い弧(6コマ)、射撃=先端から左端までの黄色い線(5コマ)、爆発=命中した範囲の炎(10コマ)。1コマ=33.3ms。</summary>
    private void DrawEffects(double now)
    {
        static int Frames(AttackType t) => t == AttackType.Melee ? AttackFx.SlashFrames : t == AttackType.Explosive ? AttackFx.ExplosionFrames : AttackFx.ShotFrames;
        _effects.RemoveAll(e => now - e.StartMs >= Frames(e.Type) * Simulator.GameFrameMs);
        var clip = new AttackFx.Clip(Arena.ViewportLeftPx, Arena.ViewportTopPx, Arena.ViewportRightPx, Arena.ViewportBottomPx);
        foreach (var ef in _effects)
        {
            int f = (int)((now - ef.StartMs) / Simulator.GameFrameMs);
            switch (ef.Type)
            {
                case AttackType.Melee:
                    AttackFx.Slash(Frame, clip, ef.Px, ef.Py, ef.WeaponId, ef.Region, f);
                    break;
                case AttackType.Explosive:
                    if (ef.Burst is { } bu) AttackFx.Explosion(Frame, clip, bu.X, bu.Y, bu.Radius, f, ef.Seed);
                    break;
                default:
                {
                    var mz = AttackFx.MuzzleOf(ef.WeaponId);
                    AttackFx.Shot(Frame, clip, ef.Px + mz.X, ef.Py + mz.Y, ef.Region.X0, f);
                    break;
                }
            }
        }
    }

    /// <summary>ダメージ数字(縁取り付きのオレンジ。敵の少し上に出て、400msで15px上昇して消える)。</summary>
    private void DrawPopups(double now)
    {
        _popups.RemoveAll(p => now - p.StartMs >= DamagePopupMs);
        foreach (var pp in _popups)
        {
            if (!_dmgImageCache.TryGetValue(pp.Text, out var img))
            {
                var gl = pp.Text.Select(c => _dmgGlyph[c - '0']).ToList();
                int h = gl.Max(g => g.H), x = 0;
                img = new Bitmap(gl.Sum(g => g.W), h);
                foreach (var g in gl) { img.Blit(g, x, (h - g.H) / 2); x += g.W; }
                if (_dmgImageCache.Count > 512) _dmgImageCache.Clear();
                _dmgImageCache[pp.Text] = img;
            }
            double rise = DamagePopupRisePx * ((now - pp.StartMs) / DamagePopupMs);
            Frame.BlitCentered(img, pp.X, pp.Y - 10 - rise);
        }
    }
}
