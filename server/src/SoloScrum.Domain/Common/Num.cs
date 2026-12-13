namespace SoloScrum.Domain.Common;

/// <summary>Rounding exactly like JavaScript's Math.round (halves go up), so every figure matches the previous version.</summary>
public static class Num
{
    public static double Round(double x) => Math.Floor(x + 0.5);

    /// <summary>Math.round(x * 100) / 100</summary>
    public static double Round2(double x) => Math.Floor(x * 100 + 0.5) / 100;

    /// <summary>Math.round(x * 10) / 10</summary>
    public static double Round1(double x) => Math.Floor(x * 10 + 0.5) / 10;
}
