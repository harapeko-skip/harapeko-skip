using QbSim.Core.Characters;
using QbSim.Core.Combat;
using QbSim.Core.Common;
using QbSim.Core.Enemies;

namespace QbSim.Core.Battle;

/// <summary>自動攻撃(攻撃間隔・リロード・弾数)と命中処理。</summary>
internal sealed class AttackSystem
{
    /// <summary>近接でリロード速度/攻撃速度の補正を持つキャラ(さやか/キリカ/悪魔ほむら/いろは)。近接の攻撃間隔にもそれぞれの ReloadRate を使う。</summary>
    private static readonly HashSet<int> MeleeReloadSkillIds = new() { 6, 36, 45, 54 };
    public const int MeleeIntervalFloorMs = 150; // 近接の攻撃間隔の下限(キャラクター.txt)
    /// <summary>
    /// 近接の攻撃間隔の絶対的な下限(ms)。ゲームより高い能力値や武器をシミュレーターで設定できるため、動作を安定させる目的で
    /// どのキャラ・どの条件でもこれより短くしない(さやかの無敵中・悪ほむ・いろは等、150msを下回れるスキルにも掛かる)。
    /// </summary>
    public const int MeleeAbsoluteMinMs = 75;

    /// <summary>待ち時間が「ちょうど0」になったことを小数の誤差で取り違えないための許容(ms)。</summary>
    private const double TimerEpsilonMs = 1e-6;

    private readonly SimContext _c;
    private readonly Survival _survival;
    public AttackSystem(SimContext c, Survival s) { _c = c; _survival = s; }

    /// <summary>近接2回攻撃を使うか(黒さやか+装弾数1の近接武器)。エディットで装弾数を2以上にした近接武器は、通常の複数弾の扱い。</summary>
    internal static bool UsesDoubleStrike(CharacterSkill ch, SimWeapon w) =>
        ch.HasMeleeDoubleStrike && w.AttackType == AttackType.Melee && w.MaxAmmo <= 1;

    /// <summary>
    /// 戦闘で使う最大装弾数。2回攻撃では「1振り目・2振り目」の2発。
    /// それ以外は、キャラ側の MaxAmmo(ほむら=射撃・爆発の装弾数2〜3倍、リボンほむら=ローズボウ2倍)を通す。
    /// 黒さやかの MaxAmmo(近接+1)は2回攻撃の専用処理で扱うため、ここでは通さない。
    /// </summary>
    internal static int EffectiveMaxAmmo(CharacterSkill ch, SimWeapon w, int love)
    {
        if (UsesDoubleStrike(ch, w)) return 2;
        if (ch.HasMeleeDoubleStrike) return w.MaxAmmo;
        return Math.Max(1, ch.MaxAmmo(w.MaxAmmo, w.Id, w.AttackType, love));
    }

    public void Reset()
    {
        var p = _c.P;
        p.AttackTimerMs = 0;
        p.Reloading = false;
        p.AmmoAnimActive = false;
        p.Ammo = p.MaxAmmo;
    }

    private void StartAmmoAnim(double totalMs)
    {
        var p = _c.P;
        p.AmmoAnimActive = true;
        p.AmmoAnimTotalMs = totalMs;
        p.AmmoAnimElapsedMs = 0;
    }

    /// <param name="reloadBaseMs">リロード速度の基準値。通常は武器のリロード時間。近接一発武器はリロード時間が無いため、武器の攻撃間隔を基準値として渡す。</param>
    /// <param name="floorMs">これより短くならない下限(攻撃間隔の下限)。</param>
    private int ReloadMs(SimWeapon w, int reloadBaseMs, int floorMs)
    {
        var p = _c.P;
        return _c.Char.ReloadRate(reloadBaseMs, floorMs, w.Id, w.CritRate, w.AttackType, _c.Eff,
            Math.Max(1, p.Hp), p.MaxHp, _c.Load.Love, _c.IsCurrentlyInvincible);
    }

    public void Tick(double dtMs)
    {
        var p = _c.P;
        if (p.Hp <= 0 || !p.AutoAttack) return;
        var ch = _c.Char;
        var w = _c.Load.Main;
        int love = _c.Load.Love;
        bool doubleStrike = UsesDoubleStrike(ch, w);
        p.MaxAmmo = EffectiveMaxAmmo(ch, w, love);

        p.AttackTimerMs -= dtMs;
        if (p.AmmoAnimActive) p.AmmoAnimElapsedMs += dtMs;
        // ゲームは30FPSのフレーム単位で動くため、待ち時間がちょうど尽きたフレームでは撃たず、次のフレームで撃つ
        // (300ms=9フレームちょうど → 10フレーム目。小数の誤差で9フレームで撃たないよう、わずかな許容を持たせる)。
        if (p.AttackTimerMs > -TimerEpsilonMs) return;

        // リロード(または近接の一振り間隔)が完了 → 全快
        if (p.Reloading)
        {
            p.Reloading = false;
            p.AmmoAnimActive = false;
            p.Ammo = p.MaxAmmo;
        }

        bool meleeSingle = p.MaxAmmo <= 1;
        if (p.Ammo <= 0)
        {
            int reloadMs = ReloadMs(w, w.ReloadRateMs, w.AttackRateMs);
            _survival.ApplyReloadDamage();
            p.AttackTimerMs = Math.Max(w.AttackType == AttackType.Melee ? MeleeAbsoluteMinMs : 50, reloadMs);
            p.Reloading = true;
            StartAmmoAnim(p.AttackTimerMs);
            return;
        }

        int attackMs = ch.AttackRate(w.AttackRateMs, w.Id, w.AttackType, p.Ammo, p.MaxAmmo, love);
        if (doubleStrike)
        {
            // 近接2回攻撃: 1振り目(装弾数が満タン)の次の振りまでは150ms固定(敏捷に関係しない)。
            // 2振り目の次は、一般キャラの近接と同じ間隔(攻撃速度÷敏捷、下限150ms)。
            bool firstStrike = p.Ammo >= p.MaxAmmo;
            attackMs = firstStrike
                ? CharacterSkill.DoubleStrikeIntervalMs
                : Math.Max(MeleeIntervalFloorMs, (int)PyMath.FloorDiv(w.AttackRateMs * 100.0, Math.Max(1, _c.Eff.Speed)));
        }
        else if (meleeSingle)
        {
            // 装弾数1の近接武器は一振りごとに次弾を即座に装填するため、一振りから次の一振りまでの
            // 間隔そのものに敏捷(リロード速度)を反映する。射撃/爆発(装弾数2以上)の攻撃間隔は敏捷の影響を受けない。
            if (MeleeReloadSkillIds.Contains(ch.Id))
                attackMs = ReloadMs(w, w.AttackRateMs, MeleeIntervalFloorMs);
            else
            {
                attackMs = (int)PyMath.FloorDiv(attackMs * 100.0, Math.Max(1, _c.Eff.Speed));
                // 一般キャラの近接は下限150ms(まどかが愛Lv10で敏捷230になっても300÷2.3≒130msにはならず150ms。資料)。
                // この下限を突破できるスキルは、メガほむ(攻撃速度+30%)だけ
                if (w.AttackType == AttackType.Melee && !ch.BypassesMeleeIntervalFloor)
                    attackMs = Math.Max(MeleeIntervalFloorMs, attackMs);
            }
        }
        p.AttackTimerMs = Math.Max(w.AttackType == AttackType.Melee ? MeleeAbsoluteMinMs : 20, attackMs);

        var waves = _c.Waves;
        if (waves is null || waves.Enemies.Count == 0) return;

        int ammoBefore = p.Ammo;
        p.Ammo -= 1;
        _c.Events.Add(new WeaponSwing(w.AttackType));
        if (meleeSingle)
        {
            // 一振り=リロード: 装弾数は0→(間隔ぶん伸びて)1に戻る様子を出す
            p.Ammo = 0;
            p.Reloading = true;
            StartAmmoAnim(p.AttackTimerMs);
            _survival.ApplyReloadDamage();
        }
        else if (doubleStrike && p.Ammo <= 0)
        {
            // 2振り目 = 次の1振り目までの間隔。装弾数は0→(間隔ぶん伸びて)満タンに戻る様子を出す
            p.Reloading = true;
            StartAmmoAnim(p.AttackTimerMs);
            _survival.ApplyReloadDamage();
        }

        // ---- 攻撃範囲の判定(近接/射撃/爆発) ----
        var boxes = waves.Enemies.Where(e => e.Alive)
            .Select(e => (e, (double)Arena.FieldXToPx(e.X), (double)Arena.EnemyLaneY(e.Id))).ToList();
        double rngUnits = ch.WeaponRange(w.RangeOrArea, w.Id, w.AttackType, love);
        int pierce = ch.PierceCount(w.Pierce, w.Id, w.AttackType, love);
        double playerPx = Arena.FieldXToPx(p.FieldX);
        var found = TargetFinder.Find(w.AttackType, rngUnits, rngUnits, pierce, playerPx, p.Y,
            p.Y + Arena.PlayerFeetOffsetPx, Arena.FieldLeftPx, boxes);

        // ノックバックの基準時計は WaveController のゲーム内経過時間(実時計を渡すと敵が突破扱いになる)
        double clock = waves.TotalElapsedMs;
        foreach (var target in found.Targets)
        {
            double distance = Math.Abs(target.X - p.FieldX);
            var result = Attack.Resolve(ch, w, _c.Eff, love, distance, ammoBefore, _c.Rng);
            int dmg = result.Damage, kb = result.Knockback;
            int tier = found.Tiers.GetValueOrDefault(target, 0);
            if (ch.Id == 21 && w.AttackType == AttackType.Explosive && tier > 0 && !result.IsInstantKill)
            {
                // メガネほむら愛スキル: 爆発の貫通(2箇所目以降の着弾)はダメージ-15%・KB-4/箇所
                dmg = PyMath.Int(dmg * Math.Max(0.0, 1 - 0.15 * tier));
                kb = Math.Max(0, kb - 4 * tier);
            }
            target.TakeDamage(dmg);
            target.ApplyKnockback(kb, clock);
            if (!result.IsInstantKill) _c.Dps.Add(dmg); // 致命打はDPSの平均から除外
            EmitDamage(target, dmg, result.IsInstantKill, result.IsCritical);
        }

        // 黒さやか(愛スキル): 近接が命中した1振りにつき、確率でQBからHPを奪う(複数の敵に当たっても1回)
        if (w.AttackType == AttackType.Melee && found.Targets.Count > 0)
        {
            double stealRate = ch.MeleeHpStealRate(love);
            int stealAmount = ch.MeleeHpStealAmount;
            if (stealRate > 0 && stealAmount > 0 && _c.Rng.NextDouble() * 100 < stealRate)
                p.Hp = Math.Min(p.MaxHp, p.Hp + stealAmount);
        }

        // 千歳ゆま: 近接攻撃と同時に、射程の先に衝撃波が発生(ダメージ1/4、ノックバック1/10)
        if (ch.Id == 39 && w.AttackType == AttackType.Melee)
        {
            double extra = ch.ShockwaveRange(love);
            if (extra > 0)
            {
                var extended = TargetFinder.Find(w.AttackType, rngUnits + extra, rngUnits + extra, pierce, playerPx, p.Y,
                    p.Y + Arena.PlayerFeetOffsetPx, Arena.FieldLeftPx, boxes);
                var mainSet = new HashSet<Enemy>(found.Targets, ReferenceEqualityComparer.Instance as IEqualityComparer<Enemy>);
                foreach (var target in extended.Targets)
                {
                    if (mainSet.Contains(target)) continue;
                    double distance = Math.Abs(target.X - p.FieldX);
                    var r = Attack.Resolve(ch, w, _c.Eff, love, distance, ammoBefore, _c.Rng);
                    int swDamage = r.IsInstantKill ? r.Damage : r.Damage / 4;
                    double baseKb = w.Knockback * _c.Eff.Magic / 100.0;
                    double swKb = ch.KnockbackBonus(baseKb / 10, love, 0, null, w.AttackType);
                    target.TakeDamage(swDamage);
                    target.ApplyKnockback(PyMath.Int(swKb), clock);
                    if (!r.IsInstantKill) _c.Dps.Add(swDamage);
                    EmitDamage(target, swDamage, r.IsInstantKill, r.IsCritical);
                }
            }
        }

        _c.Events.Add(new AttackFired(w.AttackType, found.Region, found.Burst));
    }

    private void EmitDamage(Enemy target, int dmg, bool instant, bool crit) =>
        _c.Events.Add(new DamageDealt(target.Id, Arena.FieldXToPx(target.X), Arena.EnemyLaneY(target.Id), dmg, instant, crit));
}
