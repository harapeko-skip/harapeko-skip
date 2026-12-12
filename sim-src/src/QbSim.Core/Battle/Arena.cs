using QbSim.Core.Combat;
using QbSim.Core.Common;
using QbSim.Core.Enemies;

namespace QbSim.Core.Battle;

/// <summary>
/// 戦闘フィールドの座標系(1320x880レイアウト上のpx)。1ゲーム単位=1px。
/// 橙(真の490x300フィールド)の左上=(547,466)、紫(表示窓)=(558,613)-(909,762) は
/// 000_top_00.png からの実測値。敵の出現・移動/プレイヤーの移動は紫の窓の中に限る。
/// 画面上は敵が左→右へ進む(field_x=370(出現側)が画面左、-120が画面右)。
/// </summary>
public static class Arena
{
    public const int FieldLeftPx = 547, FieldTopPx = 466, FieldWidthPx = 490, FieldHeightPx = 300;
    public const int ViewportLeftPx = 558, ViewportTopPx = 613, ViewportRightPx = 909, ViewportBottomPx = 762;

    /// <summary>プレイヤーが動ける field_x の範囲(窓の左右端に対応)。</summary>
    public const double PlayerFieldXMax = Enemy.FieldRightBound - (ViewportLeftPx - FieldLeftPx);
    public const double PlayerFieldXMin = Enemy.FieldRightBound - (ViewportRightPx - FieldLeftPx);
    public const double PlayerXMargin = 10;

    public const double PlayerSpriteHalfHeight = 24; // スプライト実寸に合わせた上下の移動端
    public const double EnemyLaneMargin = 12;
    public const int EnemyLaneSpread = 36;
    public const double PlayerFeetOffsetPx = TargetFinder.PlayerHalfHeightUnits * TargetFinder.PxPerUnit;

    /// <summary>開始時のプレイヤーの縦位置を、窓の中央から下へずらす量(px)。ブラウザ版 v1.28 で 8 を足した(Windows版は 0)。</summary>
    public const int PlayerStartShiftDownPx = 8;

    public const double PlayerStartY = (ViewportTopPx + ViewportBottomPx) / 2 + PlayerStartShiftDownPx; // 整数除算(687)+8=695

    /// <summary>開始時のプレイヤー位置: 右の壁(移動の右端)から左へこのpx離す(左の壁ぴったりだと不自然なため)。</summary>
    public const double PlayerStartFromRightWallPx = 40;
    public const double PlayerStartFieldX = PlayerFieldXMin + PlayerXMargin + PlayerStartFromRightWallPx;

    /// <summary>敵が出現する縦位置の範囲を、窓の中央から上へずらす量(px)。</summary>
    public const int EnemyLaneShiftUpPx = 20;

    /// <summary>敵/プレイヤーの field_x を画面のxへ(Python版 _field_x_to_px)。</summary>
    public static int FieldXToPx(double fieldX) =>
        PyMath.Int(FieldLeftPx + (Enemy.FieldRightBound - fieldX) / Enemy.FieldTravelDistance * FieldWidthPx);

    /// <summary>敵ごとに固定した縦位置(レーン)。窓の中央(上へ20pxずらした位置)±36、窓の上下の余白12内に収める。</summary>
    public static int EnemyLaneY(int enemyId)
    {
        // Python版は random.Random(id).randint(-36,36)。値は見た目の散らし方だけに使うため、
        // 移植では同じ範囲で一様な整数ハッシュに置き換えた(Pythonの乱数列とは一致しない)。
        uint h = (uint)enemyId * 2654435761u;
        h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
        int off = (int)(h % (2 * EnemyLaneSpread + 1)) - EnemyLaneSpread;
        int center = (ViewportTopPx + ViewportBottomPx) / 2 - EnemyLaneShiftUpPx;
        double laneTop = ViewportTopPx + EnemyLaneMargin;
        double laneBottom = ViewportBottomPx - EnemyLaneMargin;
        return (int)Math.Max(laneTop, Math.Min(laneBottom, center + off));
    }
}
