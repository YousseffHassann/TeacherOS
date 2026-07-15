using System.Text.Json;
using System.Text.Json.Serialization;

namespace TeacherOS.Api.Infrastructure;

/// <summary>
/// Serializes every <see cref="DateTime"/> as UTC with the "Z" suffix. All persisted timestamps
/// are UTC by convention, but SQL Server columns drop the kind, so values materialize as
/// <see cref="DateTimeKind.Unspecified"/> and would otherwise be written without an offset —
/// which browsers then misread as local time.
/// </summary>
public sealed class UtcDateTimeConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetDateTime();
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        var utc = value.Kind == DateTimeKind.Local
            ? value.ToUniversalTime()
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        writer.WriteStringValue(utc);
    }
}
