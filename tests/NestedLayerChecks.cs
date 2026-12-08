using CadDrawingNumber;

internal static class NestedLayerChecks
{
    internal static int Run()
    {
        int checks=0;
        void Expect(string actual,string expected,string reason)
        { if(actual!=expected) throw new Exception($"{reason}: {actual} != {expected}"); checks++; }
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
