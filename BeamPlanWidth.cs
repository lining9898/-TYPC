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

        internal WidthResult(WidthStatus status, double width = 0)
        {
            Status = status;
            Width = width;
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
            double foundWidth = 0;
            foreach (var axis in candidates)
            {
                double left = double.PositiveInfinity;
                double right = double.PositiveInfinity;
                bool onEdge = false;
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
                    else if (distance > 0)
                        left = Math.Min(left, distance);
                    else
                        right = Math.Min(right, -distance);
                }
                if (onEdge || double.IsInfinity(left) || double.IsInfinity(right))
                    continue;
                double width = left + right;
                if (width > searchDistance)
                    continue;
                if (foundDirection == null)
                {
                    foundDirection = axis;
                    foundWidth = width;
                }
                else if (!Parallel(foundDirection, axis) || Math.Abs(width - foundWidth) > 0.01)
                    return new WidthResult(WidthStatus.Ambiguous);
            }
            return foundDirection == null
                ? new WidthResult(WidthStatus.NoPair)
                : new WidthResult(WidthStatus.Measured, foundWidth);
        }

        private static bool Parallel(BeamEdge first, BeamEdge second)
        {
            return Math.Abs(first.U * second.V - first.V * second.U) <= ParallelSine;
        }
    }
}
