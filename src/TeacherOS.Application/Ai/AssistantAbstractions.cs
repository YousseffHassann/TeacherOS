using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Attendance;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Ai;

public sealed record AssistantAskRequest(string Message);

public sealed record AssistantReplyDto(string Text, string ModelName);

/// <summary>
/// The conversational teacher copilot. Unlike <see cref="IAiCompletionProvider"/> (single-shot
/// drafts), the assistant runs an agent loop: the model calls <see cref="IAssistantTools"/> to
/// look up real data before answering. Implemented in Infrastructure over the agent runtime.
/// </summary>
public interface IAssistantAgent
{
    /// <summary>False when no API key is configured — the feature is hidden, not stubbed.</summary>
    bool IsAvailable { get; }
    Task<AssistantReplyDto> AskAsync(string message, CancellationToken ct = default);
}

/// <summary>
/// The operations the assistant model may invoke as tools. Every method is tenant-safe by
/// construction: repositories apply tenant global query filters, so the model can only ever
/// see the calling teacher's own students. Results are prose (not JSON) — they go straight
/// into the model's context. "Not found" is returned as text so the model can recover.
/// </summary>
public interface IAssistantTools
{
    Task<string> FindStudentsAsync(string name, CancellationToken ct = default);
    Task<string> GetStudentSummaryAsync(string studentId, CancellationToken ct = default);
}

public sealed class AssistantTools(
    IRepository<Student> students,
    IAttendanceService attendanceService,
    IGradeService gradeService,
    IPaymentService paymentService) : IAssistantTools
{
    public async Task<string> FindStudentsAsync(string name, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Provide part of the student's name to search for.";

        var term = name.Trim();
        var matches = await students.Query()
            .Where(s => s.FullName.Contains(term))
            .OrderBy(s => s.FullName)
            .Take(5)
            .Select(s => new { s.Id, s.FullName, s.GradeLevel })
            .ToListAsync(ct);

        return matches.Count == 0
            ? $"No students matching \"{term}\" — ask the teacher to check the spelling."
            : string.Join("\n", matches.Select(m =>
                $"- {m.FullName} ({m.GradeLevel ?? "grade unknown"}) — id: {m.Id}"));
    }

    public async Task<string> GetStudentSummaryAsync(string studentId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(studentId, out var id))
            return "Invalid student id — pass the exact id returned by find_students.";

        var student = await students.GetByIdAsync(id, ct);
        if (student is null)
            return "No student with that id — use find_students to get a valid id.";

        var attendance = await attendanceService.GetStudentSummaryAsync(id, ct);
        var grades = await gradeService.GetStudentSummaryAsync(id, ct);
        var payments = await paymentService.GetStudentStatusAsync(id, ct);

        var recentGrades = string.Join("; ", grades.Entries.Take(4)
            .Select(e => $"{e.Title}: {e.Score}/{e.MaxScore}"));

        return $"""
            - Name: {student.FullName}, {student.GradeLevel ?? "grade unknown"}
            - Attendance: {attendance.Present} present, {attendance.Absent} absent, {attendance.Late} late of {attendance.TotalSessions} sessions ({attendance.AttendanceRate}% rate)
            - Grades: average {(grades.AveragePercent is { } avg ? $"{avg}%" : "n/a")} across {grades.Entries.Count} graded items. Recent: {(recentGrades.Length > 0 ? recentGrades : "none")}
            - Payments: {payments.Status}{(payments.Balance > 0 ? $", outstanding balance {payments.Balance:0.##}" : "")}
            """;
    }
}
