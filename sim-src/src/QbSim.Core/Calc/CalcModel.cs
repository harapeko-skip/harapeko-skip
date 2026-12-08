using System.Text.Json.Nodes;
using QbSim.Core.Common;
using QbSim.Core.Combat;
using QbSim.Core.Data;

namespace QbSim.Core.Calc;

/// <summary>プレビュー1枠(武器・クオリティ・接頭語の下に出る説明)。左の情報列と、効果の列(1〜3列)。メッセージのみの場合あり。</summary>
public sealed class PreviewBlock
{
    public StyledText? Message { get; set; }
    public List<StyledText> Info { get; } = new();
    public List<List<StyledText>> Columns { get; } = new();
}

/// <summary>結果パネルの本文の1要素。</summary>
public abstract record ResultItem;
/// <summary>基本ステータスの1行(項目名と値)。</summary>
public sealed record BaseRow(string Label, string Value) : ResultItem;
/// <summary>区切り線。PadTop/PadBottomは線の上下の余白(px)。</summary>
public sealed record Separator(int PadTop, int PadBottom) : ResultItem;
/// <summary>文字1行。IndentX=左余白、PadTop/PadBottom=上下の余白(px)。</summary>
public sealed record TextRow(StyledText Text, int IndentX, int PadTop, int PadBottom) : ResultItem;

/// <summary>
/// 武器計算機の状態と表示内容(画面に依存しない)。Python版 app.py の選択パネルの連動(武器・クオリティ・接頭語・Lv・スロット)と
/// _refresh_* の文字生成の移植。ドロップダウンの「表示中の値」と「実際の選択値」が食い違う場面(入手不可の表示等)もそのまま持つ。
/// </summary>
public enum DialogKind { None, RegisterWeapon, RegisterPrefix }

public sealed class CalcModel
{
    public const int SlotCount = 7;
    /// <summary>計算機用に複製したデータ。登録した武器・接頭語はここにだけ入り、シミュレーター側のデータには影響しない。</summary>
    private readonly GameData _d;
    private readonly SlotStore _slots;
    /// <summary>エディット武器ごとの編集内容(武器名→状態)。必要になったとき初期値で作る。</summary>
    private readonly Dictionary<string, EditState> _edit = new();

    public string Weapon { get; private set; }
    public int WeaponLv { get; private set; }
    public string Quality { get; private set; }
    public int QualityLv { get; private set; }
    public string Prefix { get; private set; } = "(記述なし)";
    public int PrefixLv { get; private set; }
    public bool GameMode { get; private set; } = true;

    // ドロップダウンの表示状態
    public string TierShown { get; private set; }
    public List<string> PrefixNames { get; private set; } = new();
    public string PrefixShown { get; private set; } = "";
    public List<string> PrefixLvs { get; private set; } = new();
    public string PrefixLvShown { get; private set; } = "Lv0";

    // 表示内容
    public PreviewBlock WeaponPreview { get; } = new();
    public PreviewBlock QualityPreview { get; } = new();
    public PreviewBlock PrefixPreview { get; } = new();
    public string Name { get; private set; } = "";
    /// <summary>武器名のうち、先頭の接頭語(無ければ空)。Name = NameHead + NameTail。名前が長いとき画面が2行に分けるために使う。</summary>
    public string NameHead { get; private set; } = "";
    /// <summary>武器名のうち、接頭語以外(クオリティ+武器名+「+Lv」)。</summary>
    public string NameTail { get; private set; } = "";
    public List<ResultItem> Body { get; } = new();

    public IReadOnlyList<string> TierValues { get; }
    /// <summary>武器ドロップダウンの一覧。登録した武器は「登録する(…)」の直後に入る。</summary>
    public IReadOnlyList<string> WeaponValues => _d.WeaponOrder;
    public IReadOnlyList<string> QualityValues => _d.QualityOrder;
    public SlotStore Slots => _slots;

    /// <summary>保存枠のツールチップに出す武器の表示名(記録のない枠はnull)。Python版は記録内容そのまま(Lvの合計=武器Lv+クオリティLv+接頭語Lv)で名前を作る。</summary>
    public string? SlotTooltipName(int idx)
    {
        var e = _slots.Get(idx);
        if (e == null) return null;
        try
        {
            int total = e["weapon_lv"]!.GetValue<int>() + e["quality_lv"]!.GetValue<int>() + e["prefix_lv"]!.GetValue<int>();
            return WeaponDrop.DisplayName(e["weapon"]!.GetValue<string>(), e["quality"]!.GetValue<string>(), e["prefix"]!.GetValue<string>(), total);
        }
        catch (Exception) { return null; }   // 壊れた記録でも画面を止めない
    }
    /// <summary>登録できなかった理由など、画面へ出す案内。</summary>
    public string? Notice { get; set; }

    /// <summary>「登録する(…)」の項目を選んだとき、画面が開くべきダイアログ。画面は <see cref="TakePendingDialog"/> で受け取る。</summary>
    public DialogKind PendingDialog { get; private set; }
    public string? PendingTrigger { get; private set; }

    public (DialogKind Kind, string? Trigger) TakePendingDialog()
    {
        var r = (PendingDialog, PendingTrigger);
        PendingDialog = DialogKind.None;
        PendingTrigger = null;
        return r;
    }

    /// <summary>登録済みの接頭語名(未登録ならnull)。登録ダイアログの初期表示に使う。</summary>
    public string? CustomPrefixName => _d.CustomPrefixName;
    /// <summary>「登録する(…)」の項目で選べる見た目の武器一覧。</summary>
    public IReadOnlyList<string> CategoryWeapons(string trigger) => _d.Edit.CategoryWeapons[trigger];
    /// <summary>登録ダイアログの名前欄に薄く出す初期名(ヨーヨー/水鉄砲/打ち上げ花火)。</summary>
    public string RegisterPlaceholder(string trigger) => _d.RegisterWeaponLabels.GetValueOrDefault(trigger, "");

    /// <summary>登録した武器なら、その登録元の「登録する(…)」項目名(アイコンは種別ごとで、トリガーと同じ)。そうでなければnull。</summary>
    public string? TriggerOf(string weapon) => _d.CustomByTrigger.FirstOrDefault(kv => kv.Value == weapon && _d.CustomWeapons.ContainsKey(weapon)).Key;
    /// <summary>「登録する(…)」項目の武器種(melee/ranged/explosive)。</summary>
    public string TriggerWeaponType(string trigger) => _d.WeaponType(trigger);

    /// <summary>この武器の見た目に使う武器名(登録武器なら選んだ武器、そうでなければ武器自身)。</summary>
    public string IconWeapon(string weapon) => _d.CustomWeapons.TryGetValue(weapon, out var c) ? c.Weapon : weapon;

    public CalcModel(GameData d, SlotStore slots)
    {
        _d = d.CloneForCalc();
        _slots = slots;
        ApplyRegistry();
        TierValues = d.PrefixTiers.Select(t => $"キャラLv{t}").ToList();
        Weapon = d.WeaponOrder[0];
        Quality = d.QualityOrder[0];
        TierShown = TierValues[0];
        // 初期状態: Python版と同様に、接頭語の一覧を作ってから最初の表示を行う
        PrefixShown = "(記述なし)";
        ReloadPrefixNameCombo();
        Refresh();
    }

    // ============== 選択の変更(Python版 app.py の _on_*_change と対応) ==============
    public void OnWeaponChange(string value)
    {
        if (_d.RegisterWeaponLabels.ContainsKey(value))
        {
            // トリガー項目は実在の武器ではなく、名前登録パネルを開くための項目。選択は変えず、ダイアログの決定後に反映する
            PendingDialog = DialogKind.RegisterWeapon; PendingTrigger = value;
            return;
        }
        Weapon = value;
        if (_d.EditTemplateKey(value) != null) EnsureEdit(value);
        string p = Prefix;
        if (!string.IsNullOrEmpty(p) && p != "(記述なし)" && p != "なし" && !_d.WeaponAllowed(p, value)) Prefix = "なし";
        ReloadPrefixNameCombo();
        Refresh();
    }

    public void OnWeaponLvChange(int lv) { WeaponLv = lv; Refresh(); }
    public void OnQualityChange(string value) { Quality = value; Refresh(); }
    public void OnQualityLvChange(int lv) { QualityLv = lv; Refresh(); }
    public void OnTierChange(string tierShown) { TierShown = tierShown; ReloadPrefixNameCombo(); Refresh(); }

    public void OnPrefixChange(string value)
    {
        if (value == _d.RegisterPrefixLabel) { PendingDialog = DialogKind.RegisterPrefix; return; }
        Prefix = value;
        PrefixShown = value;
        UpdatePrefixLvState();
        Refresh();
    }

    public void OnPrefixLvChange(string shown)
    {
        PrefixLvShown = shown;
        PrefixLv = int.Parse(shown.Replace("Lv", ""));
        Refresh();
    }

    // ============== エディット武器(能力値の編集) ==============
    /// <summary>選択中の武器がエディット武器か(Editボタンの表示条件)。</summary>
    public bool IsEditWeapon => _d.EditTemplateKey(Weapon) != null;

    private void EnsureEdit(string weapon)
    {
        if (_edit.ContainsKey(weapon)) return;
        _edit[weapon] = EditState.Defaults(_d.Edit, _d.EditTemplateKey(weapon)!);
    }

    /// <summary>これまでに編集内容を持った武器の一覧(武器名→状態)。テストと保存の確認用。</summary>
    public IReadOnlyDictionary<string, EditState> EditStates => _edit;

    /// <summary>選択中のエディット武器の編集内容(読み取り用の複製)。エディット武器でなければnull。</summary>
    public EditState? CurrentEditState()
    {
        if (!IsEditWeapon) return null;
        EnsureEdit(Weapon);
        return _edit[Weapon].Clone();
    }

    /// <summary>Editボタン: 編集パネルの作業を始める。エディット武器でなければnull。</summary>
    public EditSession? BeginEdit()
    {
        if (!IsEditWeapon) return null;
        EnsureEdit(Weapon);
        return new EditSession(_d, Weapon, _edit[Weapon]);
    }

    /// <summary>編集パネルの決定。追加効果はLv0時点の値として確定するため、武器レベルをLv0に戻す。</summary>
    public void ConfirmEdit(EditState state)
    {
        if (!IsEditWeapon) return;
        _edit[Weapon] = state.Clone();
        WeaponLv = 0;
        Refresh();
    }

    /// <summary>チェック済みの追加効果を通常武器の効果と同じ形にする。値はLv0の値で、武器Lvを1つ上げるごとに同じ値が加算される(Lv3で4倍)。</summary>
    private List<Effect> EditEffects(string weapon)
    {
        var res = new List<Effect>();
        if (!_edit.TryGetValue(weapon, out var st)) return res;
        int mult = WeaponLv + 1;
        foreach (var od in _d.Edit.OptionDefs[_d.EditTemplateKey(weapon)!])
        {
            if (!st.Options.TryGetValue(od.Key, out var opt) || !opt.Checked || opt.Value == 0) continue;
            res.Add(new Effect(od.Key, od.Unit, Math.Round(opt.Value * mult, 4, MidpointRounding.ToEven)) { IsFloat = od.Decimals != 0 });
        }
        return res;
    }

    /// <summary>エディット武器の現在の基本値(通常武器の WeaponsBase と同じ形)。リロード速度は編集不可の固定値1000。</summary>
    private WeaponBase EditBase(string weapon)
    {
        string template = _d.EditTemplateKey(weapon)!;
        var b = _edit.TryGetValue(weapon, out var st) ? st.Base : _d.Edit.BaseDefaults[template].ToDictionary(k => k.Key, k => k.Value);
        bool explosive = _d.WeaponType(weapon) == "explosive";
        int range = PyMath.Round(b["range"]);
        bool hasAmmo = b.ContainsKey("ammo");
        return new WeaponBase(b["dmg_min"], b["dmg_max"], explosive ? null : range, explosive ? range : null,
            PyMath.Round(b["aspd"]), hasAmmo ? 1000 : null, hasAmmo ? PyMath.Round(b["ammo"]) : null);
    }

    // ============== 登録(武器・接頭語) ==============
    /// <summary>
    /// 武器の登録ダイアログの決定/キャンセル。キャンセルや未選択はname/chosenがnull(何もしない)。
    /// 登録できない名前などで拒否したときはfalse(理由は Notice)。画面はダイアログを開いたまま理由を見せる。
    /// </summary>
    public bool ConfirmRegisterWeapon(string trigger, string? name, string? chosen)
    {
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(chosen)) return true;
        name = name.Trim();
        if (!_d.Edit.CategoryWeapons.TryGetValue(trigger, out var cat) || !cat.Contains(chosen)) { Notice = "見た目に選べない武器です。"; return false; }
        string? err = _d.CheckWeaponName(trigger, name);
        if (err != null) { Notice = err; return false; }
        _d.CustomByTrigger.TryGetValue(trigger, out var old);
        _d.RegisterCustomWeapon(trigger, name, chosen);
        if (old != null) _edit.Remove(old);
        Weapon = name;
        EnsureEdit(name);
        string p = Prefix;
        if (!string.IsNullOrEmpty(p) && p != "(記述なし)" && p != "なし" && !_d.WeaponAllowed(p, name)) Prefix = "なし";
        ReloadPrefixNameCombo();
        Refresh();
        SaveRegistry();
        return true;
    }

    /// <summary>接頭語の登録ダイアログの決定/キャンセル。名前が空・nullなら選択は変えない。登録できない名前ならfalse(理由は Notice)。</summary>
    public bool ConfirmRegisterPrefix(string? name)
    {
        name = name?.Trim();
        if (!string.IsNullOrEmpty(name))
        {
            string? err = _d.CheckPrefixName(name);
            if (err != null) { Notice = err; return false; }
            _d.SetCustomPrefix(name);
            Prefix = name;
            SaveRegistry();
        }
        ReloadPrefixNameCombo();
        PrefixShown = Prefix;
        UpdatePrefixLvState();
        Refresh();
        return true;
    }

    /// <summary>登録内容を slots.json に残す(再起動後も使えるようにする)。</summary>
    private void SaveRegistry()
    {
        var weapons = new JsonObject();
        foreach (var trigger in _d.RegisterWeaponLabels.Keys)
            if (_d.CustomByTrigger.TryGetValue(trigger, out var n) && _d.CustomWeapons.TryGetValue(n, out var c))
                weapons[trigger] = new JsonObject { ["name"] = c.Name, ["weapon"] = c.Weapon };
        var reg = new JsonObject { ["weapons"] = weapons };
        if (_d.CustomPrefixName != null) reg["prefix"] = _d.CustomPrefixName;
        _slots.SetRegistry(reg);
    }

    /// <summary>起動時に、slots.json に残した登録内容を復元する。壊れた・不正な項目は無視する。</summary>
    private void ApplyRegistry() => _d.ApplyRegistry(_slots.Registry);

    public void ToggleMode() { GameMode = !GameMode; Refresh(); }

    public void Reset()
    {
        Weapon = _d.WeaponOrder[0];
        WeaponLv = 0;
        Quality = _d.QualityOrder[0];
        QualityLv = 0;
        TierShown = TierValues[0];
        ReloadPrefixNameCombo();
        Prefix = "(記述なし)";
        PrefixShown = "(記述なし)";
        PrefixLv = 0;
        UpdatePrefixLvState();
        Refresh();
    }

    /// <summary>接頭語の一覧を、階層と武器種に合わせて作り直す。</summary>
    private void ReloadPrefixNameCombo()
    {
        int tierIdx = TierValues.ToList().IndexOf(TierShown);
        int tier = _d.PrefixTiers[tierIdx];
        var names = _d.PrefixNamesForTier(tier);
        if (!string.IsNullOrEmpty(Weapon))
        {
            var filtered = names.Where(n => _d.WeaponAllowed(n, Weapon)).ToList();
            if (filtered.Count > 0) names = filtered;
        }
        // Dropdown.set_values: 表示中の値が新しい一覧に無ければ先頭にする
        PrefixNames = names;
        if (!names.Contains(PrefixShown)) PrefixShown = names[0];
        if (Prefix == "なし")
            PrefixShown = "(入手不可)"; // 選べる項目は表示したまま、表示だけ入手不可と分かるようにする
        else if (!names.Contains(Prefix))
        {
            Prefix = names[0];
            PrefixShown = names[0];
        }
        UpdatePrefixLvState();
    }

    private void UpdatePrefixLvState()
    {
        if (string.IsNullOrEmpty(Prefix) || _d.Prefixes.All(x => x.Name != Prefix)) return;
        var info = _d.Prefix(Prefix);
        if (info.FixedLv4) { PrefixLvs = new() { "Lv4" }; PrefixLvShown = "Lv4"; PrefixLv = 4; }
        else if (info.FixedLv0) { PrefixLvs = new() { "Lv0" }; PrefixLvShown = "Lv0"; PrefixLv = 0; }
        else { PrefixLvs = new() { "Lv0", "Lv1", "Lv2", "Lv3", "Lv4" }; PrefixLvShown = $"Lv{PrefixLv}"; }
    }

    // ============== スロット(記録した武器。slots.json) ==============
    /// <summary>左クリック: 記録済みなら読み込み、空なら現在の構成を保存。</summary>
    public void SlotClick(int idx)
    {
        if (_slots.Get(idx) != null) LoadSlot(idx); else SaveSlot(idx);
    }

    /// <summary>右クリック: 記録済みなら消去。</summary>
    public void SlotRightClick(int idx)
    {
        if (_slots.Get(idx) != null) _slots.Set(idx, null);
    }

    private void SaveSlot(int idx)
    {
        var entry = new JsonObject
        {
            ["weapon"] = Weapon, ["weapon_lv"] = WeaponLv, ["quality"] = Quality, ["quality_lv"] = QualityLv,
            ["tier"] = int.Parse(TierShown.Replace("キャラLv", "")), ["prefix"] = Prefix, ["prefix_lv"] = PrefixLv,
        };
        string? template = _d.EditTemplateKey(Weapon);
        if (template != null)
        {
            EnsureEdit(Weapon);
            entry["edit_data"] = _edit[Weapon].ToJson(_d.Edit, template);
        }
        // 登録した武器・接頭語は、登録が上書きされても枠だけで復元できるよう、名前・種類・見た目の武器を枠にも残す
        if (_d.CustomWeapons.TryGetValue(Weapon, out var cw) && TriggerOf(Weapon) is { } trig)
            entry["custom"] = new JsonObject { ["trigger"] = trig, ["name"] = cw.Name, ["weapon"] = cw.Weapon };
        if (_d.CustomPrefixName != null && Prefix == _d.CustomPrefixName) entry["custom_prefix"] = _d.CustomPrefixName;
        _slots.Set(idx, entry);
    }

    private void LoadSlot(int idx)
    {
        var e = _slots.Get(idx);
        if (e == null) return;
        string weapon = e["weapon"]?.GetValue<string>() ?? "";
        RestoreCustomFromSlot(e, weapon);   // 登録が上書きされていても、この枠の武器・接頭語を「登録する」の現在の登録に戻す
        // 枠に登録の情報が無く、登録も失われている場合(古い記録)は、既定の武器に戻す
        if (!_d.WeaponTypes.Any(w => w.Name == weapon))
        {
            if (e["custom"] != null) Notice = "この枠の武器は、同じ名前の別の登録があるため呼び出せません。";
            weapon = _d.WeaponOrder[0];
        }
        Weapon = weapon;
        string? template = _d.EditTemplateKey(weapon);
        if (template != null)
        {
            if (e["edit_data"] is JsonObject) _edit[weapon] = EditState.FromJson(e["edit_data"], _d.Edit, template);
            else EnsureEdit(weapon);
        }
        WeaponLv = e["weapon_lv"]!.GetValue<int>();
        Quality = e["quality"]!.GetValue<string>();
        QualityLv = e["quality_lv"]!.GetValue<int>();
        TierShown = $"キャラLv{e["tier"]!.GetValue<int>()}";
        Prefix = e["prefix"]!.GetValue<string>();
        ReloadPrefixNameCombo();
        PrefixLv = e["prefix_lv"]!.GetValue<int>();
        UpdatePrefixLvState();
        Refresh();
    }

    /// <summary>
    /// 枠に残した「custom」(武器の名前・種類・見た目の武器)と「custom_prefix」を、現在の登録に戻す。
    /// 登録は種類(近接/射撃/爆発)ごとに1つだけなので、別の武器が登録されていれば、この枠の武器で上書きする。
    /// 同じ名前が別の種類にすでに登録されているときなど、登録できなければ何もしない。
    /// </summary>
    private void RestoreCustomFromSlot(JsonObject e, string weapon)
    {
        bool changed = false;
        try
        {
            if (e["custom"] is JsonObject c)
            {
                string? trigger = c["trigger"]?.GetValue<string>(), name = c["name"]?.GetValue<string>(), chosen = c["weapon"]?.GetValue<string>();
                if (trigger != null && name != null && chosen != null && name == weapon
                    && _d.Edit.CategoryWeapons.TryGetValue(trigger, out var cat) && cat.Contains(chosen))
                {
                    bool already = _d.CustomByTrigger.TryGetValue(trigger, out var cur) && cur == name
                        && _d.CustomWeapons.TryGetValue(name, out var cw) && cw.Weapon == chosen;
                    if (!already && _d.CheckWeaponName(trigger, name) == null)
                    {
                        _d.CustomByTrigger.TryGetValue(trigger, out var old);
                        _d.RegisterCustomWeapon(trigger, name, chosen);
                        if (old != null) _edit.Remove(old);
                        changed = true;
                    }
                }
            }
            string? cp = e["custom_prefix"]?.GetValue<string>();
            if (cp != null && _d.CustomPrefixName != cp && _d.CheckPrefixName(cp) == null) { _d.SetCustomPrefix(cp); changed = true; }
        }
        catch (Exception) { /* 壊れた枠でも画面を止めない */ }
        if (changed) SaveRegistry();
    }

    // ============== 表示内容の生成(Python版 _refresh_* の移植) ==============
    private static StyledText Info(string t, string color = CalcEngine.Neutral) => new(t, color, 11, false);
    private static StyledText Effect(string t, bool good) => new(t, good ? CalcEngine.Good : CalcEngine.Bad, 11, true);

    private List<(string Text, bool Good)> EffectLines(IEnumerable<Effect>? e, string weapon, bool filterByType)
    {
        var merged = EffectSet.Merge(e);
        var filt = filterByType && !string.IsNullOrEmpty(weapon) ? merged.FilterForWeaponType(_d.WeaponType(weapon)) : merged;
        string? wtype = _d.WeaponTypes.Any(w => w.Name == weapon) ? _d.WeaponType(weapon) : null;
        return CalcEngine.SortedItems(_d, filt).Select(kv => CalcEngine.FmtBonus(_d, kv.Key.Item1, kv.Value, kv.Key.Item2, wtype, filt.IsFloat(kv.Key.Item1, kv.Key.Item2))).ToList();
    }

    private void Refresh()
    {
        RefreshWeaponPreview();
        RefreshQualityPreview();
        RefreshPrefixPreview();
        RefreshResult();
    }

    private void RefreshWeaponPreview()
    {
        var pv = WeaponPreview; pv.Message = null; pv.Info.Clear(); pv.Columns.Clear();
        bool isEdit = IsEditWeapon;
        var b = isEdit ? EditBase(Weapon) : _d.WeaponsBase[Weapon];
        // エディット武器のダメージは小数(Pythonのfloat表示「1.0」)、通常武器のダメージはデータどおり
        string Dmg(double v) => isEdit ? CalcEngine.PyFloat(v) : CalcEngine.Num(v);
        pv.Info.Add(Info($"ダメージ: {Dmg(b.DmgMin)}～{Dmg(b.DmgMax)}"));
        pv.Info.Add(b.Area != null ? Info($"範囲: {b.Area}") : Info($"射程: {b.Range}"));
        pv.Info.Add(Info($"攻撃速度: {b.Aspd}"));
        if (b.Reload != null) pv.Info.Add(Info($"リロード速度: {b.Reload}"));
        if (b.Ammo != null) pv.Info.Add(Info($"装弾数: {b.Ammo}"));
        if (isEdit) pv.Info.Add(Info("Editボタンで能力を編集できます", CalcEngine.Sub));
        else pv.Info.Add(Info($"必要スコア: {_d.WeaponLevels[Weapon][WeaponLv]!.Score}", CalcEngine.Sub));

        var lines = EffectLines(isEdit ? EditEffects(Weapon) : _d.WeaponLevels[Weapon][WeaponLv]!.E, Weapon, true);
        int n = lines.Count;
        int ncols = n <= 4 ? 1 : n <= 8 ? 2 : 3;
        int perCol = n > 0 ? (n + ncols - 1) / ncols : 1;
        for (int i = 0; i < ncols; i++) pv.Columns.Add(new List<StyledText>());
        for (int i = 0; i < n; i++) pv.Columns[Math.Min(i / perCol, ncols - 1)].Add(Effect(lines[i].Text, lines[i].Good));
    }

    private void FillTwoCol(PreviewBlock pv, int[] req, IEnumerable<Effect>? e)
    {
        pv.Message = null; pv.Info.Clear(); pv.Columns.Clear();
        pv.Info.Add(Info($"必要: Lv{req[0]}", CalcEngine.Sub));
        pv.Info.Add(Info($"wave{req[1]}～", CalcEngine.Sub));
        pv.Info.Add(Info($"score{req[2]}～", CalcEngine.Sub));
        var col = new List<StyledText>();
        foreach (var (text, good) in EffectLines(e, Weapon, true)) col.Add(Effect(text, good));
        pv.Columns.Add(col);
    }

    private void RefreshQualityPreview()
    {
        var q = _d.Quality[Quality];
        FillTwoCol(QualityPreview, q.Req.ToArray(), q.Levels[QualityLv]?.E);
    }

    private void RefreshPrefixPreview()
    {
        var pv = PrefixPreview;
        if (Prefix == "なし")
        {
            pv.Info.Clear(); pv.Columns.Clear();
            pv.Message = new StyledText("この武器では選択中の接頭語が使用できません", CalcEngine.Bad, 11, true);
            return;
        }
        var p = _d.Prefix(Prefix);
        FillTwoCol(pv, p.Req.ToArray(), PrefixLv < p.Levels.Count ? p.Levels[PrefixLv]?.E : null);
    }

    private void RefreshResult()
    {
        Body.Clear();
        string? quality = string.IsNullOrEmpty(Quality) ? null : Quality;
        string? prefix = string.IsNullOrEmpty(Prefix) ? null : Prefix;
        bool isEdit = IsEditWeapon;
        var we = isEdit ? EditEffects(Weapon) : _d.WeaponLevels[Weapon][WeaponLv]!.E;
        var qe = quality != null ? _d.Quality[quality].Levels[QualityLv]?.E : null;
        List<Effect>? pe = null;
        if (prefix != null)
        {
            var pl = _d.Prefix(prefix).Levels;
            if (PrefixLv < pl.Count) pe = pl[PrefixLv]?.E;
        }
        int totalLv = WeaponLv + QualityLv + PrefixLv;
        (NameHead, NameTail) = WeaponDrop.DisplayNameParts(Weapon, quality, prefix, totalLv);
        Name = NameHead + NameTail;

        string wtype = _d.WeaponType(Weapon);
        var filtered = EffectSet.Merge(we, qe, pe).FilterForWeaponType(wtype);
        foreach (var (label, val) in CalcEngine.BaseLines(_d, Weapon, filtered, isEdit ? EditBase(Weapon) : null)) Body.Add(new BaseRow(label, val));

        if (GameMode)
        {
            Body.Add(new Separator(6, 4));
            var items = CalcEngine.SortedItems(_d, filtered);
            if (items.Count == 0) Body.Add(new TextRow(new StyledText("（追加効果なし）", CalcEngine.Sub, 11, false), 0, 1, 1));
            foreach (var kv in items)
            {
                var (t, good) = CalcEngine.FmtBonus(_d, kv.Key.Item1, kv.Value, kv.Key.Item2, wtype, filtered.IsFloat(kv.Key.Item1, kv.Key.Item2));
                Body.Add(new TextRow(new StyledText(t, good ? CalcEngine.Good : CalcEngine.Bad, 12, true), 0, 1, 1));
            }
        }

        Body.Add(new Separator(8, 8));
        if (!GameMode)
        {
            RenderDetail(we, qe, pe, wtype, totalLv);
            Body.Add(new Separator(8, 8));
        }

        var (text, obtainable) = CalcEngine.Acquisition(_d, Weapon, WeaponLv, quality, QualityLv, prefix, PrefixLv);
        Body.Add(new TextRow(new StyledText("入手条件", CalcEngine.Gold, 11, true), 6, 2, 2));
        if (text == null)
            Body.Add(new TextRow(new StyledText("クオリティ・接頭語を選択すると判定します。", CalcEngine.Sub, 10, false), 6, 0, 10));
        else if (!obtainable)
            Body.Add(new TextRow(new StyledText("この武器は入手できません", CalcEngine.Bad, 11, true), 6, 0, 10));
        else
            Body.Add(new TextRow(new StyledText(text, CalcEngine.Neutral, 10, false), 6, 0, 10));
    }

    private void RenderDetail(IEnumerable<Effect>? we, IEnumerable<Effect>? qe, IEnumerable<Effect>? pe, string wtype, int totalLv)
    {
        void Section(string title, IEnumerable<Effect>? e)
        {
            Body.Add(new TextRow(new StyledText(title, CalcEngine.Section, 11, true), 0, 4, 1));
            var set = EffectSet.Merge(e).FilterForWeaponType(wtype);
            var items = CalcEngine.SortedItems(_d, set);
            if (items.Count == 0) Body.Add(new TextRow(new StyledText("（効果なし）", CalcEngine.Sub, 10, false), 10, 0, 0));
            foreach (var kv in items)
            {
                var (t, good) = CalcEngine.FmtBonus(_d, kv.Key.Item1, kv.Value, kv.Key.Item2, wtype, set.IsFloat(kv.Key.Item1, kv.Key.Item2));
                Body.Add(new TextRow(new StyledText(t, good ? CalcEngine.Good : CalcEngine.Bad, 10, false), 10, 0, 0));
            }
        }
        Section($"武器レベル LV{WeaponLv}", we);
        Section($"クオリティ LV{QualityLv}", qe);
        Section($"接頭語 LV{PrefixLv}", pe);
        Body.Add(new TextRow(new StyledText($"◆ 合計（同項目は加算・合計Lv+{totalLv}）", CalcEngine.Gold, 11, true), 0, 8, 1));
        var totalSet = EffectSet.Merge(we, qe, pe).FilterForWeaponType(wtype);
        var total = CalcEngine.SortedItems(_d, totalSet);
        if (total.Count == 0) Body.Add(new TextRow(new StyledText("（追加効果なし）", CalcEngine.Sub, 10, false), 10, 0, 0));
        foreach (var kv in total)
        {
            var (t, good) = CalcEngine.FmtBonus(_d, kv.Key.Item1, kv.Value, kv.Key.Item2, wtype, totalSet.IsFloat(kv.Key.Item1, kv.Key.Item2));
            Body.Add(new TextRow(new StyledText(t, good ? CalcEngine.Good : CalcEngine.Bad, 10, false), 10, 0, 0));
        }
    }
}
