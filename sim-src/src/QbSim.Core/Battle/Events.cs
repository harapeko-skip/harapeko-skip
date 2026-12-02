using QbSim.Core.Characters;
using QbSim.Core.Combat;

namespace QbSim.Core.Battle;

/// <summary>戦闘ロジックから画面へ伝える出来事。画面側は Simulator.DrainEvents() で受け取り、演出(ダメージ数字・エフェクト・台詞)に使う。</summary>
public abstract record BattleEvent;

public sealed record BattleStarted : BattleEvent;
public sealed record BattleEnded(int FinalWave) : BattleEvent;
/// <summary>武器を振った/撃った瞬間(攻撃モーション開始用)。</summary>
public sealed record WeaponSwing(AttackType Type) : BattleEvent;
/// <summary>攻撃範囲の表示用。Burst は爆発武器が命中したときのみ。</summary>
public sealed record AttackFired(AttackType Type, AttackRegion Region, Burst? Burst) : BattleEvent;
/// <summary>与ダメージ。(Px,Py)は着弾後の敵の画面座標(ダメージ数字の表示位置)。</summary>
public sealed record DamageDealt(int EnemyId, int Px, int Py, int Amount, bool IsInstantKill, bool IsCritical) : BattleEvent;
public sealed record PlayerDamaged(int Amount, int Hp, int MaxHp) : BattleEvent;
public sealed record PlayerDown : BattleEvent;
/// <summary>戦闘不能からの復帰/回復ボタンによる全快。</summary>
public sealed record PlayerRecovered : BattleEvent;
public sealed record NagisaTransformChanged(bool Transformed) : BattleEvent;
public sealed record DpsUpdated(int Value) : BattleEvent;
