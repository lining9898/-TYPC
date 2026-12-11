using System;
using System.Collections.Generic;

namespace CadDrawingNumber;

internal readonly struct AnnotationBox
{
    internal readonly double MinX, MinY, MaxX, MaxY;
    private readonly double[]? _corners;

    internal AnnotationBox(double minX, double minY, double maxX, double maxY)
    {
        MinX = Math.Min(minX, maxX); MinY = Math.Min(minY, maxY);
        MaxX = Math.Max(minX, maxX); MaxY = Math.Max(minY, maxY);
        _corners = null;
    }

    private AnnotationBox(double[] corners)
    {
        _corners = (double[])corners.Clone();
        MinX = MaxX = corners[0]; MinY = MaxY = corners[1];
        for (int i = 2; i < 8; i += 2)
        {
            MinX = Math.Min(MinX, corners[i]); MaxX = Math.Max(MaxX, corners[i]);
            MinY = Math.Min(MinY, corners[i + 1]); MaxY = Math.Max(MaxY, corners[i + 1]);
        }
    }

    internal static AnnotationBox FromCorners(double[] corners)
    {
        if (corners.Length != 8) throw new ArgumentException("Expected four text corners.");
        return new AnnotationBox(corners);
    }

    internal double Distance(double x, double y)
    {
        if (_corners != null)
        {
            bool positive = false, negative = false;
            double distance = double.PositiveInfinity, area = 0;
            for (int i = 0; i < 8; i += 2)
            {
                int j = (i + 2) % 8;
                var side = new BeamEdge(_corners[i], _corners[i + 1], _corners[j], _corners[j + 1]);
                double cross = side.U * (y - side.Y) - side.V * (x - side.X);
                positive |= cross > 1e-8; negative |= cross < -1e-8;
                area += _corners[i] * _corners[j + 1] - _corners[j] * _corners[i + 1];
                distance = Math.Min(distance, CornerDistance(side, x, y));
            }
            if (Math.Abs(area) > 1e-8 && !(positive && negative)) return 0;
            return distance;
        }
        double dx = Math.Max(0, Math.Max(MinX - x, x - MaxX));
        double dy = Math.Max(0, Math.Max(MinY - y, y - MaxY));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    internal double Distance(BeamEdge line)
    {
        double endX = line.X + line.U * line.Length, endY = line.Y + line.V * line.Length;
        if (_corners != null)
        {
            double polygonDistance = Math.Min(Distance(line.X, line.Y), Distance(endX, endY));
            for (int i = 0; i < 8; i += 2)
            {
                int j = (i + 2) % 8;
                var side = new BeamEdge(_corners[i], _corners[i + 1], _corners[j], _corners[j + 1]);
                double den = line.U * side.V - line.V * side.U;
                if (Math.Abs(den) > 1e-10)
                {
                    double dx = side.X - line.X, dy = side.Y - line.Y;
                    double alongLine = (dx * side.V - dy * side.U) / den;
                    double alongSide = (dx * line.V - dy * line.U) / den;
                    if (alongLine >= 0 && alongLine <= line.Length && alongSide >= 0 && alongSide <= side.Length) return 0;
                }
                polygonDistance = Math.Min(polygonDistance, CornerDistance(line, side.X, side.Y));
            }
            return polygonDistance;
        }
        double first = 0, last = line.Length;
        if (Clip(line.X, line.U, MinX, MaxX, ref first, ref last) &&
            Clip(line.Y, line.V, MinY, MaxY, ref first, ref last))
            return 0;
        double distance = Math.Min(Distance(line.X, line.Y), Distance(endX, endY));
        distance = Math.Min(distance, CornerDistance(line, MinX, MinY));
        distance = Math.Min(distance, CornerDistance(line, MinX, MaxY));
        distance = Math.Min(distance, CornerDistance(line, MaxX, MinY));
        return Math.Min(distance, CornerDistance(line, MaxX, MaxY));
    }

    private static double CornerDistance(BeamEdge line, double x, double y)
    {
        double station = Math.Max(0, Math.Min(line.Length, (x - line.X) * line.U + (y - line.Y) * line.V));
        double dx = x - line.X - station * line.U, dy = y - line.Y - station * line.V;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static bool Clip(double origin, double direction, double low, double high, ref double first, ref double last)
    {
        if (Math.Abs(direction) < 1e-10)
            return origin >= low && origin <= high;
        double a = (low - origin) / direction, b = (high - origin) / direction;
        first = Math.Max(first, Math.Min(a, b));
        last = Math.Min(last, Math.Max(a, b));
        return first <= last;
    }
}

internal sealed class BeamLeaderPath
{
    internal readonly List<BeamEdge> Segments = new List<BeamEdge>();
    internal readonly double Length;
    internal readonly bool FirstIsAnchor;

    internal BeamLeaderPath(IEnumerable<BeamEdge> segments, bool firstIsAnchor = false)
    {
        FirstIsAnchor = firstIsAnchor;
        foreach (var segment in segments)
            if (segment.Length > 0.001)
            {
                Segments.Add(segment);
                Length += segment.Length;
            }
    }
}

internal static class LeaderWidth
{
    // Start with the text axis for plain strokes. An explicit CAD arrow can
    // test its endpoint without a direction restriction.
    internal static WidthResult Locate(IList<BeamEdge> edges, IList<BeamLeaderPath> leaders,
        AnnotationBox text, double ux, double uy, double textHeight, double maxWidth, double tipReach = 0)
    {
        if (!(textHeight > 0))
            return new WidthResult(WidthStatus.NoPair);
        if (leaders.Count == 0)
            return new WidthResult(WidthStatus.NoPair, detail: "所选图层与范围内未读到引线，请补选引线图层");
        var aligned = new List<BeamEdge>();
        foreach (var edge in edges)
            if (Math.Abs(edge.U * uy - edge.V * ux) <= 0.087155743) // 5 degrees
                aligned.Add(edge);

        double near = 0.8 * textHeight;
        WidthResult? found = null;
        int validLength = 0, nearText = 0, checkedEnds = 0;
        foreach (var path in leaders)
        {
            if (path.Segments.Count == 0 || path.Length < near || path.Length > 12 * textHeight)
                continue;
            validLength++;
            bool close = false;
            foreach (var segment in path.Segments)
                if (text.Distance(segment) <= near)
                {
                    close = true;
                    break;
                }
            if (!close)
                continue;
            nearText++;
            var line = path.Segments[0];
            var tail = path.Segments[path.Segments.Count - 1];
            double endX = tail.X + tail.U * tail.Length, endY = tail.Y + tail.V * tail.Length;
            bool headNear = text.Distance(line.X, line.Y) <= near;
            bool tailNear = text.Distance(endX, endY) <= near;
            if (!path.FirstIsAnchor && headNear && tailNear)
                continue;

            // A multi-row callout can lie alongside the MIDDLE of the stroke.
            // In that case inspect both ends, accepting only one beam pair.
            for (int end = 0; end < 2; end++)
            {
                if (path.FirstIsAnchor ? end != 0 : (end == 0 && headNear) || (end == 1 && tailNear))
                    continue;
                double x = end == 0 ? line.X : endX, y = end == 0 ? line.Y : endY;
                checkedEnds++;
                var tip = end == 0 ? line : tail;
                double sign = end == 0 ? -1 : 1;
                var candidate = AtTip(edges, path.FirstIsAnchor ? edges : aligned, x, y, ux, uy,
                    sign * tip.U, sign * tip.V, maxWidth, tipReach);
                if (candidate.Status == WidthStatus.Ambiguous)
                    return candidate;
                if (candidate.Status != WidthStatus.Measured)
                    continue;
                if (found != null && !found.HasSameEdges(candidate))
                    return new WidthResult(WidthStatus.Ambiguous);
                found = candidate;
            }
        }
        if (found != null) return found;
        string reason = validLength == 0 ? "已读到引线，但长度不符合当前字高的搜索范围"
            : nearText == 0 ? "已读到引线，但未找到靠近该文字的路径，请核对引线图层"
            : checkedEnds == 0 ? "引线两端均靠近文字，无法确定指向梁的端点"
            : aligned.Count == 0 ? "未读到与标注方向一致的梁边，请核对梁线图层及嵌套图块"
            : "引线端点处未找到完整梁边对，请核对梁边图层、范围与引线端点";
        return new WidthResult(WidthStatus.NoPair, detail: reason);
    }

    internal static WidthResult AtTip(IList<BeamEdge> edges, IList<BeamEdge> preciseEdges, double x, double y,
        double ux, double uy, double towardX, double towardY, double maxWidth, double reach)
    {
        var precise = PlanWidth.Check(preciseEdges, x, y, maxWidth, centerOnBeam: true);
        if (precise.Status != WidthStatus.NoPair || !(reach > 0)) return precise;
        var near = PlanWidth.NearLeaderTip(edges, x, y, ux, uy, towardX, towardY, maxWidth, reach);
        if (near.Status != WidthStatus.NoPair || towardX == 0 && towardY == 0) return near;
        // The terminal segment may be perpendicular to the beam even when
        // the text baseline is not parallel to it.
        return PlanWidth.NearLeaderTip(edges, x, y, -towardY, towardX, towardX, towardY, maxWidth, reach);
    }
}
