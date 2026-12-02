using System.Globalization;
using QbSim.Core.Combat;
using QbSim.Core.Common;
using QbSim.Core.Data;

namespace QbSim.Core.Calc;

/// <summary>計算機の表示に使う文字の定義(1行分)。Colorは "#RRGGBB"(大文字)。</summary>
public sealed record StyledText(string Text, string Color, int Size, bool Bold);

/// <summary>計算機の計算・整形(Python版 engine.py の compute_base_lines / fmt_bonus / acquisition_info 等の移植)。</summary>
public static class CalcEngine
{
    public const string Neutral = "#EDEAF5", Sub = "#B9AFC9", Good = "#7CFFA8", Bad = "#FF7C8A", Gold = "#FFD37A", White = "#FFFFFF", Section = "#C9A6FF";

    /// <summary>Pythonの数値の文字表現(整数値なら小数点なし、小数ならそのまま)。</summary>
    public static string Num(double v) =>
        v == Math.Floor(v) && Math.Abs(v) < 1e15 ? ((long)v).ToString(CultureInfo.InvariantCulture) : v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Pythonの float の表示(整数値でも「1.0」の形にする)。</summary>
    public static string PyFloat(double v) =>
        v == Math.Floor(v) && Math.Abs(v) < 1e15 ? ((long)v).ToString(CultureInfo.InvariantCulture) + ".0" : v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>値がPythonで float 型なら「1.0」形、int 型なら整数形で表す。</summary>
    public static string NumOf(double v, bool isFloat) => isFloat ? PyFloat(v) : Num(v);

    /// <summary>項目の並び順(ゲームの表示順=STAT_LABELSの定義順)。</summary>
    public static List<KeyValuePair<(string, string), double>> SortedItems(GameData d, EffectSet filtered)
    {
        var order = d.StatLabels.Keys.ToList();
        int Idx(string k) { int i = order.IndexOf(k); return i >= 0 ? i : 999; }
        return filtered.Items().OrderBy(kv => Idx(kv.Key.Item1)).ToList(); // OrderByは安定ソート
    }

    /// <summary>効果1件の表示文字と色(good/bad)。</summary>
    public static (string Text, bool Good) FmtBonus(GameData d, string key, double val, string unit, string? wtype, bool isFloat = false)
    {
        string label = d.StatLabels.TryGetValue(key, out var l) ? l : key;
        if (key == "range" && wtype == "explosive") label = "範囲";
        string txt;
        if (unit == "pct")
            txt = $"{label}{(val >= 0 ? "+" : "")}{NumOf(val, isFloat)}%";
        else if (unit == "cnt")
            txt = key == "pierce" ? $"最大{NumOf(val, isFloat)}匹の敵を貫通" : $"{label}{(val >= 0 ? "+" : "")}{NumOf(val, isFloat)}体";
        else
        {
            val = PyMath.Int(val); // flat項目は小数点以下を切り捨てて表示
            txt = $"{label}{(val >= 0 ? "+" : "")}{Num(val)}";
        }
        return (txt, val >= 0);
    }

    /// <summary>補正込みの基本ステータス行(ダメージ・射程/範囲・攻撃速度・リロード・装弾数)。baseOverrideはエディット武器の基本値。</summary>
    public static List<(string Label, string Value)> BaseLines(GameData d, string weapon, EffectSet filtered, WeaponBase? baseOverride = null)
    {
        var b = baseOverride ?? d.WeaponsBase[weapon];
        string wtype = d.WeaponType(weapon);
        double dmgPct = filtered.Get("dmg", "pct");
        // 最小/最大ダメージの加算値は、エディット武器では0.1刻みの小数になる。Python版と同じく小数のまま計算し、最後に切り捨てる
        double mindmgFlat = filtered.Get("mindmg", "flat");
        double maxdmgFlat = filtered.Get("maxdmg", "flat");
        // ゲーム本体と同じ2段階の式(最小値と振れ幅をそれぞれ切り捨ててから合算)
        double brand = b.DmgMax - b.DmgMin;
        double mult = (100 + dmgPct) / 100;
        double minDamage = Math.Max(1, PyMath.Int(b.DmgMin * mult) + mindmgFlat);
        double randDamage = Math.Max(0, PyMath.Int(brand * mult) - mindmgFlat + maxdmgFlat);
        int fmin = PyMath.Int(minDamage);
        int fmax = PyMath.Int(minDamage + randDamage);
        var lines = new List<(string, string)> { ("ダメージ", $"{fmin} ～ {fmax}") };

        double rangePct = filtered.Get("range", "pct");
        if (wtype == "explosive") lines.Add(("範囲", PyMath.Int(b.Area!.Value * (1 + rangePct / 100)).ToString()));
        else lines.Add(("射程", PyMath.Int(b.Range!.Value * (1 + rangePct / 100)).ToString()));

        double aspdPct = filtered.Get("aspd", "pct");
        double denom = 100 + aspdPct;
        int faspd = denom > 0 ? PyMath.Int(b.Aspd * 100 / denom) : b.Aspd;
        // 近接武器は300msが下限(ゲーム本体の仕様)。下限に掛かるときは、制限が無い場合の値を括弧で参考表示する(例: 300 (195))
        int rawAspd = Math.Max(100, faspd);
        lines.Add(("攻撃速度(ms)", wtype == "melee" && rawAspd < WeaponBuilder.MeleeMinAttackRateMs
            ? $"{WeaponBuilder.MeleeMinAttackRateMs} ({rawAspd})"
            : rawAspd.ToString()));

        if (wtype != "melee")
        {
            double rdenom = 100 + filtered.Get("reload", "pct");
            int freload = rdenom > 0 ? PyMath.Int(b.Reload!.Value * 100 / rdenom) : b.Reload!.Value;
            lines.Add(("リロード速度(ms)", Math.Max(300, freload).ToString()));
            double ammoPct = filtered.Get("ammo", "pct");
            lines.Add(("装弾数", Math.Max(1, PyMath.Int(b.Ammo!.Value * (1 + ammoPct / 100))).ToString()));
        }
        return lines;
    }

    /// <summary>入手条件(表示文字, 入手可能か)。クオリティ/接頭語が未選択ならテキストはnull。</summary>
    public static (string? Text, bool Obtainable) Acquisition(GameData d, string weapon, int wlv, string? quality, int qlv, string? prefix, int plv)
    {
        if (string.IsNullOrEmpty(quality) || string.IsNullOrEmpty(prefix)) return (null, true);
        if (prefix == "なし") return ("この武器は入手できません", false);
        var q = d.Quality[quality];
        var p = d.Prefix(prefix);
        int charlv = Math.Max(q.Req[0], p.Req[0]);
        int wave = Math.Max(q.Req[1], p.Req[1]);
        int score = d.WeaponLevels[weapon][wlv]!.Score + q.Req[2] + q.Levels[qlv]!.Score + p.Req[2] + p.Levels[plv]!.Score;

        // クオリティは「解禁済みの上位2種」からしか抽選されない
        var unlockedQ = d.QualityOrder.Where(n => d.Quality[n].Req[0] <= charlv).ToList();
        bool qualityOk = unlockedQ.Skip(Math.Max(0, unlockedQ.Count - 2)).Contains(quality);

        // 接頭語は「上位20種」の枠からしか抽選されない(要求Lvの高いグループから数える)
        var unlockedTiers = d.PrefixTiers.Where(t => t <= charlv).ToList();
        int cum = 0;
        bool prefixOk = false;
        for (int i = unlockedTiers.Count - 1; i >= 0; i--)
        {
            var namesT = d.PrefixNamesForTier(unlockedTiers[i]).Where(n => d.WeaponAllowed(n, weapon)).ToList();
            if (namesT.Contains(prefix)) { prefixOk = cum < 20; break; }
            cum += namesT.Count;
            if (cum >= 20) break;
        }
        return ($"Lv:{charlv}以上　スコア:{score}以上　wave数:{wave}以上", qualityOk && prefixOk);
    }
}
