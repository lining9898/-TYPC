
using System;
using System.Linq;
using CadDrawingNumber;

internal static class LeaderRepairChecks
{
    internal static int Run()
    {
        int checks = 0;
        void Require(bool ok, string name) { if (!ok) throw new Exception(name); checks++; }
        var edges = new[] { new BeamEdge(0,-200,8000,-200), new BeamEdge(0,200,8000,200) };
        var callout = new AnnotationBox(4500,700,4650,810);
        var tip = new BeamEdge(4000,0,4300,700);
        var tail = new BeamEdge(4300,700,4650,700);
        WidthResult Locate(AnnotationBox area, params BeamLeaderPath[] paths) =>
            LeaderWidth.Locate(edges,paths,area,1,0,100,1500,50);
        void Measured(WidthResult v) => Require(v.Status==WidthStatus.Measured && Math.Abs(v.Width-400)<0.001,
            "connected callout reports the 400 mm beam");

        Measured(Locate(callout,LeaderFragmentJoin.Join(new[]{tip,tail},1).ToArray()));
        var reversed = new[] { new BeamEdge(4650,700,4300.5,700),new BeamEdge(4300,700,4000,0) };
        Measured(Locate(callout,LeaderFragmentJoin.Join(reversed,1).ToArray()));
        Require(LeaderFragmentJoin.Join(new[]{tip,new BeamEdge(4302,700,4650,700)},1).Count==2,
            "gaps above join tolerance never connect");
        var unjoined = Locate(callout,new BeamLeaderPath(new[]{tip}),new BeamLeaderPath(new[]{tail}));
        Require(unjoined.Status==WidthStatus.NoPair,"fragments in separate layer/block groups must stay separate");
        var branching = LeaderFragmentJoin.Join(new[]{tip,tail,new BeamEdge(4300,700,4450,920)},1);
        Require(branching.Count==1 && branching[0].UncertainFragments &&
            Locate(callout,branching.ToArray()).Status!=WidthStatus.Measured,"no arbitrary branch choice");
        var closed = LeaderFragmentJoin.Join(new[]{tip,tail,new BeamEdge(4650,700,4000,0)},1);
        Require(closed.Count==1 && closed[0].UncertainFragments,"closed marks are not leaders");
        var longCallout = new AnnotationBox(4500,1450,4650,1560);
        var longSegments = new[] { new BeamEdge(4000,0,4300,1450), new BeamEdge(4300,1450,4650,1450) };
        Measured(Locate(longCallout,new BeamLeaderPath(longSegments,true)));
        Require(Locate(longCallout,new BeamLeaderPath(longSegments,false)).Status==WidthStatus.NoPair,
            "the length cap is not lifted for unauthoritative strokes");
        var midOnly = new AnnotationBox(4200,700,4410,850);
        Require(Locate(midOnly,new BeamLeaderPath(longSegments,true)).Status==WidthStatus.NoPair,
            "a long arrow passing close to unrelated mid-path text is not adopted");
        var d = new BeamWidthDifference(BeamWidthDifference.Id("TEST",2),"KL6 第2跨","原位",350,450);
        Require(d.Code=="WTEST-02" && d.Delta==-100 && d.Line.Contains("原位 450") && d.Line.Contains("-100"),
            "report uses the adopted local width and signed delta");
        return checks;
    }
}
