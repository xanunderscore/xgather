using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace xgather.GameData;

[JsonConverter(typeof(NewtypeConverter<BaseId>))]
public readonly record struct BaseId(uint Id)
{
    public static implicit operator BaseId(uint id) => new(id);
    public override string ToString() => Id.ToString();
}

[JsonConverter(typeof(NewtypeConverter<ItemId>))]
public readonly record struct ItemId(uint Id)
{
    public static implicit operator ItemId(uint id) => new(id);
    public override string ToString() => Id.ToString();
}

[JsonConverter(typeof(NewtypeConverter<GroupId>))]
public readonly record struct GroupId(uint Id)
{
    public static implicit operator GroupId(uint id) => new(id);
    public override string ToString() => Id.ToString();
}

[JsonConverter(typeof(NewtypeConverter<LayoutId>))]
public readonly record struct LayoutId(uint Id)
{
    public static implicit operator LayoutId(uint id) => new(id);
    public override string ToString() => Id.ToString();
}

[JsonConverter(typeof(NewtypeConverter<NameId>))]
public readonly record struct NameId(uint Id)
{
    public static implicit operator NameId(uint id) => new(id);
    public override string ToString() => Id.ToString();
}

internal class NewtypeConverter<T> : JsonConverter<T> where T : unmanaged
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => (T)Activator.CreateInstance(typeof(T), JsonSerializer.Deserialize<uint>(ref reader, options))!;

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        unsafe
        {
            var x = stackalloc T[1];
            x[0] = value;
            var y = Unsafe.AsRef<uint>(x);
            writer.WriteNumberValue(y);
        }
    }

    public override T ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var key = reader.GetString();
        if (uint.TryParse(key, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var num))
            return (T)Activator.CreateInstance(typeof(T), num)!;

        throw new JsonException($"Value {key} does not appear to be a valid number");
    }

    public override void WriteAsPropertyName(Utf8JsonWriter writer, [DisallowNull] T value, JsonSerializerOptions options) => writer.WritePropertyName(value.ToString()!);
}
