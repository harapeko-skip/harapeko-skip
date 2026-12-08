using QbSim.Core.Characters;
using QbSim.Core.Common;
using QbSim.Core.Data;

namespace QbSim.Core.Combat;

/// <summary>武器の最終ステータス(武器Lv+クオリティ+接頭語を合成した結果)。</summary>
public sealed record SimWeapon(
    string Name, int Id, AttackType AttackType,
    int MinDamage, int RandDamage, double CritRate, int Knockback,
    double DeadRate, double QbHpRate, double QbMaxHpRate,
    int RangeOrArea, int AttackRateMs, int ReloadRateMs, int MaxAmmo, int Pierce = 0);

/// <summary>効果の合計。キーは (項目, 単位)。0の項目は含めない(Python版 merge_effects と同じ)。</summary>
public sealed class EffectSet
{
    private readonly Dictionary<(string, string), double> _m = new();
    /// <summary>値がPython版で float 型になる項目(いずれかの寄与が float なら float)。表示が「1.0」の形になる。</summary>
    private readonly HashSet<(string, string)> _f = new();

    public static EffectSet Merge(params IEnumerable<Effect>?[] sources)
    {
        var s = new EffectSet();
        foreach (var src in sources)
        {
            if (src == null) continue;
            foreach (var e in src)
            {
                s._m[(e.K, e.U)] = s._m.GetValueOrDefault((e.K, e.U)) + e.V;
                if (e.IsFloat) s._f.Add((e.K, e.U));
            }
        }
        foreach (var k in s._m.Where(kv => kv.Value == 0).Select(kv => kv.Key).ToList()) { s._m.Remove(k); s._f.Remove(k); }
        return s;
    }

    public double Get(string key, string unit) => _m.GetValueOrDefault((key, unit));
    /// <summary>全項目((項目,単位)→値)。</summary>
    public IEnumerable<KeyValuePair<(string, string), double>> Items() => _m;
    public bool Remove(string key, string unit) { _f.Remove((key, unit)); return _m.Remove((key, unit)); }
    public void Set(string key, string unit, double v) => _m[(key, unit)] = v;
    /// <summary>この項目の値がPython版でfloat型か(表示が「1.0」の形になる)。</summary>
    public bool IsFloat(string key, string unit) => _f.Contains((key, unit));

    /// <summary>近接=装弾数/貫通/攻撃速度を無視しリロード速度%を攻撃速度に置き換え、爆発=貫通を無視。</summary>
    public EffectSet FilterForWeaponType(string weaponType)
    {
        var o = new EffectSet();
        foreach (var kv in _m) o._m[kv.Key] = kv.Value;
        foreach (var k in _f) o._f.Add(k);
        if (weaponType == "melee")
        {
            o.Remove("ammo", "pct");
            o.Remove("pierce", "cnt");
            o.Remove("aspd", "pct"); // 元の攻撃速度補正は無視される(ゲーム内ルール)
            double rv = o.Get("reload", "pct");
            bool rvFloat = o.IsFloat("reload", "pct");
            o.Remove("reload", "pct");
            if (rv != 0) { o.Set("aspd", "pct", rv); if (rvFloat) o._f.Add(("aspd", "pct")); } // 代わりにリロード速度%が攻撃速度%になる
        }
        else if (weaponType == "explosive")
        {
            o.Remove("pierce", "cnt");
        }
        return o;
    }
}

/// <summary>エディット武器(登録した武器)を戦闘で使うための、基本値・追加効果・見た目のID(登録時に選んだ武器のID)。</summary>
public sealed record WeaponOverride(WeaponBase Base, List<Effect> Effects, int Id);

public static class WeaponBuilder
{
    /// <summary>近接武器の攻撃間隔の下限(ms)。ゲーム本体の仕様。</summary>
    public const int MeleeMinAttackRateMs = 300;

    public static readonly IReadOnlyDictionary<string, int> NameToId = new Dictionary<string, int>
    {
        ["ピストル"] = 0, ["マスケット銃"] = 1, ["ミニミ"] = 2, ["ローズボウ"] = 3, ["ブラックボウ"] = 4,
        ["消火器"] = 5, ["パイプ爆弾"] = 6, ["ロケットランチャー"] = 7, ["ゴルフクラブ"] = 8,
        ["金属バット"] = 9, ["サーベル"] = 10, ["スピア"] = 11, ["ティロフィナーレ"] = 12,
        ["パンチ"] = 13, ["モベホーン"] = 14, ["クロスボウ"] = 15,
    };

    private static AttackType ToAttackType(string wtype) => wtype switch
    {
        "ranged" => AttackType.Ranged,
        "explosive" => AttackType.Explosive,
        _ => AttackType.Melee,
    };

    /// <summary>選択中の武器の効果を合成(フィルター済み)。</summary>
    public static EffectSet MergedEffects(GameData d, string weapon, int wlv, string? quality, int qlv, string? prefix, int plv, WeaponOverride? ov = null)
    {
        var we = ov != null ? ov.Effects : d.WeaponLevels[weapon][wlv]!.E;
        var qe = quality != null ? d.Quality[quality].Levels[qlv]?.E : null;
        List<Effect>? pe = null;
        if (prefix != null)
        {
            var pl = d.Prefix(prefix).Levels;
            if (plv < pl.Count) pe = pl[plv]?.E;
        }
        return EffectSet.Merge(we, qe, pe).FilterForWeaponType(d.WeaponType(weapon));
    }

    /// <summary>武器の魔力等ボーナス(mp/agi/mnd/luck の加算分)。</summary>
    public static WeaponBonus BonusOf(GameData d, string weapon, int wlv, string? quality, int qlv, string? prefix, int plv, WeaponOverride? ov = null)
    {
        var f = MergedEffects(d, weapon, wlv, quality, qlv, prefix, plv, ov);
        return new WeaponBonus(
            PyMath.Int(f.Get("mp", "flat")), PyMath.Int(f.Get("agi", "flat")),
            PyMath.Int(f.Get("mnd", "flat")), PyMath.Int(f.Get("luck", "flat")));
    }

    public static SimWeapon Build(GameData d, string weapon, int wlv, string? quality, int qlv, string? prefix, int plv, WeaponOverride? ov = null)
    {
        string wtype = d.WeaponType(weapon);
        var b = ov != null ? ov.Base : d.WeaponsBase[weapon];
        var f = MergedEffects(d, weapon, wlv, quality, qlv, prefix, plv, ov);

        double dmgPct = f.Get("dmg", "pct");
        int mindmgFlat = PyMath.Int(f.Get("mindmg", "flat"));
        int maxdmgFlat = PyMath.Int(f.Get("maxdmg", "flat"));
        double brand = b.DmgMax - b.DmgMin;
        double mult = (100 + dmgPct) / 100;
        int minDamage = Math.Max(1, PyMath.Int(b.DmgMin * mult) + mindmgFlat);
        int randDamage = Math.Max(0, PyMath.Int(brand * mult) - mindmgFlat + maxdmgFlat);

        double rangePct = f.Get("range", "pct");
        int rangeOrArea = wtype == "explosive"
            ? PyMath.Int(b.Area!.Value * (1 + rangePct / 100))
            : PyMath.Int(b.Range!.Value * (1 + rangePct / 100));

        double aspdPct = f.Get("aspd", "pct");
        double denom = 100 + aspdPct;
        int attackRateMs = denom > 0 ? PyMath.Int(b.Aspd * 100 / denom) : b.Aspd;
        attackRateMs = Math.Max(100, attackRateMs);
        if (wtype == "melee") attackRateMs = Math.Max(MeleeMinAttackRateMs, attackRateMs); // ゲーム本体: 近接武器の攻撃速度は300msが下限

        int reloadRateMs, maxAmmo;
        if (wtype != "melee")
        {
            double reloadPct = f.Get("reload", "pct");
            double rdenom = 100 + reloadPct;
            reloadRateMs = rdenom > 0 ? PyMath.Int(b.Reload!.Value * 100 / rdenom) : b.Reload!.Value;
            reloadRateMs = Math.Max(300, reloadRateMs);
            double ammoPct = f.Get("ammo", "pct");
            maxAmmo = Math.Max(1, PyMath.Int(b.Ammo!.Value * (1 + ammoPct / 100)));
        }
        else
        {
            reloadRateMs = 0;
            maxAmmo = 1;
        }

        return new SimWeapon(
            weapon, ov != null ? ov.Id : NameToId[weapon], ToAttackType(wtype), minDamage, randDamage,
            f.Get("crit", "pct"), PyMath.Int(f.Get("kb", "flat")), f.Get("fatal", "pct"),
            f.Get("hpcur", "pct"), f.Get("hpmax", "pct"),
            rangeOrArea, attackRateMs, reloadRateMs, maxAmmo,
            wtype == "ranged" ? PyMath.Int(f.Get("pierce", "cnt")) : 0);
    }
}
