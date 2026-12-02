using QbSim.Core.Common;

namespace QbSim.Core.Characters;

public enum AttackType { Ranged = 0, Explosive = 1, Melee = 2 }

/// <summary>UI入力(青い枠)の生値。4項目とも初期値100、範囲-300〜300。</summary>
public sealed class BaseStatus
{
    public int Magic { get; set; } = 100;
    public int Speed { get; set; } = 100;
    public int Mental { get; set; } = 100;
    public int Luck { get; set; } = 100;
}

/// <summary>playerStatus()適用後の実効ステータス。ダメージ計算等はすべてこちらを使う。</summary>
public readonly record struct EffectiveStatus(int Magic, int Speed, int Mental, int Luck);

/// <summary>武器(メイン/サブ)が持つ4ステータスへの加算値。</summary>
public readonly record struct WeaponBonus(int MagicBonus = 0, int SpeedBonus = 0, int MentalBonus = 0, int LuckBonus = 0);

/// <summary>
/// ダメージ計算への追加補正(Python版の damage_modifiers() が返していた辞書を、型付きの項目にしたもの)。
/// null の項目は「そのキャラには無い補正」を意味する。
/// </summary>
public sealed class DamageModifiers
{
    /// <summary>武器の最低ダメージへの加算(love_level)。</summary>
    public Func<int, double>? MinDamageAdd { get; init; }
    /// <summary>クリティカル率(%)への加算(love_frac)。</summary>
    public Func<double, double>? CritRateAdd { get; init; }
    /// <summary>即死判定率への乗算(love_level)。</summary>
    public Func<int, double>? DeadRateMult { get; init; }
    /// <summary>クリティカル率への距離依存の加算(love_level, distance)。</summary>
    public Func<int, double, double>? CritRateAddByDistance { get; init; }
    /// <summary>即死判定率への距離依存の加算(love_level, distance)。</summary>
    public Func<int, double, double>? DeadRateAddByDistance { get; init; }
    /// <summary>QB最大HP割合ダメージ%への加算(love_level)。</summary>
    public Func<int, double>? QbMaxHpRateAdd { get; init; }
    /// <summary>射撃・爆発のHP割合ダメージへの魔力スケール(magic, love_level)。</summary>
    public Func<int, int, double>? RangedHpRateExtraScaleByMagic { get; init; }
    /// <summary>100%超のクリティカル率で複数回抽選するか(マミのみ)。</summary>
    public bool MultiCrit { get; init; }
    /// <summary>マミ: 射撃武器の最後の一発のクリ率加算(love_level)。</summary>
    public Func<int, double>? LastShotCritRateAdd { get; init; }
    /// <summary>マミ: 最終ダメージへの加算(love_frac, base_damage)。</summary>
    public Func<double, double, double>? FinalAddFlat { get; init; }
    /// <summary>リボほむ: ブラックボウのみ威力倍率。</summary>
    public double? BlackbowFinalMult { get; init; }
    /// <summary>リボほむ: ブラックボウのみクリ率加算(love_level)。</summary>
    public Func<int, double>? BlackbowCritRateAdd { get; init; }
    /// <summary>キリカ: 前方向移動時の近接ダメージ倍率(love_level)。</summary>
    public Func<int, double>? MeleeForwardMoveMult { get; init; }

    public static readonly DamageModifiers None = new();
}

/// <summary>
/// 全キャラ共通のデフォルト実装(無補正のキャラ)。各キャラは該当する関数だけをオーバーライドする。
/// 出典: QBfuji.swf (v1.6) ore.orelib.logic.Calculator.as(行番号はPython版のコメント参照)。
/// 愛は愛レベル(1〜10)のみを扱い、love_frac = love / 10 を「愛値÷10000」の代わりに使う。
/// </summary>
public abstract class CharacterSkill
{
    public const int StatFloor = -300;        // シミュレーター独自(本家は10)
    public const int StatCapDefault = 200;    // 本家のデフォルト上限
    public const int MaxShootingRange = 100 + 300 - 8 + 14; // Calculator.maxShootingRange() = 406

    public abstract int Id { get; }
    public abstract string Name { get; }

    protected IRng Rng { get; }
    protected CharacterSkill(IRng rng) { Rng = rng; }

    // ---- ステータス確定(Calculator.playerStatus) ----
    public virtual EffectiveStatus EffectiveStatusOf(BaseStatus b, WeaponBonus main, WeaponBonus sub, int love)
    {
        return new EffectiveStatus(
            Combine(b.Magic, main.MagicBonus + sub.MagicBonus),
            Combine(b.Speed, main.SpeedBonus + sub.SpeedBonus),
            Combine(b.Mental, main.MentalBonus + sub.MentalBonus),
            Combine(b.Luck, main.LuckBonus + sub.LuckBonus));
    }

    /// <summary>生値+武器ボーナス+追加加算を、下限〜上限に収める(上限は既定200)。</summary>
    protected static int Combine(int raw, int bonus, int extra = 0, int cap = StatCapDefault) =>
        PyMath.Clamp(raw + bonus + extra, StatFloor, cap);

    // ---- 移動速度(Calculator.speed) ----
    public virtual double MoveSpeed(EffectiveStatus s, int? mainWeaponId, int? subWeaponId, int love) =>
        60.0 * s.Speed / 100;

    // ---- 攻撃速度(Calculator.attackRate) ----
    public virtual int AttackRate(int weaponAttackRate, int weaponId, AttackType t, int currentAmmo, int maxAmmo, int love) =>
        weaponAttackRate;

    // ---- リロード速度(Calculator.reloadRate) ----
    public virtual int ReloadRate(int weaponReloadRate, int weaponAttackRate, int weaponId, double weaponCritRate,
        AttackType t, EffectiveStatus st, int currentHp, int maxHp, int love, bool isInvincible = false)
    {
        int floor = AttackRate(weaponAttackRate, weaponId, t, weaponAttackRate, weaponAttackRate, love);
        int baseVal = (int)PyMath.FloorDiv(weaponReloadRate * 100.0, Math.Max(1, st.Speed));
        return Math.Max(floor, baseVal);
    }

    // ---- 貫通数(同時に当たる敵の上限は 1+貫通) ----
    public virtual int PierceCount(int basePierce, int weaponId, AttackType t, int love) => basePierce;

    // ---- 最大装弾数(Calculator.maxAmmo) ----
    public virtual int MaxAmmo(int weaponMaxAmmo, int weaponId, AttackType t, int love) => weaponMaxAmmo;

    // ---- 射程(Calculator.range) ----
    public virtual double WeaponRange(double weaponRange, int weaponId, AttackType t, int love) => weaponRange;

    // ---- ダメージ計算への追加補正(Calculator.damage) ----
    public virtual DamageModifiers GetDamageModifiers() => DamageModifiers.None;

    // ---- ノックバックへの追加補正(Calculator.knockback) ----
    /// <param name="moveBit">1=上/2=左(QB方向)/4=右/8=下 の移動キー入力ビットOR。</param>
    /// <param name="distance">対QB距離(杏子用)。nullなら未使用。</param>
    /// <param name="t">攻撃種別(ゆま用)。nullなら未使用。</param>
    public virtual double KnockbackBonus(double baseKb, int love, int moveBit = 0, double? distance = null, AttackType? t = null) => baseKb;

    // ---- 復帰時間(Calculator.recoverTime) ----
    public virtual int RecoverTimeMs(EffectiveStatus st) => (int)PyMath.FloorDiv(20000.0 * 100, Math.Max(1, st.Mental));

    // ---- その他特殊機構(既定は全て無効) ----
    public virtual bool HasGas => false;
    public virtual int GasIntervalMs(int love) => PyMath.Round(200 - 50 * ((love * 1000) / 10000.0));
    public virtual int GasKnockback(int love) => love == 0 ? 0 : love + 2;
    public virtual int GasDamage(int qbCurrentHp) => 0;
    public virtual bool IsNagisa => false;
    public virtual bool IsIroha => false;
    /// <summary>近接の攻撃間隔の下限150msを突破できるスキルか(メガほむの攻撃速度+30%)。他の一般キャラは敏捷が230でも150msが下限。</summary>
    public virtual bool BypassesMeleeIntervalFloor => false;
    public virtual bool IsCharlotte => false;

    /// <summary>被弾ダメージを完全に無効化する確率(%)。</summary>
    public virtual double DodgeRate(int love) => 0;
    /// <summary>本来致死の一撃を無効化し相手を即死させる確率(%)。</summary>
    public virtual double CounterOnDeathRate(int love) => 0;
    /// <summary>リロード毎に受けるダメージ(悪魔ほむら)。無いキャラはnull。</summary>
    public virtual int? ReloadDamage(int currentHp) => null;
    /// <summary>近接の衝撃波の追加射程(ゆま)。無いキャラは0。</summary>
    public virtual double ShockwaveRange(int love) => 0;

    // ---- 黒さやか用の拡張点(他のキャラは既定のまま=従来と同じ動き。乱数も消費しない) ----
    /// <summary>近接2回攻撃のスキルか。1振り目の次の振りまでは <see cref="DoubleStrikeIntervalMs"/> 固定、2振り目の次は通常の近接の間隔。</summary>
    public virtual bool HasMeleeDoubleStrike => false;
    public const int DoubleStrikeIntervalMs = 150;
    /// <summary>QBから受けるダメージの軽減後の値。既定は軽減なし。</summary>
    public virtual int ReduceIncomingDamage(int amount, int love) => amount;
    /// <summary>近接が命中した1振りごとに、QBからHPを奪う確率(%)。0なら無し。</summary>
    public virtual double MeleeHpStealRate(int love) => 0;
    /// <summary>1回で奪うHPの量。</summary>
    public virtual int MeleeHpStealAmount => 0;
}
