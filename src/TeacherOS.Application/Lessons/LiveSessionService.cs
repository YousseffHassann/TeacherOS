using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Attendance;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Lessons;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Lessons;

public sealed record StartLiveSessionRequest(LiveProvider Provider, string? YouTubeUrl = null);

/// <summary>Which ways of going live this center has. A YouTube link always works.</summary>
public sealed record LiveOptionsDto(bool ProtectedAvailable);

public sealed record LiveSessionDto(
    Guid Id,
    Guid LessonId,
    LiveProvider Provider,
    LiveSessionStatus Status,
    DateTime StartedAtUtc,
    DateTime? EndedAtUtc,
    LiveRecordingStatus? RecordingStatus,
    // Staff only: students watching right now while live; everyone who joined once ended.
    int? ViewerCount = null,
    // Staff only, once ended: how many of them stayed long enough to be marked present.
    int? AttendedCount = null,
    // Staff only, protected sessions while live: the provider is receiving the broadcast.
    // Null when it could not be asked.
    bool? OnAir = null);

/// <summary>What the host types into their streaming software for a protected broadcast.</summary>
public sealed record LiveIngestDto(string ServerUrl, string StreamKey);

/// <summary>
/// How to play a live session. YouTube: <see cref="Url"/> is the stream's watch link and
/// never expires. Protected: a signed HLS manifest URL the player must renew (by joining
/// again) before <see cref="ExpiresInSeconds"/> runs out.
/// </summary>
public sealed record LivePlaybackDto(LiveProvider Provider, string Url, int ExpiresInSeconds);

public sealed record LiveHeartbeatDto(LiveSessionStatus Status, int WatchedSeconds);

/// <summary>A broadcast the signed-in student can join right now.</summary>
public sealed record LiveNowDto(
    Guid SessionId, Guid LessonId, string LessonTitle, string CourseTitle, DateTime StartedAtUtc);

public interface ILiveSessionService
{
    Task<LiveOptionsDto> GetOptionsAsync(CancellationToken ct = default);

    /// <summary>
    /// Staff: the lesson's most recent session in any state (null when it never went live),
    /// so the page can show a running broadcast, a recording still being finished, or the
    /// outcome of the last one. Students: the running broadcast only, else null.
    /// </summary>
    Task<LiveSessionDto?> GetForLessonAsync(Guid lessonId, CancellationToken ct = default);

    /// <summary>Starts broadcasting a published lesson and tells its students.</summary>
    Task<LiveSessionDto> StartAsync(Guid lessonId, StartLiveSessionRequest request, CancellationToken ct = default);

    Task<LiveIngestDto> GetIngestAsync(Guid sessionId, CancellationToken ct = default);

    /// <summary>
    /// Ends the session: the recording goes to the lesson's materials (at once for YouTube,
    /// as soon as the provider has it for a protected one) and the students who followed it
    /// are marked present. Idempotent.
    /// </summary>
    Task<LiveSessionDto> EndAsync(Guid sessionId, CancellationToken ct = default);

    /// <summary>Admits the caller and returns how to play the broadcast.</summary>
    Task<LivePlaybackDto> JoinAsync(Guid sessionId, CancellationToken ct = default);

    /// <summary>The player's periodic "still here"; also how it learns the session ended.</summary>
    Task<LiveHeartbeatDto> HeartbeatAsync(Guid sessionId, CancellationToken ct = default);

    Task<IReadOnlyList<LiveNowDto>> GetMyLiveNowAsync(CancellationToken ct = default);

    /// <summary>Asks the provider again for a recording that was not ready when the session
    /// ended. Called by the background job; a no-op for any other session.</summary>
    Task SyncRecordingAsync(Guid sessionId, CancellationToken ct = default);
}

/// <summary>
/// Live lessons. The app carries no video — it decides who may watch, tells the students, and
/// keeps the outcome:
/// - Joining goes through the lesson's own access rule plus the fee rule of an in-person
///   session, so a live lesson is never a way around either.
/// - Presence is earned, not claimed: the player's heartbeats add wall-clock time only, and
///   attendance needs a real share of the session (see <see cref="RequiredSeconds"/>). It has
///   to be earned because being marked present credits the lesson's videos as watched, which
///   opens the next lesson.
/// - The recording becomes a lesson resource. A protected recording is a Video like any
///   upload, so view limits, watch tracking and the progression gate all apply to it; the
///   students who attended live are credited with it.
/// </summary>
public sealed class LiveSessionService(
    IRepository<LiveSession> sessions,
    IRepository<LiveSessionViewer> viewers,
    IRepository<LiveChannel> channels,
    IRepository<Lesson> lessons,
    IRepository<LessonResource> resources,
    IRepository<GroupStudent> enrollments,
    IRepository<Student> students,
    IRepository<Tenant> tenants,
    IUnitOfWork unitOfWork,
    ILiveStreamGateway gateway,
    ILessonAccessService lessonAccess,
    ILessonGateService lessonGates,
    ILessonWatchService lessonWatch,
    IAttendanceService attendance,
    IPaymentService payments,
    INotificationService notifications,
    ICurrentUser currentUser,
    IClock clock,
    ILogger<LiveSessionService> logger) : ILiveSessionService
{
    /// <summary>Share of the session a student must follow to be marked present.</summary>
    public const double AttendanceFraction = 0.5;
    /// <summary>Presence shorter than this never counts, however short the others' was.</summary>
    public const double MinimumAttendanceSeconds = 300;
    // The player reports every 30s; a longer silence than this (tab closed, phone asleep)
    // is time away, not time watched.
    private const double HeartbeatGraceSeconds = 90;
    // Longer than any lesson, so playback is never interrupted by a renewal mid-class.
    private static readonly TimeSpan PlaybackLifetime = TimeSpan.FromHours(6);
    private static readonly TimeSpan RecordingCheckInterval = TimeSpan.FromSeconds(15);
    // Slack between this server's clock and the provider's timestamps.
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);
    // No recording this long after the end means nothing was ever broadcast.
    private static readonly TimeSpan NoRecordingAfter = TimeSpan.FromMinutes(10);
    // A recording the provider has not finished by now is not waited for any longer.
    private static readonly TimeSpan RecordingGiveUpAfter = TimeSpan.FromHours(6);

    private bool IsStaff =>
        currentUser.IsInRole(RoleNames.Teacher) ||
        currentUser.IsInRole(RoleNames.CenterAdmin) ||
        currentUser.IsInRole(RoleNames.PlatformAdmin);

    public async Task<LiveOptionsDto> GetOptionsAsync(CancellationToken ct = default) =>
        new(await ProtectedAvailableAsync(ct));

    public async Task<LiveSessionDto?> GetForLessonAsync(Guid lessonId, CancellationToken ct = default)
    {
        if (!IsStaff)
        {
            var live = await sessions.Query()
                .Include(s => s.Lesson).ThenInclude(l => l!.Sessions)
                .FirstOrDefaultAsync(s => s.LessonId == lessonId && s.Status == LiveSessionStatus.Live, ct);
            if (live?.Lesson is null) return null;
            await lessonAccess.EnsureCanViewAsync(live.Lesson, ct);
            return ToDto(live);
        }

        var session = await sessions.Query()
            .Where(s => s.LessonId == lessonId)
            .OrderByDescending(s => s.StartedAtUtc)
            .FirstOrDefaultAsync(ct);
        if (session is null) return null;

        // Opening the lesson is also what fetches a recording that was not ready at the end —
        // the background job does the same, but not every host keeps one running.
        if (session.RecordingStatus == LiveRecordingStatus.Pending
            && (session.RecordingCheckedAtUtc is not { } checkedAt || clock.UtcNow - checkedAt >= RecordingCheckInterval))
            await SyncRecordingAsync(session, ct);

        return await ToStaffDtoAsync(session, ct);
    }

    public async Task<LiveSessionDto> StartAsync(
        Guid lessonId, StartLiveSessionRequest request, CancellationToken ct = default)
    {
        var hostUserId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var lesson = await lessons.Query()
            .Include(l => l.Sessions)
            .FirstOrDefaultAsync(l => l.Id == lessonId, ct)
            ?? throw new NotFoundException(nameof(Lesson), lessonId);

        if (!lesson.IsPublished)
            throw new ConflictException(ValidationMessages.L(
                "Publish the lesson first — students can only join a published lesson.",
                "انشر الدرس أولًا — لا يستطيع الطلاب الانضمام إلا إلى درس منشور."));
        if (await sessions.Query().AnyAsync(s => s.LessonId == lessonId && s.Status == LiveSessionStatus.Live, ct))
            throw new ConflictException(ValidationMessages.L(
                "This lesson is already live.", "هذا الدرس مباشر بالفعل."));

        var session = new LiveSession
        {
            TenantId = lesson.TenantId,
            LessonId = lesson.Id,
            HostUserId = hostUserId,
            Provider = request.Provider,
            StartedAtUtc = clock.UtcNow
        };

        switch (request.Provider)
        {
            case LiveProvider.YouTube:
                session.ExternalUrl = NormalizeYouTubeUrl(request.YouTubeUrl)
                    ?? throw new ConflictException(ValidationMessages.L(
                        "Paste the link of your YouTube live stream.",
                        "الصق رابط البث المباشر على يوتيوب."));
                break;

            case LiveProvider.Cloudflare:
                if (!await ProtectedAvailableAsync(ct))
                    throw new ForbiddenAccessException(ValidationMessages.L(
                        "Protected live streaming is not enabled for this center.",
                        "البث المباشر المحمي غير مفعّل لهذا السنتر."));
                // One input per host: two lessons broadcasting into it would be one video.
                if (await sessions.Query().AnyAsync(s =>
                        s.HostUserId == hostUserId && s.Provider == LiveProvider.Cloudflare
                        && s.Status == LiveSessionStatus.Live, ct))
                    throw new ConflictException(ValidationMessages.L(
                        "You already have a protected live lesson running — end it first.",
                        "لديك حصة مباشرة محمية تعمل بالفعل — أنهِها أولًا."));
                session.ProviderInputId = await OpenChannelAsync(lesson.TenantId, hostUserId, ct);
                break;

            default:
                throw new ConflictException("Unknown live provider.");
        }

        await sessions.AddAsync(session, ct);
        await unitOfWork.SaveChangesAsync(ct);

        var audience = await enrollments.Query()
            .Where(LessonAudience.AudienceOf(lesson))
            .Select(e => e.StudentId)
            .Distinct()
            .ToListAsync(ct);
        await notifications.NotifyLiveLessonStartedAsync(lesson.Id, lesson.Title, audience, ct);

        return await ToStaffDtoAsync(session, ct);
    }

    public async Task<LiveIngestDto> GetIngestAsync(Guid sessionId, CancellationToken ct = default)
    {
        var session = await sessions.GetByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(nameof(LiveSession), sessionId);
        if (session.Provider != LiveProvider.Cloudflare || session.Status != LiveSessionStatus.Live
            || session.ProviderInputId is null)
            throw new ConflictException(ValidationMessages.L(
                "Broadcast settings exist only while a protected live lesson is running.",
                "إعدادات البث متاحة فقط أثناء حصة مباشرة محمية."));

        var ingest = await gateway.GetIngestAsync(session.ProviderInputId, ct);
        return new LiveIngestDto(ingest.ServerUrl, ingest.StreamKey);
    }

    public async Task<LiveSessionDto> EndAsync(Guid sessionId, CancellationToken ct = default)
    {
        var session = await sessions.Query()
            .Include(s => s.Lesson).ThenInclude(l => l!.Sessions)
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct)
            ?? throw new NotFoundException(nameof(LiveSession), sessionId);
        if (session.Status == LiveSessionStatus.Ended)
            return await ToStaffDtoAsync(session, ct); // a second click ends nothing twice

        var lesson = session.Lesson
            ?? throw new NotFoundException(nameof(Lesson), session.LessonId);
        session.Status = LiveSessionStatus.Ended;
        session.EndedAtUtc = clock.UtcNow;

        if (session.Provider == LiveProvider.YouTube)
        {
            // YouTube keeps the finished stream at the same link, so the link is the recording.
            var recording = new LessonResource
            {
                TenantId = session.TenantId,
                LessonId = session.LessonId,
                ResourceType = LessonResourceType.Link,
                FileName = RecordingTitle(session, 1),
                ExternalUrl = session.ExternalUrl,
                SortOrder = await NextSortOrderAsync(session.LessonId, ct)
            };
            await resources.AddAsync(recording, ct);
            session.RecordingStatus = LiveRecordingStatus.Saved;
            session.RecordingResourceId = recording.Id;
        }
        else
        {
            session.RecordingStatus = LiveRecordingStatus.Pending;
        }

        var present = await FlagAttendedViewersAsync(session, ct);
        await unitOfWork.SaveChangesAsync(ct);

        if (present.Count > 0)
            await attendance.RecordOnlineAttendanceAsync(lesson, session.StartedAtUtc, present, ct);

        if (session.Provider == LiveProvider.Cloudflare)
        {
            try
            {
                await gateway.SetInputEnabledAsync(session.ProviderInputId!, false, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The session is over either way; the input is re-armed (and closed again)
                // by the host's next session.
                logger.LogWarning(ex, "Could not close the live input of session {SessionId}.", session.Id);
            }
            await SyncRecordingAsync(session, ct);
        }

        return await ToStaffDtoAsync(session, ct);
    }

    public async Task<LivePlaybackDto> JoinAsync(Guid sessionId, CancellationToken ct = default)
    {
        var session = await sessions.Query()
            .Include(s => s.Lesson).ThenInclude(l => l!.Sessions)
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct)
            ?? throw new NotFoundException(nameof(LiveSession), sessionId);
        if (session.Status != LiveSessionStatus.Live || session.Lesson is null)
            throw new ConflictException(ValidationMessages.L(
                "This live lesson has ended.", "انتهت هذه الحصة المباشرة."));

        var student = await lessonAccess.EnsureCanViewAsync(session.Lesson, ct);
        if (student is not null)
            await AdmitAsync(session, student, ct);

        return session.Provider == LiveProvider.YouTube
            ? new LivePlaybackDto(session.Provider, session.ExternalUrl!, 0)
            : new LivePlaybackDto(
                session.Provider,
                gateway.CreatePlaybackUrl(session.ProviderInputId!, PlaybackLifetime),
                (int)PlaybackLifetime.TotalSeconds);
    }

    public async Task<LiveHeartbeatDto> HeartbeatAsync(Guid sessionId, CancellationToken ct = default)
    {
        var session = await sessions.GetByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(nameof(LiveSession), sessionId);
        if (IsStaff) return new LiveHeartbeatDto(session.Status, 0); // staff previews are not tracked

        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var viewer = await viewers.Query()
            .FirstOrDefaultAsync(v => v.LiveSessionId == sessionId && v.Student!.UserId == userId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "Join the live lesson first.", "انضم إلى الحصة المباشرة أولًا."));

        if (session.Status == LiveSessionStatus.Live)
        {
            Accrue(viewer, clock.UtcNow);
            await unitOfWork.SaveChangesAsync(ct);
        }
        return new LiveHeartbeatDto(session.Status, (int)viewer.WatchedSeconds);
    }

    public async Task<IReadOnlyList<LiveNowDto>> GetMyLiveNowAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId ?? throw new ForbiddenAccessException();
        var student = await students.Query().FirstOrDefaultAsync(s => s.UserId == userId, ct)
            ?? throw new ForbiddenAccessException(ValidationMessages.L("No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));
        if (!student.IsActive) return [];

        var scope = await enrollments.Query()
            .Where(e => e.StudentId == student.Id && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.GroupId, e.Group!.CourseId })
            .ToListAsync(ct);
        if (scope.Count == 0) return [];
        var groupIds = scope.Select(s => s.GroupId).ToHashSet();
        var courseIds = scope.Select(s => s.CourseId).ToHashSet();

        var delivered = lessons.Query()
            .Where(l => l.IsPublished)
            .Where(LessonAudience.DeliveredTo(groupIds, courseIds));
        var live = await sessions.Query()
            .Where(s => s.Status == LiveSessionStatus.Live)
            .Join(delivered, s => s.LessonId, l => l.Id,
                (s, l) => new LiveNowDto(s.Id, l.Id, l.Title, l.Course!.Title, s.StartedAtUtc))
            .ToListAsync(ct);
        if (live.Count == 0) return [];

        // A lesson still behind a quiz or unwatched videos is not offered: joining would refuse.
        var locked = await lessonGates.GetLockedLessonsAsync(student.Id, ct);
        return live
            .Where(x => !locked.ContainsKey(x.LessonId))
            .OrderByDescending(x => x.StartedAtUtc)
            .ToList();
    }

    public async Task SyncRecordingAsync(Guid sessionId, CancellationToken ct = default)
    {
        var session = await sessions.GetByIdAsync(sessionId, ct)
            ?? throw new NotFoundException(nameof(LiveSession), sessionId);
        await SyncRecordingAsync(session, ct);
    }

    /// <summary>
    /// How long a student must have followed a session to be marked present: half of it,
    /// measured against the session's longest viewer rather than the clock when that is
    /// shorter — a session left open for hours after the class went home must not make
    /// attendance unreachable — and never less than <see cref="MinimumAttendanceSeconds"/>
    /// (or half the session, for one shorter than that).
    /// </summary>
    public static double RequiredSeconds(double sessionSeconds, double longestWatchedSeconds)
    {
        var basis = Math.Min(sessionSeconds, longestWatchedSeconds);
        var floor = Math.Min(MinimumAttendanceSeconds, sessionSeconds * AttendanceFraction);
        return Math.Max(basis * AttendanceFraction, floor);
    }

    /// <summary>Accepts a pasted YouTube link (any of its hosts) as https; null for anything else.</summary>
    public static string? NormalizeYouTubeUrl(string? raw)
    {
        if (!Uri.TryCreate(raw?.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;

        var host = uri.Host.ToLowerInvariant();
        foreach (var prefix in new[] { "www.", "m." })
            if (host.StartsWith(prefix, StringComparison.Ordinal))
                host = host[prefix.Length..];
        if (host is not ("youtube.com" or "youtu.be")) return null;

        return new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri.ToString();
    }

    private async Task<bool> ProtectedAvailableAsync(CancellationToken ct)
    {
        if (!gateway.IsConfigured || currentUser.TenantId is not { } tenantId) return false;
        return await tenants.Query().AnyAsync(t => t.Id == tenantId && t.ProtectedLiveEnabled, ct);
    }

    /// <summary>The host's own live input, created on first use, opened for this session.</summary>
    private async Task<string> OpenChannelAsync(Guid tenantId, Guid userId, CancellationToken ct)
    {
        try
        {
            var channel = await channels.Query().FirstOrDefaultAsync(c => c.UserId == userId, ct);
            if (channel is null)
            {
                channel = new LiveChannel
                {
                    TenantId = tenantId,
                    UserId = userId,
                    ProviderInputId = await gateway.CreateInputAsync($"muthabr-{tenantId:N}-{userId:N}", ct)
                };
                await channels.AddAsync(channel, ct);
            }
            await gateway.SetInputEnabledAsync(channel.ProviderInputId, true, ct);
            return channel.ProviderInputId;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "The streaming provider refused to open a live input for user {UserId}.", userId);
            throw new ConflictException(ValidationMessages.L(
                "The streaming service did not respond. Try again in a moment, or go live with a YouTube link.",
                "خدمة البث لم تستجب. حاول مرة أخرى بعد قليل، أو ابدأ البث برابط يوتيوب."));
        }
    }

    private async Task AdmitAsync(LiveSession session, Student student, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var viewer = await viewers.Query()
            .FirstOrDefaultAsync(v => v.LiveSessionId == session.Id && v.StudentId == student.Id, ct);
        if (viewer is not null)
        {
            Accrue(viewer, now); // a reload or a playback renewal — not a new arrival
            await unitOfWork.SaveChangesAsync(ct);
            return;
        }

        // A live lesson is a session like one in the room, so the fee rule of the QR pass at
        // the door applies — once, on the way in.
        var groupId = await enrollments.Query()
            .Where(LessonAudience.EnrolledIn(session.Lesson!, student.Id))
            .OrderBy(e => e.GroupId)
            .Select(e => e.GroupId)
            .FirstAsync(ct);
        if (!await payments.CanAttendSessionAsync(student.Id, groupId, sessionAlreadyAttended: false, ct))
            throw new ForbiddenAccessException(ValidationMessages.L(
                "This live lesson is locked until the fees are settled.",
                "هذه الحصة المباشرة مقفولة حتى سداد المصاريف."));

        await viewers.AddAsync(new LiveSessionViewer
        {
            TenantId = session.TenantId,
            LiveSessionId = session.Id,
            StudentId = student.Id,
            JoinedAtUtc = now,
            LastSeenAtUtc = now
        }, ct);
        await unitOfWork.SaveChangesAsync(ct);
    }

    /// <summary>Credits the time since the viewer was last heard from, unless they were away.</summary>
    private static void Accrue(LiveSessionViewer viewer, DateTime now)
    {
        var elapsed = (now - viewer.LastSeenAtUtc).TotalSeconds;
        if (elapsed > 0 && elapsed <= HeartbeatGraceSeconds)
            viewer.WatchedSeconds += elapsed;
        viewer.LastSeenAtUtc = now;
    }

    /// <summary>Flags the viewers who earned attendance (not yet saved) and returns their students.</summary>
    private async Task<List<Guid>> FlagAttendedViewersAsync(LiveSession session, CancellationToken ct)
    {
        var rows = await viewers.Query().Where(v => v.LiveSessionId == session.Id).ToListAsync(ct);
        if (rows.Count == 0) return [];

        var required = RequiredSeconds(
            (session.EndedAtUtc!.Value - session.StartedAtUtc).TotalSeconds,
            rows.Max(v => v.WatchedSeconds));
        var attended = rows.Where(v => v.WatchedSeconds > 0 && v.WatchedSeconds >= required).ToList();
        foreach (var viewer in attended) viewer.Attended = true;
        return attended.Select(v => v.StudentId).ToList();
    }

    /// <summary>
    /// Saves whatever the provider has finished recording from this session as lesson videos,
    /// then settles the session's recording state. Safe to repeat: a recording already saved
    /// is recognised by its provider id.
    /// </summary>
    private async Task SyncRecordingAsync(LiveSession session, CancellationToken ct)
    {
        if (session.Provider != LiveProvider.Cloudflare || session.RecordingStatus != LiveRecordingStatus.Pending
            || session.ProviderInputId is null || session.EndedAtUtc is not { } endedAt)
            return;

        var now = clock.UtcNow;
        session.RecordingCheckedAtUtc = now;

        IReadOnlyList<LiveRecording> recordings;
        try
        {
            recordings = await gateway.ListRecordingsAsync(session.ProviderInputId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not list the recordings of live session {SessionId}; it stays pending.", session.Id);
            await unitOfWork.SaveChangesAsync(ct);
            return;
        }

        // The input accepts broadcasts only while its host's session is open, so whatever it
        // started recording inside this window belongs to this session.
        var mine = recordings
            .Where(r => r.CreatedUtc >= session.StartedAtUtc - ClockSkew && r.CreatedUtc <= endedAt + ClockSkew)
            .OrderBy(r => r.CreatedUtc)
            .ToList();
        var ready = mine.Where(r => r.IsReady && !r.IsLive).ToList();
        var readyIds = ready.Select(r => r.VideoId).ToList();
        var savedIds = await resources.Query()
            .Where(r => r.LessonId == session.LessonId && r.StreamVideoId != null && readyIds.Contains(r.StreamVideoId))
            .Select(r => r.StreamVideoId!)
            .ToListAsync(ct);

        var added = new List<LessonResource>();
        var failed = 0;
        var sortOrder = await NextSortOrderAsync(session.LessonId, ct);
        foreach (var recording in ready.Where(r => !savedIds.Contains(r.VideoId)))
        {
            try
            {
                await gateway.ProtectVideoAsync(recording.VideoId, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Never hand out a recording that could be played without a signed URL.
                logger.LogWarning(ex, "Could not protect recording {VideoId} of live session {SessionId}; it is not saved yet.", recording.VideoId, session.Id);
                failed++;
                continue;
            }

            var resource = new LessonResource
            {
                TenantId = session.TenantId,
                LessonId = session.LessonId,
                ResourceType = LessonResourceType.Video,
                // A broadcast that dropped and resumed arrives as several recordings.
                FileName = RecordingTitle(session, savedIds.Count + added.Count + 1),
                StreamVideoId = recording.VideoId,
                ContentType = "application/vnd.apple.mpegurl",
                SortOrder = sortOrder++
            };
            await resources.AddAsync(resource, ct);
            added.Add(resource);
        }

        var unfinished = mine.Count - ready.Count + failed;
        var age = now - endedAt;
        if (unfinished == 0 || age >= RecordingGiveUpAfter)
        {
            if (savedIds.Count + added.Count > 0)
                session.RecordingStatus = LiveRecordingStatus.Saved;
            else if (age >= NoRecordingAfter)
                session.RecordingStatus = LiveRecordingStatus.Unavailable;
        }
        if (added.Count > 0)
            session.RecordingResourceId ??= added[0].Id;
        await unitOfWork.SaveChangesAsync(ct);

        if (added.Count == 0) return;

        // Marking them present credited the videos the lesson had at that moment; the
        // recording of the very class they sat arrives later and must not gate them.
        var attendedIds = await viewers.Query()
            .Where(v => v.LiveSessionId == session.Id && v.Attended)
            .Select(v => v.StudentId)
            .ToListAsync(ct);
        await lessonWatch.MarkLessonWatchedAsync(session.LessonId, attendedIds, ct);
    }

    private async Task<LiveSessionDto> ToStaffDtoAsync(LiveSession session, CancellationToken ct)
    {
        var rows = viewers.Query().Where(v => v.LiveSessionId == session.Id);
        if (session.Status == LiveSessionStatus.Ended)
            return ToDto(session) with
            {
                ViewerCount = await rows.CountAsync(ct),
                AttendedCount = await rows.CountAsync(v => v.Attended, ct)
            };

        var since = clock.UtcNow.AddSeconds(-HeartbeatGraceSeconds);
        return ToDto(session) with
        {
            ViewerCount = await rows.CountAsync(v => v.LastSeenAtUtc >= since, ct),
            OnAir = session.Provider == LiveProvider.Cloudflare ? await IsOnAirAsync(session, ct) : null
        };
    }

    private async Task<bool?> IsOnAirAsync(LiveSession session, CancellationToken ct)
    {
        try
        {
            var recordings = await gateway.ListRecordingsAsync(session.ProviderInputId!, ct);
            return recordings.Any(r => r.IsLive);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not ask the streaming provider whether session {SessionId} is on air.", session.Id);
            return null;
        }
    }

    private async Task<int> NextSortOrderAsync(Guid lessonId, CancellationToken ct)
    {
        var max = await resources.Query()
            .Where(r => r.LessonId == lessonId)
            .Select(r => (int?)r.SortOrder)
            .MaxAsync(ct);
        return (max ?? 0) + 1;
    }

    private static string RecordingTitle(LiveSession session, int part)
    {
        // Invariant: an Arabic request culture must not turn the date into another calendar.
        var date = session.StartedAtUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var title = ValidationMessages.L(
            $"Live lesson recording — {date}",
            $"تسجيل الحصة المباشرة — {date}");
        return part > 1 ? $"{title} ({part})" : title;
    }

    private static LiveSessionDto ToDto(LiveSession s) => new(
        s.Id, s.LessonId, s.Provider, s.Status, s.StartedAtUtc, s.EndedAtUtc, s.RecordingStatus);
}
