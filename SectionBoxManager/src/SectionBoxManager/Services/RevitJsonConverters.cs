using System;
using Autodesk.Revit.DB;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SectionBoxManager.Services
{
    /// <summary>
    /// Serializes <see cref="XYZ"/> as {"X":..,"Y":..,"Z":..}.
    /// Without this, Newtonsoft walks XYZ's other public members and fails to
    /// round-trip (XYZ has no public parameterless constructor).
    /// </summary>
    public class XYZConverter : JsonConverter<XYZ>
    {
        public override void WriteJson(JsonWriter writer, XYZ value, JsonSerializer serializer)
        {
            if (value == null) { writer.WriteNull(); return; }
            writer.WriteStartObject();
            writer.WritePropertyName("X"); writer.WriteValue(value.X);
            writer.WritePropertyName("Y"); writer.WriteValue(value.Y);
            writer.WritePropertyName("Z"); writer.WriteValue(value.Z);
            writer.WriteEndObject();
        }

        public override XYZ ReadJson(
            JsonReader reader, Type objectType, XYZ existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            JObject o = JObject.Load(reader);
            double x = o.Value<double?>("X") ?? 0.0;
            double y = o.Value<double?>("Y") ?? 0.0;
            double z = o.Value<double?>("Z") ?? 0.0;
            return new XYZ(x, y, z);
        }
    }

    /// <summary>
    /// Serializes <see cref="ElementId"/> as its underlying long value.
    /// Revit 2024+ uses <c>long</c> for ElementId.Value.
    /// </summary>
    public class ElementIdConverter : JsonConverter<ElementId>
    {
        public override void WriteJson(JsonWriter writer, ElementId value, JsonSerializer serializer)
        {
            if (value == null) { writer.WriteNull(); return; }
            writer.WriteValue(value.Value);
        }

        public override ElementId ReadJson(
            JsonReader reader, Type objectType, ElementId existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return ElementId.InvalidElementId;
            long raw = Convert.ToInt64(reader.Value);
            return new ElementId(raw);
        }
    }

    /// <summary>
    /// Shared serializer settings used across the addin for anything that
    /// touches Revit types. Add new converters here as the model grows.
    /// </summary>
    internal static class RevitJsonSettings
    {
        public static JsonSerializerSettings Default { get; } = new JsonSerializerSettings
        {
            Formatting = Formatting.None,
            NullValueHandling = NullValueHandling.Ignore,
            Converters = new JsonConverter[]
            {
                new XYZConverter(),
                new ElementIdConverter(),
            }
        };
    }
}
