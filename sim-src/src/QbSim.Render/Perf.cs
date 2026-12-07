using System.Diagnostics;

namespace QbSim.Render;

/// <summary>
/// 動作の重さの調査用の、処理時間の記録(ブラウザ版の ?debug が読む)。1フレームごとに上書きする。
/// 計測そのものは、Stopwatch の呼び出しが数回なので、負担はごく小さい。
/// </summary>
public static class Perf
{
    // 0=戦闘の計算(固定刻みのTick・イベント) 1=(予備) 2=背景のコピー 3=マスコット 4=能力値・スロット・ちび絵 5=フィールド(敵・自機)
    // 6=バー・パッド・DPS・波 7=攻撃の演出 8=ダメージ表示・赤フラッシュ 9=計算機の描画 10=(WebHost)Shell.Update全体 11=(WebHost)JSON作成 12=(WebHost)JSへ渡す
    public static readonly double[] Ms = new double[14];
    public static int SimTicks;      // このフレームで進めた戦闘の固定刻みの回数
    public static int Enemies;       // 画面上の敵の数
    private static long _t;

    public static void Begin() => _t = Stopwatch.GetTimestamp();

    public static void Lap(int slot)
    {
        long n = Stopwatch.GetTimestamp();
        Ms[slot] = (n - _t) * 1000.0 / Stopwatch.Frequency;
        _t = n;
    }

    public static double Since(long start) => (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
    public static long Now() => Stopwatch.GetTimestamp();
}
