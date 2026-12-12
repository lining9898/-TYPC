
using System;
using CadDrawingNumber;
internal static class BeamWidthDeskChecks
{
    internal static int Run()
    {
        int checkedCount=0;
        void Req(bool value,string name){if(!value)throw new Exception(name);checkedCount++;}
        Req(!BeamWidthDeskRules.Suggest("梁线",0,0,0),"layer name cannot override zero readable geometry");
        Req(BeamWidthDeskRules.Suggest("梁边-主体",0,3,0),"recognized named beam layer");
        Req(!BeamWidthDeskRules.Suggest("BEAM-TEXT",0,4,0),"annotation construction strokes not suggested as edges");
        Req(!BeamWidthDeskRules.Suggest("0",3,10,0),"anonymous strokes not guessed as leaders");
        Req(BeamWidthDeskRules.Suggest("0",3,1,1),"native leader recognized on generic layer");
        Req(BeamWidthDeskRules.Suggest("B-COLUMN",4,3,0),"recognizable closed support layers");
        Req(BeamWidthDeskRules.Suggest("标注",1,1,0)&&BeamWidthDeskRules.Suggest("标注",2,1,0),"different annotation roles may share a layer");
        Req(BeamWidthDeskRules.ShowRow(0,"不一致")&&!BeamWidthDeskRules.ShowRow(0,"未测到")&&
            !BeamWidthDeskRules.ShowRow(0,"测点一致")&&!BeamWidthDeskRules.ShowRow(0,"范围待核"),"default shows true mismatches only");
        Req(BeamWidthDeskRules.ShowRow(1,"未测到")&&!BeamWidthDeskRules.ShowRow(1,"不一致"),"unable to measure is a separate category");
        Req(BeamWidthDeskRules.ShowRow(2,"测点一致")&&BeamWidthDeskRules.ShowRow(2,"范围待核")&&
            !BeamWidthDeskRules.ShowRow(2,"未测到"),"a partial match is neither a mismatch nor missing width");
        Req(BeamWidthDeskRules.ShowRow(3,"一致")&&!BeamWidthDeskRules.ShowRow(3,"测点一致"),"full sample match filter omits partial coverage");
        Req(BeamReviewRolePolicy.CanPickLayerFromText(BeamReviewRole.Central,true),"a single-line text may seed a central layer even if the picked text is not a beam label");
        Req(BeamReviewRolePolicy.CanPickLayerFromText(BeamReviewRole.Local,true),"text can seed the separate local annotation role");
        Req(!BeamReviewRolePolicy.CanPickLayerFromText(BeamReviewRole.Central,false) &&
            !BeamReviewRolePolicy.CanPickLayerFromText(BeamReviewRole.Edge,true) &&
            !BeamReviewRolePolicy.CanPickLayerFromText(BeamReviewRole.Leader,true),"text does not relax geometry roles");
        Req(!BeamReviewRolePolicy.AcceptLabel(false,true,false),"choosing a layer using generic text does not change central label parsing");
        int edge=1<<(int)BeamReviewRole.Edge, central=1<<(int)BeamReviewRole.Central,
            leader=1<<(int)BeamReviewRole.Leader, support=1<<(int)BeamReviewRole.Support;
        Req(BeamWidthDeskRules.PreviewSelected(central,central,false),"checked central label is highlighted");
        Req(!BeamWidthDeskRules.PreviewSelected(central,0,false),"unchecking last role removes preview");
        Req(BeamWidthDeskRules.PreviewSelected(edge|support,support,false),"same object stays lit if another qualifying role remains checked");
        Req(!BeamWidthDeskRules.PreviewSelected(leader,edge|leader,false),"shared layer does not present ordinary leader-only strokes as usable");
        Req(BeamWidthDeskRules.PreviewSelected(leader,edge|leader,true),"native leaders retain preview on shared layer");
        return checkedCount;
    }
}

