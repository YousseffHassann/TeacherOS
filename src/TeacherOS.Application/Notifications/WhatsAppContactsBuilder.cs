using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;

namespace TeacherOS.Application.Notifications;

/// <summary>
/// Builds wa.me tap-to-send contact lists for a set of students. WhatsApp has no
/// send API in this deployment — staff tap each contact to send the prefilled text,
/// which opens with the center's name and the Muthabr mark like every other chat message.
/// </summary>
public sealed class WhatsAppContactsBuilder(
    IRepository<Student> students,
    IRepository<StudentParent> studentParents,
    IRepository<Parent> parents,
    IRepository<Tenant> tenants,
    IOptions<AppOptions> appOptions)
{
    /// <summary>Students themselves plus their parents (announcements, reminders).</summary>
    public Task<List<WhatsAppContactDto>> ForFamiliesAsync(
        IReadOnlyCollection<Guid> studentIds, string message, CancellationToken ct) =>
        BuildAsync(studentIds, message, includeStudents: true, ct);

    /// <summary>Parents only (absence alerts — telling the student adds nothing).</summary>
    public Task<List<WhatsAppContactDto>> ForParentsAsync(
        IReadOnlyCollection<Guid> studentIds, string message, CancellationToken ct) =>
        BuildAsync(studentIds, message, includeStudents: false, ct);

    private async Task<List<WhatsAppContactDto>> BuildAsync(
        IReadOnlyCollection<Guid> studentIds, string message, bool includeStudents, CancellationToken ct)
    {
        var contacts = await studentParents.Query()
            .Where(l => studentIds.Contains(l.StudentId))
            .Join(parents.Query(), l => l.ParentId, p => p.Id,
                // Parents have no Arabic name — the Ar parts stay null and the UI falls back to English.
                (l, p) => new { p.FirstName, p.LastName, FirstNameAr = (string?)null, LastNameAr = (string?)null, p.PhoneNumber })
            .Where(p => p.PhoneNumber != null && p.PhoneNumber != "")
            .Distinct()
            .ToListAsync(ct);

        if (includeStudents)
        {
            contacts.AddRange(await students.Query()
                .Where(s => studentIds.Contains(s.Id) && s.PhoneNumber != null && s.PhoneNumber != "")
                .Select(s => new { s.FirstName, s.LastName, s.FirstNameAr, s.LastNameAr, s.PhoneNumber })
                .ToListAsync(ct));
        }

        if (contacts.Count == 0) return [];

        // The students' own center (the tenant filter keeps them to the caller's).
        var tenantId = await students.Query()
            .Where(s => studentIds.Contains(s.Id))
            .Select(s => (Guid?)s.TenantId)
            .FirstOrDefaultAsync(ct);
        var centerName = tenantId is { } id ? await MessageBranding.CenterNameAsync(tenants, id, ct) : null;
        message = MessageBranding.WithHeader(message, centerName);

        var countryCode = appOptions.Value.DefaultPhoneCountryCode;
        return contacts
            .DistinctBy(c => c.PhoneNumber)
            .Select(c => new
            {
                Name = $"{c.FirstName} {c.LastName}",
                NameAr = string.IsNullOrWhiteSpace(c.FirstNameAr) ? null : $"{c.FirstNameAr} {c.LastNameAr}",
                c.PhoneNumber,
                Link = WhatsAppLink.TryBuild(c.PhoneNumber, countryCode, message)
            })
            .Where(c => c.Link is not null)
            .Select(c => new WhatsAppContactDto(c.Name, c.NameAr, c.PhoneNumber!, c.Link!))
            .ToList();
    }
}
