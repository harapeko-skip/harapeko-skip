namespace QbSim.Render;

/// <summary>
/// 攻撃の演出(0.29〜。アニメ調。3種類だけで、武器ごとの違いは位置だけ)。
///  - 近接: 武器の先端の少し外側を通る、先が細い薄い白の三日月の弧。上から下へ振り下ろす(6コマ)。当たらなくても出る。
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
    /// <summary>
    /// 近接の弧。(px,py)=キャラの中心(画面)、weaponId=武器、f=経過コマ(0〜5)。
    /// 弧の中心はキャラの手元(中心の6px左)、半径は手元から武器の先端までの距離(36px以上)。先頭が、振り下ろした先端の方向へ、3コマで進む。
    /// </summary>
    public static void Slash(Bitmap d, Clip c, double px, double py, int weaponId, int f)
    {
        if (f < 0 || f >= SlashFrames) return;
        double sx = px - 6, sy = py;
        var tip = MeleeTipOf(weaponId);
        double vx = px + tip.X - sx, vy = py + tip.Y - sy;
        double r = Math.Max(36, Math.Sqrt(vx * vx + vy * vy));
        double a1 = Mod360(Math.Atan2(vy, vx) * 180 / Math.PI);

        const double sweep = 100, len = 70;
        double prog = EaseOut(Math.Min(1.0, (f + 1) / 3.0));
        double aHead = a1 + sweep * (1 - prog);
        double fade = f <= 2 ? 1.0 : Math.Max(0.0, 1 - (f - 2) / 4.0);
        Crescent(d, c, sx, sy, r + 3, aHead, len, fade, 13.0, 0.62);              // 本体
        Crescent(d, c, sx, sy, r - 9, aHead + 8, len * 0.55, fade * 0.8, 5.0, 0.42);   // 速度線(内側)
        Crescent(d, c, sx, sy, r - 16, aHead + 16, len * 0.38, fade * 0.6, 3.0, 0.34);
        if (f <= 2)                                                                // 先頭のきらめき
        {
            double hp = aHead * Math.PI / 180, gx = sx + (r + 4) * Math.Cos(hp), gy = sy + (r + 4) * Math.Sin(hp);
            var (x0, y0, x1, y1) = Box(d, c, gx, gy, 12, 12);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    double rr = Math.Sqrt((x + 0.5 - gx) * (x + 0.5 - gx) + (y + 0.5 - gy) * (y + 0.5 - gy));
                    Over(d, c, x, y, Clamp01(3.4 - rr + 0.5) * 0.9, 255, 255, 255);
                    Over(d, c, x, y, Math.Exp(-(rr / 5.5) * (rr / 5.5)) * 0.35, 220, 240, 255);
                }
        }
    }

    private static void Crescent(Bitmap d, Clip c, double sx, double sy, double rc, double aHead, double len, double fade, double thick, double alpha0)
    {
        if (fade <= 0 || rc <= 1) return;
        double reach = rc + 0.55 * thick + 2;
        var (x0, y0, x1, y1) = Box(d, c, sx, sy, reach, reach);
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                double dx = x + 0.5 - sx, dy = y + 0.5 - sy, rho = Math.Sqrt(dx * dx + dy * dy);
                if (rho > reach || rho < rc - 0.45 * thick - 2) continue;
                double phi = Mod360(Math.Atan2(dy, dx) * 180 / Math.PI);
                double u = Mod360(phi - aHead) / len;
                if (u < 0 || u > 1) continue;
                double s = Math.Pow(Math.Sin(Math.PI * u), 0.75);
                if (s <= 0.02) continue;
                double ro = rc + 0.55 * thick * s, ri = rc - 0.45 * thick * s * Math.Pow(s, 0.2);
                double t = (rho - ri) / Math.Max(ro - ri, 1e-3);
                double across = Smooth(0.0, 0.6, t) * (1 - 0.25 * Smooth(0.85, 1.0, t));
                double edge = Clamp01(ro - rho + 0.6) * Clamp01(rho - ri + 0.6);
                double along = Math.Sqrt(1 - u);
                Over(d, c, x, y, alpha0 * fade * across * along * edge, 240, 248, 255);
                if (s > 0.05) { double q = (rho - ro) / 0.9; Over(d, c, x, y, Math.Exp(-q * q) * along * fade * 0.55, 255, 255, 255); }
            }
    }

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
                    double ddx = X - mx, ddy = Y - my, rr = Math.Sqrt(ddx * ddx + ddy * ddy), ang = Math.Atan2(ddy, ddx);
                    double star = Math.Pow(Math.Abs(Math.Cos(2 * ang)), 6);
                    double rad = 7.0 * (1 - 0.35 * f) * (0.35 + 0.65 * star);
                    Over(d, c, x, y, Clamp01(rad - rr + 0.5) * (1 - 0.4 * f) * 0.85, 255, 240, 170);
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
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    double rho = Math.Sqrt((x + 0.5 - bx) * (x + 0.5 - bx) + (y + 0.5 - by) * (y + 0.5 - by)), q = (rho - rr) / 1.3;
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
                for (int y = sy0; y < sy1; y++)
                    for (int x = sx0; x < sx1; x++)
                    {
                        double rr = Math.Sqrt((x + 0.5 - px) * (x + 0.5 - px) + (y + 0.5 - py) * (y + 0.5 - py));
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
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    double dx = x + 0.5 - bx, dy = y + 0.5 - cy, rho = Math.Sqrt(dx * dx + dy * dy);
                    if (rho > R * 1.6) continue;
                    double rad = R * L.Scale * grow * shrink * BlobRadius(Math.Atan2(dy, dx), seed + idx * 3, f * 0.6 + idx);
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
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    double rho = Math.Sqrt((x + 0.5 - bx) * (x + 0.5 - bx) + (y + 0.5 - by) * (y + 0.5 - by));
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
                    double ddx = X - (ax + sgx * tt), ddy = Y - (ay + sgy * tt), dd = Math.Sqrt(ddx * ddx + ddy * ddy);
                    Over(d, c, x, y, Clamp01(1.6 - dd + 0.5) * a, 255, 236, 140);
                }
        }
    }
}
