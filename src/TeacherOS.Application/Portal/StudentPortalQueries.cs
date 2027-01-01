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
    bool CanPayOnline,
    // The lesson to put front and centre on the home page: the newest one with videos still
    // unwatched, else the newest one the student can open. Null when nothing is open yet.
    LessonListItemDto? ContinueLesson = null);

public sealed record MyAssignmentDto(
    Guid Id, string Title, string CourseTitle, string? Instructions,
    DateTime? DueDateUtc, decimal MaxScore,
    string MyStatus, // Missing | Submitted | Late | Graded
    decimal? Score, string? Feedback, string? MyAnswer,
    // Photos attached to the answer — including ones uploaded but not submitted yet.
    IReadOnlyList<AnswerPhotoDto> MyPhotos);

public sealed record MyExamDto(
    Guid Id, string Title, string CourseTitle, int DurationMinutes,
    DateTime? AvailableFromUtc, DateTime? AvailableToUtc,
    int QuestionCount, decimal MaxScore,
    // TimedOut: started, never submitted, and out of time — closed until the teacher extends the exam.
    string MyStatus, // NotStarted | InProgress | TimedOut | Submitted | Graded
    decimal? TotalScore,
    string? LessonTitle, decimal PassPercent,
    bool? Passed, // lesson quizzes only; null until an attempt is fully graded
    // A failed lesson quiz, or a retake the teacher granted while extending the exam.
    bool CanRetake, bool CanReview,
    // Lesson quizzes only: the quiz stays closed until the lesson's videos are watched.
    Guid? LessonId = null, bool RequiresVideoWatch = false,
    // Set while the exam's still-open window is the only thing holding the answer review back.
    DateTime? ReviewOpensAtUtc = null);

/// <summary>Cheap identity facts for the portal chrome (nav, guards) — no aggregates.</summary>
public sealed record StudentPortalProfileDto(
    string StudentName,
    string? StudentNameAr,
    bool IsOnlineOnly);

public interface IStudentPortalQueries
{
    /// <summary>Who the signed-in student is, for the shell — notably whether they are
    /// online-only (no QR entry pass, so the "My pass" surface is hidden).</summary>
    Task<StudentPortalProfileDto> GetMyProfileAsync(CancellationToken ct = default);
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
    IRepository<LessonResourceWatch> resourceWatches,
    IRepository<Assignment> assignments,
    IRepository<AssignmentSubmission> submissions,
    AnswerPhotoStore answerPhotos,
    IRepository<Exam> exams,
    IRepository<ExamAttempt> attempts,
    IAttendanceService attendanceService,
    IGradeService gradeService,
    ICurrentUser currentUser,
    IStudentQrCodeService qrCodes,
    IPaymentService payments,
    IOnlinePaymentOptions onlinePayments,
    ILessonGateService lessonGates,
    ILessonEntitlements entitlements,
    ISignedImageUrls imageUrls,
    IClock clock) : IStudentPortalQueries
{
    /// <summary>A lesson counts as "new" on the cards for this long after it was created.</summary>
    private static readonly TimeSpan NewBadgeWindow = TimeSpan.FromDays(7);

    public async Task<StudentPortalProfileDto> GetMyProfileAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        return new StudentPortalProfileDto(student.FullName, student.FullNameAr, student.IsOnlineOnly);
    }

    public async Task<StudentDashboardDto> GetDashboardAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        var myAssignments = await GetMyAssignmentsAsync(ct);
        var myExams = await GetMyExamsAsync(ct);
        var myLessons = await GetMyLessonsAsync(ct);
        // Locked lessons never lead the home page: "continue" must be something they can open.
        var open = myLessons.Where(l => !l.IsLocked).ToList();
        var continueLesson = open.FirstOrDefault(l => l.VideoCount > 0 && l.WatchedVideoCount < l.VideoCount)
            ?? open.FirstOrDefault();
        var grades = await gradeService.GetStudentSummaryAsync(student.Id, ct);
        var attendance = await attendanceService.GetStudentSummaryAsync(student.Id, ct);
        var status = await payments.GetStudentStatusAsync(student.Id, ct);
        var canPayOnline = await onlinePayments.IsConfiguredAsync(ct);
        var now = clock.UtcNow;

        return new StudentDashboardDto(
            student.FullName,
            student.FullNameAr,
            myAssignments.Count(a => a.MyStatus == "Missing"),
            myExams.Count(e => e.MyStatus == "NotStarted" && (e.AvailableToUtc is null || e.AvailableToUtc > now)),
            myLessons.Count,
            grades.AveragePercent,
            attendance,
            status.Balance,
            "EGP",
            canPayOnline,
            continueLesson);
    }

    public async Task<IReadOnlyList<LessonListItemDto>> GetMyLessonsAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        if (!student.IsActive) return []; // inactive students see no materials at all

        var scope = await entitlements.ScopeOfAsync(student.Id, ct);
        IReadOnlyCollection<Guid> groupIds = scope.GroupIds;
        IReadOnlyCollection<Guid> ownedIds = scope.OwnedLessonIds;
        var paidThrough = await payments.GetPaidThroughUtcAsync(student.Id, ct);
        var paymentLimit = paidThrough is { } pt && clock.UtcNow > pt ? pt : (DateTime?)null;

        // Everything they can open, plus their courses' purchase-only lessons as cards to buy.
        var query = lessons.Query()
            .Where(l => l.IsPublished)
            .Where(LessonAudience.VisibleTo(scope));

        // Payment lapsed (or never made): the full list stays, with the unpaid lessons
        // rendered as payment-locked cards, so the student sees what a payment unlocks.
        // A lesson they enrolled in on their own is paid for already, and a purchase-only
        // lesson is unlocked by buying it, not by tuition.
        var paymentLocked = new HashSet<Guid>();
        if (paymentLimit is { } cutoff)
            paymentLocked = (await query
                .Where(l => (l.LessonDateUtc ?? l.CreatedAtUtc) > cutoff &&
                    l.AccessMode != LessonAccessMode.PurchaseOnly && !ownedIds.Contains(l.Id))
                .Select(l => l.Id)
                .ToListAsync(ct)).ToHashSet();

        // The poster path never leaves the server: it is projected only to sign the image URL.
        var newSince = clock.UtcNow - NewBadgeWindow;
        var rows = await query
            .OrderByDescending(l => l.LessonDateUtc ?? l.CreatedAtUtc)
            .Select(l => new
            {
                Item = new LessonListItemDto(
                    l.Id, l.CourseId, l.Course!.Title, l.GroupId, l.Group!.Name,
                    l.Title, l.Topic, l.LessonDateUtc, l.IsPublished, l.Resources.Count,
                    l.Sessions.Where(s => groupIds.Contains(s.GroupId)).OrderBy(s => s.SessionDateUtc)
                        .Select(s => new LessonSessionDto(s.Id, s.GroupId, s.Group!.Name, s.SessionDateUtc)).ToList(),
                    false, null,
                    l.Resources.Count(r => r.ResourceType == LessonResourceType.Video)),
                l.PosterStoragePath,
                l.CreatedAtUtc,
                l.AccessMode,
                l.Price,
                l.OnlinePrice
            })
            .ToListAsync(ct);
        var list = rows.Select(x => x.Item with
        {
            HasPoster = x.PosterStoragePath != null,
            PosterUrl = imageUrls.LessonPoster(x.Item.Id, x.PosterStoragePath),
            IsNew = x.CreatedAtUtc >= newSince,
            IsOwned = scope.Owned.ContainsKey(x.Item.Id),
            AccessExpiresAtUtc = scope.Owned.GetValueOrDefault(x.Item.Id),
            Price = x.AccessMode == LessonAccessMode.Groups ? null
                : student.IsOnlineOnly && x.OnlinePrice is not null ? x.OnlinePrice : x.Price
        }).ToList();
        var purchaseLocked = rows
            .Where(x => x.AccessMode == LessonAccessMode.PurchaseOnly && !scope.Owned.ContainsKey(x.Item.Id))
            .Select(x => x.Item.Id)
            .ToHashSet();

        var lessonIds = list.Select(l => l.Id).ToList();
        var watchedByLesson = await resourceWatches.Query()
            .Where(w => w.StudentId == student.Id && w.CompletedAtUtc != null &&
                w.Resource!.ResourceType == LessonResourceType.Video &&
                lessonIds.Contains(w.Resource!.LessonId))
            .GroupBy(w => w.Resource!.LessonId)
            .Select(g => new { LessonId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.LessonId, x => x.Count, ct);

        // Locked lessons stay listed (the student should see what is coming) but carry the
        // quiz that unlocks them instead of being openable.
        var locked = await lessonGates.GetLockedLessonsAsync(student.Id, ct);
        return list
            .Select(l =>
            {
                var watched = watchedByLesson.GetValueOrDefault(l.Id);
                // Bought lessons are open: no tuition window or progression gate applies.
                if (l.IsOwned) return l with { WatchedVideoCount = watched };
                if (purchaseLocked.Contains(l.Id))
                    return l with { IsLocked = true, LockKind = "Purchase", WatchedVideoCount = watched };
                // Payment wins over progression gates: no amount of watching opens it.
                if (paymentLocked.Contains(l.Id))
                    return l with { IsLocked = true, LockKind = "Payment", WatchedVideoCount = watched };
                locked.TryGetValue(l.Id, out var gate);
                return l with
                {
                    IsLocked = gate is not null,
                    LockedByExamTitle = gate?.ExamTitle,
                    LockKind = gate?.Kind.ToString(),
                    LockedByLessonId = gate?.GateLessonId,
                    LockedByLessonTitle = gate?.GateLessonTitle,
                    WatchedVideoCount = watched
                };
            })
            .ToList();
    }

    public async Task<LessonDto> GetMyLessonAsync(Guid lessonId, CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        if (!student.IsActive)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "Your account is inactive — contact your center.",
                "حسابك غير نشط — تواصل مع السنتر."));

        var lesson = await lessons.Query()
            .Include(l => l.Sessions)
            .FirstOrDefaultAsync(l => l.Id == lessonId && l.IsPublished, ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);
        // Owners, or group members past the tuition window, progression gates and membership.
        await entitlements.EnsureStudentCanOpenAsync(lesson, student.Id, ct);
        var (groupIds, _) = await MyScopeAsync(student.Id, ct);

        var row = await lessons.Query()
            .Where(l => l.Id == lessonId)
            .Select(l => new
            {
                Dto = new LessonDto(
                    l.Id, l.CourseId, l.Course!.Title, l.GroupId, l.Group!.Name,
                    l.Title, l.Description, l.Summary, l.Topic, l.LessonDateUtc, l.IsPublished,
                    l.Resources.OrderBy(r => r.SortOrder).Select(r => new LessonResourceDto(
                        r.Id, r.ResourceType, r.FileName, r.ContentType, r.FileSizeBytes,
                        r.ExternalUrl, r.SortOrder, r.PdfStoredPath != null, null, r.MaxViews)).ToList(),
                    l.Sessions.Where(s => groupIds.Contains(s.GroupId)).OrderBy(s => s.SessionDateUtc)
                        .Select(s => new LessonSessionDto(s.Id, s.GroupId, s.Group!.Name, s.SessionDateUtc)).ToList()),
                l.PosterStoragePath
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);
        var dto = row.Dto with
        {
            HasPoster = row.PosterStoragePath != null,
            PosterUrl = imageUrls.LessonPoster(row.Dto.Id, row.PosterStoragePath)
        };
        return await WithMyWatchesAsync(dto, student.Id, ct);
    }

    /// <summary>Attaches the student's own watch progress to the lesson's video resources.</summary>
    private async Task<LessonDto> WithMyWatchesAsync(LessonDto dto, Guid studentId, CancellationToken ct)
    {
        var videoIds = dto.Resources
            .Where(r => r.ResourceType == LessonResourceType.Video)
            .Select(r => r.Id)
            .ToList();
        if (videoIds.Count == 0) return dto;

        var myWatches = await resourceWatches.Query()
            .Where(w => w.StudentId == studentId && videoIds.Contains(w.LessonResourceId))
            .ToListAsync(ct);
        if (myWatches.Count == 0) return dto;

        var map = myWatches.ToDictionary(w => w.LessonResourceId, LessonWatchService.ToDto);
        return dto with
        {
            Resources = dto.Resources
                .Select(r => map.TryGetValue(r.Id, out var watch) ? r with { Watch = watch } : r)
                .ToList()
        };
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
        var myPhotos = await answerPhotos.ForStudentHomeworkAsync(student.Id, ct);

        return list.Select(a =>
        {
            mySubmissions.TryGetValue(a.Id, out var sub);
            var status = sub is null ? "Missing"
                : sub.Score is not null ? "Graded"
                : sub.Status == SubmissionStatus.Late ? "Late"
                : "Submitted";
            return new MyAssignmentDto(
                a.Id, a.Title, a.CourseTitle, a.Instructions, a.DueDateUtc, a.MaxScore,
                status, sub?.Score, sub?.Score is not null ? sub.Feedback : null, sub?.TextAnswer,
                myPhotos[a.Id].ToList());
        }).ToList();
    }

    public async Task<IReadOnlyList<MyExamDto>> GetMyExamsAsync(CancellationToken ct = default)
    {
        var student = await RequireStudentAsync(ct);
        var scope = await entitlements.ScopeOfAsync(student.Id, ct);
        IReadOnlyCollection<Guid> groupIds = scope.GroupIds;
        IReadOnlyCollection<Guid> courseIds = scope.CourseIds;
        IReadOnlyCollection<Guid> ownedIds = scope.OwnedLessonIds;

        // A lesson quiz goes with its lesson: an owned lesson brings its quiz, and a
        // purchase-only lesson's quiz stays hidden from group members who did not buy it.
        var list = await exams.Query()
            .Where(e => e.Status == AssessmentStatus.Published &&
                ((e.LessonId != null && ownedIds.Contains(e.LessonId.Value)) ||
                 ((e.GroupId == null ? courseIds.Contains(e.CourseId) : groupIds.Contains(e.GroupId.Value)) &&
                  (e.Lesson == null || e.Lesson.AccessMode != LessonAccessMode.PurchaseOnly))))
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

        // Lesson quizzes stay closed until the lesson's videos are watched.
        var quizLessonIds = list.Where(e => e.LessonId != null).Select(e => e.LessonId!.Value).Distinct().ToList();
        var unwatched = (await lessonGates.GetLessonsWithUnwatchedVideosAsync(student.Id, quizLessonIds, ct)).ToHashSet();

        var now = clock.UtcNow;
        return list.Select(e =>
        {
            myAttempts.TryGetValue(e.Id, out var examAttempts);
            var latest = examAttempts?.FirstOrDefault();
            var gradedScores = examAttempts?
                .Where(a => a.Status == AttemptStatus.Graded)
                .Select(a => a.TotalScore)
                .ToList();
            // Pass/fail exists only for lesson quizzes: they carry the pass mark, may be
            // retaken until passed, and keep answer review closed until passed.
            bool? passed = e.LessonId is not null && e.MaxScore > 0 && gradedScores is { Count: > 0 }
                ? gradedScores.Any(s => Exam.IsPassing(e.PassPercent, s, e.MaxScore))
                : null;
            // Same rules as ExamAttemptService.StartAsync, so "Resume" / "Retake" only show
            // where they lead somewhere: an attempt that ran out unsubmitted is closed for good
            // unless the teacher has extended the exam since.
            var status = latest is null ? "NotStarted"
                : !latest.IsReopened && latest.HasTimedOut(e.DurationMinutes, e.AvailableToUtc, now) ? "TimedOut"
                : latest.Status.ToString();
            var canRetake = latest is { Status: not AttemptStatus.InProgress } &&
                (latest.IsReopened || (latest.Status == AttemptStatus.Graded && passed == false));
            var reviewable = Exam.ReviewableAttempt(e.LessonId, e.PassPercent, e.MaxScore, examAttempts ?? []) is not null;
            var sealedUntil = reviewable ? Exam.AnswersSealedUntil(e.AvailableToUtc, now) : null;
            return new MyExamDto(
                e.Id, e.Title, e.CourseTitle, e.DurationMinutes,
                e.AvailableFromUtc, e.AvailableToUtc, e.QuestionCount, e.MaxScore,
                status, latest?.Status == AttemptStatus.Graded ? latest.TotalScore : null,
                e.LessonTitle, e.PassPercent, passed, canRetake, reviewable && sealedUntil is null,
                e.LessonId, e.LessonId is { } quizLesson && unwatched.Contains(quizLesson),
                sealedUntil);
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
