using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace QbSim.Core.Data;

/// <summary>効果1件。k=項目キー(dmg, crit, kb ...)、u=単位(pct/flat/cnt)、v=値。</summary>
public sealed record Effect(
    [property: JsonPropertyName("k")] string K,
    [property: JsonPropertyName("u")] string U,
    [property: JsonPropertyName("v")] double V)
{
    /// <summary>Python版で値が float 型(表示が「1.0」の形になる)だったかどうか。エディット武器の追加効果だけが使う。</summary>
    [JsonIgnore] public bool IsFloat { get; init; }
}

public sealed record Level(
    [property: JsonPropertyName("score")] int Score,
    [property: JsonPropertyName("e")] List<Effect> E);

public sealed record WeaponBase(
    double DmgMin, double DmgMax, int? Range, int? Area, int Aspd, int? Reload, int? Ammo);

public sealed record WeaponTypeEntry(string Name, string Type);

public sealed record Restrict(string Kind, List<string>? Names);

public sealed record QualityDef(List<int> Req, List<Level?> Levels);

public sealed record PrefixDef(
    string Name, List<int> Req, Restrict Restrict,
    bool FixedLv0, bool FixedLv4, bool Internal, List<Level?> Levels);

public sealed record WaveRow(int Wave, int Amount, int Hp, int Atk, int Spd);

/// <summary>Wave1〜150の公式テーブル(出現数・HP・攻撃力・速度)。</summary>
public sealed class WaveTable
{
    public const int WaveMax = 150;
    private readonly WaveRow[] _rows;
    public WaveTable(IEnumerable<WaveRow> rows)
    {
        _rows = rows.OrderBy(r => r.Wave).ToArray();
        if (_rows.Length != WaveMax) throw new InvalidDataException("Waveテーブルは150行必要です");
    }
    /// <summary>範囲外は1〜150に丸める(Python版 wave_base_stats と同じ)。</summary>
    public WaveRow Get(int wave) => _rows[Math.Min(Math.Max(1, wave), WaveMax) - 1];
}

/// <summary>武器計算機・シミュレーター共通のゲームデータ一式。gamedata.json(tools/export_data.py で生成)から読み込む。</summary>
public sealed class GameData
{
    public Dictionary<string, string> StatLabels { get; init; } = new();
    /// <summary>武器名→種別(melee/ranged/explosive)。定義順を保持(排出の乱数選択が順序依存のため)。</summary>
    public List<WeaponTypeEntry> WeaponTypes { get; init; } = new();
    public Dictionary<string, WeaponBase> WeaponsBase { get; init; } = new();
    public Dictionary<string, List<Level?>> WeaponLevels { get; init; } = new();
    public List<string> QualityOrder { get; init; } = new();
    public Dictionary<string, QualityDef> Quality { get; init; } = new();
    /// <summary>接頭語(定義順。排出の乱数選択が順序依存)。</summary>
    public List<PrefixDef> Prefixes { get; init; } = new();
    public WaveTable Waves { get; init; } = null!;
    /// <summary>計算機の武器ドロップダウンの並び(「登録する(…)」を含む)。</summary>
    public List<string> WeaponOrder { get; init; } = new();
    public List<int> PrefixTiers { get; init; } = new();
    public Dictionary<string, string> RegisterWeaponLabels { get; init; } = new();
    public string RegisterPrefixLabel { get; init; } = "登録する";
    /// <summary>エディット機能(能力値編集・登録)のデータ。</summary>
    public EditDefs Edit { get; init; } = new();

    private Dictionary<string, string>? _typeByName;
    private Dictionary<string, PrefixDef>? _prefixByName;

    public string WeaponType(string weaponName) =>
        (_typeByName ??= WeaponTypes.ToDictionary(w => w.Name, w => w.Type))[weaponName];

    public PrefixDef Prefix(string name) =>
        (_prefixByName ??= Prefixes.ToDictionary(p => p.Name))[name];

    /// <summary>キャラLvの階層に属する接頭語名(定義順)。</summary>
    public List<string> PrefixNamesForTier(int tier) => Prefixes.Where(p => p.Req[0] == tier).Select(p => p.Name).ToList();

    /// <summary>この接頭語がこの武器に付き得るか(data.weapon_allowed)。</summary>
    public bool WeaponAllowed(string prefixName, string weaponName)
    {
        var r = Prefix(prefixName).Restrict;
        string t = WeaponType(weaponName);
        return r.Kind switch
        {
            "all" => true,
            "melee" => t == "melee",
            "ranged" => t == "ranged",
            "explosive" => t == "explosive",
            "not_melee" => t != "melee",
            "not_ranged" => t != "ranged",
            "not_explosive" => t != "explosive",
            "exclude" => !(r.Names?.Contains(weaponName) ?? false),
            "only" => r.Names?.Contains(weaponName) ?? false,
            _ => true,
        };
    }

    // ---- エディット武器・登録接頭語(計算機用の複製に対してのみ使う。シミュレーター側のデータには触れない) ----
    public static readonly IReadOnlyList<string> EditTemplateNames = new[] { "ヨーヨー", "水鉄砲", "打ち上げ花火" };
    public const int MaxRegisterNameLength = 9;

    /// <summary>登録済みのカスタム武器(名前→情報)。</summary>
    public Dictionary<string, CustomWeapon> CustomWeapons { get; } = new();
    /// <summary>「登録する(…)」の項目→現在登録されているカスタム武器名(未登録なら無し)。</summary>
    public Dictionary<string, string> CustomByTrigger { get; } = new();
    /// <summary>登録済みの接頭語名(未登録ならnull)。</summary>
    public string? CustomPrefixName { get; private set; }

    /// <summary>計算機用の複製。武器・接頭語の一覧と辞書だけを複製し、登録の追加・入れ替えがもとのデータに影響しないようにする。</summary>
    public GameData CloneForCalc() => new()
    {
        StatLabels = StatLabels, WeaponTypes = new(WeaponTypes), WeaponsBase = new(WeaponsBase), WeaponLevels = new(WeaponLevels),
        QualityOrder = QualityOrder, Quality = Quality, Prefixes = new(Prefixes), Waves = Waves, WeaponOrder = new(WeaponOrder),
        PrefixTiers = PrefixTiers, RegisterWeaponLabels = RegisterWeaponLabels, RegisterPrefixLabel = RegisterPrefixLabel, Edit = Edit,
    };

    /// <summary>エディット武器ならテンプレート名(ヨーヨー/水鉄砲/打ち上げ花火)、そうでなければnull(Python版 data.edit_template_key)。</summary>
    public string? EditTemplateKey(string weapon)
    {
        if (EditTemplateNames.Contains(weapon)) return weapon;
        return CustomWeapons.TryGetValue(weapon, out var c) ? c.Template : null;
    }

    private bool IsBuiltInWeaponName(string name) =>
        WeaponTypes.Any(w => w.Name == name && !CustomWeapons.ContainsKey(w.Name)) && !CustomWeapons.ContainsKey(name);

    private static int CharCount(string s) => s.EnumerateRunes().Count();

    /// <summary>武器の登録名として使えない理由。使えるならnull。Python版にない安全確認(組み込みの武器名・他の登録と重なると、表や基本値の対応が壊れるため)。</summary>
    public string? CheckWeaponName(string trigger, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "名前が空です。";
        if (CharCount(name) > MaxRegisterNameLength) return $"名前は{MaxRegisterNameLength}文字までです。";
        if (!RegisterWeaponLabels.TryGetValue(trigger, out var template)) return "登録できない項目です。";
        if (WeaponOrder.Contains(name) && !CustomWeapons.ContainsKey(name)) return "同じ名前の武器があるため登録できません。";
        if (RegisterWeaponLabels.ContainsKey(name)) return "この名前は使えません。";
        if (EditTemplateNames.Contains(name) && name != template) return "この名前は別の種類の登録用に使われているため登録できません。";
        if (CustomWeapons.ContainsKey(name) && CustomByTrigger.GetValueOrDefault(trigger) != name) return "別の種類にすでに同じ名前が登録されています。";
        return null;
    }

    /// <summary>登録する(近接/射撃/爆発)で、そのカテゴリの武器を1つだけ登録する(既存があれば入れ替え。Python版 data.register_custom_weapon)。</summary>
    public void RegisterCustomWeapon(string trigger, string name, string chosenWeapon)
    {
        string template = RegisterWeaponLabels[trigger];
        string triggerType = WeaponType(trigger);
        if (CustomByTrigger.TryGetValue(trigger, out var old) && CustomWeapons.Remove(old))
        {
            WeaponTypes.RemoveAll(w => w.Name == old);
            if (!EditTemplateNames.Contains(old)) { WeaponsBase.Remove(old); WeaponLevels.Remove(old); }
            WeaponOrder.Remove(old);
        }
        CustomWeapons[name] = new CustomWeapon(name, template, chosenWeapon, Edit.CategoryWeaponId[chosenWeapon]);
        WeaponTypes.Add(new WeaponTypeEntry(name, triggerType));
        WeaponsBase[name] = WeaponsBase[template];     // 実際の基本値はエディット状態から作る。ここは名前での参照を通すための値
        WeaponLevels[name] = WeaponLevels[template];
        WeaponOrder.Insert(WeaponOrder.IndexOf(trigger) + 1, name);   // トリガーの直後に出す
        CustomByTrigger[trigger] = name;
        _typeByName = null;
    }

    /// <summary>接頭語の登録名として使えない理由。使えるならnull。</summary>
    public string? CheckPrefixName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "名前が空です。";
        if (CharCount(name) > MaxRegisterNameLength) return $"名前は{MaxRegisterNameLength}文字までです。";
        if (Prefixes.Any(p => p.Name == name && p.Name != CustomPrefixName)) return "同じ名前の接頭語があるため登録できません。";
        return null;
    }

    /// <summary>登録接頭語を1つだけ登録する(既存があれば入れ替え。効果は持たない。Python版 data.set_custom_prefix)。</summary>
    public void SetCustomPrefix(string name)
    {
        if (CustomPrefixName != null) Prefixes.RemoveAll(p => p.Name == CustomPrefixName);
        var levels = Edit.CustomPrefixScores.Select(sc => (Level?)new Level(sc, new List<Effect>())).ToList();
        Prefixes.Add(new PrefixDef(name, Edit.CustomPrefixReq.ToList(), new Restrict("all", null), false, false, false, levels));
        CustomPrefixName = name;
        _prefixByName = null;
    }

    /// <summary>
    /// slots.json の "registry"(登録した武器・接頭語)を、この複製に復元する。壊れた・不正な項目は無視する。
    /// 計算機(CalcModel)とシミュレーター(SimView)が、同じ登録内容で武器を組み立てるための共通の処理。
    /// </summary>
    public void ApplyRegistry(JsonObject? reg)
    {
        if (reg == null) return;
        try
        {
            if (reg["weapons"] is JsonObject ws)
                foreach (var kv in ws)
                {
                    if (kv.Value is not JsonObject o) continue;
                    string? name = o["name"]?.GetValue<string>(), chosen = o["weapon"]?.GetValue<string>();
                    if (name == null || chosen == null) continue;
                    if (!Edit.CategoryWeapons.TryGetValue(kv.Key, out var cat) || !cat.Contains(chosen)) continue;
                    if (CheckWeaponName(kv.Key, name) != null) continue;
                    RegisterCustomWeapon(kv.Key, name, chosen);
                }
            string? prefix = reg["prefix"]?.GetValue<string>();
            if (prefix != null && CheckPrefixName(prefix) == null) SetCustomPrefix(prefix);
        }
        catch (Exception) { /* 登録情報が壊れていても続ける */ }
    }

    // ---- 読み込み ----
    public static GameData Load(string path) => Parse(File.ReadAllText(path));

    public static GameData Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var opt = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        T Get<T>(string name) => root.GetProperty(name).Deserialize<T>(opt)!;

        var weaponsBaseRaw = root.GetProperty("weaponsBase").EnumerateObject();
        var wb = new Dictionary<string, WeaponBase>();
        foreach (var p in weaponsBaseRaw)
        {
            var o = p.Value;
            int? OptInt(string n) => o.GetProperty(n).ValueKind == JsonValueKind.Null ? null : o.GetProperty(n).GetInt32();
            wb[p.Name] = new WeaponBase(o.GetProperty("dmgMin").GetDouble(), o.GetProperty("dmgMax").GetDouble(),
                OptInt("range"), OptInt("area"), o.GetProperty("aspd").GetInt32(), OptInt("reload"), OptInt("ammo"));
        }

        var waves = Get<List<List<int>>>("waveTable")
            .Select(r => new WaveRow(r[0], r[1], r[2], r[3], r[4]));

        return new GameData
        {
            StatLabels = Get<Dictionary<string, string>>("statLabels"),
            WeaponTypes = Get<List<WeaponTypeEntry>>("weaponType"),
            WeaponsBase = wb,
            WeaponLevels = Get<Dictionary<string, List<Level?>>>("weaponLevels"),
            QualityOrder = Get<List<string>>("qualityOrder"),
            Quality = Get<Dictionary<string, QualityDef>>("quality"),
            Prefixes = Get<List<PrefixDef>>("prefix"),
            Waves = new WaveTable(waves),
            WeaponOrder = Get<List<string>>("weaponOrder"),
            PrefixTiers = Get<List<int>>("prefixTiers"),
            RegisterWeaponLabels = Get<Dictionary<string, string>>("registerWeaponLabels"),
            RegisterPrefixLabel = root.GetProperty("registerPrefixLabel").GetString()!,
            Edit = EditDefs.Parse(root.GetProperty("edit")),
        };
    }
}
