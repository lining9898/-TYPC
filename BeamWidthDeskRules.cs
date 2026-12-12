
using System;
namespace CadDrawingNumber;
internal static class BeamWidthDeskRules
{
    internal static bool Suggest(string name,int role,int count,int nativeLeaders)
    {
        if(count<=0)return false;
        string u=(name??"").ToUpperInvariant();
        switch(role)
        {
            case 0: return u.Contains("梁线") || u.Contains("梁边") ||
                (u.Contains("BEAM") && !u.Contains("TEXT") && !u.Contains("LEAD") && !u.Contains("TAG"));
            case 1:
            case 2: return true;
            case 3: return nativeLeaders>0||u.Contains("引线")||u.Contains("LEAD");
            case 4: return u.Contains("柱")||u.Contains("支座")||u.Contains("墙")||u.Contains("COL")||u.Contains("WALL")||u.Contains("SUP");
            default:return false;
        }
    }

    internal static bool PreviewSelected(int readableRoles, int checkedRoles, bool nativeLeader)
    {
        // Shared edge/leader layer: ordinary strokes may qualify as edges
        // but cannot be previewed as leaders on that same layer.
        if ((checkedRoles & (1 << (int)BeamReviewRole.Edge)) != 0 && !nativeLeader)
            readableRoles &= ~(1 << (int)BeamReviewRole.Leader);
        return (readableRoles & checkedRoles) != 0;
    }

    internal static bool ShowRow(int filter,string status) => filter==4 ||
        (filter==0?status=="不一致":filter==1?status=="未测到"||status=="待核":
         filter==2?status=="范围待核"||status=="测点一致":filter==3&&status=="一致");
}