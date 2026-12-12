
using System;
using System.Globalization;

namespace CadDrawingNumber;

internal sealed class BeamWidthDifference
{
    internal readonly string Code, Target, Basis;
    internal readonly double Measured, Expected;
    internal double Delta => Measured - Expected;

    internal BeamWidthDifference(string code, string target, string basis, double measured, double expected)
    {
        Code = code;
        Target = target;
        Basis = basis;
        Measured = measured;
        Expected = expected;
    }

    internal static string NewBatch() => Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();

    internal static string Id(string batch, int index) =>
        "W" + batch + "-" + index.ToString("D2", CultureInfo.InvariantCulture);

    internal string Line => $"[{Code}] {Target} | 实测 {Measured:0.##} / {Basis} {Expected:0.##} mm | 差 {Delta:+0.##;-0.##;0} mm";
}
