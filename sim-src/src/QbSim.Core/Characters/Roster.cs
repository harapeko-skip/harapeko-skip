using QbSim.Core.Common;

namespace QbSim.Core.Characters;

// 各キャラの計算式。Python版 characters.py と1対1で対応(式・演算順・丸め方まで同じにしてある)。
// 数値の丸めは PyMath(Python互換の //・round・int)を通すこと。

/// <summary>0: 鹿目まどか</summary>
public sealed class Madoka(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 0;
    public override string Name => "鹿目まどか";

    public override int PierceCount(int basePierce, int weaponId, AttackType t, int love)
    {
        // 射撃武器の貫通力2〜3倍。元々貫通補正が無い武器でも+1体(射撃武器に限る)。
        if (t != AttackType.Ranged) return basePierce;
        if (basePierce <= 0) return 1;
        return PyMath.Int(basePierce * Math.Round(2 + love / 10.0, 3));
    }

    public override EffectiveStatus EffectiveStatusOf(BaseStatus b, WeaponBonus main, WeaponBonus sub, int love)
    {
        double loveFrac = love / 10.0;
        int flat = PyMath.Int(20 + loveFrac * 10);          // Calculator.as 316行目
        int capAdd = PyMath.Int(flat * love * 0.1);          // 上限突破量
        int cap = StatCapDefault + capAdd;
        return new EffectiveStatus(
            Combine(b.Magic, main.MagicBonus + sub.MagicBonus, flat, cap),
            Combine(b.Speed, main.SpeedBonus + sub.SpeedBonus, flat, cap),
            Combine(b.Mental, main.MentalBonus + sub.MentalBonus, flat, cap),
            Combine(b.Luck, main.LuckBonus + sub.LuckBonus, flat, cap));
    }
}

/// <summary>3: 暁美ほむら(クーほむ)</summary>
public sealed class Homura(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 3;
    public override string Name => "暁美ほむら";

    public override int AttackRate(int weaponAttackRate, int weaponId, AttackType t, int currentAmmo, int maxAmmo, int love)
    {
        if (t != AttackType.Melee) // 愛スキル: 遠距離武器の攻撃速度+3〜30%
            return Math.Max(100, (int)PyMath.FloorDiv(weaponAttackRate * 100.0, 100 + love * 3));
        return weaponAttackRate;
    }

    public override int MaxAmmo(int weaponMaxAmmo, int weaponId, AttackType t, int love) =>
        t != AttackType.Melee ? weaponMaxAmmo * (20 + love) / 10 : weaponMaxAmmo; // 装弾数 2+(愛値÷10000)倍=2.1〜3.0倍(整数計算。小数だと 50×2.3 が114になる誤差を避ける)

    public override double WeaponRange(double weaponRange, int weaponId, AttackType t, int love) =>
        t == AttackType.Ranged ? MaxShootingRange : weaponRange; // 射撃武器は射程無限
}

/// <summary>6: 美樹さやか</summary>
public sealed class Sayaka(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 6;
    public override string Name => "美樹さやか";

    public override int ReloadRate(int weaponReloadRate, int weaponAttackRate, int weaponId, double weaponCritRate,
        AttackType t, EffectiveStatus st, int currentHp, int maxHp, int love, bool isInvincible = false)
    {
        if (t == AttackType.Melee) // 近接武器攻撃速度+40〜60%
        {
            double loveFrac = love / 10.0;
            double denom = 140 + loveFrac * 20;
            double val = PyMath.FloorDiv(weaponReloadRate * 10000.0, Math.Max(1.0, st.Speed * denom));
            // 近接の攻撃間隔下限は呼び出し側が渡す weaponAttackRate に従う(他キャラ共通の下限150ms)。
            val = Math.Max(weaponAttackRate, PyMath.Int(val));
            if (isInvincible && love > 0)
            {
                // 愛スキル: 無敵中は近接攻撃速度がさらに1.35〜1.8倍(最後に乗算)。
                double mult = 1.30 + 0.05 * love;   // 資料: 上昇量(倍)=1.30+(0.05×愛レベル)(愛Lv1で1.35、Lv10で1.8)
                // 通常時の床(150ms)を掛けた値に、さらに倍率を掛ける(ゲーム本体の仕様)。ここでは床を掛け直さない
                // (最大で150/1.8=83ms。全体の下限は AttackSystem.MeleeAbsoluteMinMs で掛ける)
                val = PyMath.Int(val / mult);
            }
            return PyMath.Int(val);
        }
        return base.ReloadRate(weaponReloadRate, weaponAttackRate, weaponId, weaponCritRate, t, st, currentHp, maxHp, love);
    }

    // 被致命打率 = 武器の素の致命打率 × (1+loveLevel/20)
    public override DamageModifiers GetDamageModifiers() => new() { DeadRateMult = love => 1 + love / 20.0 };

    // 復帰速度3倍
    public override int RecoverTimeMs(EffectiveStatus st) => base.RecoverTimeMs(st) / 3;
}

/// <summary>9: 巴マミ</summary>
public sealed class Mami(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 9;
    public override string Name => "巴マミ";

    // ダメージ+20〜70%(最後に乗算、魔力補正の対象外)、クリ率+15〜30%(幸運補正なし)、
    // 複数回クリティカル、射撃武器の残弾1(最後の一発)にはさらに +100+5×愛Lv(コード値を採用)。
    public override DamageModifiers GetDamageModifiers() => new()
    {
        FinalAddFlat = (loveFrac, baseDmg) => baseDmg * (0.2 + loveFrac * 0.5),
        CritRateAdd = loveFrac => 15 + loveFrac * 15,
        MultiCrit = true,
        LastShotCritRateAdd = love => 100 + 5 * love,
    };
}

/// <summary>12: 佐倉杏子(あんこ)</summary>
public sealed class Kyoko(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 12;
    public override string Name => "佐倉杏子";

    /// <summary>プレイヤー半幅10+QB半幅14 の実際の接触距離。</summary>
    public const double ContactFieldDist = 24;

    public override double WeaponRange(double weaponRange, int weaponId, AttackType t, int love) =>
        t == AttackType.Melee ? weaponRange * (1.4 + love / 10.0 * 0.1) : weaponRange; // 近接射程+40〜50%

    public override double KnockbackBonus(double baseKb, int love, int moveBit = 0, double? distance = null, AttackType? t = null)
    {
        double kb = baseKb + 5; // 通常スキル: KB+5固定
        if (love > 0 && distance is double dist)
        {
            if (dist - ContactFieldDist <= 0)
            {
                kb += 5 + love;   // 接触する範囲: KB増加量=5+愛レベル
            }
            else
            {
                // 資料: 射程=(QBとの距離)-16、距離値=射程-10(0以下は0)、補正=距離値÷(愛Lv×2)を切り捨て、KB増加量=6-補正(最小1)
                double range = dist - 16;
                double d2 = Math.Max(range - 10, 0);
                kb += Math.Max(6 - PyMath.Int(d2 / (love * 2)), 1);
            }
        }
        return kb;
    }
}

/// <summary>18: まど神様(復帰時の周囲無敵化は1人用のため実装しない)</summary>
public sealed class Madogami(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 18;
    public override string Name => "まど神様";

    public override EffectiveStatus EffectiveStatusOf(BaseStatus b, WeaponBonus main, WeaponBonus sub, int love)
    {
        double loveFrac = love / 10.0;
        int luckFlat = PyMath.Int(20 + loveFrac * 30);
        int luckCapAdd = 50 + love * 5;                      // 資料: 上限増加量=50+5×愛レベル(愛Lv0で250、Lv10で300)
        if (love > 0)
        {
            // 幸運以外の3ステの「素の値」(武器加算前)の合計に応じて幸運へ追加加算
            luckFlat += PyMath.Int((b.Magic - 100 + (b.Mental - 100) + (b.Speed - 100)) * 0.05 * love);
        }
        return new EffectiveStatus(
            Combine(b.Magic, main.MagicBonus + sub.MagicBonus),
            Combine(b.Speed, main.SpeedBonus + sub.SpeedBonus),
            Combine(b.Mental, main.MentalBonus + sub.MentalBonus),
            Combine(b.Luck, main.LuckBonus + sub.LuckBonus, luckFlat, StatCapDefault + luckCapAdd));
    }
}

/// <summary>21: メガネほむら(メガほむ)</summary>
public sealed class Megahomu(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 21;
    public override string Name => "メガネほむら";
    public override bool BypassesMeleeIntervalFloor => true;   // 攻撃速度+30%は近接の下限150msを下回れる

    public override int AttackRate(int weaponAttackRate, int weaponId, AttackType t, int currentAmmo, int maxAmmo, int love) =>
        Math.Max(100, (int)PyMath.FloorDiv(weaponAttackRate * 100.0, 130)); // 攻撃速度+30%(全武器種)

    public override double WeaponRange(double weaponRange, int weaponId, AttackType t, int love) =>
        t == AttackType.Explosive ? weaponRange * (1.1 + love / 10.0 * 0.2) : weaponRange; // 爆発武器の範囲+10〜30%

    public override int PierceCount(int basePierce, int weaponId, AttackType t, int love)
    {
        // 爆発物が1.4〜5匹貫通(小数=確率)。貫通ごとのダメージ-15%・KB-4は戦闘側で処理する。
        if (t != AttackType.Explosive) return basePierce;
        double pierceF = 1.4 + (love - 1) * 0.4; // 愛Lv1で1.4、愛Lv10で5.0
        int floorP = PyMath.Int(pierceF);
        double frac = pierceF - floorP;
        return Rng.NextDouble() < frac ? floorP + 1 : floorP;
    }
}

/// <summary>24: お菓子の魔女(シャルロッテ)</summary>
public sealed class Charlotte(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 24;
    public override string Name => "お菓子の魔女";
    public override bool IsCharlotte => true;

    private static readonly Dictionary<int, double> WeaponA = new()
    {
        [2] = 0, [12] = 0, [7] = 0,        // ミニミ/ティロ/ロケラン
        [1] = 0.1, [5] = 0.1, [6] = 0.1,   // マスケ/消火器/パイプ
        [3] = 0.2, [4] = 0.2,              // ローズ/黒弓
        [11] = 0.4,                        // スピア
        [9] = 0.5,                         // バット
        [8] = 0.6,                         // ゴルフ
        [10] = 0.7,                        // サーベル
        [14] = 0.8,                        // モベホーン
        [0] = 1.0, [13] = 1.0,             // ピストル/パンチ
    };

    private static double A(int? id) => id is int i && WeaponA.TryGetValue(i, out var v) ? v : 0;

    public override EffectiveStatus EffectiveStatusOf(BaseStatus b, WeaponBonus main, WeaponBonus sub, int love)
    {
        int mentalBonus = 0, dexBonus = 0;
        if (love > 0)
        {
            // 敏捷(素の値)の一部が精神へ、精神(素の値)の一部が敏捷へ加算(上限は突破しない)
            mentalBonus = Math.Max(PyMath.Int((b.Speed - 100) * love * 0.05), 0);
            dexBonus = Math.Max(PyMath.Int((b.Mental - 100) * love * 0.05), 0);
        }
        return new EffectiveStatus(
            Combine(b.Magic, main.MagicBonus + sub.MagicBonus),
            Combine(b.Speed, main.SpeedBonus + sub.SpeedBonus, dexBonus),
            Combine(b.Mental, main.MentalBonus + sub.MentalBonus, mentalBonus),
            Combine(b.Luck, main.LuckBonus + sub.LuckBonus));
    }

    public override double MoveSpeed(EffectiveStatus s, int? mainWeaponId, int? subWeaponId, int love)
    {
        double loveFrac = love / 10.0;
        double a = A(mainWeaponId);
        if (subWeaponId != null) // サブ未装備のときはメイン武器のみで決まる
            a = Math.Min(a, A(subWeaponId));
        double mult = 2 + a * loveFrac;
        return (60.0 * s.Speed / 100) * mult;
    }
}

/// <summary>27: 志筑仁美(腹パン)</summary>
public sealed class Hitomi(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 27;
    public override string Name => "志筑仁美";
    public override bool HasGas => true;

    public override int GasDamage(int qbCurrentHp) => PyMath.Round(100 + qbCurrentHp / 8.0);

    public override DamageModifiers GetDamageModifiers() => new()
    {
        CritRateAddByDistance = (love, distance) =>
        {
            double loveFrac = love / 10.0;
            return (distance - 16) <= 32 + PyMath.Int(loveFrac * 8) ? 100 : 0; // 近距離で常にクリティカル
        },
        DeadRateAddByDistance = (love, distance) =>
            love > 0 && (distance - 16) <= 8 + love * 2 ? love + 5 : 0, // 至近距離で致命打付与
    };
}

/// <summary>
/// 30: 絶望さやか(黒さやか)
/// スキル: 近接2回攻撃(2振り目までは150ms固定)・QBから受けるダメージ 3〜5分の1。愛スキル: 近接が命中した1振りごとに、(5+愛Lv)%でQBからHP1を奪う。
/// 戦闘(<c>AttackSystem</c>/<c>Survival</c>)は <see cref="HasMeleeDoubleStrike"/>・<see cref="ReduceIncomingDamage"/>・<see cref="MeleeHpStealRate"/> を使う。
/// 下の <see cref="AttackRate"/>/<see cref="ReloadRate"/>/<see cref="MaxAmmo"/> は、Python版から移植した個別計算(突き合わせテスト用)で、0.26以降の戦闘では使わない。
/// </summary>
public sealed class Kurosaya(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 30;
    public override string Name => "絶望さやか";

    public override bool HasMeleeDoubleStrike => true;

    /// <summary>被ダメージ = QBの攻撃力 ÷ [3 + 2×(愛値÷10000)](小数点第4位を四捨五入)。愛値=愛Lv×1000。整数のHPに四捨五入し、最低1ダメージ。</summary>
    public override int ReduceIncomingDamage(int amount, int love)
    {
        if (amount <= 0) return amount;
        decimal denom = 3m + 2m * love / 10m;
        decimal v = Math.Round(amount / denom, 3, MidpointRounding.AwayFromZero);
        int dmg = (int)Math.Floor(v + 0.5m);
        return Math.Max(1, dmg);
    }

    /// <summary>回復する確率(%) = 5 + 愛Lv(愛Lv0でも5%)。</summary>
    public override double MeleeHpStealRate(int love) => 5 + love;
    public override int MeleeHpStealAmount => 1;

    public override int AttackRate(int weaponAttackRate, int weaponId, AttackType t, int currentAmmo, int maxAmmo, int love)
    {
        if (t == AttackType.Melee)
        {
            // 近接2回攻撃: 1発目(通常速度)→2発目(150ms固定)を交互に繰り返す。
            if (currentAmmo < maxAmmo) return 150;
            return weaponAttackRate;
        }
        return weaponAttackRate;
    }

    public override int ReloadRate(int weaponReloadRate, int weaponAttackRate, int weaponId, double weaponCritRate,
        AttackType t, EffectiveStatus st, int currentHp, int maxHp, int love, bool isInvincible = false)
    {
        if (t == AttackType.Melee)
            return (int)PyMath.FloorDiv(weaponAttackRate * 100.0, Math.Max(1, st.Speed));
        return base.ReloadRate(weaponReloadRate, weaponAttackRate, weaponId, weaponCritRate, t, st, currentHp, maxHp, love);
    }

    public override int MaxAmmo(int weaponMaxAmmo, int weaponId, AttackType t, int love) =>
        t == AttackType.Melee ? weaponMaxAmmo + 1 : weaponMaxAmmo; // 近接武器で弾数+1(2回攻撃用)
}

/// <summary>33: 美国織莉子(オリコ)</summary>
public sealed class Oriko(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 33;
    public override string Name => "美国織莉子";

    public override int ReloadRate(int weaponReloadRate, int weaponAttackRate, int weaponId, double weaponCritRate,
        AttackType t, EffectiveStatus st, int currentHp, int maxHp, int love, bool isInvincible = false)
    {
        if (t != AttackType.Melee) // 近接以外リロード速度+25%
        {
            int val = (int)PyMath.FloorDiv(weaponReloadRate * 10000.0, Math.Max(1, st.Speed * 125));
            int floor = AttackRate(weaponAttackRate, weaponId, t, weaponAttackRate, weaponAttackRate, love);
            return Math.Max(floor, val);
        }
        return base.ReloadRate(weaponReloadRate, weaponAttackRate, weaponId, weaponCritRate, t, st, currentHp, maxHp, love);
    }

    public override double DodgeRate(int love) => 85 + 10 * (love / 10.0);
    public override double CounterOnDeathRate(int love) => 50 + 3 * love;
}

/// <summary>36: 呉キリカ</summary>
public sealed class Kirika(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 36;
    public override string Name => "呉キリカ";

    public override EffectiveStatus EffectiveStatusOf(BaseStatus b, WeaponBonus main, WeaponBonus sub, int love)
    {
        double loveFrac = love / 10.0;
        int dexFlat = PyMath.Int(40 + loveFrac * 40); // 上限無視で敏捷+40〜80
        return new EffectiveStatus(
            Combine(b.Magic, main.MagicBonus + sub.MagicBonus),
            Combine(b.Speed, main.SpeedBonus + sub.SpeedBonus, dexFlat, StatCapDefault + dexFlat),
            Combine(b.Mental, main.MentalBonus + sub.MentalBonus),
            Combine(b.Luck, main.LuckBonus + sub.LuckBonus));
    }

    public override int ReloadRate(int weaponReloadRate, int weaponAttackRate, int weaponId, double weaponCritRate,
        AttackType t, EffectiveStatus st, int currentHp, int maxHp, int love, bool isInvincible = false)
    {
        if (t == AttackType.Melee)
        {
            int floor = weaponAttackRate - love * 5; // 近接攻撃速度の下限を短縮
            int val = (int)PyMath.FloorDiv(weaponReloadRate * 100.0, Math.Max(1, st.Speed));
            return Math.Max(floor, val);
        }
        return base.ReloadRate(weaponReloadRate, weaponAttackRate, weaponId, weaponCritRate, t, st, currentHp, maxHp, love);
    }

    public override double KnockbackBonus(double baseKb, int love, int moveBit = 0, double? distance = null, AttackType? t = null)
    {
        double kb = baseKb + 2;
        if ((moveBit & 2) != 0) kb += 8;        // 前(QBの来る方向)移動中
        else if ((moveBit & 9) != 0) kb += 3;   // 横方向(上 or 下)
        else if ((moveBit & 4) != 0) kb -= 2;   // バック方向
        return kb;
    }

    // 前方向移動時、近接ダメージ×(1+loveLevel/10*0.5)
    public override DamageModifiers GetDamageModifiers() => new() { MeleeForwardMoveMult = love => 1 + love / 10.0 * 0.5 };
}

/// <summary>39: 千歳ゆま(周囲の仲間を回復するスキルは1人用のため実装しない)</summary>
public sealed class Yuma(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 39;
    public override string Name => "千歳ゆま";

    /// <summary>近接の衝撃波の追加射程 = 30 + 45×love_frac(本体の射程とは別枠)。</summary>
    public override double ShockwaveRange(int love) => 30 + 45 * love / 10;   // 資料: 小数点以下切り捨て(整数除算)

    public double KbProcRate(int love) => 10 + love;

    // 11〜20%で追加KB。近接+50/射撃+20/爆発+10(魔力補正を受けない、加算のみ)
    public override double KnockbackBonus(double baseKb, int love, int moveBit = 0, double? distance = null, AttackType? t = null)
    {
        if (t is not AttackType type) return baseKb;
        if (Rng.NextDouble() * 100 < KbProcRate(love))
        {
            int bonus = type switch { AttackType.Melee => 50, AttackType.Ranged => 20, AttackType.Explosive => 10, _ => 0 };
            return baseKb + bonus;
        }
        return baseKb;
    }
}

/// <summary>42: リボンほむら(リボほむ)</summary>
public sealed class Ribohomu(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 42;
    public override string Name => "リボンほむら";

    public override EffectiveStatus EffectiveStatusOf(BaseStatus b, WeaponBonus main, WeaponBonus sub, int love)
    {
        int flat = love > 0 ? love * 2 : 0; // 全ステータス+2〜20(200は超えない)
        return new EffectiveStatus(
            Combine(b.Magic, main.MagicBonus + sub.MagicBonus, flat),
            Combine(b.Speed, main.SpeedBonus + sub.SpeedBonus, flat),
            Combine(b.Mental, main.MentalBonus + sub.MentalBonus, flat),
            Combine(b.Luck, main.LuckBonus + sub.LuckBonus, flat));
    }

    public override int AttackRate(int weaponAttackRate, int weaponId, AttackType t, int currentAmmo, int maxAmmo, int love)
    {
        if (weaponId == 3) // ローズボウ 攻撃速度+25〜30%
        {
            double loveFrac = love / 10.0;
            return Math.Max(100, PyMath.Int(weaponAttackRate * 100.0 / (125 + 5 * loveFrac)));
        }
        return weaponAttackRate;
    }

    public override int ReloadRate(int weaponReloadRate, int weaponAttackRate, int weaponId, double weaponCritRate,
        AttackType t, EffectiveStatus st, int currentHp, int maxHp, int love, bool isInvincible = false)
    {
        if (weaponId == 4) // ブラックボウ リロード速度+25〜30%
        {
            double loveFrac = love / 10.0;
            double val = PyMath.FloorDiv(weaponReloadRate * 10000.0, Math.Max(1.0, st.Speed * (125 + 5 * loveFrac)));
            return PyMath.Int(val);
        }
        return base.ReloadRate(weaponReloadRate, weaponAttackRate, weaponId, weaponCritRate, t, st, currentHp, maxHp, love);
    }

    public override int MaxAmmo(int weaponMaxAmmo, int weaponId, AttackType t, int love) =>
        weaponId == 3 ? weaponMaxAmmo * 2 : weaponMaxAmmo; // ローズボウ 装弾数2倍

    public override double WeaponRange(double weaponRange, int weaponId, AttackType t, int love) =>
        weaponId == 4 ? MaxShootingRange : weaponRange; // ブラックボウ 射程無限

    public override DamageModifiers GetDamageModifiers() => new()
    {
        MinDamageAdd = love => 15 + 5 * love / 10,     // 基本ダメージ+15〜20(資料: 小数点以下切り捨て=整数除算)
        BlackbowFinalMult = 1.5,                       // ブラックボウのみ威力1.5倍
        BlackbowCritRateAdd = love => 20 + 5 * (love / 10.0), // ブラックボウのみクリ率+20〜25%
    };
}

/// <summary>45: 悪魔ほむら(悪ほむ)</summary>
public sealed class Akuhomu(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 45;
    public override string Name => "悪魔ほむら";

    public override int ReloadRate(int weaponReloadRate, int weaponAttackRate, int weaponId, double weaponCritRate,
        AttackType t, EffectiveStatus st, int currentHp, int maxHp, int love, bool isInvincible = false)
    {
        double loveFrac = love / 10.0;
        double hpRatio = 1 - (currentHp - 1) / (double)Math.Max(1, maxHp - 1);
        // 攻撃間隔の下限は呼び出し側が渡す weaponAttackRate に従う(近接一発=150ms、射撃/爆発=武器自身の攻撃間隔)。
        int floor = weaponAttackRate;
        if (t == AttackType.Melee)
        {
            double bonus = (50 + loveFrac * 25) * hpRatio;
            // HP残量による加速までは通常の下限(150ms)が掛かり、そのあとに愛スキルの+3〜30%が掛かって150msを下回る
            // (資料: 575ms以下の武器は150msまで→愛スキルで最短115ms、600msの武器は171ms→131ms、900msは257ms→197ms)。
            // 全体の下限は AttackSystem.MeleeAbsoluteMinMs で掛ける
            double val = Math.Max(floor, PyMath.FloorDiv(weaponReloadRate * 10000.0, Math.Max(1.0, st.Speed * (100 + bonus))));
            val = PyMath.FloorDiv(val * 100, 100 + love * 3); // 愛スキル: 近接攻撃速度+3〜30%
            return PyMath.Int(val);
        }
        else
        {
            double bonus = (75 + loveFrac * 25) * hpRatio;
            double val = PyMath.FloorDiv(weaponReloadRate * 10000.0, Math.Max(1.0, st.Speed * (100 + bonus)));
            return PyMath.Int(Math.Max(floor, val));
        }
    }

    // リロード毎に受けるダメージ(HPは1で止まる)
    public override int? ReloadDamage(int currentHp) => Math.Min(20, currentHp / 10 + 1);
}

/// <summary>48: 百江なぎさ</summary>
public sealed class Nagisa(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 48;
    public override string Name => "百江なぎさ";
    public override bool IsNagisa => true;

    public override int AttackRate(int weaponAttackRate, int weaponId, AttackType t, int currentAmmo, int maxAmmo, int love) =>
        Math.Max(100, PyMath.Int(weaponAttackRate * 100.0 / (100 + (maxAmmo - currentAmmo) * 0.8 * love)));

    public override double KnockbackBonus(double baseKb, int love, int moveBit = 0, double? distance = null, AttackType? t = null) =>
        love > 0 ? baseKb + 4 : baseKb; // 遠距離武器のみKB+4(近接以外の判定は呼び出し側で)

    public override DamageModifiers GetDamageModifiers() => new()
    {
        QbMaxHpRateAdd = love => love > 0 ? love / 10.0 : 0,
        // 遠距離武器のみ: 割合ダメージ部分に magic/100 を追加で乗算
        RangedHpRateExtraScaleByMagic = (magic, love) => love > 0 ? magic / 100.0 : 1,
    };

    /// <summary>変身時に一度だけ消費するHP。</summary>
    public int TransformCost => 50;
    /// <summary>変身の最大持続時間(ms)。切れると自動解除。</summary>
    public int TransformDurationMs => 2000;
    /// <summary>変身中、被ダメージをこの値に軽減する。</summary>
    public int BebeCounterDamage => 1;
}

/// <summary>54: 環いろは</summary>
public sealed class Iroha(IRng rng) : CharacterSkill(rng)
{
    public override int Id => 54;
    public override string Name => "環いろは";
    public override bool IsIroha => true;

    public override int AttackRate(int weaponAttackRate, int weaponId, AttackType t, int currentAmmo, int maxAmmo, int love)
    {
        // 3点バースト: 3発までは通常速度、4発目相当のタイミングでディレイ倍率
        double loveFrac = love / 10.0;
        if (t == AttackType.Melee) return weaponAttackRate;
        if (currentAmmo < 2) return 10; // バースト内の連射はほぼ即時
        return PyMath.Int(weaponAttackRate * (2.5 - loveFrac));
    }

    public override int ReloadRate(int weaponReloadRate, int weaponAttackRate, int weaponId, double weaponCritRate,
        AttackType t, EffectiveStatus st, int currentHp, int maxHp, int love, bool isInvincible = false)
    {
        int baseVal = base.ReloadRate(weaponReloadRate, weaponAttackRate, weaponId, weaponCritRate, t, st, currentHp, maxHp, love);
        // love>0 のときだけ乱数を消費する(Python版の短絡評価と同じ)
        if (love > 0 && 100 * Rng.NextDouble() < weaponCritRate)
        {
            // クリティカルリロード: 敏捷を一時的に近1.2〜2倍/遠1.5〜2.5倍として再計算
            double mult = t == AttackType.Melee ? (1.2 + love * 0.08) : (1.5 + love * 0.1);
            double val = PyMath.FloorDiv(weaponReloadRate * 100.0, Math.Max(1.0, st.Speed * mult));
            return PyMath.Int(Math.Min(val, baseVal));
        }
        return baseVal;
    }
}

/// <summary>全17キャラの名簿。</summary>
public static class Roster
{
    public static IReadOnlyDictionary<int, CharacterSkill> Create(IRng rng)
    {
        CharacterSkill[] all =
        {
            new Madoka(rng), new Homura(rng), new Sayaka(rng), new Mami(rng), new Kyoko(rng),
            new Madogami(rng), new Megahomu(rng), new Charlotte(rng), new Hitomi(rng),
            new Kurosaya(rng), new Oriko(rng), new Kirika(rng), new Yuma(rng),
            new Ribohomu(rng), new Akuhomu(rng), new Nagisa(rng), new Iroha(rng),
        };
        return all.ToDictionary(c => c.Id);
    }
}
