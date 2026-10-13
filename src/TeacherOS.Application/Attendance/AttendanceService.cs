using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Notifications;
using TeacherOS.Application.Payments;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Lessons;

namespace TeacherOS.Application.Attendance;

public sealed record CreateAttendanceSessionRequest(Guid GroupId, DateTime? SessionDateUtc, string? Notes, Guid? LessonId);

public sealed record AttendanceSessionDto(
    Guid Id, Guid GroupId, string GroupName, string CourseTitle,
    DateTime SessionDateUtc, string? Notes, int PresentCount, int TotalMarked);

public sealed record MarkRecordItem(Guid StudentId, AttendanceStatus Status, string? Note);
public sealed record MarkRecordsRequest(IReadOnlyList<MarkRecordItem> Records);

/// <summary>Roster row for the take-attendance screen: every active student + current mark.</summary>
public sealed record SessionRosterEntry(
    Guid StudentId, string FullName, string? FullNameAr, string? GradeLevel,
    AttendanceStatus? Status, string? Note, CheckinMethod? Method);

public sealed record SessionDetailDto(
    AttendanceSessionDto Session,
    IReadOnlyList<SessionRosterEntry> Roster,
    IReadOnlyList<WhatsAppContactDto>? WhatsAppContacts = null);

public sealed record QrSessionCheckinRequest(string Token);
public sealed record ExternalCodeCheckinRequest(string ExternalCode);
public sealed record QrSessionCheckinResult(bool IsValid, string? Reason, Guid? StudentId, string? StudentName, string? StudentNameAr, bool Marked);

public sealed record StudentAttendanceSummaryDto(
    int TotalSessions, int Present, int Absent, int Late, int Excused, double AttendanceRate);

public interface IAttendanceService
{
    Task<AttendanceSessionDto> CreateSessionAsync(CreateAttendanceSessionRequest request, CancellationToken ct = default);
    Task<PagedResult<AttendanceSessionDto>> GetSessionsAsync(int page, int pageSize, Guid? groupId, CancellationToken ct = default);
    Task<SessionDetailDto> GetSessionAsync(Guid sessionId, CancellationToken ct = default);
    Task<SessionDetailDto> MarkRecordsAsync(Guid sessionId, MarkRecordsRequest request, CancellationToken ct = default);
    Task<QrSessionCheckinResult> QrCheckinAsync(Guid sessionId, string qrToken, CancellationToken ct = default);
    Task<QrSessionCheckinResult> ExternalCodeCheckinAsync(Guid sessionId, string externalCode, CancellationToken ct = default);
    Task<StudentAttendanceSummaryDto> GetStudentSummaryAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>
    /// Marks the students who followed a lesson's live broadcast as present, each on the
    /// sheet of their own group, and credits the lesson's videos as watched — the same
    /// outcome as sitting the class. Joins the lesson's attendance session of that day when
    /// one exists (a class held in the room and online at once shares one sheet), else opens
    /// one. Never overwrites a mark that already counts as attended. Returns the students
    /// newly marked. <paramref name="lesson"/> must have its Sessions loaded.
    /// </summary>
    Task<IReadOnlyCollection<Guid>> RecordOnlineAttendanceAsync(
        Lesson lesson, DateTime sessionDateUtc, IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default);
}

public sealed class AttendanceService(
    IRepository<AttendanceSession> sessions,
    IRepository<AttendanceRecord> records,
    IRepository<Group> groups,
    IRepository<GroupStudent> enrollments,
    IUnitOfWork unitOfWork,
    IStudentQrCodeService qrCodeService,
    INotificationService notificationService,
    IPaymentService payments,
    ILessonWatchService lessonWatch,
    ICurrentUser currentUser,
    IClock clock,
    WhatsAppContactsBuilder whatsAppContacts,
    IValidator<CreateAttendanceSessionRequest> createValidator) : IAttendanceService
{
    public async Task<AttendanceSessionDto> CreateSessionAsync(CreateAttendanceSessionRequest request, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);

        var group = await groups.GetByIdAsync(request.GroupId, ct)
            ?? throw new NotFoundException(nameof(Group), request.GroupId);

        var session = new AttendanceSession
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            GroupId = group.Id,
            LessonId = request.LessonId,
            SessionDateUtc = request.SessionDateUtc ?? clock.UtcNow,
            Notes = request.Notes
        };
        await sessions.AddAsync(session, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return (await GetSessionAsync(session.Id, ct)).Session;
    }

    public async Task<PagedResult<AttendanceSessionDto>> GetSessionsAsync(
        int page, int pageSize, Guid? groupId, CancellationToken ct = default)
    {
        var query = sessions.Query();
        if (groupId is not null) query = query.Where(s => s.GroupId == groupId);

        return await query
            .OrderByDescending(s => s.SessionDateUtc)
            .Select(s => new AttendanceSessionDto(
                s.Id, s.GroupId, s.Group!.Name, s.Group.Course!.Title,
                s.SessionDateUtc, s.Notes,
                s.Records.Count(r => r.Status == AttendanceStatus.Present || r.Status == AttendanceStatus.Late),
                s.Records.Count))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<SessionDetailDto> GetSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        var session = await sessions.Query()
            .Where(s => s.Id == sessionId)
            .Select(s => new AttendanceSessionDto(
                s.Id, s.GroupId, s.Group!.Name, s.Group.Course!.Title,
                s.SessionDateUtc, s.Notes,
                s.Records.Count(r => r.Status == AttendanceStatus.Present || r.Status == AttendanceStatus.Late),
                s.Records.Count))
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(AttendanceSession), sessionId);

        // Full active roster merged with any existing marks: optimized for fast entry.
        // Online-only students follow the group remotely and never appear on the sheet —
        // listing them would only accrue "absent" marks and parent alerts.
        var roster = await enrollments.Query()
            .Where(e => e.GroupId == session.GroupId && e.Status == GroupStudentStatus.Active
                        && !e.Student!.IsOnlineOnly)
            .OrderBy(e => e.Student!.FirstName).ThenBy(e => e.Student!.LastName)
            .Select(e => new SessionRosterEntry(
                e.StudentId,
                e.Student!.FirstName + " " + e.Student.LastName,
                e.Student.FirstNameAr + " " + e.Student.LastNameAr,
                e.Student.GradeLevel,
                null, null, null))
            .ToListAsync(ct);

        var marks = await records.Query()
            .Where(r => r.AttendanceSessionId == sessionId)
            .ToDictionaryAsync(r => r.StudentId, ct);

        var merged = roster
            .Select(entry => marks.TryGetValue(entry.StudentId, out var record)
                ? entry with { Status = record.Status, Note = record.Note, Method = record.Method }
                : entry)
            .ToList();

        return new SessionDetailDto(session, merged);
    }

    /// <summary>Bulk upsert: one call marks the whole class. Existing marks are overwritten.</summary>
    public async Task<SessionDetailDto> MarkRecordsAsync(Guid sessionId, MarkRecordsRequest request, CancellationToken ct = default)
    {
        var session = await sessions.GetByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(nameof(AttendanceSession), sessionId);

        var enrolledIds = await enrollments.Query()
            .Where(e => e.GroupId == session.GroupId && e.Status == GroupStudentStatus.Active)
            .Select(e => e.StudentId)
            .ToHashSetAsync(ct);

        var invalid = request.Records.FirstOrDefault(r => !enrolledIds.Contains(r.StudentId));
        if (invalid is not null)
            throw new NotFoundException("Enrolled student", invalid.StudentId);

        var existing = await records.Query()
            .Where(r => r.AttendanceSessionId == sessionId)
            .ToDictionaryAsync(r => r.StudentId, ct);

        var newlyAbsent = new List<Guid>();
        var newlyAttended = new List<Guid>();
        foreach (var item in request.Records)
        {
            if (existing.TryGetValue(item.StudentId, out var record))
            {
                if (item.Status == AttendanceStatus.Absent && record.Status != AttendanceStatus.Absent)
                    newlyAbsent.Add(item.StudentId);
                if (IsAttended(item.Status) && !IsAttended(record.Status))
                    newlyAttended.Add(item.StudentId);
                record.Status = item.Status;
                record.Note = item.Note;
                record.Method = CheckinMethod.Manual;
                record.RecordedAtUtc = clock.UtcNow;
            }
            else
            {
                if (item.Status == AttendanceStatus.Absent)
                    newlyAbsent.Add(item.StudentId);
                if (IsAttended(item.Status))
                    newlyAttended.Add(item.StudentId);
                await records.AddAsync(new AttendanceRecord
                {
                    AttendanceSessionId = sessionId,
                    StudentId = item.StudentId,
                    Status = item.Status,
                    Note = item.Note,
                    Method = CheckinMethod.Manual,
                    RecordedAtUtc = clock.UtcNow
                }, ct);
            }
        }

        await unitOfWork.SaveChangesAsync(ct);

        // A student marked present sat the lesson live, so a lesson-linked session credits
        // its videos as watched — the watch requirement exists for students following the
        // recording online. Only transitions credit; re-saving the sheet re-marks nothing.
        if (session.LessonId is { } lessonId && newlyAttended.Count > 0)
            await lessonWatch.MarkLessonWatchedAsync(lessonId, newlyAttended, ct);

        // Alert parents only on transitions into Absent — re-saving the sheet doesn't spam.
        foreach (var studentId in newlyAbsent)
            await notificationService.NotifyAbsenceAsync(studentId, session.SessionDateUtc, ct);

        var detail = await GetSessionAsync(sessionId, ct);
        if (newlyAbsent.Count == 0) return detail;

        // Tap-to-send WhatsApp list for the parents of newly absent students, one
        // personalized message per student, in the teacher's UI language.
        var contacts = new List<WhatsAppContactDto>();
        foreach (var studentId in newlyAbsent)
        {
            var name = detail.Roster.FirstOrDefault(r => r.StudentId == studentId)?.FullName ?? "";
            var message = ValidationMessages.L(
                $"{name} was marked absent from the session on {session.SessionDateUtc:yyyy-MM-dd}.",
                $"تغيّب {name} عن حصة يوم {session.SessionDateUtc:yyyy-MM-dd}.");
            contacts.AddRange(await whatsAppContacts.ForParentsAsync([studentId], message, ct));
        }
        return detail with { WhatsAppContacts = contacts };
    }

    /// <summary>Scan a monthly student QR pass and mark the student present in this session.</summary>
    public async Task<QrSessionCheckinResult> QrCheckinAsync(Guid sessionId, string qrToken, CancellationToken ct = default)
    {
        var session = await sessions.GetByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(nameof(AttendanceSession), sessionId);

        var scan = await qrCodeService.ValidateTokenAsync(qrToken, ct);
        if (!scan.IsValid || scan.StudentId is null)
            return new QrSessionCheckinResult(false, scan.Reason, null, null, null, false);

        var enrolled = await enrollments.Query().AnyAsync(e =>
            e.GroupId == session.GroupId &&
            e.StudentId == scan.StudentId &&
            e.Status == GroupStudentStatus.Active, ct);
        if (!enrolled)
            return new QrSessionCheckinResult(false, "Student is not enrolled in this group.", scan.StudentId, scan.StudentName, scan.StudentNameAr, false);

        return await MarkPresentAsync(
            session, scan.StudentId.Value, scan.StudentName, scan.StudentNameAr, CheckinMethod.Qr, ct);
    }

    /// <summary>Use the student's center-issued external code when their QR pass is unavailable.</summary>
    public async Task<QrSessionCheckinResult> ExternalCodeCheckinAsync(
        Guid sessionId, string externalCode, CancellationToken ct = default)
    {
        var session = await sessions.GetByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(nameof(AttendanceSession), sessionId);

        var code = (externalCode ?? string.Empty).Trim();
        if (code.Length == 0)
            return new QrSessionCheckinResult(false,
                ValidationMessages.L("Enter the student's external code.", "أدخل الكود الخارجي للطالب."),
                null, null, null, false);

        // Resolve through this session's active roster. This prevents a valid code from
        // another group being used to bypass the same enrollment rule as QR check-in.
        var matches = await enrollments.Query()
            .Where(e => e.GroupId == session.GroupId &&
                        e.Status == GroupStudentStatus.Active &&
                        !e.Student!.IsOnlineOnly &&
                        e.Student.ExternalCode == code)
            .Select(e => new
            {
                e.StudentId,
                StudentName = e.Student!.FirstName + " " + e.Student.LastName,
                StudentNameAr = e.Student.FirstNameAr + " " + e.Student.LastNameAr
            })
            .Take(2)
            .ToListAsync(ct);

        if (matches.Count == 0)
            return new QrSessionCheckinResult(false,
                ValidationMessages.L("No student in this group has that external code.", "لا يوجد طالب في هذه المجموعة يحمل هذا الكود الخارجي."),
                null, null, null, false);

        if (matches.Count > 1)
            return new QrSessionCheckinResult(false,
                ValidationMessages.L("This external code belongs to more than one student. Update the duplicate codes first.", "هذا الكود الخارجي مسجل لأكثر من طالب. عدّل الأكواد المكررة أولاً."),
                null, null, null, false);

        var student = matches[0];
        return await MarkPresentAsync(
            session, student.StudentId, student.StudentName, student.StudentNameAr,
            CheckinMethod.ExternalCode, ct);
    }

    private async Task<QrSessionCheckinResult> MarkPresentAsync(
        AttendanceSession session,
        Guid studentId,
        string? studentName,
        string? studentNameAr,
        CheckinMethod method,
        CancellationToken ct)
    {
        var record = await records.Query()
            .FirstOrDefaultAsync(r => r.AttendanceSessionId == session.Id && r.StudentId == studentId, ct);

        // Per-session plans are charged for the session being entered: a student who has
        // used up their paid sessions is refused now (not one session later), unless this
        // is a re-scan of a session they're already marked present for.
        var alreadyAttended = record is { Status: AttendanceStatus.Present or AttendanceStatus.Late };
        if (!await payments.CanAttendSessionAsync(studentId, session.GroupId, alreadyAttended, ct))
            return new QrSessionCheckinResult(false, ValidationMessages.L(
                "This session isn't paid for yet — settle the per-session fee, then try again.",
                "لم يتم دفع رسوم هذه الحصة — سدّد رسوم الحصة ثم حاول مرة أخرى."),
                studentId, studentName, studentNameAr, false);

        if (record is null)
        {
            await records.AddAsync(new AttendanceRecord
            {
                AttendanceSessionId = session.Id,
                StudentId = studentId,
                Status = AttendanceStatus.Present,
                Method = method,
                RecordedAtUtc = clock.UtcNow
            }, ct);
        }
        else
        {
            record.Status = AttendanceStatus.Present;
            record.Method = method;
            record.RecordedAtUtc = clock.UtcNow;
        }

        await unitOfWork.SaveChangesAsync(ct);

        // Walking in the door substitutes for watching the recording (see MarkRecordsAsync).
        if (!alreadyAttended && session.LessonId is { } lessonId)
            await lessonWatch.MarkLessonWatchedAsync(lessonId, [studentId], ct);

        return new QrSessionCheckinResult(true, null, studentId, studentName, studentNameAr, true);
    }

    public async Task<IReadOnlyCollection<Guid>> RecordOnlineAttendanceAsync(
        Lesson lesson, DateTime sessionDateUtc, IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default)
    {
        var ids = studentIds.Distinct().ToList();
        if (ids.Count == 0) return [];

        // A student enrolled in two of the lesson's groups is marked once, in the first.
        var placements = await enrollments.Query()
            .Where(LessonAudience.AudienceOf(lesson))
            .Where(e => ids.Contains(e.StudentId))
            .OrderBy(e => e.GroupId)
            .Select(e => new { e.StudentId, e.GroupId })
            .ToListAsync(ct);
        var studentsByGroup = placements
            .GroupBy(p => p.StudentId)
            .Select(g => g.First())
            .GroupBy(p => p.GroupId, p => p.StudentId);

        var dayStart = sessionDateUtc.Date;
        var dayEnd = dayStart.AddDays(1);
        var now = clock.UtcNow;
        var newlyAttended = new List<Guid>();
        foreach (var group in studentsByGroup)
        {
            var session = await sessions.Query()
                .Where(s => s.GroupId == group.Key && s.LessonId == lesson.Id
                            && s.SessionDateUtc >= dayStart && s.SessionDateUtc < dayEnd)
                .OrderBy(s => s.SessionDateUtc)
                .FirstOrDefaultAsync(ct);
            if (session is null)
            {
                session = new AttendanceSession
                {
                    TenantId = lesson.TenantId,
                    GroupId = group.Key,
                    LessonId = lesson.Id,
                    SessionDateUtc = sessionDateUtc,
                    Notes = ValidationMessages.L("Live lesson", "حصة مباشرة")
                };
                await sessions.AddAsync(session, ct);
            }

            var groupStudentIds = group.ToList();
            var existing = await records.Query()
                .Where(r => r.AttendanceSessionId == session.Id && groupStudentIds.Contains(r.StudentId))
                .ToDictionaryAsync(r => r.StudentId, ct);
            foreach (var studentId in groupStudentIds)
            {
                if (existing.TryGetValue(studentId, out var record))
                {
                    if (IsAttended(record.Status)) continue;
                    record.Status = AttendanceStatus.Present;
                    record.Method = CheckinMethod.Online;
                    record.RecordedAtUtc = now;
                }
                else
                {
                    await records.AddAsync(new AttendanceRecord
                    {
                        AttendanceSessionId = session.Id,
                        StudentId = studentId,
                        Status = AttendanceStatus.Present,
                        Method = CheckinMethod.Online,
                        RecordedAtUtc = now
                    }, ct);
                }
                newlyAttended.Add(studentId);
            }
        }

        await unitOfWork.SaveChangesAsync(ct);

        // Following the broadcast substitutes for watching the recording (see MarkRecordsAsync).
        if (newlyAttended.Count > 0)
            await lessonWatch.MarkLessonWatchedAsync(lesson.Id, newlyAttended, ct);
        return newlyAttended;
    }

    /// <summary>Present and Late both mean the student was at the lesson.</summary>
    private static bool IsAttended(AttendanceStatus status) =>
        status is AttendanceStatus.Present or AttendanceStatus.Late;

    public async Task<StudentAttendanceSummaryDto> GetStudentSummaryAsync(Guid studentId, CancellationToken ct = default)
    {
        var counts = await records.Query()
            .Where(r => r.StudentId == studentId && !r.Session!.IsDeleted)
            .GroupBy(r => r.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        int Of(AttendanceStatus status) => counts.FirstOrDefault(c => c.Status == status)?.Count ?? 0;
        var present = Of(AttendanceStatus.Present);
        var late = Of(AttendanceStatus.Late);
        var total = counts.Sum(c => c.Count);

        return new StudentAttendanceSummaryDto(
            total, present, Of(AttendanceStatus.Absent), late, Of(AttendanceStatus.Excused),
            total == 0 ? 0 : Math.Round((present + late) / (double)total * 100, 1));
    }
}

public sealed class CreateAttendanceSessionRequestValidator : AbstractValidator<CreateAttendanceSessionRequest>
{
    public CreateAttendanceSessionRequestValidator()
    {
        RuleFor(x => x.GroupId).NotEmpty();
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}
