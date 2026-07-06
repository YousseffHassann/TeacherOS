using TeacherOS.Domain.Common;

namespace TeacherOS.Domain.Ai;

public enum AiGenerationType
{
    Exam = 1,
    Homework = 2,
    Summary = 3,
    ParentMessage = 4,
    Insight = 5
}

public enum AiGenerationStatus
{
    Completed = 1,
    Failed = 2
}

/// <summary>
/// One AI generation: the request inputs and the produced output, kept as history so
/// teachers can revisit and reuse past generations. (The spec's separate
/// AIGenerationRequests/Outputs tables are merged — one row per generation is enough
/// for the MVP and keeps queries trivial.)
/// </summary>
public class AiGeneration : BaseEntity, ITenantOwned
{
    public Guid TenantId { get; set; }
    public Guid RequestedByUserId { get; set; }
    public AiGenerationType Type { get; set; }
    /// <summary>The request DTO serialized as JSON, for reproducibility.</summary>
    public required string InputJson { get; set; }
    public string? OutputText { get; set; }
    public string? ModelName { get; set; }
    public AiGenerationStatus Status { get; set; } = AiGenerationStatus.Completed;
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
