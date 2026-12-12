namespace CadDrawingNumber;

internal enum BeamReviewRole { Edge, Central, Local, Leader, Support }

internal static class BeamReviewRolePolicy
{
    internal static bool AcceptLabel(bool hasBeamId, bool centralLayer, bool localLayer) =>
        hasBeamId ? centralLayer : localLayer;

    // Unstructured linework on an edge layer cannot also be trusted as an arrow.
    internal static bool AcceptLeader(bool nativeLeader, bool edgeLayer, bool leaderLayer) =>
        leaderLayer && (nativeLeader || !edgeLayer);
}