namespace QbSim.Core.Battle;

/// <summary>QBがプレイヤーに接触したときの被ダメージ判定(敵ごとに500msのクールダウン)。</summary>
internal sealed class ContactSystem
{
    public const double ContactFieldDist = 24;   // プレイヤー半幅10+QB半幅14
    public const double ContactVerticalPx = 20;
    public const double CooldownMs = 500;
    private readonly SimContext _c;
    private readonly Survival _survival;
    private readonly Dictionary<int, double> _lastContactMs = new();

    public ContactSystem(SimContext c, Survival s) { _c = c; _survival = s; }

    public void Reset() => _lastContactMs.Clear();

    public void Tick()
    {
        if (_c.Waves is null) return;
        var p = _c.P;
        foreach (var e in _c.Waves.Enemies)
        {
            if (Math.Abs(e.X - p.FieldX) > ContactFieldDist) continue;
            if (Math.Abs(Arena.EnemyLaneY(e.Id) - p.Y) > ContactVerticalPx) continue;
            double last = _lastContactMs.GetValueOrDefault(e.Id, -1e9);
            if (_c.NowMs - last < CooldownMs) continue;
            _lastContactMs[e.Id] = _c.NowMs;
            _survival.ApplyDamage(e.Atk, e);
            // なぎさ(変身中)・シャルロッテ(常時)は接触したQBを捕食(即死)する。無敵ボタン中は発動しない。
            if ((p.NagisaTransformed || _c.Char.IsCharlotte) && !p.ManualInvincible && e.Alive)
                e.TakeDamage(Survival.NagisaPredationDamage);
        }
    }
}
