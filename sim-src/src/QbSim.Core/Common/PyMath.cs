namespace QbSim.Core.Common;

/// <summary>
/// Python版と同じ結果を出すための数値関数。
/// 特に // (切り捨て除算)と round(銀行丸め)、int()(0方向への切り捨て)は
/// C#の標準演算と挙動が違う場面があるため、ここに集約する。
/// </summary>
public static class PyMath
{
    /// <summary>Pythonの a // b。CPythonのfloat_divmodと同じ手順(整数値でも同じ結果になる)。</summary>
    public static double FloorDiv(double a, double b)
    {
        double mod = a % b; // C#の%はfmod相当
        double div = (a - mod) / b;
        if (mod != 0.0 && (b < 0.0) != (mod < 0.0))
        {
            mod += b;
            div -= 1.0;
        }
        double floordiv;
        if (div != 0.0)
        {
            floordiv = Math.Floor(div);
            if (div - floordiv > 0.5) floordiv += 1.0;
        }
        else
        {
            floordiv = Math.CopySign(0.0, a / b);
        }
        return floordiv;
    }

    /// <summary>Pythonの int(x)(0方向への切り捨て)。</summary>
    public static int Int(double x) => (int)Math.Truncate(x);

    /// <summary>Pythonの round(x)(最近接偶数への丸め=銀行丸め)。</summary>
    public static int Round(double x) => (int)Math.Round(x, MidpointRounding.ToEven);

    public static int Clamp(int v, int lo, int hi) => Math.Max(lo, Math.Min(hi, v));
}
