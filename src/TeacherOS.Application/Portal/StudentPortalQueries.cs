using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Attendance;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;

using TeacherOS.Application.Payments;
using TeacherOS.Application.Students;

namespace TeacherOS.Application.Portal;

public sealed record StudentDashboardDto(
    string StudentName,
    string? StudentNameAr,
    int PendingAssignments,
    int UpcomingExams,
    int PublishedLessons,
    decimal? AverageGradePercent,
    StudentAttendanceSummaryDto Attendance,
    decimal OutstandingBalance,
    string CurrencyCode,
    bool CanPayOnline);

public sealed record MyAssignmentDto(
    Guid Id, string Title, string CourseTitle, string? Instructions,
    DateTime? DueDateUtc, decimal MaxScore,
    string MyStatus, // Missing | Submitted | Late | Graded
    decimal? Score, string? Feedback, string? MyAnswer);

public sealed record MyExamDto(
    Guid Id, string Title, string CourseTitle, int DurationMinutes,
    DateTime? AvailableFromUtc, DateTime? AvailableToUtc,
    int QuestionCount, decimal MaxScore,
    string MyStatus, // NotStarted | InProgress | Submitted | Graded
    decimal? TotalScore,
    string? LessonTitle, decimal PassPercent,
    bool? Passed, // lesson quizzes only; null until an attempt is fully graded
    bool CanRetake, bool CanReview);

public interface IStudentPortalQueries
{
    Task<StudentDashboardDto> GetDashboardAsync(CancellationToken ct = default);
    Task<IReadOnlyList<LessonListItemDto>> GetMyLessonsAsync(CancellationToken ct = default);
    Task<LessonDto> GetMyLessonAsync(Guid lessonId, CancellationToken ct = default);
    Task<IReadOnlyList<MyAssignmentDto>> GetMyAssignmentsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<MyExamDto>> GetMyExamsAsync(CancellationToken ct = default);
    Task<StudentGradeSummaryDto> GetMyGradesAsync(CancellationToken ct = default);
    /// <summary>The signed-in student's own monthly QR entry pass.</summary>
    Task<StudentQrCodeDto> GetMyQrCodeAsync(CancellationToken ct = default);
}

/// <summary>
/// Read side of the student portal. Every query starts from the caller's own student
/// profile and only surfaces published content targeted at groups the student is
/// actively enrolled in — the same rules the write endpoints enforce.
/// </summary>
public sealed class StudentPortalQueries(
    IRepository<Student> students,
    IRepository<GroupStudent> enrollments,
    IRepository<Lesson> lessons,
    IRepository<Assignment> assignments,
    IRepository<AssignmentSubmission> submissions,
    IRepository<Exam> exams,
    IRepository<ExamAttempt> attempts,
    IAttendanceService attendanceService,
    IGradeService gradeService,
    ICurrentUser currentUser,
    IStudentQrCodeService qrCodes,
    IPaymentService payments,
    IPaymobConfigService paymobConfig,
    ILessonGateService lessonGates,
    IClock clock) : IStudentPortalQueries
{
    public async Task<StudentDashboardDto> GetDashboardAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        var myAssignments = await GetMyAssignmentsAsync(ct);
        var myExams = await GetMyExamsAsync(ct);
        var lessonsCount = (await GetMyLessonsAsync(ct)).Count;
        var grades = await gradeService.GetStudentSummaryAsync(student.Id, ct);
        var attendance = await attendanceService.GetStudentSummaryAsync(student.Id, ct);
        var status = await payments.GetStudentStatusAsync(student.Id, ct);
        var canPayOnline = await paymobConfig.IsConfiguredAsync(ct);
        var now = clock.UtcNow;

        return new StudentDashboardDto(
            student.FullName,
            student.FullNameAr,
            myAssignments.Count(a => a.MyStatus == "Missing"),
            myExams.Count(e => e.MyStatus == "NotStarted" && (e.AvailableToUtc is null || e.AvailableToUtc > now)),
            lessonsCount,
            grades.AveragePercent,
            attendance,
            status.Balance,
            "EGP",
            canPayOnline);
    }

    public async Task<IReadOnlyList<LessonListItemDto>> GetMyLessonsAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        if (!student.IsActive) return []; // inactive students see no materials at all

        var (groupIds, courseIds) = await MyScopeAsync(student.Id, ct);
        var paidThrough = await payments.GetPaidThroughUtcAsync(student.Id, ct);

        var query = lessons.Query()
            .Where(l => l.IsPublished)
            .Where(LessonAudience.DeliveredTo(groupIds, courseIds));

        // Payment lapsed: only the lessons from the paid period stay accessible.
        if (paidThrough is { } limit && clock.UtcNow > limit)
            query = query.Where(l => (l.LessonDateUtc ?? l.CreatedAtUtc) <= limit);

        var list = await query
            .OrderByDescending(l => l.LessonDateUtc ?? l.CreatedAtUtc)
            .Select(l => new LessonListItemDto(
                l.Id, l.CourseId, l.Course!.Title, l.GroupId, l.Group!.Name,
                l.Title, l.Topic, l.LessonDateUtc, l.IsPublished, l.Resources.Count,
                l.Sessions.Where(s => groupIds.Contains(s.GroupId)).OrderBy(s => s.SessionDateUtc)
                    .Select(s => new LessonSessionDto(s.Id, s.GroupId, s.Group!.Name, s.SessionDateUtc)).ToList()))
            .ToListAsync(ct);

        // Locked lessons stay listed (the student should see what is coming) but carry the
        // quiz that unlocks them instead of being openable.
        var locked = await lessonGates.GetLockedLessonsAsync(student.Id, ct);
        return list
            .Select(l => locked.TryGetValue(l.Id, out var gate)
                ? l with { IsLocked = true, LockedByExamTitle = gate.ExamTitle }
                : l)
            .ToList();
    }

    public async Task<LessonDto> GetMyLessonAsync(Guid lessonId, CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        if (!student.IsActive)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Your account is inactive — contact your center.",
                "حسابك غير نشط — تواصل مع السنتر."));
        await EnsureLessonNotPaymentLockedAsync(student.Id, lessonId, ct);
        await lessonGates.EnsureNotQuizLockedAsync(student.Id, lessonId, ct);
        var (groupIds, courseIds) = await MyScopeAsync(student.Id, ct);

        var dto = await lessons.Query()
            .Where(l => l.Id == lessonId && l.IsPublished)
            .Where(LessonAudience.DeliveredTo(groupIds, courseIds))
            .Select(l => new LessonDto(
                l.Id, l.CourseId, l.Course!.Title, l.GroupId, l.Group!.Name,
                l.Title, l.Description, l.Summary, l.Topic, l.LessonDateUtc, l.IsPublished,
                l.Resources.OrderBy(r => r.SortOrder).Select(r => new LessonResourceDto(
                    r.Id, r.ResourceType, r.FileName, r.ContentType, r.FileSizeBytes,
                    r.ExternalUrl, r.SortOrder, r.PdfStoredPath != null)).ToList(),
                l.Sessions.Where(s => groupIds.Contains(s.GroupId)).OrderBy(s => s.SessionDateUtc)
                    .Select(s => new LessonSessionDto(s.Id, s.GroupId, s.Group!.Name, s.SessionDateUtc)).ToList()))
            .FirstOrDefaultAsync(ct);
        return dto ?? throw new NotFoundException(nameof(Lesson), lessonId);
    }

    public async Task<IReadOnlyList<MyAssignmentDto>> GetMyAssignmentsAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        var (groupIds, courseIds) = await MyScopeAsync(student.Id, ct);

        var list = await assignments.Query()
            .Where(a => a.Status == AssessmentStatus.Published &&
                (a.GroupId == null ? courseIds.Contains(a.CourseId) : groupIds.Contains(a.GroupId.Value)))
            .OrderByDescending(a => a.DueDateUtc ?? a.CreatedAtUtc)
            .Select(a => new { a.Id, a.Title, CourseTitle = a.Course!.Title, a.Instructions, a.DueDateUtc, a.MaxScore })
            .ToListAsync(ct);

        var mySubmissions = await submissions.Query()
            .Where(s => s.StudentId == student.Id)
            .ToDictionaryAsync(s => s.AssignmentId, ct);

        return list.Select(a =>
        {
            mySubmissions.TryGetValue(a.Id, out var sub);
            var status = sub is null ? "Missing"
                : sub.Score is not null ? "Graded"
                : sub.Status == SubmissionStatus.Late ? "Late"
                : "Submitted";
            return new MyAssignmentDto(
                a.Id, a.Title, a.CourseTitle, a.Instructions, a.DueDateUtc, a.MaxScore,
                status, sub?.Score, sub?.Score is not null ? sub.Feedback : null, sub?.TextAnswer);
        }).ToList();
    }

    public async Task<IReadOnlyList<MyExamDto>> GetMyExamsAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        var (groupIds, courseIds) = await MyScopeAsync(student.Id, ct);

        var list = await exams.Query()
            .Where(e => e.Status == AssessmentStatus.Published &&
                (e.GroupId == null ? courseIds.Contains(e.CourseId) : groupIds.Contains(e.GroupId.Value)))
            .OrderByDescending(e => e.AvailableFromUtc ?? e.CreatedAtUtc)
            .Select(e => new
            {
                e.Id, e.Title, CourseTitle = e.Course!.Title, e.DurationMinutes,
                e.AvailableFromUtc, e.AvailableToUtc,
                QuestionCount = e.Questions.Count, MaxScore = e.Questions.Sum(q => q.Points),
                e.LessonId, LessonTitle = e.Lesson != null ? e.Lesson.Title : null, e.PassPercent
            })
            .ToListAsync(ct);

        var myAttempts = (await attempts.Query()
            .Where(a => a.StudentId == student.Id)
            .OrderByDescending(a => a.StartedAtUtc)
            .ToListAsync(ct))
            .GroupBy(a => a.ExamId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return list.Select(e =>
        {
            myAttempts.TryGetValue(e.Id, out var examAttempts);
            var latest = examAttempts?.FirstOrDefault();
            var gradedScores = examAttempts?
                .Where(a => a.Status == AttemptStatus.Graded)
                .Select(a => a.TotalScore)
                .ToList();
            // Pass/fail exists only for lesson quizzes: they carry the pass mark, may be
            // retaken until passed, and unlock answer review once passed.
            bool? passed = e.LessonId is not null && e.MaxScore > 0 && gradedScores is { Count: > 0 }
                ? gradedScores.Any(s => Exam.IsPassing(e.PassPercent, s, e.MaxScore))
                : null;
            var status = latest is null ? "NotStarted" : latest.Status.ToString();
            var canRetake = latest?.Status == AttemptStatus.Graded && passed == false;
            return new MyExamDto(
                e.Id, e.Title, e.CourseTitle, e.DurationMinutes,
                e.AvailableFromUtc, e.AvailableToUtc, e.QuestionCount, e.MaxScore,
                status, latest?.Status == AttemptStatus.Graded ? latest.TotalScore : null,
                e.LessonTitle, e.PassPercent, passed, canRetake, passed == true);
        }).ToList();
    }

    public async Task<StudentGradeSummaryDto> GetMyGradesAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        return await gradeService.GetStudentSummaryAsync(student.Id, ct);
    }

    public async Task<StudentQrCodeDto> GetMyQrCodeAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        return await qrCodes.GetOrCreateCurrentAsync(student.Id, ct);
    }

    /// <summary>Materials newer than the paid-through moment stay locked until payment.</summary>
    private async Task EnsureLessonNotPaymentLockedAsync(Guid studentId, Guid lessonId, CancellationToken ct)
    {
        var paidThrough = await payments.GetPaidThroughUtcAsync(studentId, ct);
        if (paidThrough is not { } limit || clock.UtcNow <= limit) return;

        var lessonDate = await lessons.Query()
            .Where(l => l.Id == lessonId)
            .Select(l => (DateTime?)(l.LessonDateUtc ?? l.CreatedAtUtc))
            .FirstOrDefaultAsync(ct);
        if (lessonDate is { } date && date > limit)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "This lesson is locked until the fees are settled.",
                "هذا الدرس مقفول حتى سداد المصاريف."));
    }

    private async Task<Student> RequireStudentAsync(CancellationToken ct) =>
        await students.Query().FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
        ?? throw new ForbiddenAccessException(ValidationMessages.L("No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));

    /// <summary>The student's active group ids and the course ids those groups belong to.</summary>
    private async Task<(HashSet<Guid> GroupIds, HashSet<Guid> CourseIds)> MyScopeAsync(Guid studentId, CancellationToken ct)
    {
        var scope = await enrollments.Query()
            .Where(e => e.StudentId == studentId && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.GroupId, e.Group!.CourseId })
            .ToListAsync(ct);
        return (scope.Select(s => s.GroupId).ToHashSet(), scope.Select(s => s.CourseId).ToHashSet());
    }
}
