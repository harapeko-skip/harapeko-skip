using QbSim.Core.Characters;
using QbSim.Core.Common;

namespace QbSim.Core.Combat;

public sealed record AttackResult(int Damage, bool IsInstantKill = false, bool IsCritical = false,
    int CriticalMultiplier = 1, int Knockback = 0);

/// <summary>攻撃1回のダメージ・ノックバック計算(Calculator.as の damage()/knockback() の再現)。</summary>
public static class Attack
{
    public const int InstantKillDamage = 99999;

    public static double DistanceDecay(double weaponRange, double distance, bool infiniteRange)
    {
        if (infiniteRange || weaponRange <= 0) return 1.0;
        if (distance <= weaponRange) return 1.0;
        double decay = 1 - 0.9 * (distance - weaponRange) / weaponRange;
        return Math.Max(0.1, decay);
    }

    /// <summary>射程による威力減衰は射撃武器のみ。爆発・近接は無し、ほむほむとリボほむのブラックボウは射程無限。</summary>
    public static bool HasInfiniteRange(CharacterSkill c, SimWeapon w)
    {
        if (w.AttackType != AttackType.Ranged) return true;
        if (c.Id == 3) return true;
        if (c.Id == 42 && w.Id == 4) return true;
        return false;
    }

    public static AttackResult Resolve(CharacterSkill c, SimWeapon w, EffectiveStatus st, int love, double distance,
        int ammoRemaining, IRng rng, bool isMovingForward = false, double? loveFrac = null, int moveBit = 0)
    {
        double lf = loveFrac ?? love / 10.0;
        bool infinite = HasInfiniteRange(c, w);
        double decay = DistanceDecay(w.RangeOrArea, distance, infinite);
        var mods = c.GetDamageModifiers();

        double minDamage = w.MinDamage;
        if (mods.MinDamageAdd != null) minDamage += mods.MinDamageAdd(love);

        // 乱数の消費順は Python 版と同一(ダメージ→即死→クリティカル→ノックバック内の乱数)
        double baseDamage = minDamage + w.RandDamage * decay * rng.NextDouble();

        bool blackbow = c.Id == 42 && w.Id == 4;
        if (blackbow && mods.BlackbowFinalMult is double bm) baseDamage *= bm;

        double critRate = w.CritRate * st.Luck / 100;
        if (mods.CritRateAdd != null) critRate += mods.CritRateAdd(lf);
        if (blackbow && mods.BlackbowCritRateAdd != null) critRate += mods.BlackbowCritRateAdd(love);
        if (mods.CritRateAddByDistance != null) critRate += mods.CritRateAddByDistance(love, distance);

        double deadRate = w.DeadRate;
        if (mods.DeadRateMult != null) deadRate *= mods.DeadRateMult(love);
        if (mods.DeadRateAddByDistance != null) deadRate += mods.DeadRateAddByDistance(love, distance);

        if (PyMath.Int(100 * rng.NextDouble()) < deadRate)
            return new AttackResult(InstantKillDamage, IsInstantKill: true);

        if (mods.MultiCrit)
        {
            if (w.AttackType == AttackType.Ranged && ammoRemaining == 1 && mods.LastShotCritRateAdd != null)
                critRate += mods.LastShotCritRateAdd(love);
            double flatAdd = mods.FinalAddFlat != null ? mods.FinalAddFlat(lf, baseDamage) : 0;
            double remaining = critRate;
            int critMult = 1;
            while (remaining > 0)
            {
                if (PyMath.Int(100 * rng.NextDouble()) < PyMath.Int(remaining)) critMult *= 5;
                remaining -= 100;
            }
            double total = baseDamage * critMult * st.Magic / 100 + flatAdd * critMult;
            int kbm = Knockback(c, w, st, love, distance, moveBit);
            return new AttackResult(PyMath.Int(total), IsCritical: critMult > 1, CriticalMultiplier: critMult, Knockback: kbm);
        }

        if (mods.MeleeForwardMoveMult != null && w.AttackType == AttackType.Melee && isMovingForward)
            baseDamage *= mods.MeleeForwardMoveMult(love);

        bool isCrit = PyMath.Int(100 * rng.NextDouble()) < PyMath.Int(critRate);
        double final = baseDamage * (isCrit ? 5 : 1) * st.Magic / 100;
        int kb = Knockback(c, w, st, love, distance, moveBit);
        return new AttackResult(PyMath.Int(final), IsCritical: isCrit, Knockback: kb);
    }

    public static int Knockback(CharacterSkill c, SimWeapon w, EffectiveStatus st, int love,
        double? distance = null, int moveBit = 0)
    {
        double kb = w.Knockback * st.Magic / 100.0;
        kb = c.KnockbackBonus(kb, love, moveBit, distance, w.AttackType);
        if (c.Id == 42 && w.Id == 3) kb += 4;
        return PyMath.Int(kb);
    }
}
