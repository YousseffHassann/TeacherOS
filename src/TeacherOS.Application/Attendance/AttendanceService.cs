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
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Attendance;

/// <summary>A group sheet names its group (and optionally the lesson taught); a lesson sheet names
/// only the lesson. At least one of the two is required.</summary>
public sealed record CreateAttendanceSessionRequest(Guid? GroupId, DateTime? SessionDateUtc, string? Notes, Guid? LessonId);

public sealed record AttendanceSessionDto(
    Guid Id, Guid? GroupId, string? GroupName, string CourseTitle,
    DateTime SessionDateUtc, string? Notes, int PresentCount, int TotalMarked,
    Guid? LessonId = null, string? LessonTitle = null,
    // Null while the lesson is still running: unmarked students are not absent yet.
    DateTime? EndedAtUtc = null);

public sealed record MarkRecordItem(Guid StudentId, AttendanceStatus Status, string? Note);
public sealed record MarkRecordsRequest(IReadOnlyList<MarkRecordItem> Records);

/// <summary>Roster row for the take-attendance screen: everyone who belongs on the sheet + current mark.</summary>
public sealed record SessionRosterEntry(
    Guid StudentId, string FullName, string? FullNameAr, string? GradeLevel,
    AttendanceStatus? Status, string? Note, CheckinMethod? Method,
    // Why they are on the sheet: their group (null when in none of the lesson's groups), and
    // whether they enrolled in the lesson on their own.
    string? GroupName = null, bool EnrolledInLesson = false);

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
    /// <summary>Newest first. <paramref name="groupId"/> also matches lesson sheets its members
    /// were marked on; <paramref name="lessonId"/> lists every sheet of one lesson.</summary>
    Task<PagedResult<AttendanceSessionDto>> GetSessionsAsync(
        int page, int pageSize, Guid? groupId, Guid? lessonId = null, CancellationToken ct = default);
    Task<SessionDetailDto> GetSessionAsync(Guid sessionId, CancellationToken ct = default);
    Task<SessionDetailDto> MarkRecordsAsync(Guid sessionId, MarkRecordsRequest request, CancellationToken ct = default);

    /// <summary>
    /// Ends the lesson: saves <paramref name="finalMarks"/> (the taps not saved yet), then marks
    /// everyone on the sheet who is still unmarked absent and alerts their parents — the one
    /// moment "not here yet" becomes "absent". A student who already attended another sitting of
    /// the same lesson is left unmarked. Ending twice changes nothing; marks stay editable.
    /// </summary>
    Task<SessionDetailDto> EndSessionAsync(Guid sessionId, MarkRecordsRequest? finalMarks = null, CancellationToken ct = default);
    Task<QrSessionCheckinResult> QrCheckinAsync(Guid sessionId, string qrToken, CancellationToken ct = default);
    Task<QrSessionCheckinResult> ExternalCodeCheckinAsync(Guid sessionId, string externalCode, CancellationToken ct = default);
    Task<StudentAttendanceSummaryDto> GetStudentSummaryAsync(Guid studentId, CancellationToken ct = default);

    /// <summary>
    /// Marks the students who followed a lesson's live broadcast as present and credits the
    /// lesson's videos as watched — the same outcome as sitting the class. Group members go on
    /// the sheet of their own group; students who are in none of the lesson's groups (they
    /// enrolled in the lesson on their own) go on the lesson's own sheet. Each joins that day's
    /// sheet when one exists (a class held in the room and online at once shares one sheet),
    /// else opens one. Never overwrites a mark that already counts as attended. Returns the
    /// students newly marked. <paramref name="lesson"/> must have its Sessions loaded.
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
    IValidator<CreateAttendanceSessionRequest> createValidator,
    IRepository<Lesson> lessons,
    IRepository<Student> students,
    ILessonEntitlements entitlements) : IAttendanceService
{
    /// <summary>Who may be marked on a sheet, and through what: the group they attended through
    /// (null when in none of the sheet's groups) and whether the lesson is theirs by enrollment.</summary>
    private sealed record Seat(Guid? GroupId, bool ViaLessonEnrollment);

    public async Task<AttendanceSessionDto> CreateSessionAsync(CreateAttendanceSessionRequest request, CancellationToken ct = default)
    {
        await createValidator.ValidateAndThrowAsync(request, ct);

        if (request.GroupId is { } groupId && await groups.GetByIdAsync(groupId, ct) is null)
            throw new NotFoundException(nameof(Group), groupId);
        if (request.LessonId is { } lessonId && await lessons.GetByIdAsync(lessonId, ct) is null)
            throw new NotFoundException(nameof(Lesson), lessonId);

        var session = new AttendanceSession
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            GroupId = request.GroupId,
            LessonId = request.LessonId,
            SessionDateUtc = request.SessionDateUtc ?? clock.UtcNow,
            Notes = request.Notes
        };
        await sessions.AddAsync(session, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return (await GetSessionAsync(session.Id, ct)).Session;
    }

    public async Task<PagedResult<AttendanceSessionDto>> GetSessionsAsync(
        int page, int pageSize, Guid? groupId, Guid? lessonId = null, CancellationToken ct = default)
    {
        var query = sessions.Query();
        if (groupId is not null)
            query = query.Where(s => s.GroupId == groupId ||
                (s.GroupId == null && s.Records.Any(r => r.GroupId == groupId)));
        if (lessonId is not null) query = query.Where(s => s.LessonId == lessonId);

        return await Project(query.OrderByDescending(s => s.SessionDateUtc)).ToPagedResultAsync(page, pageSize, ct);
    }

    /// <summary>The sheet's summary row. A lesson sheet takes its course from the lesson.</summary>
    private IQueryable<AttendanceSessionDto> Project(IQueryable<AttendanceSession> query)
    {
        var lessonQuery = lessons.Query();
        return query.Select(s => new AttendanceSessionDto(
            s.Id, s.GroupId, s.Group != null ? s.Group.Name : null,
            s.Group != null
                ? s.Group.Course!.Title
                : lessonQuery.Where(l => l.Id == s.LessonId).Select(l => l.Course!.Title).FirstOrDefault() ?? "",
            s.SessionDateUtc, s.Notes,
            s.Records.Count(r => r.Status == AttendanceStatus.Present || r.Status == AttendanceStatus.Late),
            s.Records.Count,
            s.LessonId,
            lessonQuery.Where(l => l.Id == s.LessonId).Select(l => l.Title).FirstOrDefault(),
            s.EndedAtUtc));
    }

    public async Task<SessionDetailDto> GetSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        var entity = await sessions.GetByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(nameof(AttendanceSession), sessionId);
        var session = await Project(sessions.Query().Where(s => s.Id == sessionId)).FirstAsync(ct);

        // Everyone who belongs on the sheet, merged with any existing marks: optimized for fast
        // entry. Online-only group members follow remotely and stay off a group sheet — listing
        // them would only accrue "absent" marks and parent alerts.
        var seats = await SeatsAsync(entity, forRoster: true, ct);
        var ids = seats.Keys.ToList();
        var people = await students.Query()
            .Where(s => ids.Contains(s.Id))
            .OrderBy(s => s.FirstName).ThenBy(s => s.LastName)
            .Select(s => new { s.Id, Name = s.FirstName + " " + s.LastName, NameAr = s.FirstNameAr + " " + s.LastNameAr, s.GradeLevel })
            .ToListAsync(ct);
        var groupIds = seats.Values.Where(v => v.GroupId != null).Select(v => v.GroupId!.Value).Distinct().ToList();
        var groupNames = await groups.Query()
            .Where(g => groupIds.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, g => g.Name, ct);

        var marks = await records.Query()
            .Where(r => r.AttendanceSessionId == sessionId)
            .ToDictionaryAsync(r => r.StudentId, ct);

        var roster = people.Select(p =>
        {
            var seat = seats[p.Id];
            var entry = new SessionRosterEntry(
                p.Id, p.Name, p.NameAr, p.GradeLevel, null, null, null,
                seat.GroupId is { } g ? groupNames.GetValueOrDefault(g) : null,
                seat.ViaLessonEnrollment);
            return marks.TryGetValue(p.Id, out var record)
                ? entry with { Status = record.Status, Note = record.Note, Method = record.Method }
                : entry;
        }).ToList();

        return new SessionDetailDto(session, roster);
    }

    /// <summary>
    /// Who may be marked on <paramref name="session"/>. A group sheet seats its group's active
    /// members; a lesson sheet seats the members of every group the lesson reaches (unless it is
    /// purchase-only). Both also seat the lesson's own enrollees. <paramref name="forRoster"/>
    /// leaves online-only group members off a group sheet.
    /// </summary>
    private async Task<Dictionary<Guid, Seat>> SeatsAsync(AttendanceSession session, bool forRoster, CancellationToken ct)
    {
        var owners = session.LessonId is { } ownedLesson
            ? (await entitlements.OwnersOfAsync(ownedLesson, ct)).ToHashSet()
            : [];
        var seats = new Dictionary<Guid, Seat>();

        if (session.GroupId is { } groupId)
        {
            var members = await enrollments.Query()
                .Where(e => e.GroupId == groupId && e.Status == GroupStudentStatus.Active &&
                    (!forRoster || !e.Student!.IsOnlineOnly))
                .Select(e => e.StudentId)
                .ToListAsync(ct);
            foreach (var id in members) seats[id] = new Seat(groupId, owners.Contains(id));
        }
        else if (session.LessonId is { } lessonId)
        {
            var lesson = await lessons.Query().Include(l => l.Sessions).FirstOrDefaultAsync(l => l.Id == lessonId, ct);
            if (lesson is { AccessMode: not LessonAccessMode.PurchaseOnly })
            {
                // A student in two of the lesson's groups sits in the first.
                var members = await enrollments.Query()
                    .Where(LessonAudience.AudienceOf(lesson))
                    .OrderBy(e => e.GroupId)
                    .Select(e => new { e.StudentId, e.GroupId })
                    .ToListAsync(ct);
                foreach (var m in members) seats.TryAdd(m.StudentId, new Seat(m.GroupId, owners.Contains(m.StudentId)));
            }
        }

        foreach (var id in owners) seats.TryAdd(id, new Seat(null, true));
        return seats;
    }

    /// <summary>Bulk upsert: one call marks the whole class. Existing marks are overwritten.</summary>
    public async Task<SessionDetailDto> MarkRecordsAsync(Guid sessionId, MarkRecordsRequest request, CancellationToken ct = default)
    {
        var session = await sessions.GetByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(nameof(AttendanceSession), sessionId);

        var newlyAbsent = await ApplyMarksAsync(session, request.Records, ct);
        return await AbsenceFollowUpAsync(session, newlyAbsent, ct);
    }

    public async Task<SessionDetailDto> EndSessionAsync(
        Guid sessionId, MarkRecordsRequest? finalMarks = null, CancellationToken ct = default)
    {
        var session = await sessions.GetByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(nameof(AttendanceSession), sessionId);

        var newlyAbsent = finalMarks is { Records.Count: > 0 }
            ? await ApplyMarksAsync(session, finalMarks.Records, ct)
            : [];
        if (session.EndedAtUtc is null)
            newlyAbsent.AddRange(await CloseAsync(session, ct));

        return await AbsenceFollowUpAsync(session, newlyAbsent, ct);
    }

    /// <summary>Closes the sheet and marks the students still unmarked absent; returns them.</summary>
    private async Task<List<Guid>> CloseAsync(AttendanceSession session, CancellationToken ct)
    {
        // The roster, not every seat: online-only group members follow remotely and are never
        // absent from the room.
        var seats = await SeatsAsync(session, forRoster: true, ct);
        var marked = await records.Query()
            .Where(r => r.AttendanceSessionId == session.Id)
            .Select(r => r.StudentId)
            .ToListAsync(ct);
        var unmarked = seats.Keys.Except(marked).ToList();

        // A lesson taught in several sittings: whoever sat another one did not miss the lesson.
        if (session.LessonId is { } lessonId && unmarked.Count > 0)
        {
            var attendedElsewhere = await records.Query()
                .Where(r => r.AttendanceSessionId != session.Id
                            && r.Session!.LessonId == lessonId && !r.Session.IsDeleted
                            && unmarked.Contains(r.StudentId)
                            && (r.Status == AttendanceStatus.Present || r.Status == AttendanceStatus.Late))
                .Select(r => r.StudentId)
                .Distinct()
                .ToListAsync(ct);
            unmarked = unmarked.Except(attendedElsewhere).ToList();
        }

        var now = clock.UtcNow;
        foreach (var studentId in unmarked)
        {
            var record = new AttendanceRecord
            {
                AttendanceSessionId = session.Id, StudentId = studentId,
                Status = AttendanceStatus.Absent, Method = CheckinMethod.Manual, RecordedAtUtc = now
            };
            Place(record, seats[studentId]);
            await records.AddAsync(record, ct);
        }
        session.EndedAtUtc = now;
        await unitOfWork.SaveChangesAsync(ct);
        return unmarked;
    }

    /// <summary>Upserts the marks and credits the lesson's videos to the students who newly
    /// attended; returns the students who newly became absent.</summary>
    private async Task<List<Guid>> ApplyMarksAsync(
        AttendanceSession session, IReadOnlyList<MarkRecordItem> items, CancellationToken ct)
    {
        var sessionId = session.Id;
        var seats = await SeatsAsync(session, forRoster: false, ct);
        var invalid = items.FirstOrDefault(r => !seats.ContainsKey(r.StudentId));
        if (invalid is not null)
            throw new NotFoundException("Enrolled student", invalid.StudentId);

        var existing = await records.Query()
            .Where(r => r.AttendanceSessionId == sessionId)
            .ToDictionaryAsync(r => r.StudentId, ct);

        var newlyAbsent = new List<Guid>();
        var newlyAttended = new List<Guid>();
        foreach (var item in items)
        {
            var seat = seats[item.StudentId];
            if (existing.TryGetValue(item.StudentId, out var record))
            {
                if (item.Status == AttendanceStatus.Absent && record.Status != AttendanceStatus.Absent)
                    newlyAbsent.Add(item.StudentId);
                if (IsAttended(item.Status) && !IsAttended(record.Status))
                    newlyAttended.Add(item.StudentId);
            }
            else
            {
                if (item.Status == AttendanceStatus.Absent)
                    newlyAbsent.Add(item.StudentId);
                if (IsAttended(item.Status))
                    newlyAttended.Add(item.StudentId);
                record = new AttendanceRecord { AttendanceSessionId = sessionId, StudentId = item.StudentId };
                await records.AddAsync(record, ct);
            }
            record.Status = item.Status;
            record.Note = item.Note;
            record.Method = CheckinMethod.Manual;
            record.RecordedAtUtc = clock.UtcNow;
            Place(record, seat);
        }

        await unitOfWork.SaveChangesAsync(ct);

        // A student marked present sat the lesson live, so a lesson-linked session credits
        // its videos as watched — the watch requirement exists for students following the
        // recording online. Only transitions credit; re-saving the sheet re-marks nothing.
        if (session.LessonId is { } lessonId && newlyAttended.Count > 0)
            await lessonWatch.MarkLessonWatchedAsync(lessonId, newlyAttended, ct);
        return newlyAbsent;
    }

    /// <summary>Alerts the parents of the newly absent and returns the refreshed sheet, with the
    /// tap-to-send WhatsApp list for them.</summary>
    private async Task<SessionDetailDto> AbsenceFollowUpAsync(
        AttendanceSession session, IReadOnlyCollection<Guid> newlyAbsent, CancellationToken ct)
    {
        // Alert parents only on transitions into Absent — re-saving the sheet doesn't spam.
        foreach (var studentId in newlyAbsent)
            await notificationService.NotifyAbsenceAsync(studentId, session.SessionDateUtc, ct);

        var detail = await GetSessionAsync(session.Id, ct);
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

        var seats = await SeatsAsync(session, forRoster: false, ct);
        if (!seats.TryGetValue(scan.StudentId.Value, out var seat))
            return new QrSessionCheckinResult(false, NotOnSheetMessage(session), scan.StudentId, scan.StudentName, scan.StudentNameAr, false);

        return await MarkPresentAsync(
            session, seat, scan.StudentId.Value, scan.StudentName, scan.StudentNameAr, CheckinMethod.Qr, ct);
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

        // Resolve through this sheet's own seats, so a valid code from another group cannot
        // bypass the same rule as QR check-in. Online-only group members are not in the room.
        var seats = await SeatsAsync(session, forRoster: true, ct);
        var ids = seats.Keys.ToList();
        var matches = await students.Query()
            .Where(s => ids.Contains(s.Id) && s.ExternalCode == code)
            .Select(s => new
            {
                StudentId = s.Id,
                StudentName = s.FirstName + " " + s.LastName,
                StudentNameAr = s.FirstNameAr + " " + s.LastNameAr
            })
            .Take(2)
            .ToListAsync(ct);

        if (matches.Count == 0)
            return new QrSessionCheckinResult(false, session.GroupId is not null
                    ? ValidationMessages.L("No student in this group has that external code.", "لا يوجد طالب في هذه المجموعة يحمل هذا الكود الخارجي.")
                    : ValidationMessages.L("No student of this lesson has that external code.", "لا يوجد طالب في هذه الحصة يحمل هذا الكود الخارجي."),
                null, null, null, false);

        if (matches.Count > 1)
            return new QrSessionCheckinResult(false,
                ValidationMessages.L("This external code belongs to more than one student. Update the duplicate codes first.", "هذا الكود الخارجي مسجل لأكثر من طالب. عدّل الأكواد المكررة أولاً."),
                null, null, null, false);

        var student = matches[0];
        return await MarkPresentAsync(
            session, seats[student.StudentId], student.StudentId, student.StudentName, student.StudentNameAr,
            CheckinMethod.ExternalCode, ct);
    }

    private static string NotOnSheetMessage(AttendanceSession session) => session.GroupId is not null
        ? ValidationMessages.L("Student is not enrolled in this group.", "الطالب غير مسجّل في هذه المجموعة.")
        : ValidationMessages.L("Student is not enrolled in this lesson.", "الطالب غير مشترك في هذه الحصة.");

    private async Task<QrSessionCheckinResult> MarkPresentAsync(
        AttendanceSession session,
        Seat seat,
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
        // is a re-scan of a session they're already marked present for. A student who
        // enrolled in the lesson on their own paid for it already.
        var alreadyAttended = record is { Status: AttendanceStatus.Present or AttendanceStatus.Late };
        if (!seat.ViaLessonEnrollment && seat.GroupId is { } billedGroup &&
            !await payments.CanAttendSessionAsync(studentId, billedGroup, alreadyAttended, ct))
            return new QrSessionCheckinResult(false, ValidationMessages.L(
                "This session isn't paid for yet — settle the per-session fee, then try again.",
                "لم يتم دفع رسوم هذه الحصة — سدّد رسوم الحصة ثم حاول مرة أخرى."),
                studentId, studentName, studentNameAr, false);

        if (record is null)
        {
            record = new AttendanceRecord { AttendanceSessionId = session.Id, StudentId = studentId };
            await records.AddAsync(record, ct);
        }
        record.Status = AttendanceStatus.Present;
        record.Method = method;
        record.RecordedAtUtc = clock.UtcNow;
        Place(record, seat);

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
        var owners = (await entitlements.OwnersOfAsync(lesson.Id, ct)).ToHashSet();

        // A student enrolled in two of the lesson's groups is marked once, in the first.
        var placements = (await enrollments.Query()
                .Where(LessonAudience.AudienceOf(lesson))
                .Where(e => ids.Contains(e.StudentId))
                .OrderBy(e => e.GroupId)
                .Select(e => new { e.StudentId, e.GroupId })
                .ToListAsync(ct))
            .GroupBy(p => p.StudentId)
            .Select(g => g.First())
            .ToList();
        var placed = placements.Select(p => p.StudentId).ToHashSet();
        // Students in none of the lesson's groups are there on their own enrollment.
        var enrolledOnly = ids.Where(id => !placed.Contains(id) && owners.Contains(id)).ToList();

        var dayStart = sessionDateUtc.Date;
        var dayEnd = dayStart.AddDays(1);
        var newlyAttended = new List<Guid>();

        foreach (var group in placements.GroupBy(p => p.GroupId, p => p.StudentId))
        {
            var groupId = group.Key;
            var sheet = await DaySheetAsync(lesson, groupId, sessionDateUtc, dayStart, dayEnd, ct);
            await MarkOnlineAsync(sheet, group.Select(id => (id, new Seat(groupId, owners.Contains(id)))), newlyAttended, ct);
        }
        if (enrolledOnly.Count > 0)
        {
            var sheet = await DaySheetAsync(lesson, null, sessionDateUtc, dayStart, dayEnd, ct);
            await MarkOnlineAsync(sheet, enrolledOnly.Select(id => (id, new Seat(null, true))), newlyAttended, ct);
        }

        await unitOfWork.SaveChangesAsync(ct);

        // Following the broadcast substitutes for watching the recording (see MarkRecordsAsync).
        if (newlyAttended.Count > 0)
            await lessonWatch.MarkLessonWatchedAsync(lesson.Id, newlyAttended, ct);
        return newlyAttended;
    }

    /// <summary>That day's sheet of the lesson for one group (or the lesson's own sheet when
    /// <paramref name="groupId"/> is null), opened as a "Live lesson" sheet when none exists.</summary>
    private async Task<AttendanceSession> DaySheetAsync(
        Lesson lesson, Guid? groupId, DateTime sessionDateUtc, DateTime dayStart, DateTime dayEnd, CancellationToken ct)
    {
        var sheet = await sessions.Query()
            .Where(s => s.GroupId == groupId && s.LessonId == lesson.Id
                        && s.SessionDateUtc >= dayStart && s.SessionDateUtc < dayEnd)
            .OrderBy(s => s.SessionDateUtc)
            .FirstOrDefaultAsync(ct);
        if (sheet is not null) return sheet;

        sheet = new AttendanceSession
        {
            TenantId = lesson.TenantId,
            GroupId = groupId,
            LessonId = lesson.Id,
            SessionDateUtc = sessionDateUtc,
            // Opened by the broadcast, not by a teacher taking attendance in a room: it records
            // who followed online and is born closed, so nobody is ever marked absent on it.
            EndedAtUtc = clock.UtcNow,
            Notes = ValidationMessages.L("Live lesson", "حصة مباشرة")
        };
        await sessions.AddAsync(sheet, ct);
        return sheet;
    }

    private async Task MarkOnlineAsync(
        AttendanceSession sheet, IEnumerable<(Guid StudentId, Seat Seat)> attendees, List<Guid> newlyAttended, CancellationToken ct)
    {
        var list = attendees.ToList();
        var studentIds = list.Select(a => a.StudentId).ToList();
        var existing = await records.Query()
            .Where(r => r.AttendanceSessionId == sheet.Id && studentIds.Contains(r.StudentId))
            .ToDictionaryAsync(r => r.StudentId, ct);
        var now = clock.UtcNow;
        foreach (var (studentId, seat) in list)
        {
            if (existing.TryGetValue(studentId, out var record))
            {
                if (IsAttended(record.Status)) continue;
            }
            else
            {
                record = new AttendanceRecord { AttendanceSessionId = sheet.Id, StudentId = studentId };
                await records.AddAsync(record, ct);
            }
            record.Status = AttendanceStatus.Present;
            record.Method = CheckinMethod.Online;
            record.RecordedAtUtc = now;
            Place(record, seat);
            newlyAttended.Add(studentId);
        }
    }

    private static void Place(AttendanceRecord record, Seat seat)
    {
        record.GroupId = seat.GroupId;
        record.ViaLessonEnrollment = seat.ViaLessonEnrollment;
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
        RuleFor(x => x)
            .Must(x => x.GroupId is not null || x.LessonId is not null)
            .WithName("GroupId")
            .WithMessage(_ => ValidationMessages.L("Choose a group or a lesson.", "اختر مجموعة أو حصة."));
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}
