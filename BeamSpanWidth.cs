using System;
using System.Collections.Generic;

namespace CadDrawingNumber;

internal sealed class BeamSupport
{
    internal readonly IList<BeamEdge> Outline;

    private BeamSupport(IList<BeamEdge> outline) { Outline = outline; }

    internal static BeamSupport? Create(IList<BeamEdge> outline)
    {
        if (outline.Count < 3) return null;
        // Range() intersects the beam axis with every outline edge, so concave
        // supports (L/T shaped walls, irregular columns) are usable. Only reject
        // completely collinear, zero-area outlines.
        for (int i = 0; i < outline.Count; i++)
        {
            var a = outline[i]; var b = outline[(i + 1) % outline.Count];
            if (Math.Abs(a.U * b.V - a.V * b.U) > 1e-8)
                return new BeamSupport(outline);
        }
        return null;
    }

    internal bool Range(double x, double y, double ux, double uy, out double low, out double high)
    {
        low = double.PositiveInfinity; high = double.NegativeInfinity;
        foreach (var edge in Outline)
        {
            double ax = edge.X - x, ay = edge.Y - y;
            double bx = ax + edge.U * edge.Length, by = ay + edge.V * edge.Length;
            double da = ux * ay - uy * ax, db = ux * by - uy * bx;
            if (da * db > 0) continue;
            if (Math.Abs(da - db) < 1e-9) continue;
            double t = da / (da - db);
            double station = (ax + (bx - ax) * t) * ux + (ay + (by - ay) * t) * uy;
            low = Math.Min(low, station); high = Math.Max(high, station);
        }
        return high - low > 0.001 && !double.IsInfinity(low);
    }
}

internal sealed class BeamSpan
{
    internal readonly double Low, High;
    internal readonly List<WidthResult> Samples = new List<WidthResult>();
    internal readonly List<WidthResult> SpotChecks = new List<WidthResult>();
    internal double? FirstGapStation;
    internal bool HasGap => FirstGapStation.HasValue;

    internal BeamSpan(double low, double high) { Low = low; High = high; }
    internal bool Contains(double station) => station > Low && station < High;
}

internal sealed class BeamSpanTrace
{
    internal readonly List<BeamSpan> Spans = new List<BeamSpan>();
    internal int AnchorSpan = -1;
    internal readonly double X, Y, U, V;

    internal BeamSpanTrace(double x, double y, double u, double v)
    { X = x; Y = y; U = u; V = v; }
}

internal sealed class LocalBeamWidth
{
    internal readonly WidthResult Position;
    internal readonly decimal Width;
    internal LocalBeamWidth(WidthResult position, decimal width)
    { Position = position; Width = width; }
}

internal enum SpanWidthBasis { Central, Local, Conflict }

internal static class SpanWidth
{
    private sealed class Interval
    {
        internal double Low, High;
        internal Interval(double low, double high) { Low = low; High = high; }
    }

    internal static BeamSpanTrace Trace(IList<BeamEdge> edges, IList<BeamSupport> supports,
        WidthResult anchor, double maxWidth, double gapTolerance)
    {
        var axis = anchor.First;
        double u = axis?.U ?? 1, v = axis?.V ?? 0;
        if (u < -1e-8 || Math.Abs(u) <= 1e-8 && v < 0) { u = -u; v = -v; }
        var trace = new BeamSpanTrace(anchor.X, anchor.Y, u, v);
        if (anchor.Status != WidthStatus.Measured || axis == null) return trace;
        var nodes = new List<Interval>();
        foreach (var support in supports)
            if (support.Range(trace.X, trace.Y, trace.U, trace.V, out double low, out double high))
                nodes.Add(new Interval(low, high));

        // Reciprocal, strictly nearest transverse boundaries can define a
        // support. Ties remain unresolved. Longitudinal coverage is checked
        // below, so a gap between parallel beams cannot silently bridge spans.
        var crossings = new List<double>();
        var aligned = new List<BeamEdge>();
        foreach (var edge in edges)
        {
            double dot = edge.U * trace.U + edge.V * trace.V;
            if (Math.Abs(edge.U * trace.V - edge.V * trace.U) <= 0.001745328)
                aligned.Add(edge);
            if (Math.Abs(dot) > 0.001745328) continue;
            double den = trace.U * edge.V - trace.V * edge.U;
            double station = (trace.U * (trace.Y - edge.Y) - trace.V * (trace.X - edge.X)) / den;
            // CAD exports often leave hundredths of a millimeter between
            // collinear fragments at a node; do not lose the transverse pair.
            if (station < -gapTolerance || station > edge.Length + gapTolerance) continue;
            double x = edge.X + station * edge.U, y = edge.Y + station * edge.V;
            crossings.Add((x - trace.X) * trace.U + (y - trace.Y) * trace.V);
        }
        crossings.Sort();
        var unique = new List<double>();
        foreach (double crossing in crossings)
            if (unique.Count == 0 || crossing - unique[unique.Count - 1] > gapTolerance)
                unique.Add(crossing);
        for (int i = 0; i + 1 < unique.Count; i++)
        {
            double width = unique[i + 1] - unique[i];
            double before = i == 0 ? double.PositiveInfinity : unique[i] - unique[i - 1];
            double after = i + 2 == unique.Count ? double.PositiveInfinity : unique[i + 2] - unique[i + 1];
            if (width > maxWidth || width + gapTolerance >= before || width + gapTolerance >= after)
                continue;
            double low = unique[i], high = unique[i + 1];
            double middle = (low + high) / 2;
            var probe = PlanWidth.Check(aligned, trace.X + middle * trace.U, trace.Y + middle * trace.V, maxWidth);
            // An ordinary crossing cannot split two uninterrupted longitudinal
            // edges. A selected support outline still takes precedence.
            if (probe.Status == WidthStatus.Measured &&
                Covers(probe.First!, trace, low, high, gapTolerance) &&
                Covers(probe.Second!, trace, low, high, gapTolerance))
                continue;
            nodes.Add(new Interval(low, high));
        }
        nodes.Sort((a, b) => a.Low.CompareTo(b.Low));
        var merged = new List<Interval>();
        foreach (var node in nodes)
        {
            if (merged.Count > 0 && node.Low <= merged[merged.Count - 1].High + gapTolerance)
                merged[merged.Count - 1].High = Math.Max(merged[merged.Count - 1].High, node.High);
            else merged.Add(new Interval(node.Low, node.High));
        }
        var all = new List<BeamSpan>();
        int anchorIndex = -1;
        for (int i = 1; i < merged.Count; i++)
        {
            var span = Measure(aligned, trace, merged[i - 1].High, merged[i].Low, maxWidth, gapTolerance);
            if (span.Contains(0)) anchorIndex = all.Count;
            all.Add(span);
        }
        if (anchorIndex < 0 || all[anchorIndex].Samples.Count == 0) return trace;
        int first = anchorIndex, last = anchorIndex;
        while (first > 0 && all[first - 1].Samples.Count > 0 && !all[first - 1].HasGap) first--;
        while (last + 1 < all.Count && all[last + 1].Samples.Count > 0 && !all[last + 1].HasGap) last++;
        for (int i = first; i <= last; i++) trace.Spans.Add(all[i]);
        trace.AnchorSpan = anchorIndex - first;
        return trace;
    }

    private static bool Covers(BeamEdge edge, BeamSpanTrace trace, double low, double high, double tolerance)
    {
        double start = (edge.X - trace.X) * trace.U + (edge.Y - trace.Y) * trace.V;
        double end = start + edge.Length * (edge.U * trace.U + edge.V * trace.V);
        return Math.Min(start, end) < low - tolerance && Math.Max(start, end) > high + tolerance;
    }

    private static BeamSpan Measure(IList<BeamEdge> aligned, BeamSpanTrace trace,
        double low, double high, double maxWidth, double gapTolerance)
    {
        var span = new BeamSpan(low, high);
        var cuts = new List<double> { low, high };
        foreach (var edge in aligned)
        {
            double start = (edge.X - trace.X) * trace.U + (edge.Y - trace.Y) * trace.V;
            double end = start + edge.Length * (edge.U * trace.U + edge.V * trace.V);
            if (start > low && start < high) cuts.Add(start);
            if (end > low && end < high) cuts.Add(end);
        }
        cuts.Sort();
        for (int i = 1; i < cuts.Count; i++)
        {
            if (cuts[i] - cuts[i - 1] <= gapTolerance) continue;
            double station = (cuts[i] + cuts[i - 1]) / 2;
            var result = PlanWidth.Check(aligned, trace.X + station * trace.U, trace.Y + station * trace.V,
                maxWidth, centerOnBeam: true);
            if (result.Status == WidthStatus.Measured) span.Samples.Add(result);
            else if (!span.HasGap) span.FirstGapStation = station;
        }
        span.SpotChecks.AddRange(SampleStations(aligned, trace, low, high, maxWidth, gapTolerance));
        return span;
    }

    // Sample the clear span first at 1/4 and 3/4. A missing pair or
    // conflicting samples earns one midpoint check, never a fabricated width.
    internal static List<WidthResult> SampleStations(IList<BeamEdge> aligned, BeamSpanTrace trace,
        double low, double high, double maxWidth, double geometryTolerance)
    {
        var results = new List<WidthResult>(3);
        if (high - low <= 4 * geometryTolerance) return results;
        void Probe(double fraction)
        {
            double station = low + (high - low) * fraction;
            var value = PlanWidth.Check(aligned, trace.X + station * trace.U, trace.Y + station * trace.V,
                maxWidth, centerOnBeam: true);
            if (value.Status == WidthStatus.Measured) results.Add(value);
        }
        Probe(0.25);
        Probe(0.75);
        if (results.Count < 2 || Math.Abs(results[0].Width - results[1].Width) > geometryTolerance)
            Probe(0.5);
        return results;
    }

    // Without supports we only know where these TWO proven edges overlap,
    // not a clear span. Never probe beyond their shared projection.
    internal static List<WidthResult> SampleKnownSegment(IList<BeamEdge> edges, WidthResult anchor,
        double maxWidth, double geometryTolerance)
    {
        if (anchor.Status != WidthStatus.Measured || anchor.First == null || anchor.Second == null)
            return new List<WidthResult>();
        var axis = anchor.First;
        var trace = new BeamSpanTrace(anchor.X, anchor.Y, axis.U, axis.V);
        void Bounds(BeamEdge edge, out double low, out double high)
        {
            double a = (edge.X - trace.X) * trace.U + (edge.Y - trace.Y) * trace.V;
            double b = a + edge.Length * (edge.U * trace.U + edge.V * trace.V);
            low = Math.Min(a,b);
            high = Math.Max(a,b);
        }
        Bounds(anchor.First, out double low1, out double high1);
        Bounds(anchor.Second, out double low2, out double high2);
        var aligned = new List<BeamEdge>();
        foreach (var edge in edges)
            if (Math.Abs(edge.U * trace.V - edge.V * trace.U) <= 0.001745328)
                aligned.Add(edge);
        var points = SampleStations(aligned, trace, Math.Max(low1,low2), Math.Min(high1,high2),
            maxWidth, geometryTolerance);
        points.RemoveAll(point => !point.HasSameEdges(anchor));
        return points;
    }

    internal static bool Owns(BeamSpanTrace trace, BeamSpan span, WidthResult local, IList<BeamEdge> edges, double maxWidth)
    {
        if (local.Status != WidthStatus.Measured) return false;
        double station = (local.X - trace.X) * trace.U + (local.Y - trace.Y) * trace.V;
        if (!span.Contains(station)) return false;
        var aligned = new List<BeamEdge>();
        foreach (var edge in edges)
            if (Math.Abs(edge.U * trace.V - edge.V * trace.U) <= 0.001745328)
                aligned.Add(edge);
        var probe = PlanWidth.Check(aligned, trace.X + station * trace.U, trace.Y + station * trace.V, maxWidth);
        return probe.Status == WidthStatus.Measured && probe.HasSameEdges(local);
    }

    internal static SpanWidthBasis Resolve(BeamSpanTrace trace, BeamSpan span, IList<BeamEdge> edges,
        IList<LocalBeamWidth> locals, double maxWidth, decimal centralWidth, out decimal expected)
    {
        expected = centralWidth;
        bool found = false;
        foreach (var local in locals)
            if (Owns(trace, span, local.Position, edges, maxWidth))
            {
                if (found && expected != local.Width) return SpanWidthBasis.Conflict;
                expected = local.Width;
                found = true;
            }
        return found ? SpanWidthBasis.Local : SpanWidthBasis.Central;
    }

}
