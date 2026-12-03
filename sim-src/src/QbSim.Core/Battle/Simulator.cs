using QbSim.Core.Characters;
using QbSim.Core.Common;
using QbSim.Core.Data;
using QbSim.Core.Enemies;

namespace QbSim.Core.Battle;

/// <summary>
/// 模擬戦シミュレーターの戦闘ロジック全体(画面に依存しない)。
/// 画面側は ①構成を <see cref="SetLoadout"/> で渡す ②一定間隔(約50ms)で <see cref="Tick"/> を呼ぶ
/// ③<see cref="DrainEvents"/> で出来事を受けて演出する ④状態は読み取り専用プロパティで描画する、だけでよい。
/// 時間は全てゲーム内時計(Tickのdtの合計)。実時計は一切使わない。
/// </summary>
public sealed class Simulator
{
    /// <summary>1tickで進める時間の上限。ウィンドウドラッグ等で止まった分を「無かったこと」にするため。</summary>
    public const double MaxTickMs = 200;
    public const double DefaultTickMs = 50;      // Python版と同じ刻み(突き合わせテスト用。初回のTickもこの値)
    /// <summary>ゲーム本来のフレームレート(30FPS)。画面での戦闘は、この1フレーム(33.3ms)ごとに進める(0.28〜)。</summary>
    public const int GameFps = 30;
    public const double GameFrameMs = 1000.0 / GameFps;

    private readonly GameData _data;
    private readonly IReadOnlyDictionary<int, CharacterSkill> _roster;
    private readonly SimContext _c;
    private readonly Survival _survival;
    private readonly AttackSystem _attack;
    private readonly ContactSystem _contact;
    private readonly Movement _movement;
    private bool _firstTick = true;

    public Simulator(GameData data, IRng rng, Loadout initial)
    {
        _data = data;
        _roster = Roster.Create(rng);
        _c = new SimContext { Rng = rng, Load = initial, Char = _roster[initial.CharacterId] };
        _survival = new Survival(_c);
        _attack = new AttackSystem(_c, _survival);
        _contact = new ContactSystem(_c, _survival);
        _movement = new Movement(_c);
        SetLoadout(initial);
    }

    // ---------------- 状態(読み取り) ----------------
    public bool InBattle => _c.InBattle;
    public PlayerState Player => _c.P;
    public EffectiveStatus Status => _c.Eff;
    public Loadout Loadout => _c.Load;
    public CharacterSkill Character => _c.Char;
    public WaveController? Waves => _c.Waves;
    public double NowMs => _c.NowMs;
    public double Dps => _c.Dps.Value;
    public bool IsCurrentlyInvincible => _c.IsCurrentlyInvincible;
    public bool IsPostRecoveryInvincible => _c.IsPostRecoveryInvincible;
    public bool IsMoving => _c.NowMs < _c.P.MovingUntilMs;

    /// <summary>HPバーの緑の割合。通常はHP/最大HP、戦闘不能中は復帰までの経過割合(左から右へ伸びる)。</summary>
    public double HpBarRatio
    {
        get
        {
            var p = _c.P;
            if (p.Hp > 0) return Math.Clamp(p.Hp / (double)Math.Max(1, p.MaxHp), 0.0, 1.0);
            if (p.RecoverTotalMs <= 0 || p.RecoverDeadlineMs is null) return 0.0;
            double remaining = Math.Max(0.0, p.RecoverDeadlineMs.Value - _c.NowMs);
            return Math.Clamp(1 - remaining / p.RecoverTotalMs, 0.0, 1.0);
        }
    }

    /// <summary>装弾数バーの割合。リロード中(近接は一振りの間隔中)は経過割合。</summary>
    public double AmmoBarRatio
    {
        get
        {
            var p = _c.P;
            if (p.AmmoAnimActive && p.AmmoAnimTotalMs > 0) return Math.Clamp(p.AmmoAnimElapsedMs / p.AmmoAnimTotalMs, 0.0, 1.0);
            return Math.Clamp(p.Ammo / (double)Math.Max(1, p.MaxAmmo), 0.0, 1.0);
        }
    }

    public IReadOnlyList<BattleEvent> DrainEvents()
    {
        var list = _c.Events.ToArray();
        _c.Events.Clear();
        return list;
    }

    // ---------------- 構成の変更(戦闘外のみ) ----------------
    public void SetLoadout(Loadout load)
    {
        _c.Load = load;
        _c.Char = _roster[load.CharacterId];
        _c.Eff = _c.Char.EffectiveStatusOf(load.Base, load.MainBonus, load.SubBonus, load.Love);
        var p = _c.P;
        p.MaxHp = Math.Max(1, _c.Eff.Mental);
        p.MaxAmmo = AttackSystem.EffectiveMaxAmmo(_c.Char, load.Main, load.Love);
        if (!_c.InBattle)
        {
            p.Hp = p.MaxHp;      // 戦闘外は常に全快表示
            p.Ammo = p.MaxAmmo;
            p.Reloading = false;
            p.AmmoAnimActive = false;
        }
        else
        {
            p.Hp = Math.Min(p.Hp, p.MaxHp);
            p.Ammo = Math.Min(p.Ammo, p.MaxAmmo);
        }
        if (p.NagisaTransformed && load.CharacterId != 48) _survival.EndNagisaTransform();
    }

    // ---------------- 戦闘の開始・終了 ----------------
    public void StartBattle()
    {
        if (_c.InBattle) return;
        _c.InBattle = true;
        _c.Waves = new WaveController(_data.Waves, _c.Rng, _c.Load.StartWave);
        _c.Dps.Reset();
        _contact.Reset();
        _attack.Reset();
        _firstTick = true;
        _c.Events.Add(new BattleStarted());
    }

    public void StopBattle()
    {
        if (!_c.InBattle) return;
        _c.InBattle = false;
        var p = _c.P;
        p.Reloading = false;
        p.AmmoAnimActive = false;
        p.Ammo = p.MaxAmmo;
        _contact.Reset();
        _c.Events.Add(new BattleEnded(_c.Waves?.Wave ?? _c.Load.StartWave));
    }

    /// <summary>戦闘終了後の武器排出(Lv40の特殊枠は除外)。スコアは3500〜4000の乱数。</summary>
    public (DropResult Drop, string DisplayName) RollWeaponDrop()
    {
        int score = 3500 + (int)(_c.Rng.NextDouble() * 501);
        int wave = _c.Waves?.Wave ?? _c.Load.StartWave;
        var drop = WeaponDrop.Roll(_data, _c.Load.Level, wave, score, _c.Rng, excludeLv40: true);
        return (drop, WeaponDrop.DisplayName(drop.Weapon, drop.Quality, drop.Prefix, drop.TotalLevel));
    }

    // ---------------- 毎tick ----------------
    /// <param name="dtMs">前回のTickからの経過時間(実時間でよい)。上限 <see cref="MaxTickMs"/> に丸める。初回は50ms扱い。</param>
    public void Tick(double dtMs)
    {
        double dt = _firstTick ? DefaultTickMs : Math.Min(Math.Max(1, dtMs), MaxTickMs);
        _firstTick = false;
        _c.NowMs += dt;

        _survival.NagisaTick(dt); // 変身の残り時間は戦闘外でも進む
        if (!_c.InBattle || _c.Waves is null) return;

        _c.Waves.Update(dt);
        _contact.Tick();
        _attack.Tick(dt);
        _survival.RecoverTick();
        _survival.GasTick(dt);
        if (_c.Dps.Update(_c.NowMs)) _c.Events.Add(new DpsUpdated((int)_c.Dps.Value));
        if (_c.Waves.IsFinished) StopBattle();
    }

    // ---------------- 操作 ----------------
    public void Move(Direction dirs, double stepScale = 1.0) => _movement.Move(dirs, stepScale);

    /// <summary>
    /// 十字キー押しっぱなしの連続移動は、ゲームと同じく1フレーム(30FPS=33.3ms)に1歩。1歩の長さの倍率は 60÷30÷4 = 0.5(敏捷100で1フレーム2px=毎秒60px)。
    /// ゲームの移動速度は「60×敏捷÷100」px/秒。0.26までは30msごとに1.8px(0.45倍)だった。Shift+矢印の1歩移動は従来どおり4px。
    /// </summary>
    public const double HeldMoveIntervalMs = GameFrameMs;
    public const double HeldMoveStepScale = Movement.MoveSpeedBase / GameFps / Movement.BaseStepPx;
    public void Heal() => _survival.Heal();
    public bool ToggleNagisaTransform() => _survival.ToggleNagisaTransform();
    public void ToggleInvincible() => _c.P.ManualInvincible = !_c.P.ManualInvincible;
    public void ToggleAutoAttack() => _c.P.AutoAttack = !_c.P.AutoAttack;
}
