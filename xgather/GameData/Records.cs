using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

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

[JsonConverter(typeof(KeyConverter))]
public record struct NodeKey(BaseId BaseId, int X, int Y, int Z) : IEquatable<NodeKey>
{
    public NodeKey(BaseId b, Vector3 v) : this(b, (int)v.X, (int)v.Y, (int)v.Z) { }

    public readonly bool Equals(NodeKey other) => GetHashCode() == other.GetHashCode();

    public override readonly int GetHashCode() => (BaseId, X, Y, Z).GetHashCode();
}

internal class KeyConverter : JsonConverter<NodeKey>
{
    public override NodeKey Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var key = reader.GetString() ?? throw new JsonException("Expected string value");
        var parts = key.Split(' ');
        if (parts.Length != 4)
            throw new JsonException("Expected space-separated key");

        if (uint.TryParse(parts[0], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var baseId))
        {
            if (int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var x))
                if (int.TryParse(parts[2], System.Globalization.CultureInfo.InvariantCulture, out var y))
                    if (int.TryParse(parts[3], System.Globalization.CultureInfo.InvariantCulture, out var z))
                        return new(baseId, x, y, z);
        }

        throw new JsonException("Malformed key");
    }

    public override void Write(Utf8JsonWriter writer, NodeKey value, JsonSerializerOptions options)
    {
        writer.WriteStringValue($"{value.BaseId:X} {value.X} {value.Y} {value.Z}");
    }

    public override NodeKey ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => Read(ref reader, typeToConvert, options);
    public override void WriteAsPropertyName(Utf8JsonWriter writer, [DisallowNull] NodeKey value, JsonSerializerOptions options) => writer.WritePropertyName($"{value.BaseId:X} {value.X} {value.Y} {value.Z}");
}

public record struct NodePosition(Vector3 World, Vector3? Floor);

public record struct IslandGatherPoint(
    uint NameId,
    string Name,
    uint LayoutId,
    Vector3 Position
);
