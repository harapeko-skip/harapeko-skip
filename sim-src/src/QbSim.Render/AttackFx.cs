using QbSim.Core.Combat;

namespace QbSim.Render;

/// <summary>
/// 攻撃の演出(0.29〜。アニメ調。3種類だけで、武器ごとの違いは位置だけ)。
///  - 近接: 武器の先端の少し外側を通る、先が細い薄い水色の弧(攻撃判定の上下に収まる、なだらかな弧)。上から下へ振り下ろす(6コマ)。当たらなくても出る。
///  - 射撃: 武器の先端から画面左端までの、細い黄色の線(5コマ)。当たらなくても出る。
///  - 爆発: 命中した範囲に、不定形の炎(白→黄→橙→赤の層、火花、煙)(10コマ)。命中したときだけ出る。
/// 1コマ = ゲームの1フレーム(30FPS = 33.3ms)。計算式は tools/fx_preview(見本画像を作ったPython)と同じ。
/// 描画は、画面(不透明)の上へ、半透明で重ねる(straight alphaの重ね塗り)。clip の外には描かない(戦闘画面の外のUIを汚さない)。
/// </summary>
public static class AttackFx
{
    public const int SlashFrames = 6, ShotFrames = 5, ExplosionFrames = 10;

    /// <summary>描いてよい範囲(画面のピクセル)。</summary>
    public readonly record struct Clip(int X0, int Y0, int X1, int Y1);

    // ---- 武器の先端(キャラの中心からの相対px)。武器を持ったキャラの合成画像(assets_src/weapons_motion)から割り出した値。キャラによらず同じ ----
    /// <summary>近接: 振り下ろした姿勢(03)の、武器の先端。パンチ(13)は素手で短いので固定値。</summary>
    private static readonly Dictionary<int, (double X, double Y)> MeleeTip = new()
    {
        [8] = (-55, 32), [9] = (-57, 25), [10] = (-57, 25), [11] = (-66, 38), [13] = (-38, 20),
    };
    /// <summary>射撃: 反動の姿勢(02)の、銃口(最も左の点)。</summary>
    private static readonly Dictionary<int, (double X, double Y)> Muzzle = new()
    {
        [0] = (-34, 3.6), [1] = (-58, 6.3), [2] = (-61, 4.9), [3] = (-37, 1.0), [4] = (-34, 1.1), [12] = (-65, -1.0), [15] = (-42, 9.0),
    };
    private static (double X, double Y) MeleeTipOf(int weaponId) => MeleeTip.TryGetValue(weaponId, out var t) ? t : (-52, 26);   // 登録した武器など
    public static (double X, double Y) MuzzleOf(int weaponId) => Muzzle.TryGetValue(weaponId, out var t) ? t : (-45, 4);

    // ---------------------------------------------------------------- 共通 ----
    private static double Smooth(double a, double b, double x) { double t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }
    private static double EaseOut(double t) => 1 - (1 - t) * (1 - t);
    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    /// <summary>1ピクセルに、色 (r,g,b) を不透明度 a で重ねる。</summary>
    private static void Over(Bitmap d, Clip c, int x, int y, double a, int r, int g, int b)
    {
        if (a <= 0.004 || x < c.X0 || x >= c.X1 || y < c.Y0 || y >= c.Y1 || x < 0 || y < 0 || x >= d.W || y >= d.H) return;
        if (a > 1) a = 1;
        int i = (y * d.W + x) * 4; var p = d.Px;
        p[i] = (byte)(p[i] + (b - p[i]) * a + 0.5);
        p[i + 1] = (byte)(p[i + 1] + (g - p[i + 1]) * a + 0.5);
        p[i + 2] = (byte)(p[i + 2] + (r - p[i + 2]) * a + 0.5);
    }

    /// <summary>範囲 (cx±hw, cy±hh) を、画面と clip に収めた整数の範囲にする。</summary>
    private static (int x0, int y0, int x1, int y1) Box(Bitmap d, Clip c, double cx, double cy, double hw, double hh) =>
        (Math.Max(Math.Max(0, c.X0), (int)Math.Floor(cx - hw)), Math.Max(Math.Max(0, c.Y0), (int)Math.Floor(cy - hh)),
         Math.Min(Math.Min(d.W, c.X1), (int)Math.Ceiling(cx + hw) + 1), Math.Min(Math.Min(d.H, c.Y1), (int)Math.Ceiling(cy + hh) + 1));

    private static double Mod360(double v) { v %= 360; return v < 0 ? v + 360 : v; }

    /// <summary>決まった乱数(0〜1)。(seed, i) が同じなら同じ値。爆発の形・火花の向きを、爆発ごとに変えるために使う。</summary>
    private static double Rand(int seed, int i)
    {
        unchecked
        {
            uint h = (uint)(seed * 374761393 + i * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216.0;
        }
    }

    // ---------------------------------------------------------------- 近接 ----
    /// <summary>斬撃の経路(折れ線)。点の座標、先頭からの道のり、全長。</summary>
    private readonly record struct SlashPath(double[] X, double[] Y, double[] S, double Total);

    private const int PathSteps = 16;

    /// <summary>
    /// 斬撃の経路。攻撃判定の矩形(rx0,ry0)-(rx1,ry1)に収まる、なだらかな弧。
    /// 上の端=判定の右上(rx1,ry0) → 左へ膨らんで、判定の左端(rx0)・上から12割の高さ(判定の下端より下)が頂点 → 右下へ戻り、頂点から高さの3割下の(bx)で終わる。
    /// 上半分は横半径=(rx1-rx0)・縦半径=高さの12割、下半分は横半径=(bx-rx0)・縦半径=高さの3割の、4分の1楕円をつなぐ(頂点で縦向きの接線がそろうので、折れ目は出ない)。
    /// inset &gt; 0 は、内側の速度線用(頂点を右へ、上下を内側へ寄せる)。
    /// </summary>
    private static SlashPath MakeSlashPath(double rx0, double ry0, double rx1, double ry1, double bx, double inset)
    {
        rx0 += inset; ry0 += inset * 0.6; ry1 -= inset * 0.6;
        double h = ry1 - ry0, cy = ry0 + 1.2 * h, cx = rx1;                // 頂点は判定の高さの12割(判定の下端より下。振り下ろしの絵は、判定より下まで届く)
        double a1 = cx - rx0, b1 = cy - ry0, a2 = bx - rx0, b2 = 0.3 * h;     // 下の端は頂点から判定の高さの3割下
        int n = PathSteps * 2 + 1;
        var xs = new double[n]; var ys = new double[n]; var ss = new double[n];
        for (int i = 0; i <= PathSteps; i++)                       // 上半分: 270° → 180°
        {
            double ang = (270 - 90.0 * i / PathSteps) * Math.PI / 180;
            xs[i] = cx + a1 * Math.Cos(ang); ys[i] = cy + b1 * Math.Sin(ang);
        }
        for (int i = 1; i <= PathSteps; i++)                       // 下半分: 180° → 90°
        {
            double ang = (180 - 90.0 * i / PathSteps) * Math.PI / 180;
            xs[PathSteps + i] = bx + a2 * Math.Cos(ang); ys[PathSteps + i] = cy + b2 * Math.Sin(ang);
        }
        for (int i = 1; i < n; i++) ss[i] = ss[i - 1] + Math.Sqrt((xs[i] - xs[i - 1]) * (xs[i] - xs[i - 1]) + (ys[i] - ys[i - 1]) * (ys[i] - ys[i - 1]));
        return new SlashPath(xs, ys, ss, ss[n - 1]);
    }

    private static (double X, double Y) PointAt(in SlashPath p, double s)
    {
        s = Math.Clamp(s, 0, p.Total);
        int i = 1; while (i < p.S.Length - 1 && p.S[i] < s) i++;
        double seg = Math.Max(p.S[i] - p.S[i - 1], 1e-6), t = (s - p.S[i - 1]) / seg;
        return (p.X[i - 1] + (p.X[i] - p.X[i - 1]) * t, p.Y[i - 1] + (p.Y[i] - p.Y[i - 1]) * t);
    }

    /// <summary>
    /// 近接の斬撃。(px,py)=キャラの中心(画面)、region=近接の攻撃判定(画面のpx。X0=左端,Y0=上端,X1=右端,Y1=下端)、weaponId=武器、f=経過コマ(0〜5)。
    /// 弧の上の端=判定の上端、頂点の左右=判定の左端・高さは判定の12割、下の端の左右=武器の先端の位置。先頭が上から下へ、3コマで進む。
    /// </summary>
    public static void Slash(Bitmap d, Clip c, double px, double py, int weaponId, AttackRegion region, int f)
    {
        if (f < 0 || f >= SlashFrames) return;
        double rx1 = region.X1, ry0 = region.Y0, ry1 = region.Y1;
        double rx0 = Math.Min(region.X0, rx1 - 20);                  // 射程が極端に短くても、弧の横幅は20px以上
        var tip = MeleeTipOf(weaponId);
        double bx = Math.Clamp(px + tip.X, rx0 + 14, rx1 - 4);
        double prog = EaseOut(Math.Min(1.0, (f + 1) / 3.0));
        double fade = f <= 2 ? 1.0 : Math.Max(0.0, 1 - (f - 2) / 4.0);

        var main = MakeSlashPath(rx0, ry0, rx1, ry1, bx, 0);
        Stroke(d, c, main, main.Total * prog, main.Total * 0.8, fade, 11.0, 0.86);                       // 本体
        var in1 = MakeSlashPath(rx0, ry0, rx1, ry1, bx, 5);
        Stroke(d, c, in1, in1.Total * prog, in1.Total * 0.5, fade * 0.8, 4.5, 0.62);                    // 速度線(内側)
        var in2 = MakeSlashPath(rx0, ry0, rx1, ry1, bx, 9);
        Stroke(d, c, in2, in2.Total * prog, in2.Total * 0.35, fade * 0.6, 3.0, 0.5);
        if (f <= 2)                                                                                      // 先頭のきらめき
        {
            var (gx, gy) = PointAt(main, main.Total * prog);
            var (x0, y0, x1, y1) = Box(d, c, gx, gy, 12, 12);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    double rr = Math.Sqrt((x + 0.5 - gx) * (x + 0.5 - gx) + (y + 0.5 - gy) * (y + 0.5 - gy));
                    Over(d, c, x, y, Clamp01(3.4 - rr + 0.5) * 0.9, 190, 225, 255);
                    Over(d, c, x, y, Math.Exp(-(rr / 5.5) * (rr / 5.5)) * 0.5, 80, 170, 255);
                }
        }
    }

    /// <summary>
    /// 経路に沿った、先が細い線。先頭(道のり sHead)から後ろへ長さ len の範囲に描く。太さは中ほどが最大(thick)、両端は0。
    /// </summary>
    private static void Stroke(Bitmap d, Clip c, in SlashPath p, double sHead, double len, double fade, double thick, double alpha0)
    {
        if (fade <= 0 || len <= 1) return;
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        for (int i = 0; i < p.X.Length; i++)
        {
            if (p.X[i] < minX) minX = p.X[i]; if (p.X[i] > maxX) maxX = p.X[i];
            if (p.Y[i] < minY) minY = p.Y[i]; if (p.Y[i] > maxY) maxY = p.Y[i];
        }
        double pad = thick + 3;
        var (x0, y0, x1, y1) = Box(d, c, (minX + maxX) / 2, (minY + maxY) / 2, (maxX - minX) / 2 + pad, (maxY - minY) / 2 + pad);

        // 軽量化: 線分ごとの値を先に計算し、各ピクセルでは「その近くを通る線分」だけを調べる。
        // m より遠いピクセルは、何も描かれない(太さの半分+光のにじみの範囲より外)ので、結果は同じ。
        int segs = p.X.Length - 1;
        if (segs > SegMax) segs = SegMax;
        double m = 0.5 * thick + 2.4;
        var sb = SegBuf;
        for (int k = 0; k < segs; k++)
        {
            double ax = p.X[k], ay = p.Y[k], bx2 = p.X[k + 1], by2 = p.Y[k + 1];
            double vx = bx2 - ax, vy = by2 - ay, l2 = vx * vx + vy * vy;
            int o = k * 9;
            sb[o] = ax; sb[o + 1] = ay; sb[o + 2] = vx; sb[o + 3] = vy;
            sb[o + 4] = l2 > 1e-9 ? 1.0 / l2 : 0;
            sb[o + 5] = Math.Min(ax, bx2) - m; sb[o + 6] = Math.Max(ax, bx2) + m;
            sb[o + 7] = Math.Min(ay, by2) - m; sb[o + 8] = Math.Max(ay, by2) + m;
        }
        var row = SegRow;
        for (int y = y0; y < y1; y++)
        {
            double qy = y + 0.5;
            int cnt = 0;
            for (int k = 0; k < segs; k++)
                if (qy >= sb[k * 9 + 7] && qy <= sb[k * 9 + 8]) row[cnt++] = k;
            if (cnt == 0) continue;
            for (int x = x0; x < x1; x++)
            {
                double qx = x + 0.5, best = double.MaxValue, bestS = 0;
                for (int j = 0; j < cnt; j++)
                {
                    int k = row[j], o = k * 9;
                    if (qx < sb[o + 5] || qx > sb[o + 6]) continue;
                    double ax = sb[o], ay = sb[o + 1], vx = sb[o + 2], vy = sb[o + 3];
                    double t = Clamp01(((qx - ax) * vx + (qy - ay) * vy) * sb[o + 4]);
                    double dx = qx - (ax + vx * t), dy = qy - (ay + vy * t), dd = dx * dx + dy * dy;
                    if (dd < best) { best = dd; bestS = p.S[k] + (p.S[k + 1] - p.S[k]) * t; }
                }
                if (best == double.MaxValue) continue;
                double u = (sHead - bestS) / len;
                if (u < 0 || u > 1) continue;
                double s = Math.Pow(Math.Sin(Math.PI * u), 0.75);
                if (s <= 0.02) continue;
                double dist = Math.Sqrt(best), half = 0.5 * thick * s;
                double along = Math.Sqrt(1 - u);
                Over(d, c, x, y, alpha0 * fade * along * Clamp01(half - dist + 0.6), 80, 170, 255);
                double q = (dist - half) / 0.9;
                if (s > 0.05) Over(d, c, x, y, Math.Exp(-q * q) * along * fade * 0.5, 150, 205, 255);
            }
        }
    }

    private const int SegMax = PathSteps * 2;
    private static readonly double[] SegBuf = new double[SegMax * 9];   // 描画は1スレッドだけなので、使い回してよい
    private static readonly int[] SegRow = new int[SegMax];

    // ---------------------------------------------------------------- 射撃 ----
    private static readonly double[] ShotAlpha = { 1.0, 0.8, 0.55, 0.3, 0.12 };

    /// <summary>射撃の線。(mx,my)=銃口(画面)、leftX=画面左端、f=経過コマ(0〜4)。</summary>
    public static void Shot(Bitmap d, Clip c, double mx, double my, double leftX, int f)
    {
        if (f < 0 || f >= ShotFrames || mx - leftX < 2) return;
        double a = ShotAlpha[f];
        var (x0, y0, x1, y1) = Box(d, c, (mx + leftX) / 2, my, (mx - leftX) / 2 + 9, 7);
        double span = Math.Max(mx - leftX, 1);
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                double X = x + 0.5, Y = y + 0.5;
                if (X <= mx && X >= leftX)
                {
                    double along = Clamp01((mx - X) / span), dist = Math.Abs(Y - my);
                    double w0 = 0.9 * (1 - 0.4 * along) * (1 - 0.12 * f);
                    double core = Clamp01(w0 - dist + 0.5);
                    double gw = 3.0 * (1 - 0.3 * along);
                    double glow = 0.32 * Math.Exp(-(dist / gw) * (dist / gw));
                    double fall = 1 - 0.5 * along;
                    Over(d, c, x, y, glow * fall * a, 255, 214, 64);
                    Over(d, c, x, y, core * fall * a, 255, 250, 200);
                }
                if (f <= 1)                                                        // 銃口の小さな光
                {
                    double ddx = X - mx, ddy = Y - my, r2 = ddx * ddx + ddy * ddy;
                    if (r2 < 56.25)                                                // 光の半径は最大7px(+0.5)。それより遠いピクセルは何も描かれない
                    {
                        double rr = Math.Sqrt(r2), ang = Math.Atan2(ddy, ddx);
                        double star = Math.Pow(Math.Abs(Math.Cos(2 * ang)), 6);
                        double rad = 7.0 * (1 - 0.35 * f) * (0.35 + 0.65 * star);
                        Over(d, c, x, y, Clamp01(rad - rr + 0.5) * (1 - 0.4 * f) * 0.85, 255, 240, 170);
                    }
                }
            }
    }

    // ---------------------------------------------------------------- 爆発 ----
    private static readonly double[] HAmp = { 0.55, 0.40, 0.30, 0.20 };
    private static readonly int[] HK = { 3, 5, 8, 13 };

    /// <summary>炎の外周の凸凹(角度ごとの半径の倍率)。爆発ごと(seed)に形が違う。</summary>
    private static double BlobRadius(double phi, int seed, double t)
    {
        double n = 0, sum = 0;
        for (int i = 0; i < 4; i++)
        {
            double ph = Rand(seed, i) * 2 * Math.PI;
            n += HAmp[i] * Math.Sin(HK[i] * phi + ph + 0.8 * t * (1 + 0.3 * i)); sum += HAmp[i];
        }
        return 1 + 0.26 * n / sum;
    }

    private static readonly double HSum = HAmp[0] + HAmp[1] + HAmp[2] + HAmp[3];
    private static readonly double[] BlobPh = new double[4];
    /// <summary>層ごとに1回だけ、凸凹の位相を計算しておく(ピクセルごとに乱数を引き直さない)。BlobRadius と同じ値になる。</summary>
    private static void BlobPrep(int seed, double t)
    {
        for (int i = 0; i < 4; i++) BlobPh[i] = Rand(seed, i) * 2 * Math.PI + 0.8 * t * (1 + 0.3 * i);
    }
    private static double BlobRadiusP(double phi)
    {
        double n = HAmp[0] * Math.Sin(HK[0] * phi + BlobPh[0]) + HAmp[1] * Math.Sin(HK[1] * phi + BlobPh[1])
                 + HAmp[2] * Math.Sin(HK[2] * phi + BlobPh[2]) + HAmp[3] * Math.Sin(HK[3] * phi + BlobPh[3]);
        return 1 + 0.26 * n / HSum;
    }

    private static readonly (double Scale, int R, int G, int B, int End, double Rise)[] FlameLayers =
    {
        (1.00, 235, 70, 30, 9, 0.14), (0.78, 255, 140, 36, 8, 0.08), (0.54, 255, 208, 72, 6, 0.03), (0.30, 255, 248, 220, 4, 0.0),
    };

    /// <summary>爆発。(bx,by)=着弾した範囲の中心、radius=範囲の半径(px)、f=経過コマ(0〜9)、seed=形の種(爆発ごとに変える)。</summary>
    public static void Explosion(Bitmap d, Clip c, double bx, double by, double radius, int f, int seed)
    {
        if (f < 0 || f >= ExplosionFrames || radius < 4) return;
        double R = radius;
        double grow = EaseOut(Math.Min(1.0, (f + 1) / 3.0));
        double half = R * 1.6 + 4;
        var (x0, y0, x1, y1) = Box(d, c, bx, by - R * 0.3, half, half);

        // 衝撃の輪
        if (f <= 3)
        {
            double rr = R * (0.55 + 0.6 * f / 3.0), ra = 0.6 * (1 - f / 3.0);
            double rIn = rr - 5.2, rOut = rr + 5.2, rIn2 = rIn > 0 ? rIn * rIn : -1, rOut2 = rOut * rOut;   // |q|<4 の帯(|rho-rr|<5.2)だけ描く
            var (rx0, ry0, rx1, ry1) = Box(d, c, bx, by, rOut + 1, rOut + 1);
            for (int y = ry0; y < ry1; y++)
                for (int x = rx0; x < rx1; x++)
                {
                    double ex = x + 0.5 - bx, ey = y + 0.5 - by, e2 = ex * ex + ey * ey;
                    if (e2 >= rOut2 || e2 <= rIn2) continue;
                    double rho = Math.Sqrt(e2), q = (rho - rr) / 1.3;
                    if (Math.Abs(q) < 4) Over(d, c, x, y, Math.Exp(-q * q) * ra, 255, 246, 220);
                }
        }
        // 煙(終盤。暗く透ける丸が上へ昇る。炎の下に描く)
        if (f >= 4)
            for (int i = 0; i < 5; i++)
            {
                double ang = Rand(seed + 55, i * 3) * 2 * Math.PI, dd = (0.1 + 0.5 * Rand(seed + 55, i * 3 + 1)) * R;
                double px = bx + Math.Cos(ang) * dd, py = by + Math.Sin(ang) * dd * 0.6 - R * 0.25 * (f - 3) / 6.0;
                double rad = R * (0.28 + 0.14 * Rand(seed + 55, i * 3 + 2)) * (0.6 + 0.1 * (f - 3));
                double al = 0.30 * Clamp01(1 - (f - 4) / 6.0);
                var (sx0, sy0, sx1, sy1) = Box(d, c, px, py, rad + 2, rad + 2);
                double lim2 = (rad + 0.7) * (rad + 0.7);
                for (int y = sy0; y < sy1; y++)
                    for (int x = sx0; x < sx1; x++)
                    {
                        double ex = x + 0.5 - px, ey = y + 0.5 - py, e2 = ex * ex + ey * ey;
                        if (e2 >= lim2) continue;
                        double rr = Math.Sqrt(e2);
                        Over(d, c, x, y, Clamp01(rad - rr + 0.7) * al, 70, 52, 56);
                    }
            }
        // 炎の層(外側ほど長く残る。熱で上へ昇る: 外側ほど上へずれる)
        for (int idx = 0; idx < FlameLayers.Length; idx++)
        {
            var L = FlameLayers[idx];
            if (f > L.End) continue;
            double life = f <= L.End - 4 ? 1.0 : Math.Max(0.0, (L.End - f) / 4.0);
            double shrink = 1.0 - 0.07 * Math.Max(0, f - 3);
            double cy = by - R * L.Rise * Math.Min(1.0, f / 7.0);
            // 軽量化: 凸凹の倍率は 0.74〜1.26。外側(1.26倍の外)は何も描かれず、内側(0.74倍の内)は常に全面なので、
            // 角度(atan2)と凸凹(sin)を計算するのは、その間の帯のピクセルだけにする。結果は同じ。
            double baseR = R * L.Scale * grow * shrink;
            double outer = baseR * 1.26 + 0.7, outer2 = outer * outer;
            double fullIn = baseR * 0.74 - (idx == 0 ? 2.4 : 0.3), fullIn2 = fullIn > 0 ? fullIn * fullIn : -1;
            BlobPrep(seed + idx * 3, f * 0.6 + idx);
            var (fx0, fy0, fx1, fy1) = Box(d, c, bx, cy, outer + 1, outer + 1);
            for (int y = fy0; y < fy1; y++)
                for (int x = fx0; x < fx1; x++)
                {
                    double dx = x + 0.5 - bx, dy = y + 0.5 - cy, rho2 = dx * dx + dy * dy;
                    if (rho2 >= outer2) continue;
                    if (rho2 < fullIn2)                                                    // 中心の近く: 常に全面(縁取りも無し)
                    {
                        Over(d, c, x, y, (idx == 0 ? 0.9 : 0.96) * life, L.R, L.G, L.B);
                        continue;
                    }
                    double rho = Math.Sqrt(rho2);
                    double rad = baseR * BlobRadiusP(Math.Atan2(dy, dx));
                    double cov = Clamp01(rad - rho + 0.7);
                    if (cov <= 0) continue;
                    if (idx == 0)
                    {
                        Over(d, c, x, y, cov * 0.9 * life, L.R, L.G, L.B);
                        Over(d, c, x, y, cov * Clamp01(2.4 - (rad - rho)) * 0.6 * life, 150, 32, 22);   // 外周の暗い縁取り
                    }
                    else Over(d, c, x, y, cov * 0.96 * life, L.R, L.G, L.B);
                }
        }
        // 最初の白い閃光
        if (f <= 1)
        {
            double fr = R * 0.62 * (1 + 0.2 * f), fa = 0.9 - 0.45 * f;
            double fr2 = fr * fr;
            var (gx0, gy0, gx1, gy1) = Box(d, c, bx, by, fr + 1, fr + 1);
            for (int y = gy0; y < gy1; y++)
                for (int x = gx0; x < gx1; x++)
                {
                    double ex = x + 0.5 - bx, ey = y + 0.5 - by, e2 = ex * ex + ey * ey;
                    if (e2 >= fr2) continue;
                    double rho = Math.Sqrt(e2);
                    Over(d, c, x, y, Clamp01(fr - rho) * fa, 255, 255, 240);
                }
        }
        // 火花(線)
        for (int i = 0; i < 12; i++)
        {
            double ang = Rand(seed + 99, i * 3) * 2 * Math.PI, v = 1.05 + 0.85 * Rand(seed + 99, i * 3 + 1), ln = 7 + 5 * Rand(seed + 99, i * 3 + 2);
            double dist = R * (0.45 + v * Math.Min(1.0, (f + 0.5) / 9.0) * 0.9), ca = Math.Cos(ang), sa = Math.Sin(ang);
            double ax = bx + ca * dist, ay = by + sa * dist, qx = ax - ca * ln, qy = ay - sa * ln;
            double a = Clamp01(1.0 * (1 - f / 8.0));
            if (a <= 0) continue;
            double sgx = qx - ax, sgy = qy - ay, sg2 = sgx * sgx + sgy * sgy;
            var (sx0, sy0, sx1, sy1) = Box(d, c, (ax + qx) / 2, (ay + qy) / 2, ln / 2 + 3, ln / 2 + 3);
            for (int y = sy0; y < sy1; y++)
                for (int x = sx0; x < sx1; x++)
                {
                    double X = x + 0.5, Y = y + 0.5, tt = Clamp01(((X - ax) * sgx + (Y - ay) * sgy) / sg2);
                    double ddx = X - (ax + sgx * tt), ddy = Y - (ay + sgy * tt), dd2 = ddx * ddx + ddy * ddy;
                    if (dd2 >= 4.41) continue;                                         // 2.1px より遠いピクセルは何も描かれない
                    Over(d, c, x, y, Clamp01(1.6 - Math.Sqrt(dd2) + 0.5) * a, 255, 236, 140);
                }
        }
    }
}
