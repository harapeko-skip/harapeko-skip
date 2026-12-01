using QbSim.Core.Common;

namespace QbSim.Core.Data;

public sealed record DropResult(string Weapon, int Wlv, string Quality, int Qlv, string? Prefix, int Plv)
{
    public int TotalLevel => Wlv + Qlv + Plv;
}

/// <summary>武器抽選(WeaponSmith.as の createWeaponData() の移植)。乱数の消費順はPython版と同じ。</summary>
public static class WeaponDrop
{
    /// <summary>Pythonの list.sort(key=lambda: (-score, rng.random())) と同じ:キーを要素の順に1回ずつ計算(乱数を消費)してから安定ソート。</summary>
    private static List<T> SortByScoreDescThenRandom<T>(IEnumerable<T> items, Func<T, int> score, IRng rng)
    {
        var keyed = items.Select(it => (Item: it, S: -score(it), R: rng.NextDouble())).ToList();
        return keyed.OrderBy(k => k.S).ThenBy(k => k.R).Select(k => k.Item).ToList();
    }

    private static int DecideLevel(List<Level?> levels, int remainingScore, int extraDrop, IRng rng)
    {
        var cand = Enumerable.Range(0, levels.Count)
            .Where(i => levels[i] != null && remainingScore >= levels[i]!.Score).ToList();
        if (cand.Count == 0) cand = new List<int> { 0 };
        cand = SortByScoreDescThenRandom(cand, i => levels[i]!.Score, rng);
        int n = Math.Max(cand.Count - extraDrop, 1);
        return cand[PyMath.Int(n * rng.NextDouble())];
    }

    public static DropResult Roll(GameData d, int level, int wave, int score, IRng rng, bool excludeLv40 = false)
    {
        // クオリティ(条件を満たすもののうち上位2種からランダム)
        var qCand = d.QualityOrder.Where(q =>
            level >= d.Quality[q].Req[0] && wave >= d.Quality[q].Req[1] && score >= d.Quality[q].Req[2]).ToList();
        if (qCand.Count == 0) qCand = new List<string> { d.QualityOrder[0] };
        qCand = SortByScoreDescThenRandom(qCand, q => d.Quality[q].Req[2], rng);
        string quality = qCand[PyMath.Int(Math.Min(qCand.Count, 2) * rng.NextDouble())];
        score -= d.Quality[quality].Req[2];

        // 武器の種類はLv/Wave/スコアに関係なく完全ランダム
        var weaponNames = d.WeaponTypes.Select(w => w.Name).ToList();
        if (excludeLv40) weaponNames = weaponNames.Where(n => !n.StartsWith("登録する")).ToList();
        string weapon = weaponNames[PyMath.Int(weaponNames.Count * rng.NextDouble())];

        // 接頭語(上位20種の枠にランダムなindex(0〜19)が入れば採用、外れれば無し)
        var pCand = d.Prefixes.Where(p =>
                !p.FixedLv0 && level >= p.Req[0] && wave >= p.Req[1] && score >= p.Req[2]
                && d.WeaponAllowed(p.Name, weapon)
                && !(excludeLv40 && p.Req[0] >= 40))
            .Select(p => p.Name).ToList();
        pCand = SortByScoreDescThenRandom(pCand, p => d.Prefix(p).Req[2], rng);
        int idx = PyMath.Int(20 * rng.NextDouble());
        string? prefix = idx < pCand.Count ? pCand[idx] : null;
        if (prefix != null) score -= d.Prefix(prefix).Req[2];

        int plv;
        if (prefix != null && d.Prefix(prefix).FixedLv4)
        {
            plv = 4; // 「映画化決定の」「十周年の」は常に+9枠(index4)固定
            score -= d.Prefix(prefix).Levels[plv]!.Score;
        }
        else if (prefix != null)
        {
            plv = DecideLevel(d.Prefix(prefix).Levels, score, wave >= 100 ? 1 : 0, rng);
            score -= d.Prefix(prefix).Levels[plv]!.Score;
        }
        else plv = 0;

        int wlv = DecideLevel(d.WeaponLevels[weapon], score, wave >= 120 ? 1 : 0, rng);
        score -= d.WeaponLevels[weapon][wlv]!.Score;

        int qlv = DecideLevel(d.Quality[quality].Levels, score, wave >= 150 ? 1 : 0, rng);
        return new DropResult(weapon, wlv, quality, qlv, prefix, plv);
    }

    public static string DisplayName(string weapon, string? quality, string? prefix, int totalLv)
    {
        var (head, tail) = DisplayNameParts(weapon, quality, prefix, totalLv);
        return head + tail;
    }

    /// <summary>表示名を「先頭の接頭語(無ければ空)」と「それ以外(クオリティ+武器名+「+Lv」)」に分けて返す。DisplayNameは両者を連結したもの。</summary>
    public static (string Head, string Tail) DisplayNameParts(string weapon, string? quality, string? prefix, int totalLv)
    {
        string head = "";
        if (!string.IsNullOrEmpty(prefix) && prefix != "(記述なし)" && prefix != "なし")
            head = prefix.Replace("(愛0%)", "").Replace("(愛150%)", "");
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(quality) && quality != "追記無し") parts.Add(quality);
        parts.Add(weapon);
        string tail = string.Concat(parts);
        if (totalLv > 0) tail += $"+{totalLv}";
        return (head, tail);
    }
}
