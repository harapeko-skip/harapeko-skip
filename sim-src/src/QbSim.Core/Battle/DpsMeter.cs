namespace QbSim.Core.Battle;

/// <summary>
/// DPS(1秒あたりのダメージ)。1秒区間ごとに「その間のダメージ合計÷回数(平均)」を計算し、
/// その1秒が経過した瞬間にだけ値を更新する(間は前の値を保持)。致命打(即死99999)は加えない。
/// </summary>
public sealed class DpsMeter
{
    private readonly List<int> _window = new();
    private double? _bucketStartMs;
    public double Value { get; private set; }

    public void Reset() { _window.Clear(); _bucketStartMs = null; Value = 0; }
    public void Add(int damage) => _window.Add(damage);

    /// <summary>区間が終わって値が更新されたら true。</summary>
    public bool Update(double nowMs)
    {
        if (_bucketStartMs is null) { _bucketStartMs = nowMs; return false; }
        if (nowMs - _bucketStartMs.Value < 1000.0) return false;
        Value = _window.Count > 0 ? (double)_window.Sum(x => (long)x) / _window.Count : 0;
        _window.Clear();
        _bucketStartMs = nowMs;
        return true;
    }
}
