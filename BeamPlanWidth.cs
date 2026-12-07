using System;
using System.Collections.Generic;

namespace CadDrawingNumber
{
    internal sealed class BeamEdge
    {
        internal readonly double X;
        internal readonly double Y;
        internal readonly double U;
        internal readonly double V;
        internal readonly double Length;

        internal BeamEdge(double x, double y, double endX, double endY)
        {
            X = x;
            Y = y;
            double dx = endX - x;
            double dy = endY - y;
            Length = Math.Sqrt(dx * dx + dy * dy);
            if (Length > 0)
            {
                U = dx / Length;
                V = dy / Length;
            }
        }
    }

    internal enum WidthStatus { Measured, NoPair, Ambiguous }

    internal sealed class WidthResult
    {
        internal readonly WidthStatus Status;
        internal readonly double Width;
        internal readonly double X;
        internal readonly double Y;
        internal readonly BeamEdge? First;
        internal readonly BeamEdge? Second;

        internal WidthResult(WidthStatus status, double width = 0, double x = 0, double y = 0, BeamEdge? first = null, BeamEdge? second = null)
        {
            Status = status;
            Width = width;
            X = x;
            Y = y;
            First = first;
            Second = second;
        }
    }

    internal static class PlanWidth
    {
        private const double ParallelSine = 0.001745328; // 0.1 degrees
        private const double PositionEpsilon = 0.001;

        internal static WidthResult Check(IList<BeamEdge> edges, double x, double y, double searchDistance)
        {
            var candidates = new List<BeamEdge>();
            foreach (var edge in edges)
            {
                double dx = x - edge.X;
                double dy = y - edge.Y;
                double station = dx * edge.U + dy * edge.V;
                double distance = edge.U * dy - edge.V * dx;
                if (edge.Length > PositionEpsilon && station >= 0 && station <= edge.Length &&
                    Math.Abs(distance) <= searchDistance)
                    candidates.Add(edge);
            }

            BeamEdge? foundDirection = null;
            double foundWidth = 0; BeamEdge? first = null, second = null;
            foreach (var axis in candidates)
            {
                double left = double.PositiveInfinity;
                double right = double.PositiveInfinity;
                bool onEdge = false; BeamEdge? leftEdge = null, rightEdge = null;
                foreach (var edge in candidates)
                {
                    if (!Parallel(axis, edge))
                        continue;
                    // Intersect each edge with the perpendicular through the reference point.
                    double dot = axis.U * edge.U + axis.V * edge.V;
                    double station = ((x - edge.X) * axis.U + (y - edge.Y) * axis.V) / dot;
                    if (station < 0 || station > edge.Length)
                        continue;
                    double distance = axis.U * (edge.Y + station * edge.V - y) -
                        axis.V * (edge.X + station * edge.U - x);
                    if (Math.Abs(distance) <= PositionEpsilon)
                        onEdge = true;
                    else if (distance > 0 && distance < left)
                        { left = distance; leftEdge = edge; }
                    else if (distance < 0 && -distance < right) { right = -distance; rightEdge = edge; }
                }
                if (onEdge || double.IsInfinity(left) || double.IsInfinity(right))
                    continue;
                double width = left + right;
                if (width > searchDistance)
                    continue;
                if (foundDirection == null)
                {
                    foundDirection = axis;
                    foundWidth = width; first = leftEdge; second = rightEdge;
                }
                else if (!Parallel(foundDirection, axis) || Math.Abs(width - foundWidth) > 0.01)
                    return new WidthResult(WidthStatus.Ambiguous);
            }
            return foundDirection == null
                ? new WidthResult(WidthStatus.NoPair)
                : new WidthResult(WidthStatus.Measured, foundWidth, x, y, first, second);
        }


    // A nearby text label has no explicit anchor. Use its baseline and longitudinal
    // projection; never use the annotated width to pick a beam.
    internal static WidthResult Locate(IList<BeamEdge> edges, double x, double y,
        double ux, double uy, double maxWidth, double textHeight)
    {
        double reach = Math.Min(maxWidth, 3 * textHeight);
        if (!(reach > 0))
            return new WidthResult(WidthStatus.NoPair);
        const double textAngle = 0.087155743; // 5 degrees
        var candidates = new List<BeamEdge>();
        foreach (var edge in edges)
        {
            double dx = x - edge.X, dy = y - edge.Y;
            double station = dx * edge.U + dy * edge.V;
            if (edge.Length > PositionEpsilon && station > PositionEpsilon &&
                station < edge.Length - PositionEpsilon &&
                Math.Abs(edge.U * uy - edge.V * ux) <= textAngle &&
                Math.Abs(edge.U * dy - edge.V * dx) <= maxWidth + reach)
                candidates.Add(edge);
        }

        WidthResult? found = null;
        for (int i = 0; i < candidates.Count; i++)
        {
            BeamEdge a = candidates[i];
            double da = a.V * (x - a.X) - a.U * (y - a.Y);
            for (int j = i + 1; j < candidates.Count; j++)
            {
                BeamEdge b = candidates[j];
                if (!Parallel(a, b) || !Offset(a, b, x, y, out double db))
                    continue;
                double low = Math.Min(da, db), high = Math.Max(da, db), width = high - low;
                if (width <= PositionEpsilon || width > maxWidth ||
                    Math.Max(0, Math.Max(low, -high)) > reach)
                    continue;
                // Non-adjacent edges are not a beam pair.
                bool interior = false;
                foreach (var other in candidates)
                    if (Parallel(a, other) && Offset(a, other, x, y, out double d) &&
                        d > low + PositionEpsilon && d < high - PositionEpsilon)
                    {
                        interior = true;
                        break;
                    }
                if (interior)
                    continue;
                double middle = (da + db) / 2;
                double px = x - a.V * middle, py = y + a.U * middle;
                if (found != null && (Math.Abs(found.X - px) > 0.01 ||
                    Math.Abs(found.Y - py) > 0.01 || Math.Abs(found.Width - width) > 0.01))
                    return new WidthResult(WidthStatus.Ambiguous);
                found = new WidthResult(WidthStatus.Measured, width, px, py, a, b);
            }
        }
        return found ?? new WidthResult(WidthStatus.NoPair);
    }

    private static bool Offset(BeamEdge axis, BeamEdge edge, double x, double y, out double offset)
    {
        double dot = axis.U * edge.U + axis.V * edge.V;
        double t = ((x - edge.X) * axis.U + (y - edge.Y) * axis.V) / dot;
        offset = axis.U * (edge.Y + t * edge.V - y) - axis.V * (edge.X + t * edge.U - x);
        return t > PositionEpsilon && t < edge.Length - PositionEpsilon;
    }

        private static bool Parallel(BeamEdge first, BeamEdge second)
        {
            return Math.Abs(first.U * second.V - first.V * second.U) <= ParallelSine;
        }
    }
}
