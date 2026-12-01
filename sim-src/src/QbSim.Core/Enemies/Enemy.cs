namespace QbSim.Core.Enemies;

public enum EnemyVariant { Normal = 0, Tough = 1, Fast = 2 }

/// <summary>敵(QB)1体。位置は出現からの経過時間で決まる(ノックバックは出現時刻をずらして表現)。</summary>
public sealed class Enemy
{
    public const double FieldRightBound = 370;
    public const double FieldLeftBound = -120;
    public const double FieldTravelDistance = FieldRightBound - FieldLeftBound; // 490

    public int Id { get; init; }
    public int Wave { get; init; }
    public int Hp { get; set; }
    public int MaxHp { get; init; }
    public int Atk { get; init; }
    public double Speed { get; init; }
    public EnemyVariant Variant { get; init; }
    public double X { get; set; } = FieldRightBound;
    public double Y { get; set; }
    public double SpawnedAtMs { get; set; }
    public bool Alive { get; set; } = true;
    public bool Breached { get; set; }

    public void Update(double nowMs)
    {
        if (!Alive) return;
        double elapsedSec = (nowMs - SpawnedAtMs) / 1000.0;
        X = FieldRightBound - Speed * elapsedSec;
        if (X <= FieldLeftBound)
        {
            X = FieldLeftBound;
            Breached = true;
            Alive = false;
        }
    }

    public void TakeDamage(int amount)
    {
        Hp = Math.Max(0, Hp - amount);
        if (Hp <= 0) Alive = false;
    }

    /// <summary>
    /// Xをdistance分だけ右(自陣から遠い方向)へ押し戻す。
    /// nowMsは必ずゲーム内時計(WaveController.TotalElapsedMs)を渡すこと(実時計を渡すと突破扱いになる)。
    /// </summary>
    public void ApplyKnockback(double distance, double nowMs)
    {
        if (!Alive || distance <= 0 || Speed <= 0) return;
        SpawnedAtMs += (distance / Speed) * 1000.0;
        Update(nowMs);
        if (X > FieldRightBound)
        {
            X = FieldRightBound;
            SpawnedAtMs = nowMs;
            Alive = true;
            Breached = false;
        }
    }
}
