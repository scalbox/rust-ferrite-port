// Ferrite lacks NavMeshObstacle: an empty component with the same fields, which does not carve
// the navmesh. Rebuilt by Convert-PluginToFerrite.ps1.

public sealed class NavMeshObstacle : global::Ferrite.MonoBehaviour
{
    public global::Ferrite.Vector3 center;
    public global::Ferrite.Vector3 size;
    public global::Ferrite.Vector3 velocity;
    public float radius;
    public float height;
    public bool carving;
    public bool carveOnlyStationary;
    public float carvingMoveThreshold;
    public float carvingTimeToStationary;
    public NavMeshObstacleShape shape;
}

public enum NavMeshObstacleShape
{
    Capsule = 0,
    Box = 1
}
