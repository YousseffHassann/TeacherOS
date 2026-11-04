using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Mastery;

public enum ParentReportStatus
{
    /// <summary>Will be sent.</summary>
    Ready = 1,
    /// <summary>No new results or practice this week; nothing to tell.</summary>
    NothingNew = 2,
    /// <summary>The parents already got this week's report.</summary>
    AlreadySent = 3,
    /// <summary>No parent with a portal account or a phone number is linked.</summary>
    NoParents = 4
}

/// <summary>One student's report as it would go out now.</summary>
public sealed record ParentReportPreviewDto(
    Guid StudentId, string StudentName, string? StudentNameAr, ParentReportStatus Status,
    string? Title, string? Message, int ParentCount, DateTime? LastSentAtUtc);

public sealed record ParentReportSettingsDto(bool WeeklyEnabled, string Language);

public sealed record GroupParentReportsDto(
    Guid GroupId, string GroupName, ParentReportSettingsDto Settings, IReadOnlyList<ParentReportPreviewDto> Students);

/// <param name="StudentIds">Limits the send to these students; null sends every Ready one.</param>
public sealed record SendParentReportsRequest(IReadOnlyList<Guid>? StudentIds);

/// <param name="WhatsAppContacts">Tap-to-send links for parents with a phone number, offered
/// only when the center has no WhatsApp gateway to send them automatically.</param>
public sealed record SendParentReportsResultDto(
    int SentCount, int RecipientCount, int SkippedCount, IReadOnlyList<WhatsAppContactDto> WhatsAppContacts);

public interface IParentReportService
{
    /// <summary>Every active student of the group with the report their parents would get now.</summary>
    Task<GroupParentReportsDto> PreviewGroupAsync(Guid groupId, CancellationToken ct = default);
    /// <summary>Sends the Ready reports of the group (or of the chosen students).</summary>
    Task<SendParentReportsResultDto> SendGroupAsync(Guid groupId, SendParentReportsRequest request, CancellationToken ct = default);
    Task<ParentReportSettingsDto> GetSettingsAsync(CancellationToken ct = default);
    Task<ParentReportSettingsDto> UpdateSettingsAsync(ParentReportSettingsDto settings, CancellationToken ct = default);
    /// <summary>The Friday job, run under one center's scope: every enrolled student's Ready report.</summary>
    Task<int> RunScheduledAsync(CancellationToken ct = default);
}

/// <summary>
/// The weekly progress report parents receive: the mastery map in a few WhatsApp-sized lines
/// (see <see cref="ParentReportComposer"/>). A student's parents hear at most one report a
/// week, and only in a week with new results or practice, so the message stays welcome.
/// </summary>
public sealed class ParentReportService(
    IMasteryService mastery,
    INotificationService notifications,
    WhatsAppContactsBuilder whatsAppContacts,
    IWhatsAppSenderResolver whatsAppResolver,
    IRepository<ParentReport> reports,
    IRepository<RematchSet> rematchSets,
    IRepository<Student> students,
    IRepository<StudentParent> studentParents,
    IRepository<Parent> parents,
    IRepository<Group> groups,
    IRepository<GroupStudent> enrollments,
    IRepository<Tenant> tenants,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock) : IParentReportService
{
    /// <summary>A report sent this recently counts as this week's.</summary>
    public static readonly TimeSpan OncePer = TimeSpan.FromDays(6);

    private sealed record Draft(Student Student, ParentReportPreviewDto Preview);

    public async Task<GroupParentReportsDto> PreviewGroupAsync(Guid groupId, CancellationToken ct = default)
    {
        var group = await RequireGroupAsync(groupId, ct);
        var tenant = await RequireTenantAsync(ct);
        var drafts = await DraftAsync(await GroupStudentsAsync(groupId, ct), tenant, ct);
        return new GroupParentReportsDto(group.Id, group.Name, Settings(tenant), drafts.Select(d => d.Preview).ToList());
    }

    public async Task<SendParentReportsResultDto> SendGroupAsync(
        Guid groupId, SendParentReportsRequest request, CancellationToken ct = default)
    {
        await RequireGroupAsync(groupId, ct);
        var tenant = await RequireTenantAsync(ct);
        var members = await GroupStudentsAsync(groupId, ct);
        if (request.StudentIds is { } chosen)
            members = members.Where(s => chosen.Contains(s.Id)).ToList();

        var drafts = await DraftAsync(members, tenant, ct);
        var (sent, reached) = await SendAsync(drafts, tenant, ParentReportTrigger.Manual, ct);

        var contacts = new List<WhatsAppContactDto>();
        var route = whatsAppResolver.Resolve(tenant.WhatsAppGateway, tenant.WhatsAppIdInstance, tenant.WhatsAppApiToken, tenant.NexusWaInstanceId);
        if (!route.CanSend)
            foreach (var draft in sent)
                contacts.AddRange(await whatsAppContacts.ForParentsAsync(
                    [draft.Student.Id], $"{draft.Preview.Title}\n\n{draft.Preview.Message}", ct));

        return new SendParentReportsResultDto(sent.Count, reached, drafts.Count - sent.Count, contacts);
    }

    public async Task<ParentReportSettingsDto> GetSettingsAsync(CancellationToken ct = default) =>
        Settings(await RequireTenantAsync(ct));

    public async Task<ParentReportSettingsDto> UpdateSettingsAsync(ParentReportSettingsDto settings, CancellationToken ct = default)
    {
        if (settings.Language is not ("ar" or "en"))
            throw new ConflictException(ValidationMessages.L("Choose Arabic or English.", "اختر العربية أو الإنجليزية."));
        var tenant = await RequireTenantAsync(ct);
        tenant.WeeklyParentReportsEnabled = settings.WeeklyEnabled;
        tenant.ParentReportLanguage = settings.Language;
        await unitOfWork.SaveChangesAsync(ct);
        return Settings(tenant);
    }

    public async Task<int> RunScheduledAsync(CancellationToken ct = default)
    {
        var tenant = await RequireTenantAsync(ct);
        if (!tenant.WeeklyParentReportsEnabled) return 0;

        var studentIds = await enrollments.Query()
            .Where(e => e.Status == GroupStudentStatus.Active)
            .Select(e => e.StudentId)
            .Distinct()
            .ToListAsync(ct);
        var enrolled = await students.Query().Where(s => studentIds.Contains(s.Id)).ToListAsync(ct);
        var (sent, _) = await SendAsync(await DraftAsync(enrolled, tenant, ct), tenant, ParentReportTrigger.Scheduled, ct);
        return sent.Count;
    }

    // -----------------------------------------------------------------------

    private async Task<(List<Draft> Sent, int Reached)> SendAsync(
        IReadOnlyList<Draft> drafts, Tenant tenant, ParentReportTrigger trigger, CancellationToken ct)
    {
        var sent = new List<Draft>();
        var reached = 0;
        foreach (var draft in drafts.Where(d => d.Preview.Status == ParentReportStatus.Ready))
        {
            var count = await notifications.SendProgressReportAsync(draft.Student.Id, draft.Preview.Title!, draft.Preview.Message!, ct);
            await reports.AddAsync(new ParentReport
            {
                TenantId = tenant.Id,
                StudentId = draft.Student.Id,
                SentAtUtc = clock.UtcNow,
                Trigger = trigger,
                Language = tenant.ParentReportLanguage,
                Message = draft.Preview.Message!,
                RecipientCount = count,
                SentByUserId = trigger == ParentReportTrigger.Manual ? currentUser.UserId : null
            }, ct);
            // Saved per student: a failure halfway must not let the next run resend the first half.
            await unitOfWork.SaveChangesAsync(ct);
            sent.Add(draft);
            reached += count;
        }
        return (sent, reached);
    }

    private async Task<List<Draft>> DraftAsync(IReadOnlyList<Student> list, Tenant tenant, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var ids = list.Select(s => s.Id).ToList();
        var arabic = tenant.ParentReportLanguage != "en";

        var lastSent = (await reports.Query()
                .Where(r => ids.Contains(r.StudentId))
                .GroupBy(r => r.StudentId)
                .Select(g => new { StudentId = g.Key, At = g.Max(r => r.SentAtUtc) })
                .ToListAsync(ct))
            .ToDictionary(r => r.StudentId, r => r.At);

        var links = await studentParents.Query()
            .Where(l => ids.Contains(l.StudentId))
            .Join(parents.Query(), l => l.ParentId, p => p.Id, (l, p) => new { l.StudentId, p.UserId, p.PhoneNumber })
            .ToListAsync(ct);
        var parentCount = links
            .Where(l => l.UserId != null || !string.IsNullOrWhiteSpace(l.PhoneNumber))
            .GroupBy(l => l.StudentId)
            .ToDictionary(g => g.Key, g => g.Count());

        var weekAgo = now - ParentReportComposer.Week;
        var practice = (await rematchSets.Query()
                .Where(s => ids.Contains(s.StudentId) && s.Status == RematchStatus.Completed && s.CompletedAtUtc >= weekAgo)
                .GroupBy(s => s.StudentId)
                .Select(g => new { StudentId = g.Key, Rounds = g.Count(), Correct = g.Sum(s => s.CorrectCount), Questions = g.Sum(s => s.QuestionCount) })
                .ToListAsync(ct))
            .ToDictionary(p => p.StudentId);

        var drafts = new List<Draft>();
        foreach (var student in list.OrderBy(s => s.FirstName).ThenBy(s => s.LastName))
        {
            var map = await mastery.GetStudentAsync(student.Id, null, ParentReportComposer.Week, ct);
            practice.TryGetValue(student.Id, out var p);
            var input = new ParentReportInput(
                student.FullName, Blank(student.FullNameAr), tenant.Name, tenant.NameAr, map.Topics,
                p?.Rounds ?? 0, p?.Correct ?? 0, p?.Questions ?? 0, now);
            var composed = ParentReportComposer.Compose(input, arabic);
            var sentAt = lastSent.TryGetValue(student.Id, out var at) ? at : (DateTime?)null;
            var parentsLinked = parentCount.GetValueOrDefault(student.Id);

            var status = parentsLinked == 0 ? ParentReportStatus.NoParents
                : sentAt is { } s && s > now - OncePer ? ParentReportStatus.AlreadySent
                : !ParentReportComposer.HasNews(input) ? ParentReportStatus.NothingNew
                : ParentReportStatus.Ready;

            drafts.Add(new Draft(student, new ParentReportPreviewDto(
                student.Id, student.FullName, Blank(student.FullNameAr), status,
                composed.Title, composed.Message, parentsLinked, sentAt)));
        }
        return drafts;
    }

    private async Task<List<Student>> GroupStudentsAsync(Guid groupId, CancellationToken ct) =>
        await enrollments.Query()
            .Where(e => e.GroupId == groupId && e.Status == GroupStudentStatus.Active)
            .Select(e => e.Student!)
            .ToListAsync(ct);

    private async Task<Group> RequireGroupAsync(Guid groupId, CancellationToken ct) =>
        await groups.GetByIdAsync(groupId, ct) ?? throw new NotFoundException(nameof(Group), groupId);

    private async Task<Tenant> RequireTenantAsync(CancellationToken ct)
    {
        var tenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));
        return await tenants.Query().FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw new NotFoundException(nameof(Tenant), tenantId);
    }

    private static ParentReportSettingsDto Settings(Tenant tenant) =>
        new(tenant.WeeklyParentReportsEnabled, tenant.ParentReportLanguage == "en" ? "en" : "ar");

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
