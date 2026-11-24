namespace xgather.GameData;

public record struct GatheringPointBase(
    uint Row,
    uint Zone,
    string Label,
    List<BaseId> Nodes,
    List<ItemId> Items,
    GatherClass Class,
    Vector2 WorldPos,
    float Radius,
    bool IsValid
)
{
    public readonly bool ContainsPoint(Vector2 point) => (point - WorldPos).LengthSquared() < Radius * Radius * 1.1f;
}

public record struct NodeLocation(
    BaseId BaseId,
    Vector3 Node,
    Vector3? Floor = null
)
{
    public override readonly int GetHashCode() => ((int)Node.X, (int)Node.Y, (int)Node.Z).GetHashCode();
}

public record struct IslandGatherPoint(
    uint NameId,
    string Name,
    uint LayoutId,
    Vector3 Position
);
