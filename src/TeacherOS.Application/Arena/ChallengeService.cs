using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Arena;

public record PublishChallenge(Guid GroupId, [Required, MaxLength(100)] string Title,
    [Required, MaxLength(80)] string Reward, [Range(1, 100000)] int Target);
public record ChallengeScore(Guid StudentId, string Name, string? NameAr, int Points);
public record ChallengeView(Guid Id, string GroupName, string Title, string Reward, int Target,
    DateTime StartsAtUtc, DateTime? ClosedAtUtc, ChallengeScore[] Scores);

public sealed class ChallengeService(IRepository<XpChallenge> challenges, IRepository<Group> groups,
    IRepository<GroupStudent> members, IRepository<StudentXpEvent> events, ICurrentUser user,
    IClock clock, IUnitOfWork unit)
{
    private bool Staff => user.IsInRole(RoleNames.Teacher) || user.IsInRole(RoleNames.CenterAdmin)
        || user.IsInRole(RoleNames.PlatformAdmin);

    public async Task<Guid> PublishAsync(PublishChallenge request, CancellationToken ct)
    {
        if (!Staff) throw new ForbiddenAccessException();
        var group = await groups.Query().SingleOrDefaultAsync(g => g.Id == request.GroupId && g.IsActive, ct)
            ?? throw new NotFoundException(nameof(Group), request.GroupId);
        var challenge = new XpChallenge
        {
            TenantId = group.TenantId, GroupId = group.Id, StartsAtUtc = clock.UtcNow,
            Title = request.Title.Trim(), Reward = request.Reward.Trim(), Target = request.Target
        };
        await challenges.AddAsync(challenge, ct);
        await unit.SaveChangesAsync(ct);
        return challenge.Id;
    }

    public async Task CloseAsync(Guid id, CancellationToken ct)
    {
        if (!Staff) throw new ForbiddenAccessException();
        var challenge = await challenges.GetByIdAsync(id, ct) ?? throw new NotFoundException(nameof(XpChallenge), id);
        if (challenge.ClosedAtUtc != null) return;
        challenge.ClosedAtUtc = clock.UtcNow;
        await unit.SaveChangesAsync(ct);
    }

    public async Task<ChallengeView[]> ListAsync(CancellationToken ct)
    {
        var roster = members.Query().Where(m => m.Status == GroupStudentStatus.Active && m.Student != null);
        if (!Staff)
        {
            if (!user.IsInRole(RoleNames.Student) || user.UserId == null) throw new ForbiddenAccessException();
            roster = roster.Where(m => m.Student!.UserId == user.UserId);
        }
        var available = challenges.Query().Where(c => c.Group != null);
        if (!Staff) available = available.Where(c => roster.Any(m => m.GroupId == c.GroupId));
        var list = await available.OrderBy(c => c.ClosedAtUtc != null).ThenByDescending(c => c.StartsAtUtc)
            .Select(c => new { c.Id, c.Group!.Name, c.Title, c.Reward, c.Target, c.StartsAtUtc, c.ClosedAtUtc })
            .ToListAsync(ct);
        if (list.Count == 0) return [];
        // Count all ledger sources, from publication or enrollment (whichever came later).
        var ledger = events.Query();
        var rows = await (from c in available
                          join m in roster on c.GroupId equals m.GroupId
                          select new
                          {
                              c.Id, m.StudentId, m.Student!.FirstName, m.Student.LastName,
                              m.Student.FirstNameAr, m.Student.LastNameAr,
                              Points = ledger.Where(e => e.StudentId == m.StudentId
                                  && e.CreatedAtUtc >= c.StartsAtUtc && e.CreatedAtUtc >= m.EnrolledAtUtc
                                  && (c.ClosedAtUtc == null || e.CreatedAtUtc < c.ClosedAtUtc))
                                  .Sum(e => e.Points)
                          }).ToListAsync(ct);
        var scores = rows.ToLookup(r => r.Id, r =>
        {
            var ar = $"{r.FirstNameAr} {r.LastNameAr}".Trim();
            return new ChallengeScore(r.StudentId, $"{r.FirstName} {r.LastName}".Trim(), ar.Length > 0 ? ar : null, r.Points);
        });
        return list.Select(c => new ChallengeView(c.Id, c.Name, c.Title, c.Reward, c.Target, c.StartsAtUtc,
            c.ClosedAtUtc, scores[c.Id].OrderByDescending(s => s.Points).ThenBy(s => s.Name).ToArray())).ToArray();
    }
}
