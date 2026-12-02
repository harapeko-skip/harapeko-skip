using QbSim.Core.Characters;
using QbSim.Core.Common;
using QbSim.Core.Enemies;

namespace QbSim.Core.Battle;

/// <summary>各システムが共有する戦闘の文脈(状態・構成・時計・乱数・イベント出力)。時計はゲーム内時計のみ。</summary>
internal sealed class SimContext
{
    public const double PostRecoveryInvincibleMs = 5000;

    public required IRng Rng { get; init; }
    public required Loadout Load { get; set; }
    public required CharacterSkill Char { get; set; }
    public EffectiveStatus Eff;
    public PlayerState P { get; } = new();
    public WaveController? Waves;
    public double NowMs;
    public bool InBattle;
    public List<BattleEvent> Events { get; } = new();
    public DpsMeter Dps { get; } = new();

    public bool IsPostRecoveryInvincible => NowMs < P.PostRecoveryInvincibleUntilMs;
    /// <summary>無敵ボタンまたは復帰直後の無敵。ダメージを受けない/さやかの愛スキル判定に使う。</summary>
    public bool IsCurrentlyInvincible => P.ManualInvincible || IsPostRecoveryInvincible;
}
