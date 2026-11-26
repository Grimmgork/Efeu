using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Efeu.Integration.Utils.Serialization;

namespace Efeu.Integration.Json;

public class EfeuValueHashJsonConverter : JsonConverter<EfeuValueHash>
{
    public override EfeuValueHash Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string? str = reader.GetString();
        return str == null ? default : EfeuValueHash.Parse(str);
    }

    public override void Write(Utf8JsonWriter writer, EfeuValueHash value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }
}