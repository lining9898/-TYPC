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
        internal readonly string Detail;

        internal WidthResult(WidthStatus status, double width = 0, double x = 0, double y = 0, BeamEdge? first = null, BeamEdge? second = null, string detail = "")
        {
            Status = status;
            Width = width;
            X = x;
            Y = y;
            First = first;
            Second = second;
            Detail = detail;
        }

        internal bool HasSameEdges(WidthResult other) => First != null && Second != null &&
            (First == other.First && Second == other.Second || First == other.Second && Second == other.First);
    }

    internal static class PlanWidth
    {
        private const double ParallelSine = 0.001745328; // 0.1 degrees
        private const double PositionEpsilon = 0.001;


        // Measure only the selected station, never infer a full span from two picks.
        internal static WidthResult MeasureSelectedPair(BeamEdge a, BeamEdge b,
            double pickX, double pickY, double maxWidth)
        {
            if (!(a.Length > PositionEpsilon && b.Length > PositionEpsilon && maxWidth > 0) ||
                !Parallel(a, b))
                return new WidthResult(WidthStatus.NoPair, detail: "两边不是可配对的平行直线段");
            double station = (pickX - a.X) * a.U + (pickY - a.Y) * a.V;
            double start = (b.X - a.X) * a.U + (b.Y - a.Y) * a.V;
            double dot = a.U * b.U + a.V * b.V;
            double end = start + dot * b.Length;
            double low = Math.Max(0, Math.Min(start, end));
            double high = Math.Min(a.Length, Math.Max(start, end));
            if (!(high - low > PositionEpsilon && station >= low && station <= high))
                return new WidthResult(WidthStatus.NoPair, detail: "第一点不在两边的共同投影范围内，请在同一跨内重新点选");
            double x = a.X + a.U * station;
            double y = a.Y + a.V * station;
            double s = (station - start) / dot;
            double bx = b.X + b.U * s;
            double by = b.Y + b.V * s;
            double width = Math.Abs(a.U * (by - y) - a.V * (bx - x));
            if (!(width > PositionEpsilon && width <= maxWidth))
                return new WidthResult(WidthStatus.NoPair, detail: "两边重合或间距超过设置的最大梁宽");
            return new WidthResult(WidthStatus.Measured, width, (x + bx) / 2, (y + by) / 2, a, b);
        }

        internal static WidthResult Check(IList<BeamEdge> edges, double x, double y, double searchDistance,
            bool centerOnBeam = false)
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
            double foundWidth = 0, centerOffset = 0;
            BeamEdge? first = null, second = null;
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
                    centerOffset = (left - right) / 2;
                }
                else if (!Parallel(foundDirection, axis) || Math.Abs(width - foundWidth) > 0.01)
                    return new WidthResult(WidthStatus.Ambiguous);
            }
            if (foundDirection == null) return new WidthResult(WidthStatus.NoPair);
            if (centerOnBeam)
            {
                x -= foundDirection.V * centerOffset;
                y += foundDirection.U * centerOffset;
            }
            return new WidthResult(WidthStatus.Measured, foundWidth, x, y, first, second);
        }


        // Probe in both normal directions at the annotation station. The
        // annotated width never participates in choosing a pair of edges.
        internal static WidthResult Locate(IList<BeamEdge> edges, double x, double y,
            double ux, double uy, double maxWidth, double textHeight,
            double? reachOverride = null, double? angleTolerance = null)
        {
            // In-place sizes can sit beyond several rows of reinforcement text.
            // Keep the search bounded, then resolve by geometric proximity below.
            double reach = Math.Min(maxWidth, reachOverride ?? 6 * textHeight);
            if (!(reach > 0))
                return new WidthResult(WidthStatus.NoPair);
            double textAngle = angleTolerance ?? 0.087155743; // 5 degrees by default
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

        var matches = new List<LocatedPair>();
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
                double distance = Math.Max(0, Math.Max(low, -high));
                if (width <= PositionEpsilon || width > maxWidth || distance > reach)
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
                bool duplicate = false;
                foreach (var match in matches)
                    if (Math.Abs(match.Result.X - px) <= 0.01 &&
                        Math.Abs(match.Result.Y - py) <= 0.01 &&
                        Math.Abs(match.Result.Width - width) <= 0.01)
                    {
                        duplicate = true;
                        break;
                    }
                if (!duplicate)
                    matches.Add(new LocatedPair(
                        new WidthResult(WidthStatus.Measured, width, px, py, a, b), distance));
            }
        }
        if (matches.Count == 0)
            return new WidthResult(WidthStatus.NoPair);
        matches.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        // Adjacent candidate bands sharing a boundary cannot be distinguished
        // as beam versus gap by distance alone. Preserve the original caution.
        for (int i = 1; i < matches.Count; i++)
            if (SharesBoundary(matches[0].Result, matches[i].Result))
                return new WidthResult(WidthStatus.Ambiguous);
        // Do not let a distant pair obscure a clear nearby match. Close choices
        // remain unresolved; the annotated width never participates in ranking.
        if (matches.Count > 1 && matches[1].Distance - matches[0].Distance <=
            Math.Max(0.01, 0.5 * textHeight))
            return new WidthResult(WidthStatus.Ambiguous);
        return matches[0].Result;
    }

        internal static WidthResult NearLeaderTip(IList<BeamEdge> edges, double x, double y,
            double ux, double uy, double towardX, double towardY, double maxWidth, double reach)
        {
            var result = Locate(edges, x, y, ux, uy, maxWidth, reach, reach);
            if (result.Status != WidthStatus.Measured) return result;

            double dx = result.X - x, dy = result.Y - y;
            double distance = Math.Sqrt(dx * dx + dy * dy);
            double toEdge = distance - result.Width / 2;
            // A point on a beam edge needs no extension. Across a gap the
            // last segment must actually point toward the measured pair.
            if (toEdge > PositionEpsilon && (towardX * dx + towardY * dy) * reach < toEdge * distance)
                return new WidthResult(WidthStatus.NoPair);
            return result;
        }

    private sealed class LocatedPair
    {
        internal readonly WidthResult Result;
        internal readonly double Distance;

        internal LocatedPair(WidthResult result, double distance)
        {
            Result = result;
            Distance = distance;
        }
    }

    private static bool SharesBoundary(WidthResult a, WidthResult b) =>
        SameBoundary(a.First, b.First) || SameBoundary(a.First, b.Second) ||
        SameBoundary(a.Second, b.First) || SameBoundary(a.Second, b.Second);

    private static bool SameBoundary(BeamEdge? a, BeamEdge? b) =>
        a != null && b != null && Parallel(a, b) &&
        Math.Abs(a.U * (b.Y - a.Y) - a.V * (b.X - a.X)) <= PositionEpsilon;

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
