using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Common;
using TeacherOS.Domain.Identity;
using TeacherOS.Infrastructure.Persistence;

namespace TeacherOS.UnitTests;

public sealed class FakeClock : IClock
{
    public DateTime UtcNow { get; set; } = new(2026, 7, 5, 12, 0, 0, DateTimeKind.Utc);
}

public sealed class FakeCurrentUser : ICurrentUser
{
    public bool IsAuthenticated { get; set; } = true;
    public Guid? UserId { get; set; } = Guid.NewGuid();
    public string? Email { get; set; } = "test@teacheros.local";
    public Guid? TenantId { get; set; }
    public IReadOnlyCollection<string> Roles { get; set; } = [RoleNames.Teacher];
    public bool IsInRole(string role) => Roles.Contains(role);
}

public sealed class FakeTenantProvider : ITenantProvider
{
    public Guid? TenantId { get; set; }
    public bool BypassTenantScope { get; set; }
}

/// <summary>
/// Test stand-in for the anonymous-request scope switch: in production
/// <c>CurrentUserService</c>/<c>TenantProvider</c> consult the override, so Set() re-scopes
/// the tenant query filter mid-request. The fakes don't consult it, so this double pushes
/// the values into them directly to reproduce the same effect.
/// </summary>
public sealed class FakeExecutionContextOverride(
    FakeCurrentUser currentUser, FakeTenantProvider tenantProvider) : IExecutionContextOverride
{
    public bool IsActive { get; private set; }
    public Guid? TenantId { get; private set; }
    public Guid? UserId { get; private set; }
    public IReadOnlyCollection<string> Roles { get; private set; } = [];

    public void Set(Guid tenantId, Guid? userId, IReadOnlyCollection<string>? roles = null)
    {
        TenantId = tenantId;
        UserId = userId;
        Roles = roles ?? [];
        IsActive = true;
        currentUser.TenantId = tenantId;
        currentUser.UserId = userId;
        currentUser.Roles = Roles;
        tenantProvider.TenantId = tenantId;
    }
}

public sealed class FakeJwtTokenService : IJwtTokenService
{
    public AccessTokenResult CreateAccessToken(User user, IReadOnlyCollection<string> roles) =>
        new($"fake-token-{user.Id:N}", 3600);
}

public sealed class FakeEmailSender : IEmailSender
{
    public bool IsConfigured { get; set; } = true;
    public List<(string To, string Subject, string Body)> Sent { get; } = [];

    public Task<bool> SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        if (!IsConfigured) return Task.FromResult(false);
        Sent.Add((to, subject, body));
        return Task.FromResult(true);
    }
}

public sealed class FakeTelegramSender : ITelegramSender
{
    public bool IsConfigured { get; set; }
    public List<(long ChatId, string Text)> Sent { get; } = [];

    public Task<string?> GetBotUsernameAsync(CancellationToken ct = default) =>
        Task.FromResult<string?>(IsConfigured ? "TeacherOSTestBot" : null);

    public Task<bool> SendAsync(long chatId, string text, CancellationToken ct = default)
    {
        if (!IsConfigured) return Task.FromResult(false);
        Sent.Add((chatId, text));
        return Task.FromResult(true);
    }
}

public sealed class FakeWhatsAppSender : IWhatsAppSender
{
    public bool IsConfigured { get; set; } = true;
    public List<(string Digits, string Text)> Sent { get; } = [];

    public Task<bool> SendAsync(string phoneDigits, string text, CancellationToken ct = default)
    {
        if (!IsConfigured) return Task.FromResult(false);
        Sent.Add((phoneDigits, text));
        return Task.FromResult(true);
    }

    public Task<bool> SendAsync(string idInstance, string apiToken, string phoneDigits, string text, CancellationToken ct = default)
    {
        Sent.Add((phoneDigits, text));
        return Task.FromResult(true);
    }

    public Task<WhatsAppInstanceState> GetInstanceStateAsync(string idInstance, string apiToken, CancellationToken ct = default) =>
        Task.FromResult(new WhatsAppInstanceState("authorized", null, null));
}

/// <summary>Routes every gateway choice to one fake sender, with the classic
/// credential rule (instance + token both present = tenant instance).</summary>
public sealed class FakeWhatsAppSenderResolver(IWhatsAppSender sender) : IWhatsAppSenderResolver
{
    public List<TeacherOS.Domain.Tenancy.TenantWhatsAppGateway?> ResolvedGateways { get; } = [];

    public TenantWhatsAppRoute Resolve(
        TeacherOS.Domain.Tenancy.TenantWhatsAppGateway? gateway,
        string? waPilotIdInstance, string? waPilotApiToken, string? nexusWaInstanceId)
    {
        ResolvedGateways.Add(gateway);
        return new TenantWhatsAppRoute(sender, waPilotIdInstance, waPilotApiToken,
            !string.IsNullOrWhiteSpace(waPilotIdInstance) && !string.IsNullOrWhiteSpace(waPilotApiToken));
    }
}

public sealed class FakeNotificationService : TeacherOS.Application.Notifications.INotificationService
{
    public List<(Guid StudentId, DateTime Date)> AbsenceAlerts { get; } = [];

    public Task<TeacherOS.Application.Common.PagedResult<TeacherOS.Application.Notifications.MyNotificationDto>> GetMyAsync(int page, int pageSize, CancellationToken ct = default) =>
        Task.FromResult(new TeacherOS.Application.Common.PagedResult<TeacherOS.Application.Notifications.MyNotificationDto>([], 1, pageSize, 0));
    public Task<int> GetMyUnreadCountAsync(CancellationToken ct = default) => Task.FromResult(0);
    public Task MarkReadAsync(Guid notificationId, CancellationToken ct = default) => Task.CompletedTask;
    public Task MarkAllReadAsync(CancellationToken ct = default) => Task.CompletedTask;
    public Task<TeacherOS.Application.Notifications.ReminderResultDto> AnnounceAsync(TeacherOS.Application.Notifications.AnnouncementRequest request, CancellationToken ct = default) =>
        Task.FromResult(new TeacherOS.Application.Notifications.ReminderResultDto(0));
    public Task<TeacherOS.Application.Notifications.ReminderResultDto> SendPaymentRemindersAsync(CancellationToken ct = default) =>
        Task.FromResult(new TeacherOS.Application.Notifications.ReminderResultDto(0));
    public Task<TeacherOS.Application.Notifications.ReminderResultDto> SendHomeworkRemindersAsync(Guid assignmentId, CancellationToken ct = default) =>
        Task.FromResult(new TeacherOS.Application.Notifications.ReminderResultDto(0));
    public Task NotifyAbsenceAsync(Guid studentId, DateTime sessionDateUtc, CancellationToken ct = default)
    {
        AbsenceAlerts.Add((studentId, sessionDateUtc));
        return Task.CompletedTask;
    }

    public List<(Guid StudentId, string ExamTitle, decimal Score, decimal MaxScore, bool IsUpdate)> GradeAlerts { get; } = [];
    public Task NotifyExamGradedAsync(Guid studentId, string examTitle, decimal score, decimal maxScore, bool isUpdate = false, CancellationToken ct = default)
    {
        GradeAlerts.Add((studentId, examTitle, score, maxScore, isUpdate));
        return Task.CompletedTask;
    }

    public List<(Guid StudentId, string Title, string Message)> ProgressReports { get; } = [];
    /// <summary>What SendProgressReportAsync reports as reached, per call.</summary>
    public int ProgressReportReach { get; set; } = 1;
    public Task<int> SendProgressReportAsync(Guid studentId, string title, string message, CancellationToken ct = default)
    {
        ProgressReports.Add((studentId, title, message));
        return Task.FromResult(ProgressReportReach);
    }

    public List<(Guid StudentId, string ArenaTitle, int Rank, int Players, int Xp)> ArenaResults { get; } = [];
    public Task NotifyArenaResultAsync(Guid studentId, string arenaTitle, int rank, int playerCount, int xpEarned, CancellationToken ct = default)
    {
        ArenaResults.Add((studentId, arenaTitle, rank, playerCount, xpEarned));
        return Task.CompletedTask;
    }

    public List<(Guid LessonId, string LessonTitle, IReadOnlyCollection<Guid> StudentIds)> LiveLessonAlerts { get; } = [];
    public Task NotifyLiveLessonStartedAsync(Guid lessonId, string lessonTitle, IReadOnlyCollection<Guid> studentIds, CancellationToken ct = default)
    {
        LiveLessonAlerts.Add((lessonId, lessonTitle, studentIds));
        return Task.CompletedTask;
    }

    public List<(Guid StudentId, decimal Amount, string Reference)> Receipts { get; } = [];
    public Task SendPaymentReceiptAsync(Guid studentId, decimal amount, string currencyCode, string referenceNumber, CancellationToken ct = default)
    {
        Receipts.Add((studentId, amount, referenceNumber));
        return Task.CompletedTask;
    }

    /// <summary>Makes the lesson discussion alerts throw, as a broken channel would.</summary>
    public bool FailCommentAlerts { get; set; }

    public List<(Guid LessonId, string AuthorName, string Body, Guid? RepliedToUserId, IReadOnlyCollection<Guid> StaffUserIds)> CommentAlerts { get; } = [];
    public Task NotifyLessonCommentAsync(
        Guid lessonId, string lessonTitle, string authorName, string body,
        Guid? repliedToUserId, IReadOnlyCollection<Guid> staffUserIds, CancellationToken ct = default)
    {
        if (FailCommentAlerts) throw new InvalidOperationException("alert channel down");
        CommentAlerts.Add((lessonId, authorName, body, repliedToUserId, staffUserIds));
        return Task.CompletedTask;
    }

    public List<(Guid LessonId, string ReactorName, string Emoji, Guid CommentAuthorUserId)> ReactionAlerts { get; } = [];
    public Task NotifyLessonCommentReactionAsync(
        Guid lessonId, string lessonTitle, string reactorName, string emoji, string commentBody,
        Guid commentAuthorUserId, CancellationToken ct = default)
    {
        if (FailCommentAlerts) throw new InvalidOperationException("alert channel down");
        ReactionAlerts.Add((lessonId, reactorName, emoji, commentAuthorUserId));
        return Task.CompletedTask;
    }
}

public sealed class FakeNotificationDispatcher : TeacherOS.Application.Notifications.INotificationDispatcher
{
    public List<(TeacherOS.Domain.Notifications.Notification Notification, IReadOnlyCollection<Guid> UserIds)> Dispatched { get; } = [];

    public Task DispatchAsync(
        TeacherOS.Domain.Notifications.Notification notification, IReadOnlyCollection<Guid> userIds, CancellationToken ct = default)
    {
        Dispatched.Add((notification, userIds));
        return Task.CompletedTask;
    }
}

/// <summary>In-memory <see cref="IFileStorage"/>: no disk, records deletions for assertions.</summary>
public sealed class FakeFileStorage : IFileStorage
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
    public List<string> Deleted { get; } = [];

    public async Task<string> SaveAsync(string category, string extension, Stream content, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        var path = $"{category}/{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        Files[path] = buffer.ToArray();
        return path;
    }

    public string GetPhysicalPath(string storedPath) => "/fake-storage/" + storedPath;
    public Stream OpenRead(string storedPath) => new MemoryStream(Files[storedPath]);
    public bool Exists(string storedPath) => Files.ContainsKey(storedPath);

    public void Delete(string storedPath)
    {
        Files.Remove(storedPath);
        Deleted.Add(storedPath);
    }
}

/// <summary>
/// In-memory <see cref="IObjectStorage"/>. Off by default, like an unconfigured bucket;
/// records what was stored and deleted, and signs URLs in a readable, assertable form —
/// or, with <see cref="SignsUrls"/> off, behaves like a relay-only provider (TeraBox).
/// </summary>
public sealed class FakeObjectStorage : IObjectStorage
{
    public bool IsConfigured { get; set; }
    public bool SignsUrls { get; set; } = true;
    /// <summary>Makes every provider call throw, as an outage would.</summary>
    public bool Unreachable { get; set; }
    public Dictionary<string, (byte[] Bytes, long Length, string ContentType)> Objects { get; } = new(StringComparer.Ordinal);
    public List<string> Deleted { get; } = [];

    public async Task<string> SaveAsync(
        string category, string extension, Stream content, long length, string contentType,
        CancellationToken ct = default)
    {
        Call();
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        var key = $"{category}/{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
        Objects[key] = (buffer.ToArray(), length, contentType);
        return key;
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        Call();
        Objects.Remove(key);
        Deleted.Add(key);
        return Task.CompletedTask;
    }

    public bool CanRead(string key) => IsConfigured;

    public string? CreateReadUrl(string key, TimeSpan lifetime)
    {
        Call();
        return SignsUrls ? ReadUrlFor(key, lifetime) : null;
    }

    public Task<ObjectRange> OpenRangeAsync(string key, long? start, long? end, CancellationToken ct = default)
    {
        Call();
        var bytes = Objects[key].Bytes;
        var from = start ?? 0;
        var to = Math.Min(end ?? bytes.Length - 1, bytes.Length - 1);
        var slice = from <= to ? bytes[(int)from..((int)to + 1)] : [];
        return Task.FromResult(new ObjectRange(new MemoryStream(slice), from, to, bytes.Length));
    }

    public static string ReadUrlFor(string key, TimeSpan lifetime) =>
        $"https://bucket.example/{key}?expires={(int)lifetime.TotalSeconds}";

    private void Call()
    {
        if (!IsConfigured) throw new InvalidOperationException("Object storage is not configured.");
        if (Unreachable) throw new HttpRequestException("Object storage is unreachable.");
    }
}

/// <summary>Uploads for the answer-photo tests: just enough bytes to pass the signature check.</summary>
public static class TestPhotos
{
    private static readonly byte[] JpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46];

    public static TeacherOS.Application.Lessons.FileUpload Jpeg(string fileName = "page.jpg") => Upload(JpegBytes, fileName);

    public static TeacherOS.Application.Lessons.FileUpload Upload(byte[] bytes, string fileName) =>
        new(new MemoryStream(bytes), fileName, null, bytes.Length);
}

/// <summary>The stub's canned replies presented as a working AI, so the AI path can be exercised
/// offline. (The bare stub reports itself offline and the question bank ignores it.)</summary>
public sealed class CannedCompletionProvider : TeacherOS.Application.Ai.IAiCompletionProvider
{
    private readonly TeacherOS.Infrastructure.Ai.StubCompletionProvider _stub = new();

    public Task<TeacherOS.Application.Ai.AiCompletion> CompleteAsync(
        TeacherOS.Application.Ai.AiPrompt prompt, CancellationToken ct = default) => _stub.CompleteAsync(prompt, ct);
}

/// <summary>OCR that always reads the same three questions.</summary>
public sealed class CannedOcrProvider : TeacherOS.Application.Ai.IOcrProvider
{
    public Task<string> ExtractTextAsync(byte[] content, string mediaType, CancellationToken ct = default) =>
        Task.FromResult("1. What is polymorphism?\n2. True or false: a subclass can override a virtual method.\n3. Define encapsulation.");
}

/// <summary>Deterministic stream tokens: "tok-{resourceId:N}" validates only for that resource.</summary>
public sealed class FakeStreamTokenService : IStreamTokenService
{
    public List<(Guid ResourceId, Guid UserId, TimeSpan Lifetime)> Issued { get; } = [];
    public List<(Guid ResourceId, Guid UserId, DateTime ExpiresUtc)> IssuedUntil { get; } = [];

    public string Issue(Guid resourceId, Guid userId, TimeSpan lifetime)
    {
        Issued.Add((resourceId, userId, lifetime));
        return TokenFor(resourceId);
    }

    public string IssueUntil(Guid resourceId, Guid userId, DateTime expiresUtc)
    {
        IssuedUntil.Add((resourceId, userId, expiresUtc));
        return TokenFor(resourceId);
    }

    public StreamTokenValidation Validate(string token, Guid resourceId) =>
        token == TokenFor(resourceId)
            ? new StreamTokenValidation(true, Guid.NewGuid(), null)
            : new StreamTokenValidation(false, null, "Stream token is invalid.");

    public static string TokenFor(Guid resourceId) => $"tok-{resourceId:N}";
}

/// <summary>
/// Scripted streaming provider: tests put <see cref="Recordings"/> in whatever state the
/// provider would report, and read back which inputs were opened and which videos touched.
/// </summary>
public sealed class FakeLiveStreamGateway : ILiveStreamGateway
{
    public bool IsConfigured { get; set; } = true;
    /// <summary>Makes every provider call throw, as an outage would.</summary>
    public bool Unreachable { get; set; }
    public List<string> CreatedInputs { get; } = [];
    public Dictionary<string, bool> InputEnabled { get; } = [];
    public List<LiveRecording> Recordings { get; } = [];
    public List<string> ProtectedVideos { get; } = [];
    public List<string> DeletedVideos { get; } = [];

    public Task<string> CreateInputAsync(string name, CancellationToken ct = default)
    {
        Call();
        var id = $"input-{CreatedInputs.Count + 1}";
        CreatedInputs.Add(id);
        return Task.FromResult(id);
    }

    public Task<LiveIngest> GetIngestAsync(string inputId, CancellationToken ct = default)
    {
        Call();
        return Task.FromResult(new LiveIngest("rtmps://live.test:443/live/", $"key-{inputId}"));
    }

    public Task SetInputEnabledAsync(string inputId, bool enabled, CancellationToken ct = default)
    {
        Call();
        InputEnabled[inputId] = enabled;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<LiveRecording>> ListRecordingsAsync(string inputId, CancellationToken ct = default)
    {
        Call();
        return Task.FromResult<IReadOnlyList<LiveRecording>>(Recordings.ToList());
    }

    public Task ProtectVideoAsync(string videoId, CancellationToken ct = default)
    {
        Call();
        ProtectedVideos.Add(videoId);
        return Task.CompletedTask;
    }

    public Task DeleteVideoAsync(string videoId, CancellationToken ct = default)
    {
        Call();
        DeletedVideos.Add(videoId);
        return Task.CompletedTask;
    }

    public string CreatePlaybackUrl(string inputOrVideoId, TimeSpan lifetime) => PlaybackUrlFor(inputOrVideoId, lifetime);

    public static string PlaybackUrlFor(string inputOrVideoId, TimeSpan lifetime) =>
        $"https://stream.test/{inputOrVideoId}/manifest/video.m3u8?ttl={(int)lifetime.TotalSeconds}";

    private void Call()
    {
        if (Unreachable) throw new HttpRequestException("The streaming provider is unreachable.");
    }
}

/// <summary>In-memory database harness wiring the real repositories and unit of work.</summary>
/// <summary>Signed poster/logo URLs over the deterministic fake tokens, for services that hand them out.</summary>
public static class TestImageUrls
{
    public static TeacherOS.Application.Common.SignedImageUrls Create(
        IStreamTokenService? tokens = null, ICurrentUser? user = null, IClock? clock = null) =>
        new(tokens ?? new FakeStreamTokenService(), user ?? new FakeCurrentUser(), clock ?? new FakeClock());
}

public sealed class TestDb : IDisposable
{
    private readonly DbContextOptions<AppDbContext> _options;
    public AppDbContext Context { get; }
    public FakeTenantProvider TenantProvider { get; }

    /// <summary>Runs once, inside the next SaveChanges, before it writes — the window where a
    /// concurrent request's commit lands in a real race. Pair with <see cref="OpenConcurrentContext"/>.</summary>
    public Func<Task>? BeforeNextSave { get; set; }

    public TestDb(FakeTenantProvider? tenantProvider = null)
    {
        TenantProvider = tenantProvider ?? new FakeTenantProvider();
        _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"teacheros-tests-{Guid.NewGuid():N}")
            .AddInterceptors(new BeforeSaveHook(this))
            .Options;
        Context = new AppDbContext(_options, TenantProvider);
    }

    /// <summary>Another context over the same database — a concurrent request, whose commits
    /// the main <see cref="Context"/> does not see in the entities it already tracks.</summary>
    public AppDbContext OpenConcurrentContext() => new(_options, TenantProvider);

    private sealed class BeforeSaveHook(TestDb db) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (db.BeforeNextSave is { } hook)
            {
                db.BeforeNextSave = null; // cleared first: the hook's own save must not re-enter
                await hook();
            }
            return result;
        }
    }

    public IRepository<TEntity> Repo<TEntity>() where TEntity : BaseEntity => new Repository<TEntity>(Context);
    public IUnitOfWork UnitOfWork => new UnitOfWork(Context);

    /// <summary>The answer-photo store over this database, issuing URLs for <paramref name="user"/>.
    /// Pass a <paramref name="storage"/> to inspect the stored files.</summary>
    public TeacherOS.Application.Assessments.AnswerPhotoStore AnswerPhotos(ICurrentUser user, FakeFileStorage? storage = null) => new(
        Repo<TeacherOS.Domain.Assessments.AnswerPhoto>(), storage ?? new FakeFileStorage(), new FakeStreamTokenService(),
        user, UnitOfWork, Microsoft.Extensions.Options.Options.Create(new TeacherOS.Application.Common.AppOptions()));

    public void Dispose() => Context.Dispose();
}

/// <summary>Records pushes instead of sending them; <see cref="Results"/> scripts what the
/// push service "answers" per endpoint (default: sent). Thread-safe — delivery is parallel.</summary>
public sealed class FakeWebPushSender : IWebPushSender
{
    private readonly List<(string Endpoint, string P256dh, string Auth, string Payload)> _sent = [];

    public bool IsConfigured { get; set; } = true;
    public string? PublicKey => IsConfigured ? "test-vapid-public-key" : null;
    public Dictionary<string, WebPushSendResult> Results { get; } = [];
    public IReadOnlyList<(string Endpoint, string P256dh, string Auth, string Payload)> Sent
    {
        get { lock (_sent) return _sent.ToList(); }
    }

    public Task<WebPushSendResult> SendAsync(string endpoint, string p256dh, string auth, string payload, CancellationToken ct = default)
    {
        lock (_sent) _sent.Add((endpoint, p256dh, auth, payload));
        return Task.FromResult(Results.GetValueOrDefault(endpoint, WebPushSendResult.Sent));
    }
}
