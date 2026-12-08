using System.Globalization;
using System.Text.Json.Nodes;
using QbSim.Core.Common;
using QbSim.Core.Data;

namespace QbSim.Core.Calc;

/// <summary>エディット武器の追加効果1項目の状態(チェックと値)。</summary>
public sealed class EditOptionState
{
    public bool Checked { get; set; }
    public double Value { get; set; }
}

/// <summary>
/// エディット武器1本の編集内容(基本値と追加効果)。Python版 app.py の edit_weapon_data の1件({'base':…, 'options':…})と同じ構成。
/// slots.json の "edit_data" にそのまま保存される。
/// </summary>
public sealed class EditState
{
    /// <summary>基本値(dmg_min, dmg_max, range, aspd, ammo)。キーはテンプレートごとに決まる。</summary>
    public Dictionary<string, double> Base { get; } = new();
    public Dictionary<string, EditOptionState> Options { get; } = new();

    public static EditState Defaults(EditDefs defs, string template)
    {
        var s = new EditState();
        foreach (var kv in defs.BaseDefaults[template]) s.Base[kv.Key] = kv.Value;
        foreach (var od in defs.OptionDefs[template]) s.Options[od.Key] = new EditOptionState { Checked = od.Checked, Value = od.Default };
        return s;
    }

    public EditState Clone()
    {
        var c = new EditState();
        foreach (var kv in Base) c.Base[kv.Key] = kv.Value;
        foreach (var kv in Options) c.Options[kv.Key] = new EditOptionState { Checked = kv.Value.Checked, Value = kv.Value.Value };
        return c;
    }

    /// <summary>基本値のうち小数で持つもの(ダメージ)。他は整数。</summary>
    public static bool BaseIsDecimal(string key) => key is "dmg_min" or "dmg_max";

    /// <summary>slots.json に書く形。整数の項目は整数、小数の項目は小数で書く。</summary>
    public JsonObject ToJson(EditDefs defs, string template)
    {
        var b = new JsonObject();
        foreach (var kv in defs.BaseDefaults[template])
        {
            double v = Base.GetValueOrDefault(kv.Key, kv.Value);
            b[kv.Key] = BaseIsDecimal(kv.Key) ? JsonValue.Create(v) : JsonValue.Create((long)Math.Round(v));
        }
        var o = new JsonObject();
        foreach (var od in defs.OptionDefs[template])
        {
            var st = Options.GetValueOrDefault(od.Key) ?? new EditOptionState { Checked = od.Checked, Value = od.Default };
            o[od.Key] = new JsonObject
            {
                ["checked"] = st.Checked,
                ["value"] = od.Decimals == 0 ? JsonValue.Create((long)Math.Round(st.Value)) : JsonValue.Create(st.Value),
            };
        }
        return new JsonObject { ["base"] = b, ["options"] = o };
    }

    /// <summary>基本値を、通常武器の WeaponsBase と同じ形にする(CalcModel.EditBase と同じ計算。リロード速度は編集不可の固定値1000)。</summary>
    public WeaponBase ToWeaponBase(bool explosive)
    {
        int range = PyMath.Round(Base["range"]);
        bool hasAmmo = Base.ContainsKey("ammo");
        return new WeaponBase(Base["dmg_min"], Base["dmg_max"], explosive ? null : range, explosive ? range : null,
            PyMath.Round(Base["aspd"]), hasAmmo ? 1000 : null, hasAmmo ? PyMath.Round(Base["ammo"]) : null);
    }

    /// <summary>チェック済みの追加効果を通常武器の効果と同じ形にする(CalcModel.EditEffects と同じ計算。値はLv0の値で、武器Lvを1つ上げるごとに同じ値が加算される)。</summary>
    public List<Effect> ToEffects(EditDefs defs, string template, int weaponLv)
    {
        var res = new List<Effect>();
        int mult = weaponLv + 1;
        foreach (var od in defs.OptionDefs[template])
        {
            if (!Options.TryGetValue(od.Key, out var opt) || !opt.Checked || opt.Value == 0) continue;
            res.Add(new Effect(od.Key, od.Unit, Math.Round(opt.Value * mult, 4, MidpointRounding.ToEven)) { IsFloat = od.Decimals != 0 });
        }
        return res;
    }

    /// <summary>JSONの数値を、書かれ方(整数・小数・文字から読んだ値)によらず double で読む。JsonValue.TryGetValue&lt;double&gt; は、long で作った値を読めない。</summary>
    private static bool TryNum(JsonNode? n, out double d)
    {
        d = 0;
        if (n is not JsonValue v) return false;
        if (v.TryGetValue(out double x)) { d = x; return true; }
        if (v.TryGetValue(out long l)) { d = l; return true; }
        if (v.TryGetValue(out int i)) { d = i; return true; }
        if (v.TryGetValue(out decimal m)) { d = (double)m; return true; }
        return false;
    }

    /// <summary>slots.json の "edit_data" から読む。欠けた項目は初期値で補う(不正な形でも落とさない)。</summary>
    public static EditState FromJson(JsonNode? node, EditDefs defs, string template)
    {
        var s = Defaults(defs, template);
        if (node is not JsonObject root) return s;
        try
        {
            if (root["base"] is JsonObject b)
                foreach (var key in s.Base.Keys.ToList())
                    if (TryNum(b[key], out var d)) s.Base[key] = d;
            if (root["options"] is JsonObject o)
                foreach (var od in defs.OptionDefs[template])
                    if (o[od.Key] is JsonObject e)
                    {
                        var st = s.Options[od.Key];
                        if (e["checked"] is JsonValue c && c.TryGetValue<bool>(out var cb)) st.Checked = cb;
                        if (TryNum(e["value"], out var d2)) st.Value = d2;
                    }
        }
        catch (Exception) { return Defaults(defs, template); }
        return s;
    }
}

/// <summary>編集パネルの1つの数値欄(▼値▲)。</summary>
public sealed record EditField(string Id, string Label, double Step, double Lo, double Hi, int Decimals, double Default, string Suffix);

/// <summary>
/// エディット武器の編集パネルの操作(決定を押すまで呼び出し元の状態に触れない作業コピー)。
/// Python版 edit_dialog.py の _Spinner(_set_val / _apply_step / 右長押しの初期値戻し)・_Checkbox・EditWeaponDialog の移植。
/// 長押しの時間制御(0.3秒後に10倍速、50ms間隔)は画面側が行い、ここは1回分の増減を受け持つ。
/// </summary>
public sealed class EditSession
{
    private readonly EditDefs _defs;
    public string Weapon { get; }
    public string Template { get; }
    public string WeaponType { get; }
    public EditState Work { get; private set; }

    public EditField DmgMin { get; }
    public EditField DmgMax { get; }
    public EditField Range { get; }
    public EditField Aspd { get; }
    /// <summary>装弾数(射撃・爆発のみ。近接はnull)。</summary>
    public EditField? Ammo { get; }
    /// <summary>追加効果の欄(定義順)。チェックの有無は Work.Options[key].Checked。</summary>
    public IReadOnlyList<(EditOptionDef Def, EditField Field, string Label)> Options { get; }
    public string Title => $"{Weapon}（{TypeLabel}）";
    public string TypeLabel => WeaponType switch { "melee" => "近接", "ranged" => "射撃", _ => "爆発" };

    public EditSession(GameData d, string weapon, EditState current)
    {
        _defs = d.Edit;
        Weapon = weapon;
        Template = d.EditTemplateKey(weapon) ?? throw new ArgumentException("エディット武器ではありません: " + weapon);
        WeaponType = d.WeaponType(weapon);
        Work = current.Clone();

        var lim = _defs.BaseLimits[Template];
        var def = _defs.BaseDefaults[Template].ToDictionary(k => k.Key, k => k.Value);
        var step = _defs.BaseStep;
        EditField B(string key, string label, int dec) => new("base:" + key, label, step[key], lim[key].Lo, lim[key].Hi, dec, def[key], "");
        DmgMin = B("dmg_min", "ダメージ", 1);
        DmgMax = B("dmg_max", "ダメージ", 1);
        Range = B("range", WeaponType == "explosive" ? "範囲" : "射程", 0);
        Aspd = B("aspd", "攻撃速度(ms)", 0);
        Ammo = def.ContainsKey("ammo") ? B("ammo", "装弾数", 0) : null;

        Options = _defs.OptionDefs[Template].Select(od => (od,
            new EditField("opt:" + od.Key, OptionLabel(d, od.Key), od.Step, od.Min, od.Max, od.Decimals, od.Default, od.Unit == "pct" ? "%" : ""),
            OptionLabel(d, od.Key))).ToList();
    }

    private string OptionLabel(GameData d, string key)
    {
        if (key == "pierce") return "貫通";
        if (key == "range" && WeaponType == "explosive") return "範囲";
        return d.StatLabels.TryGetValue(key, out var l) ? l : key;
    }

    private EditField FieldById(string id)
    {
        foreach (var f in new[] { DmgMin, DmgMax, Range, Aspd }) if (f.Id == id) return f;
        if (Ammo != null && Ammo.Id == id) return Ammo;
        foreach (var o in Options) if (o.Field.Id == id) return o.Field;
        throw new ArgumentException("不明な欄: " + id);
    }

    public double Get(string id) => id.StartsWith("base:") ? Work.Base[id[5..]] : Work.Options[id[4..]].Value;

    private void Put(string id, double v)
    {
        if (id.StartsWith("base:")) Work.Base[id[5..]] = v; else Work.Options[id[4..]].Value = v;
    }

    /// <summary>欄の表示文字。小数桁0なら整数、1なら小数1桁。</summary>
    public string Display(string id)
    {
        var f = FieldById(id);
        double v = Get(id);
        return f.Decimals == 0 ? PyMath.Round(v).ToString(CultureInfo.InvariantCulture) : v.ToString("F1", CultureInfo.InvariantCulture);
    }

    private void SetVal(EditField f, double v)
    {
        v = Math.Max(f.Lo, Math.Min(f.Hi, v));
        v = f.Decimals == 0 ? PyMath.Round(v) : Math.Round(v, f.Decimals, MidpointRounding.ToEven);
        Put(f.Id, v);
    }

    /// <summary>▲▼1回分。dir=+1/-1、mult=1(単発)または10(長押し中)。</summary>
    public void Step(string id, int dir, int mult = 1)
    {
        var f = FieldById(id);
        SetVal(f, Get(id) + dir * f.Step * mult);
    }

    /// <summary>右クリック長押し: その欄を初期値に戻す。</summary>
    public void ResetField(string id) => SetVal(FieldById(id), FieldById(id).Default);

    public bool IsChecked(string key) => Work.Options[key].Checked;
    public void Toggle(string key) => Work.Options[key].Checked = !Work.Options[key].Checked;

    /// <summary>リセット: 基本値・追加効果とも初期値に戻し、追加効果は未チェックに戻す。</summary>
    public void ResetAll() => Work = EditState.Defaults(_defs, Template);

    /// <summary>決定時に呼び出し元へ渡す内容。</summary>
    public EditState Result() => Work.Clone();
}
