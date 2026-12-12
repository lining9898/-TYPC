using CadDrawingNumber;
using System.Text.Json;

internal static class SpanChecks
{
    internal static int Run()
    {
        int checks=0;
        void Assert(bool value,string message) { if(!value) throw new Exception(message); checks++; }
        BeamSupport Support(double x) => BeamSupport.Create(new[]{
            new BeamEdge(x-100,-500,x+100,-500),new BeamEdge(x+100,-500,x+100,500),
            new BeamEdge(x+100,500,x-100,500),new BeamEdge(x-100,500,x-100,-500)})!;
        var supports=new[]{Support(0),Support(3000),Support(6000),Support(9000)};
        var edges=new List<BeamEdge>();
        for(int i=0;i<3;i++)
        {
            double half=i==1?150:100;
            edges.Add(new BeamEdge(i*3000+100,-half,(i+1)*3000-100,-half));
            edges.Add(new BeamEdge((i+1)*3000-100,half,i*3000+100,half));
        }
        var anchor=PlanWidth.Check(edges,4500,0,1500);
        var trace=SpanWidth.Trace(edges,supports,anchor,1500,0.1);
        Assert(trace.Spans.Count==3 && trace.AnchorSpan==1,"three supported spans, central leader on middle span");
        Assert(trace.Spans.All(s=>!s.HasGap),"all three spans must be covered by real beam edges");
        Assert(trace.Spans.Select(s=>Math.Round(s.Samples[0].Width)).SequenceEqual(new[]{200.0,300.0,200.0}),"each span must be measured, including remote spans");
        Assert(trace.Spans.All(s=>s.SpotChecks.Count==2),"two interior stations per known equal-width span");
        Assert(trace.Spans[1].SpotChecks.Select(p=>p.X).SequenceEqual(new[]{3800.0,5200.0}),
            "quarter stations are based on the clear span, not column centers");
        var noSupport = SpanWidth.SampleKnownSegment(edges,anchor,1500,0.1);
        Assert(noSupport.Count==2 && noSupport.All(p=>p.HasSameEdges(anchor) && p.Width==300),
            "without supports only the proven local edge pair can be sampled");
        var missingQuarter = new List<BeamEdge>{new BeamEdge(0,-100,4000,-100),
            new BeamEdge(0,100,800,100),new BeamEdge(1200,100,4000,100)};
        var sampleTrace = new BeamSpanTrace(0,0,1,0);
        var substituted = SpanWidth.SampleStations(missingQuarter,sampleTrace,0,4000,1500,0.1);
        Assert(substituted.Count==2 && substituted.Any(p=>p.X==2000) && substituted.All(p=>p.X!=1000),
            "a broken edge at quarter point falls back to midpoint, without counting the missing width");
        Assert(SpanWidth.SampleStations(missingQuarter.Take(1).ToList(),sampleTrace,0,4000,1500,0.1).Count==0,
            "a lone edge does not yield a width");
        var local=new LocalBeamWidth(PlanWidth.Check(edges,4500,0,1500),300);
        for(int i=0;i<3;i++)
        {
            var basis=SpanWidth.Resolve(trace,trace.Spans[i],edges,new[]{local},1500,200,out decimal expected);
            Assert(expected==(i==1?300:200) && basis==(i==1?SpanWidthBasis.Local:SpanWidthBasis.Central),"local width overrides only its own span");
            Assert(Math.Abs(trace.Spans[i].Samples[0].Width-(double)expected)<0.01,"mixed central/local dimensions validate all spans");
        }
        var defaultBasis=SpanWidth.Resolve(trace,trace.Spans[1],edges,Array.Empty<LocalBeamWidth>(),1500,200,out decimal defaultWidth);
        Assert(defaultBasis==SpanWidthBasis.Central && defaultWidth==200 && Math.Abs(trace.Spans[1].Samples[0].Width-(double)defaultWidth)>1,"without local override, middle span mismatch must remain detectable");
        var conflict=SpanWidth.Resolve(trace,trace.Spans[1],edges,new[]{local,new LocalBeamWidth(PlanWidth.Check(edges,5000,0,1500),400)},1500,200,out _);
        Assert(conflict==SpanWidthBasis.Conflict,"conflicting local widths within one span must remain unresolved");
        var same=SpanWidth.Resolve(trace,trace.Spans[1],edges,new[]{local,new LocalBeamWidth(PlanWidth.Check(edges,5000,0,1500),300)},1500,200,out decimal sameWidth);
        Assert(same==SpanWidthBasis.Local && sameWidth==300,"repeated identical local widths are not a conflict");
        var neighboring=new List<BeamEdge>(edges){new BeamEdge(3100,500,5900,500),new BeamEdge(3100,700,5900,700)};
        var unrelated=new LocalBeamWidth(PlanWidth.Check(neighboring,4500,600,1500),500);
        var other=SpanWidth.Resolve(trace,trace.Spans[1],neighboring,new[]{unrelated},1500,200,out decimal unchanged);
        Assert(other==SpanWidthBasis.Central && unchanged==200,"a parallel neighboring beam must not provide a local override");
        Assert(SpanWidth.Trace(edges,Array.Empty<BeamSupport>(),anchor,1500,0.1).Spans.Count==0,"missing support boundaries must not imply complete multi-span review");
        Assert(anchor.Status == WidthStatus.Measured && Math.Abs(anchor.Width - 300) < 0.01,
            "missing supports leave the local anchor width available");
        var transverse=new List<BeamEdge>(edges);
        foreach(double x in new[]{-100.0,100,2900,3100,5900,6100,8900,9100})
        {
            transverse.Add(new BeamEdge(x,-1000,x,-0.02));
            transverse.Add(new BeamEdge(x,0.02,x,1000));
        }
        var automatic=SpanWidth.Trace(transverse,Array.Empty<BeamSupport>(),anchor,1500,0.1);
        Assert(automatic.Spans.Count==3 && automatic.Spans.All(s=>!s.HasGap),"transverse beam supports survive tiny export gaps");
        var extraCrossing = new List<BeamEdge>(transverse) {
            new BeamEdge(4350,-1000,4350,1000), new BeamEdge(4650,-1000,4650,1000) };
        var measured = PlanWidth.Locate(extraCrossing, 4500, 0, 1, 0, 1500, 200);
        var crossingTrace = SpanWidth.Trace(extraCrossing, Array.Empty<BeamSupport>(), measured, 1500, 0.1);
        Assert(crossingTrace.Spans.Count == 3 && crossingTrace.AnchorSpan == 1,
            "an intersecting beam cannot split uninterrupted edges into extra spans");
        var partial=SpanWidth.Trace(edges,supports.Take(3).ToArray(),anchor,1500,0.1);
        Assert(partial.Spans.Count==2,"partial selection cannot be reported as all three spans");
        var missing=new List<BeamEdge>(edges.Take(4));
        var broken=SpanWidth.Trace(missing,supports,anchor,1500,0.1);
        Assert(broken.Spans.Count==2,"missing remote span must reduce coverage");
        var brokenInside=new List<BeamEdge>(edges.Take(4)) {
            new BeamEdge(6100,-100,8900,-100),new BeamEdge(6100,100,7000,100),new BeamEdge(7100,100,8900,100)};
        var gap=SpanWidth.Trace(brokenInside,supports,anchor,1500,0.1);
        Assert(gap.Spans.Count==2,"a real gap must not connect an additional span");
        var gapAnchor = PlanWidth.Check(brokenInside, 8000, 0, 1500);
        var traceWithGap = SpanWidth.Trace(brokenInside, supports, gapAnchor, 1500, 0.1);
        var gapSpan = traceWithGap.Spans[traceWithGap.AnchorSpan];
        Assert(gapSpan.FirstGapStation is double gapStation &&
            Math.Abs(traceWithGap.X + gapStation * traceWithGap.U - 7050) < 0.01,
            "the gap marker must point to the missing edge segment within the span");
        var variable=new List<BeamEdge>(edges.Take(4)) {
            new BeamEdge(6100,-100,7500,-100),new BeamEdge(6100,100,7500,100),
            new BeamEdge(7500,-200,8900,-200),new BeamEdge(7500,200,8900,200)};
        var changed=SpanWidth.Trace(variable,supports,anchor,1500,0.1);
        Assert(changed.Spans.Count==3 && changed.Spans[2].Samples.Select(r=>Math.Round(r.Width)).Distinct().Count()==2,"within-span width changes must remain visible for review");
        var concave=BeamSupport.Create(new[]{new BeamEdge(0,0,200,0),new BeamEdge(200,0,200,100),new BeamEdge(200,100,100,100),new BeamEdge(100,100,100,200),new BeamEdge(100,200,0,200),new BeamEdge(0,200,0,0)});
        Assert(concave != null && concave.Range(0, 150, 1, 0, out double low, out double high) && low == 0 && high == 100,
            "an L-shaped support uses its axis intersection rather than its rectangular bounds");
        foreach(double scale in new[]{0.1,10.0})
        {
            BeamEdge Transform(BeamEdge e)=>new BeamEdge(-e.Y*scale,e.X*scale,-(e.Y+e.V*e.Length)*scale,(e.X+e.U*e.Length)*scale);
            var rotated=transverse.Select(Transform).ToList();
            var rotatedAnchor=PlanWidth.Check(rotated,0,4500*scale,1500*scale);
            var rotatedTrace=SpanWidth.Trace(rotated,Array.Empty<BeamSupport>(),rotatedAnchor,1500*scale,0.1*scale);
            Assert(rotatedTrace.Spans.Count==3 && rotatedTrace.Spans.All(s=>!s.HasGap),"scaled vertical multi-span beams retain coverage");
        }
        using var actual=JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Fixtures","beam-three-spans.json")));
        var root=actual.RootElement;
        var actualEdges=root.GetProperty("Edges").EnumerateArray().Select(e=>new BeamEdge(e[0].GetDouble(),e[1].GetDouble(),e[2].GetDouble(),e[3].GetDouble())).ToList();
        var actualAnchor=PlanWidth.Check(actualEdges,root.GetProperty("AnchorX").GetDouble(),root.GetProperty("AnchorY").GetDouble(),1500);
        var actualTrace=SpanWidth.Trace(actualEdges,Array.Empty<BeamSupport>(),actualAnchor,1500,0.1);
        Assert(actualTrace.Spans.Count==3 && actualTrace.AnchorSpan==1,"DWG L14(3) must trace all three spans from its middle leader");
        Assert(actualTrace.Spans.All(s=>!s.HasGap && s.Samples.All(r=>Math.Abs(r.Width-300)<0.01)),"DWG L14(3) has measured width 300 throughout all three spans");
        return checks;
    }
}
