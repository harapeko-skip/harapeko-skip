namespace QbSim.Core.Battle;

/// <summary>プレイヤー側の可変状態(データだけ。ふるまいは各システムが持つ)。</summary>
public sealed class PlayerState
{
    public int Hp, MaxHp = 100;
    public double FieldX = Arena.PlayerStartFieldX;
    public double Y = Arena.PlayerStartY;

    // 弾薬・攻撃間隔
    public int Ammo, MaxAmmo = 1;
    public double AttackTimerMs;
    public bool Reloading;
    public bool AutoAttack = true;
    public bool AmmoAnimActive;
    public double AmmoAnimTotalMs, AmmoAnimElapsedMs;

    // 生存
    public bool ManualInvincible;                 // 無敵ボタン(テスト用トグル)
    public double PostRecoveryInvincibleUntilMs;  // 復帰/回復直後の無敵の終了時刻(ゲーム内時計)
    public double? RecoverDeadlineMs;             // 戦闘不能からの復帰時刻
    public double RecoverTotalMs;
    public double GasTimerMs;
    public bool NagisaTransformed;
    public double NagisaTimerMs;

    // 表示用
    public double MovingUntilMs;                  // この時刻まで歩行アニメを出す
}
