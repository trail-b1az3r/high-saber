using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Parser.Json
{
    // Reads an int that may have been written as a float, like "1.12459776E+09" (ChroMapper saves light random seeds that way)
    internal class LenientIntConverter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TryGetInt32(out var value)) return value;
            var d = reader.GetDouble();
            if (d >= int.MaxValue) return int.MaxValue;
            if (d <= int.MinValue) return int.MinValue;
            return (int)Math.Round(d);
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options)
        {
            writer.WriteNumberValue(value);
        }
    }
}
