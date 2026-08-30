using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Assessments;

public sealed record GradeEntryDto(
    string SourceType, Guid SourceId, string Title, DateTime? DateUtc, decimal? Score, decimal MaxScore);

public sealed record StudentGradeSummaryDto(
    Guid StudentId,
    string StudentName,
    int AssignmentsGraded,
    int ExamsGraded,
    decimal? AveragePercent,
    IReadOnlyList<GradeEntryDto> Entries);

public interface IGradeService
{
    Task<StudentGradeSummaryDto> GetStudentSummaryAsync(Guid studentId, CancellationToken ct = default);
}

public sealed class GradeService(
    IRepository<Student> students,
    IRepository<AssignmentSubmission> submissions,
    IRepository<ExamAttempt> attempts) : IGradeService
{
    public async Task<StudentGradeSummaryDto> GetStudentSummaryAsync(Guid studentId, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);

        var assignmentEntries = await submissions.Query()
            .Where(s => s.StudentId == studentId && s.Score != null)
            .Select(s => new GradeEntryDto(
                "Assignment", s.AssignmentId, s.Assignment!.Title,
                s.SubmittedAtUtc, s.Score, s.Assignment.MaxScore))
            .ToListAsync(ct);

        // Retaken quizzes leave several graded attempts per exam; the best one counts.
        var examEntries = (await attempts.Query()
                .Where(a => a.StudentId == studentId && a.Status == AttemptStatus.Graded)
                .Select(a => new GradeEntryDto(
                    "Exam", a.ExamId, a.Exam!.Title,
                    a.SubmittedAtUtc, a.TotalScore, a.Exam.Questions.Sum(q => q.Points)))
                .ToListAsync(ct))
            .GroupBy(e => e.SourceId)
            .Select(g => g.OrderByDescending(e => e.Score ?? 0).ThenByDescending(e => e.DateUtc).First())
            .ToList();

        var entries = assignmentEntries.Concat(examEntries)
            .OrderByDescending(e => e.DateUtc)
            .ToList();

        var percents = entries
            .Where(e => e.Score is not null && e.MaxScore > 0)
            .Select(e => e.Score!.Value / e.MaxScore * 100)
            .ToList();

        return new StudentGradeSummaryDto(
            student.Id, student.FullName,
            assignmentEntries.Count, examEntries.Count,
            percents.Count > 0 ? Math.Round(percents.Average(), 1) : null,
            entries);
    }
}
