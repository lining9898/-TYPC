using System;

namespace CadDrawingNumber;

internal readonly struct BeamAnnotationFrame
{
    internal readonly double U, V, Height;
    internal bool Valid => Height > 1e-10 && !double.IsInfinity(Height) && !double.IsNaN(Height);

    internal BeamAnnotationFrame(double baselineX, double baselineY, double upX, double upY)
    {
        double length = Math.Sqrt(baselineX * baselineX + baselineY * baselineY);
        U = length > 1e-10 ? baselineX / length : 0;
        V = length > 1e-10 ? baselineY / length : 0;
        // Project the transformed text-height vector perpendicular to its
        // transformed baseline. This handles rotated nonuniform block scaling.
        Height = Math.Abs(U * upY - V * upX);
    }
}
