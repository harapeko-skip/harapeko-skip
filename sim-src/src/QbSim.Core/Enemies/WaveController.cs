using QbSim.Core.Common;
using QbSim.Core.Data;

namespace QbSim.Core.Enemies;

public readonly record struct SpawnStats(int Hp, int MaxHp, int Atk, double Speed, EnemyVariant Variant);

/// <summary>Waveごとの出現・敵ステータス(Python版 enemies.py の移植)。時間は全てゲーム内時計。</summary>
public sealed class WaveController
{
    public const double WaveTimeMs = 30000;
    public const double SpawnWindowMs = 25000;
    public const double SpawnDelayMs = WaveTimeMs - SpawnWindowMs;
    public const int WaveMax = 150;

    /// <summary>シミュレーターの出現数の間引き率(1.17でフィールドを実寸化した結果、表示窓が縦の半分のため0.50)。公式テーブルは改変しない。</summary>
    public const double SimSpawnCountRatio = 0.50;

    private readonly WaveTable _table;
    private readonly IRng _rng;
    private int _nextEnemyId = 1;
    private int _spawnedThisWave;
    private double _spawnIntervalMs;
    private double _timeSinceLastSpawn;

    public int Wave { get; private set; }
    public double ElapsedInWaveMs { get; private set; }
    /// <summary>戦闘開始からのゲーム内経過時間。敵の位置計算・ノックバックの基準時計。</summary>
    public double TotalElapsedMs { get; private set; }
    public List<Enemy> Enemies { get; } = new();
    public bool IsFinished { get; private set; }
    public bool IsRunning { get; private set; } = true;

    public WaveController(WaveTable table, IRng rng, int startWave = 1)
    {
        _table = table;
        _rng = rng;
        Wave = Math.Max(1, Math.Min(WaveMax, startWave));
        _spawnIntervalMs = ComputeSpawnInterval();
    }

    public int SimSpawnAmount(int wave) =>
        Math.Max(1, PyMath.Round(_table.Get(wave).Amount * SimSpawnCountRatio));

    private double ComputeSpawnInterval() => SpawnWindowMs / Math.Max(1, SimSpawnAmount(Wave));

    public void Stop() => IsRunning = false;

    public void Update(double dtMs)
    {
        if (!IsRunning || IsFinished) return;

        TotalElapsedMs += dtMs;
        ElapsedInWaveMs += dtMs;

        if (ElapsedInWaveMs >= WaveTimeMs)
        {
            ElapsedInWaveMs -= WaveTimeMs;
            if (Wave >= WaveMax)
            {
                IsFinished = true;
                IsRunning = false;
                return;
            }
            Wave += 1;
            _spawnedThisWave = 0;
            _spawnIntervalMs = ComputeSpawnInterval();
            _timeSinceLastSpawn = 0.0;
        }

        bool inSpawnWindow = SpawnDelayMs <= ElapsedInWaveMs && ElapsedInWaveMs < WaveTimeMs;
        int amount = SimSpawnAmount(Wave);
        if (inSpawnWindow && _spawnedThisWave < amount)
        {
            _timeSinceLastSpawn += dtMs;
            while (_timeSinceLastSpawn >= _spawnIntervalMs && _spawnedThisWave < amount)
            {
                _timeSinceLastSpawn -= _spawnIntervalMs;
                SpawnOne();
            }
        }

        foreach (var e in Enemies) e.Update(TotalElapsedMs);
        Enemies.RemoveAll(e => !e.Alive);
    }

    private Enemy SpawnOne()
    {
        var s = SpawnStatsFor(Wave, _table, _rng);
        var e = new Enemy
        {
            Id = _nextEnemyId,
            Wave = Wave,
            Hp = s.Hp,
            MaxHp = s.MaxHp,
            Atk = s.Atk,
            Speed = s.Speed,
            Variant = s.Variant,
            X = Enemy.FieldRightBound,
            Y = SpawnY(Wave, _rng),
            SpawnedAtMs = TotalElapsedMs,
        };
        _nextEnemyId++;
        _spawnedThisWave++;
        Enemies.Add(e);
        return e;
    }

    // ---- 静的ヘルパー(テストからも直接呼ぶ) ----

    public static EnemyVariant SpecialRoll(int wave, IRng rng)
    {
        double appearRate, toughRate;
        if (wave > 100) { appearRate = 0.3; toughRate = 0.7; }
        else if (wave > 60) { appearRate = 0.2; toughRate = 0.6; }
        else if (wave > 20) { appearRate = 0.15; toughRate = 0.5; }
        else return EnemyVariant.Normal;
        if (rng.NextDouble() < appearRate)
            return rng.NextDouble() < toughRate ? EnemyVariant.Tough : EnemyVariant.Fast;
        return EnemyVariant.Normal;
    }

    public static SpawnStats SpawnStatsFor(int wave, WaveTable table, IRng rng)
    {
        var b = table.Get(wave);
        double hp = b.Hp, atk = b.Atk, spd = b.Spd;
        if (wave > 150) hp += (wave - 150) * 150;

        var variant = SpecialRoll(wave, rng);
        if (variant == EnemyVariant.Tough) { hp *= 5; atk *= 0.5; spd *= 0.75; }
        else if (variant == EnemyVariant.Fast) { hp *= 0.75; atk *= 2; spd *= 1.5; }

        hp = Math.Min(32000, hp);
        return new SpawnStats(PyMath.Int(hp), PyMath.Int(hp), PyMath.Int(atk), spd, variant);
    }

    public static int SpawnY(int wave, IRng rng)
    {
        double ratio = Math.Min(1.0, 0.1 * wave);
        return PyMath.Int(300 * (1 - rng.NextDouble() * ratio));
    }
}
