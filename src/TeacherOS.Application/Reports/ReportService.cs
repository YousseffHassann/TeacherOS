using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Attendance;

namespace TeacherOS.Application.Reports;

public sealed record GroupReportDto(
    Guid GroupId,
    string GroupName,
    string CourseTitle,
    int ActiveStudents,
    int SessionCount,
    double AttendanceRate,      // (present+late) / marked records
    double HomeworkCompletionRate, // submissions / (published assignments × students)
    decimal? ExamAveragePercent);

public interface IReportService
{
    Task<IReadOnlyList<GroupReportDto>> GetGroupOverviewAsync(CancellationToken ct = default);
}

public sealed class ReportService(
    IRepository<Group> groups,
    IRepository<GroupStudent> enrollments,
    IRepository<AttendanceRecord> attendanceRecords,
    IRepository<AttendanceSession> sessions,
    IRepository<Assignment> assignments,
    IRepository<AssignmentSubmission> submissions,
    IRepository<ExamAttempt> attempts) : IReportService
{
    public async Task<IReadOnlyList<GroupReportDto>> GetGroupOverviewAsync(CancellationToken ct = default)
    {
        var groupList = await groups.Query()
            .Where(g => g.IsActive)
            .Select(g => new { g.Id, g.Name, CourseTitle = g.Course!.Title, g.CourseId })
            .ToListAsync(ct);

        var reports = new List<GroupReportDto>();
        foreach (var group in groupList)
        {
            var studentIds = await enrollments.Query()
                .Where(e => e.GroupId == group.Id && e.Status == GroupStudentStatus.Active)
                .Select(e => e.StudentId)
                .ToListAsync(ct);

            // The group's own sheets plus lesson sheets its members were marked on; marks count
            // by the group the student attended through (enrollees from outside stay out).
            var sessionCount = await sessions.Query().CountAsync(s => s.GroupId == group.Id ||
                (s.GroupId == null && s.Records.Any(r => r.GroupId == group.Id)), ct);

            var marks = await attendanceRecords.Query()
                .Where(r => r.GroupId == group.Id ||
                    (r.GroupId == null && !r.ViaLessonEnrollment && r.Session!.GroupId == group.Id))
                .GroupBy(r => 1)
                .Select(g2 => new
                {
                    Total = g2.Count(),
                    Attended = g2.Count(r => r.Status == AttendanceStatus.Present || r.Status == AttendanceStatus.Late)
                })
                .FirstOrDefaultAsync(ct);

            var published = await assignments.Query()
                .Where(a => a.Status != AssessmentStatus.Draft &&
                    (a.GroupId == group.Id || (a.GroupId == null && a.CourseId == group.CourseId)))
                .Select(a => a.Id)
                .ToListAsync(ct);
            var submittedCount = published.Count == 0 || studentIds.Count == 0 ? 0
                : await submissions.Query()
                    .CountAsync(s => published.Contains(s.AssignmentId) && studentIds.Contains(s.StudentId), ct);
            var homeworkSlots = published.Count * studentIds.Count;

            // Retaken quizzes leave several graded attempts; count each student's best per exam.
            var examPercents = (await attempts.Query()
                    .Where(a => a.Status == AttemptStatus.Graded &&
                        studentIds.Contains(a.StudentId) &&
                        (a.Exam!.GroupId == group.Id || (a.Exam.GroupId == null && a.Exam.CourseId == group.CourseId)))
                    .Select(a => new { a.ExamId, a.StudentId, Score = a.TotalScore ?? 0, Max = a.Exam!.Questions.Sum(q => q.Points) })
                    .ToListAsync(ct))
                .GroupBy(a => new { a.ExamId, a.StudentId })
                .Select(g => g.OrderByDescending(a => a.Score).First())
                .ToList();

            reports.Add(new GroupReportDto(
                group.Id, group.Name, group.CourseTitle,
                studentIds.Count,
                sessionCount,
                marks is null || marks.Total == 0 ? 0 : Math.Round(marks.Attended * 100.0 / marks.Total, 1),
                homeworkSlots == 0 ? 0 : Math.Round(submittedCount * 100.0 / homeworkSlots, 1),
                examPercents.Count == 0 ? null
                    : Math.Round(examPercents.Where(e => e.Max > 0).Select(e => e.Score / e.Max * 100).DefaultIfEmpty(0).Average(), 1)));
        }

        return reports;
    }
}
