using CadDrawingNumber;

internal static class NestedLayerChecks
{
    internal static int Run()
    {
        int checks=0;
        void Expect(string actual,string expected,string reason)
        { if(actual!=expected) throw new Exception($"{reason}: {actual} != {expected}"); checks++; }
        // 1 = model, 10 and 11 = insertions of 100, 20 = nested insert
        // of 200. 40 is a dimension in 200, 41 is a private graphic.
        var owners=new Dictionary<int,int>{
            [10]=1,[11]=1,[20]=100,[30]=100,[31]=200,[32]=200,
            [40]=200,[41]=300,[42]=40,[50]=200,[51]=50,[60]=100,[70]=1
        };
        var records=new Dictionary<int,int>{{10,100},{11,100},{20,200},{60,100}};
        var selected=new HashSet<int>{10};
        (int[] Path,int Member) Pick(int hit,params int[] containers)=>
            BlockLayerPath.Resolve(1,selected,containers,hit,id=>owners[id],
                id=>records.TryGetValue(id,out var def)?def:(int?)null);
        string Describe((int[] Path,int Member) result)=>string.Join("/",result.Path)+":"+result.Member;
        void Reject(string reason,int hit,params int[] containers)
        {
            try{Pick(hit,containers);}
            catch(InvalidOperationException){checks++;return;}
            throw new Exception(reason);
        }
        Expect(Describe(Pick(30,10)),"10:30","ordinary parent member");
        Expect(Describe(Pick(31,20,10)),"10/20:31","inside-out stack");
        Expect(Describe(Pick(31,10,20,31)),"10/20:31","leaf also returned as container");
        Expect(Describe(Pick(41,40,20,10)),"10/20:40","dimension private geometry resolves to dimension");
        Expect(Describe(Pick(42,20,40,10)),"10/20:40","owned subentity, shuffled order");
        Expect(Describe(Pick(51,50,20,10)),"10/20:50","polyline in native selection stack");
        Expect(Describe(Pick(50,50,20,10,20)),"10/20:50","vertex promoted to owning polyline, duplicate containers");
        Reject("unselected same-name block",30,11);
        Reject("missing insert",31,10);
        Reject("outside selected block",70,10);
        Reject("model object must not resolve to unrelated member",70,10,30);
        Expect(Describe(Pick(32,20,10)),"10/20:32","individual pick retains the second sibling only");
        Expect(Describe(Pick(41,10,20,40)),"10/20:40","delete a complete dimension, never its internal line");
        Expect(Describe(Pick(50,20,10)),"10/20:50","native vertex promoted without polyline in stack");
        Reject("ambiguous siblings",31,10,20,32);
        Reject("insert alone",20,10);
        Reject("cyclic definitions",31,60,10);
        selected.Add(11);
        Reject("multiple possible roots",30,11,10);
        Expect(Describe(Pick(31,11,20)),"11/20:31","preserve selected instance when same name expanded");
        Expect(Describe(Pick(41,11,20,40)),"11/20:40","same definition, different composite instance");
        var inner=new LayerContainer<string,string>("leaf-definition","outer-definition","0");
        var outer=new LayerContainer<string,string>("outer-definition","model","梁边线");
        Expect(BeamNestedLayer.Resolve("0","leaf-definition","0",new[]{inner,outer}),"梁边线","two-level inheritance");
        Expect(BeamNestedLayer.Resolve("0","leaf-definition","0",new[]{outer,inner}),"梁边线","container order must not affect picking");
        Expect(BeamNestedLayer.Resolve("原位文字","leaf-definition","0",new[]{outer,inner}),"原位文字","explicit leaf layer takes priority");
        var nonzeroInner=new LayerContainer<string,string>("leaf-definition","outer-definition","引线");
        Expect(BeamNestedLayer.Resolve("0","leaf-definition","0",new[]{outer,nonzeroInner}),"引线","nearest nonzero block layer wins");
        Expect(BeamNestedLayer.Resolve("0","model","0",new[]{outer,inner}),"0","top-level zero layer stays zero");
        var attribute=new LayerContainer<string,string>("attribute-owner-ref","outer-definition","0");
        Expect(BeamNestedLayer.Resolve("0","attribute-owner-ref","0",new[]{outer,attribute}),"梁边线","attribute reference inherits through its owning insertion");
        var unrelated=new LayerContainer<string,string>("unrelated-definition","model","其他梁层");
        Expect(BeamNestedLayer.Resolve("0","leaf-definition","0",new[]{unrelated,outer,inner}),"梁边线","unrelated block must not supply inherited layer");
        Expect(BeamNestedLayer.Resolve("0","unknown-definition","0",new[]{outer,inner}),"0","missing owner does not guess an unrelated layer");
        var cycle=new[]{new LayerContainer<string,string>("a","b","0"),new LayerContainer<string,string>("b","a","0")};
        Expect(BeamNestedLayer.Resolve("0","a","0",cycle),"0","invalid cyclic ownership terminates");
        void Frame(BeamAnnotationFrame frame,double expectedHeight,double expectedU,double expectedV,string reason)
        {
            if(!frame.Valid || Math.Abs(frame.Height-expectedHeight)>1e-8 || Math.Abs(frame.U-expectedU)>1e-8 || Math.Abs(frame.V-expectedV)>1e-8)
                throw new Exception(reason);
            checks++;
        }
        Frame(new BeamAnnotationFrame(1,0,0,300),300,1,0,"horizontal annotation");
        Frame(new BeamAnnotationFrame(0,1,-300,0),300,0,1,"vertical annotation");
        Frame(new BeamAnnotationFrame(-2,0,0,600),600,-1,0,"mirrored uniform block scale");
        double angle=Math.PI/3,dx=2*Math.Cos(angle),dy=0.5*Math.Sin(angle),length=Math.Sqrt(dx*dx+dy*dy);
        Frame(new BeamAnnotationFrame(dx,dy,-600*Math.Sin(angle),150*Math.Cos(angle)),300/length,dx/length,dy/length,"rotated nonuniform scale must use height normal to baseline");
        Frame(new BeamAnnotationFrame(1,0,150,300),300,1,0,"shear component along baseline must not inflate text height");
        if(new BeamAnnotationFrame(0,0,0,300).Valid) throw new Exception("degenerate block transform must not produce a valid annotation frame");
        checks++;
        return checks;
    }
}
