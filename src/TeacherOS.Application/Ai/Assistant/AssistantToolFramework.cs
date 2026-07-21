using System.Text.Json;

namespace TeacherOS.Application.Ai.Assistant;

/// <summary>
/// One action the assistant can take, wrapping an existing Application service.
/// Tools are registered in DI and collected into the catalog by the dispatcher.
/// </summary>
public interface IAssistantTool
{
    /// <summary>snake_case, stable — persisted in audit rows.</summary>
    string Name { get; }
    /// <summary>Model-facing description: when to use it, what it needs.</summary>
    string Description { get; }
    /// <summary>JSON Schema object for the arguments.</summary>
    string ParametersJsonSchema { get; }
    /// <summary>Consequential tools pause the loop until the teacher approves.</summary>
    bool RequiresConfirmation => false;

    /// <summary>Short human summary of what this call WOULD do (confirmation dialog text).</summary>
    string Summarize(JsonElement args);

    Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct);
}

/// <summary>
/// The result fed back to the model plus display metadata for the chat UI.
/// EntityRoute lets the action chip deep-link to what was created (e.g. "/exams/{id}/edit").
/// </summary>
public sealed record AssistantToolOutcome(string ResultJson, string Summary, string? EntityRoute = null);

/// <summary>Shared JSON helpers for tool implementations.</summary>
public static class AssistantJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Serialize a tool result, truncated so one verbose result can't blow the context.</summary>
    public static string Result(object value, int maxChars = 6000)
    {
        var json = JsonSerializer.Serialize(value, Options);
        return json.Length <= maxChars
            ? json
            : JsonSerializer.Serialize(new
            {
                truncated = true,
                note = $"Result truncated to {maxChars} characters.",
                partial = json[..maxChars],
            }, Options);
    }

    public static string? GetString(JsonElement args, string name) =>
        args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static string RequireString(JsonElement args, string name) =>
        GetString(args, name) ?? throw new ArgumentException($"Missing required argument '{name}'.");

    public static Guid RequireGuid(JsonElement args, string name) =>
        Guid.TryParse(GetString(args, name), out var id)
            ? id
            : throw new ArgumentException($"Argument '{name}' must be a valid id (uuid). Look it up with a list/search tool first.");

    public static Guid? GetGuid(JsonElement args, string name) =>
        Guid.TryParse(GetString(args, name), out var id) ? id : null;

    /// <summary>Models routinely send 10.0 for integer params — accept and round.</summary>
    public static int? GetInt(JsonElement args, string name) =>
        args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.TryGetInt32(out var i) ? i : (int)Math.Round(v.GetDouble())
            : null;

    public static decimal? GetDecimal(JsonElement args, string name) =>
        args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;

    public static bool? GetBool(JsonElement args, string name) =>
        args.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : null;

    public static DateTime? GetUtcDate(JsonElement args, string name)
    {
        var raw = GetString(args, name);
        return DateTime.TryParse(raw, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var dt)
            ? dt
            : null;
    }

    public static IReadOnlyList<Guid> RequireGuidList(JsonElement args, string name)
    {
        if (!args.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array)
            throw new ArgumentException($"Missing required argument '{name}' (array of ids).");
        var list = new List<Guid>();
        foreach (var item in v.EnumerateArray())
            if (Guid.TryParse(item.GetString(), out var id)) list.Add(id);
        return list.Count > 0
            ? list
            : throw new ArgumentException($"Argument '{name}' must contain at least one valid id.");
    }
}
