using QbSim.Core.Characters;

namespace QbSim.Core.Combat;

/// <summary>表示用の攻撃範囲。近接=矩形(X0,Y0,X1,Y1)、射撃/爆発=直線(X0=左端,X1=プレイヤーX,Y0=高さ)。</summary>
public readonly record struct AttackRegion(bool IsRect, double X0, double Y0, double X1, double Y1);

public readonly record struct Burst(double X, double Y, double Radius);

public sealed class TargetResult<T> where T : class
{
    public List<T> Targets { get; init; } = new();
    public Burst? Burst { get; init; }
    public AttackRegion Region { get; init; }
    /// <summary>爆発の貫通で、何番目の着弾に巻き込まれたか(ダメージ減衰用)。直撃=0。</summary>
    public Dictionary<T, int> Tiers { get; init; } = new(ReferenceEqualityComparer.Instance as IEqualityComparer<T>);
}

/// <summary>
/// 攻撃範囲の判定(戦闘.txt準拠、Python版 combat.find_targets の移植)。
/// 座標はすべて「戦闘座標」(1ゲーム単位=1px、x は左が小さい向き)。
///   近接: 足元から左方向+上40単位の矩形。射撃: 射程に関係なく左端までの直線(1+貫通体まで)。
///   爆発: 同じ直線+命中位置に爆風(範囲値を一辺とする正方形=範囲40なら上下左右に20ずつ。敵の当たり判定と重なれば巻き込む)。直線上に敵がいなければ爆風なし。
/// </summary>
public static class TargetFinder
{
    public const double PxPerUnit = 1.0;          // 真の1:1縮尺(1.17で固定)
    public const double MeleeForwardShiftUnits = 8;   // 近接の判定の右端は、キャラの中心より8単位前方(ゲーム本体のコード)
    public const double MeleeHeightUnits = 40;    // 近接の縦の攻撃範囲(足元から上)
    public const double EnemyHalfWUnits = 14;     // QBの当たり判定(幅28)
    public const double EnemyHalfHUnits = 10;     // 同(高さ20の半分)
    public const double PlayerHalfHeightUnits = 14;
    public const double AttackMarginPx = 1;       // 食らい判定より攻撃判定がごくわずかに大きい
    public const double MeleeVerticalOffsetPx = 11; // 近接の縦判定枠を11px上へ補正(高さ40は変えない。下を6px短く・上を6px長く)

    private static bool Overlap(double a0, double a1, double b0, double b1) => a0 <= b1 && b0 <= a1;

    public static TargetResult<T> Find<T>(AttackType attackType, double rangeUnits, double areaUnits, int pierce,
        double playerPx, double playerPy, double playerFeetPy, double fieldLeftPx,
        IReadOnlyList<(T Enemy, double Px, double Py)> enemies) where T : class
    {
        double m = AttackMarginPx;
        double hw = EnemyHalfWUnits * PxPerUnit;
        double hh = EnemyHalfHUnits * PxPerUnit;

        if (attackType == AttackType.Melee)
        {
            // ゲーム本体(Calculator.attack): 近接の判定矩形は new Rectangle(x - 8 - 射程, y - 40, 射程, 40)。
            // つまり射程(判定)はキャラの中心より8単位前方(左)から、左へ武器の値そのままの長さ。判定はスプライトの左半分に重なる
            double rx1 = playerPx - MeleeForwardShiftUnits * PxPerUnit;
            double rx0 = rx1 - rangeUnits * PxPerUnit;
            double ry1 = playerFeetPy - MeleeVerticalOffsetPx;
            double ry0 = ry1 - MeleeHeightUnits * PxPerUnit;
            var hit = enemies
                .Where(t => Overlap(t.Px - hw, t.Px + hw, rx0 - m, rx1 + m)
                         && Overlap(t.Py - hh, t.Py + hh, ry0 - m, ry1 + m))
                .OrderBy(t => Math.Abs(t.Px - playerPx))   // OrderByは安定ソート(Pythonのsortと同じ)
                .Select(t => t.Enemy).ToList();
            return new TargetResult<T> { Targets = hit, Region = new AttackRegion(true, rx0, ry0, rx1, ry1) };
        }

        // 射撃・爆発: キャラ中央の高さの直線(画面左端まで)
        var onLine = enemies
            .Where(t => Math.Abs(t.Py - playerPy) <= hh + m
                     && Overlap(t.Px - hw, t.Px + hw, fieldLeftPx, playerPx + m))
            .OrderBy(t => Math.Abs(t.Px - playerPx))
            .ToList();
        var region = new AttackRegion(false, fieldLeftPx, playerPy, playerPx, 0);

        if (attackType == AttackType.Ranged)
            return new TargetResult<T> { Targets = onLine.Take(1 + Math.Max(0, pierce)).Select(t => t.Enemy).ToList(), Region = region };

        // 爆発: 直線上の最初の敵に命中→その位置に爆風。pierce>0(メガネほむら)は貫通した敵ごとに爆風。
        if (onLine.Count == 0) return new TargetResult<T> { Region = region };
        double blastHalf = areaUnits * PxPerUnit / 2;    // v0.30 browser: half of the side of the square blast
        var detonations = pierce > 0 ? onLine.Take(pierce).ToList() : onLine.Take(1).ToList();
        var ordered = new List<T>();
        var seen = new HashSet<T>(ReferenceEqualityComparer.Instance as IEqualityComparer<T>);
        var tiers = new Dictionary<T, int>(ReferenceEqualityComparer.Instance as IEqualityComparer<T>);
        for (int tierIdx = 0; tierIdx < detonations.Count; tierIdx++)
        {
            var (anchor, bx, by) = detonations[tierIdx];
            // v0.30 browser: the blast is a square centered on the hit point, 範囲 across (範囲40 = 20 up / down / left / right: 40 x 40).
            // An enemy is in it when its hit box (28 x 20) overlaps the square. (The old rule was a circle of radius 範囲 on the enemy's center.)
            var hits = enemies
                .Select(t => (t.Enemy, t.Px, t.Py, Dist: Math.Sqrt(Math.Pow(t.Px - bx, 2) + Math.Pow(t.Py - by, 2))))
                .Where(t => Overlap(t.Px - hw, t.Px + hw, bx - blastHalf, bx + blastHalf)
                         && Overlap(t.Py - hh, t.Py + hh, by - blastHalf, by + blastHalf))
                .OrderBy(t => t.Dist)
                .Select(t => (t.Enemy, t.Dist))
                .ToList();
            if (hits.All(h => !ReferenceEquals(h.Enemy, anchor)))
                hits.Insert(0, (anchor, 0.0)); // 直撃した本人は範囲がごく小さくても必ず含める
            foreach (var (e, _) in hits)
            {
                if (seen.Add(e))
                {
                    ordered.Add(e);
                    tiers[e] = tierIdx;
                }
            }
        }
        return new TargetResult<T>
        {
            Targets = ordered,
            Burst = new Burst(detonations[0].Px, detonations[0].Py, blastHalf),   // v0.30 browser: drawn as big as the blast (the square's half side = the radius of the drawing)
            Region = region,
            Tiers = tiers,
        };
    }
}
