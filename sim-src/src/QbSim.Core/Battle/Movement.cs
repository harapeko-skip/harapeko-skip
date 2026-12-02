namespace QbSim.Core.Battle;

/// <summary>プレイヤーの移動(十字キー/矢印キー)。移動量は敏捷・キャラ補正・なぎさ変身から決まる。</summary>
internal sealed class Movement
{
    public const double BaseStepPx = 4;          // 敏捷100の通常キャラの1回あたりの歩幅
    public const double MoveSpeedBase = 60;      // 敏捷100の移動速度(毎秒60)
    public const double MovingAnimHoldMs = 250;
    private readonly SimContext _c;
    public Movement(SimContext c) { _c = c; }

    private double SpeedValue(Characters.EffectiveStatus st) =>
        _c.Char.MoveSpeed(st, _c.Load.Main.Id, _c.Load.SubWeaponId, _c.Load.Love);

    public double CurrentStep()
    {
        double speed = SpeedValue(_c.Eff);
        double step = BaseStepPx * speed / MoveSpeedBase;
        if (_c.P.NagisaTransformed)
        {
            // 変身中の移動速度低下は「敏捷10のときと同じ」
            double slowed = SpeedValue(_c.Eff with { Speed = 10 });
            if (speed > 0) step *= slowed / speed;
        }
        return step;
    }

    /// <param name="stepScale">1歩の長さの倍率。既定は1(=敏捷100で4px。Shift+矢印の1歩移動・Python版との突き合わせ用)。押しっぱなしの連続移動は <see cref="Simulator.HeldMoveStepScale"/> を渡す。</param>
    public void Move(Direction dirs, double stepScale = 1.0)
    {
        var p = _c.P;
        if (p.Hp <= 0 || dirs == Direction.None) return;
        double step = CurrentStep() * stepScale;

        // field_x は敵の進行方向(左→右)に合わせた向きなので、左キーでfield_x増加=画面で左へ動く
        double dx = 0, dy = 0;
        if (dirs.HasFlag(Direction.Left)) dx += 1;
        if (dirs.HasFlag(Direction.Right)) dx -= 1;
        if (dirs.HasFlag(Direction.Up)) dy -= 1;
        if (dirs.HasFlag(Direction.Down)) dy += 1;
        if (dx == 0 && dy == 0) return;

        if (dx != 0 && dy != 0) // 斜め移動は速度が√2倍にならないよう正規化
        {
            double norm = step / Math.Sqrt(2);
            dx *= norm; dy *= norm;
        }
        else { dx *= step; dy *= step; }

        p.FieldX += dx;
        p.Y += dy;
        p.MovingUntilMs = _c.NowMs + MovingAnimHoldMs;

        p.FieldX = Math.Max(Arena.PlayerFieldXMin + Arena.PlayerXMargin,
                            Math.Min(Arena.PlayerFieldXMax - Arena.PlayerXMargin, p.FieldX));
        double laneTop = Arena.ViewportTopPx + Arena.PlayerSpriteHalfHeight;
        double laneBottom = Arena.ViewportBottomPx - Arena.PlayerSpriteHalfHeight;
        p.Y = Math.Max(laneTop, Math.Min(laneBottom, p.Y));
    }
}
