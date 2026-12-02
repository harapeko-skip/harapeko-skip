using QbSim.Core.Characters;
using QbSim.Core.Enemies;

namespace QbSim.Core.Battle;

/// <summary>被ダメージ・戦闘不能と復帰・無敵・毒ガス(仁美)・変身(なぎさ)など、プレイヤーの生存まわり。</summary>
internal sealed class Survival
{
    public const int NagisaPredationDamage = 44444;
    public const double GasRadius = 40;
    private readonly SimContext _c;
    public Survival(SimContext c) { _c = c; }

    public void ApplyDamage(int amount, Enemy? enemy)
    {
        var p = _c.P;
        if (p.Hp <= 0) return;
        if (_c.IsCurrentlyInvincible) return;
        int love = _c.Load.Love;

        // 黒さやか: QBから受けるダメージの軽減(他のキャラは軽減なし)
        amount = _c.Char.ReduceIncomingDamage(amount, love);

        // オリコ: 回避判定(成功時はダメージ無効)
        if (_c.Rng.NextDouble() * 100 < _c.Char.DodgeRate(love)) return;

        // オリコ: 本来致死の一撃を無効化し、相手を即死させるカウンター
        if (amount >= p.Hp && _c.Rng.NextDouble() * 100 < _c.Char.CounterOnDeathRate(love))
        {
            if (enemy is { Alive: true }) enemy.TakeDamage(99999);
            return;
        }

        // なぎさ: 変身(べべ)中は被ダメージが固定値に軽減される
        if (p.NagisaTransformed && _c.Char is Nagisa n) amount = Math.Min(amount, n.BebeCounterDamage);

        p.Hp = Math.Max(0, p.Hp - amount);
        _c.Events.Add(new PlayerDamaged(amount, p.Hp, p.MaxHp));
        if (p.Hp <= 0)
        {
            p.GasTimerMs = 0; // 戦闘不能に入った直後は次tickですぐ1回発生させる
            if (p.NagisaTransformed) EndNagisaTransform(); // HP0では変身を維持できない
            _c.Events.Add(new PlayerDown());
        }
    }

    /// <summary>戦闘不能中は「今からN秒後」という締切を一度だけ決め、以後は時計と比べるだけにする。</summary>
    public void RecoverTick()
    {
        var p = _c.P;
        if (p.Hp > 0) { p.RecoverDeadlineMs = null; return; }
        if (p.RecoverDeadlineMs is null)
        {
            double total = _c.Char.RecoverTimeMs(_c.Eff);
            p.RecoverTotalMs = total;
            p.RecoverDeadlineMs = _c.NowMs + total;
        }
        if (_c.NowMs >= p.RecoverDeadlineMs)
        {
            p.Hp = p.MaxHp;
            p.RecoverTotalMs = 0;
            p.RecoverDeadlineMs = null;
            p.PostRecoveryInvincibleUntilMs = _c.NowMs + SimContext.PostRecoveryInvincibleMs;
            _c.Events.Add(new PlayerRecovered());
        }
    }

    /// <summary>回復ボタン: HP全快+復帰直後と同じ5秒無敵(戦闘中・戦闘外どちらでも可)。</summary>
    public void Heal()
    {
        var p = _c.P;
        p.Hp = p.MaxHp;
        p.RecoverTotalMs = 0;
        p.RecoverDeadlineMs = null;
        p.GasTimerMs = 0;
        p.PostRecoveryInvincibleUntilMs = _c.NowMs + SimContext.PostRecoveryInvincibleMs;
        _c.Events.Add(new PlayerRecovered());
    }

    /// <summary>志筑仁美: 戦闘不能中、一定間隔で周囲のQBにダメージ+ノックバック(毒ガス)。</summary>
    public void GasTick(double dtMs)
    {
        var p = _c.P;
        if (p.Hp > 0 || !_c.Char.HasGas || _c.Waves is null) return;
        p.GasTimerMs -= dtMs;
        if (p.GasTimerMs > 0) return;
        int love = _c.Load.Love;
        p.GasTimerMs = _c.Char.GasIntervalMs(love);
        int kb = _c.Char.GasKnockback(love);
        foreach (var e in _c.Waves.Enemies)
        {
            if (!e.Alive || Math.Abs(e.X - p.FieldX) > GasRadius) continue;
            int dmg = _c.Char.GasDamage(e.Hp);
            if (dmg > 0) e.TakeDamage(dmg);
            if (kb > 0 && e.Alive) e.ApplyKnockback(kb, _c.Waves.TotalElapsedMs);
        }
    }

    // ---- なぎさの変身(べべ) ----
    public bool ToggleNagisaTransform()
    {
        var p = _c.P;
        if (_c.Char is not Nagisa n) return false;
        if (p.NagisaTransformed) { EndNagisaTransform(); return true; }
        if (p.Hp <= n.TransformCost) return false; // コストを賄えない場合は変身できない
        p.Hp -= n.TransformCost;
        p.NagisaTransformed = true;
        p.NagisaTimerMs = n.TransformDurationMs;
        _c.Events.Add(new NagisaTransformChanged(true));
        return true;
    }

    public void EndNagisaTransform()
    {
        _c.P.NagisaTransformed = false;
        _c.P.NagisaTimerMs = 0;
        _c.Events.Add(new NagisaTransformChanged(false));
    }

    /// <summary>変身の残り時間(最大2秒)を管理し、切れたら自動解除する。戦闘外でも進める。</summary>
    public void NagisaTick(double dtMs)
    {
        var p = _c.P;
        if (!p.NagisaTransformed) return;
        if (_c.Char is not Nagisa) { EndNagisaTransform(); return; }
        p.NagisaTimerMs -= dtMs;
        if (p.NagisaTimerMs <= 0) EndNagisaTransform();
    }

    /// <summary>悪魔ほむら: リロードするたびに受けるダメージ(HPは1で止まる)。</summary>
    public void ApplyReloadDamage()
    {
        var p = _c.P;
        if (p.Hp <= 0) return;
        int? dmg = _c.Char.ReloadDamage(Math.Max(1, p.Hp));
        if (dmg is int d) p.Hp = Math.Max(1, p.Hp - d);
    }
}
