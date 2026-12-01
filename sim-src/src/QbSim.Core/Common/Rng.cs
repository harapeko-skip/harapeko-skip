namespace QbSim.Core.Common;

/// <summary>乱数の注入点。ゲーム本体は <see cref="SystemRng"/>、テストは固定列を返す実装を使う。</summary>
public interface IRng
{
    /// <summary>0以上1未満の乱数。</summary>
    double NextDouble();
}

public sealed class SystemRng : IRng
{
    private readonly Random _r;
    public SystemRng() { _r = new Random(); }
    public SystemRng(int seed) { _r = new Random(seed); }
    public double NextDouble() => _r.NextDouble();
}

/// <summary>決まった値の列を順に返す乱数(Python版の出力と突き合わせるテスト用)。尽きたら例外。</summary>
public sealed class SequenceRng : IRng
{
    private readonly IReadOnlyList<double> _values;
    private int _pos;
    public SequenceRng(IReadOnlyList<double> values) { _values = values; }
    public int Consumed => _pos;
    public double NextDouble()
    {
        if (_pos >= _values.Count)
            throw new InvalidOperationException($"乱数列が足りません(要求 {_pos + 1} 個目)");
        return _values[_pos++];
    }
}
