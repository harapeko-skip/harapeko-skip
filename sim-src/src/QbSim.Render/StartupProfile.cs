using System.Diagnostics;

namespace QbSim.Render;

/// <summary>起動処理の区間ごとの所要時間の記録(調査用。通常は何もしない)。QbSim.Snap の --startup が有効にして結果を表示する。</summary>
public static class StartupProfile
{
    public static bool Enabled { get; set; }
    public static readonly List<(string Name, double Ms)> Laps = new();
    private static long _last = Stopwatch.GetTimestamp();

    public static void Lap(string name)
    {
        if (!Enabled) return;
        long now = Stopwatch.GetTimestamp();
        Laps.Add((name, Stopwatch.GetElapsedTime(_last, now).TotalMilliseconds));
        _last = now;
    }

    public static void Reset() { Laps.Clear(); _last = Stopwatch.GetTimestamp(); }
}
