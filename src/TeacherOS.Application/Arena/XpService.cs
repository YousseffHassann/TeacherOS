using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Arena;

public interface IXpService
{
    /// <summary>The signed-in student's own league card.</summary>
    Task<StudentXpDto> GetMyXpAsync(CancellationToken ct = default);
    /// <summary>A student's league card for staff, or for a parent of that student.</summary>
    Task<StudentXpDto> GetStudentXpAsync(Guid studentId, CancellationToken ct = default);
    /// <summary>Group league: staff see any group; students only groups they are enrolled in.</summary>
    Task<GroupLeaderboardDto> GetGroupLeaderboardAsync(Guid groupId, CancellationToken ct = default);
}

/// <summary>
/// Read side of the XP league. Totals, levels, badges and ranks are computed from the
/// append-only <see cref="StudentXpEvent"/> ledger on every call — at private-teacher
/// scale that is a few hundred rows, and it means nothing can drift.
/// </summary>
public sealed class XpService(
    IRepository<StudentXpEvent> xpEvents,
    IRepository<Student> students,
    IRepository<GroupStudent> enrollments,
    IRepository<Group> groups,
    IRepository<ArenaPlayer> players,
    IRepository<Parent> parents,
    IRepository<StudentParent> studentParents,
    ICurrentUser currentUser) : IXpService
{
    private bool IsStaff =>
        currentUser.IsInRole(RoleNames.Teacher) ||
        currentUser.IsInRole(RoleNames.CenterAdmin) ||
        currentUser.IsInRole(RoleNames.PlatformAdmin);

    public async Task<StudentXpDto> GetMyXpAsync(CancellationToken ct = default)
    {
        var student = await RequireMyStudentAsync(ct);
        return await BuildAsync(student, ct);
    }

    public async Task<StudentXpDto> GetStudentXpAsync(Guid studentId, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);

        if (!IsStaff)
        {
            if (currentUser.IsInRole(RoleNames.Student))
            {
                if (student.UserId != currentUser.UserId) throw new ForbiddenAccessException();
            }
            else if (currentUser.IsInRole(RoleNames.Parent))
            {
                var parent = await parents.Query().FirstOrDefaultAsync(p => p.UserId == currentUser.UserId, ct)
                    ?? throw new ForbiddenAccessException();
                var linked = await studentParents.Query()
                    .AnyAsync(l => l.ParentId == parent.Id && l.StudentId == studentId, ct);
                if (!linked) throw new ForbiddenAccessException();
            }
            else throw new ForbiddenAccessException();
        }

        return await BuildAsync(student, ct);
    }

    public async Task<GroupLeaderboardDto> GetGroupLeaderboardAsync(Guid groupId, CancellationToken ct = default)
    {
        var group = await groups.Query()
            .Where(g => g.Id == groupId)
            .Select(g => new { g.Id, g.Name, CourseTitle = g.Course!.Title })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(Group), groupId);

        Guid? myStudentId = null;
        if (!IsStaff)
        {
            var me = await RequireMyStudentAsync(ct);
            myStudentId = me.Id;
            var enrolled = await enrollments.Query()
                .AnyAsync(e => e.GroupId == groupId && e.StudentId == me.Id && e.Status == GroupStudentStatus.Active, ct);
            if (!enrolled) throw new ForbiddenAccessException();
        }

        var members = await enrollments.Query()
            .Where(e => e.GroupId == groupId && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.StudentId, e.Student!.FirstName, e.Student.LastName, e.Student.FirstNameAr, e.Student.LastNameAr })
            .ToListAsync(ct);
        var ids = members.Select(m => m.StudentId).ToList();

        var totals = await xpEvents.Query()
            .Where(x => ids.Contains(x.StudentId))
            .GroupBy(x => x.StudentId)
            .Select(g => new
            {
                StudentId = g.Key,
                Xp = g.Sum(x => x.Points),
                Played = g.Count(x => x.Source == XpSource.ArenaPlayed)
            })
            .ToListAsync(ct);
        var byStudent = totals.ToDictionary(t => t.StudentId);

        var ranked = members
            .Select(m =>
            {
                byStudent.TryGetValue(m.StudentId, out var t);
                return (m, Xp: t?.Xp ?? 0, Played: t?.Played ?? 0);
            })
            .OrderByDescending(r => r.Xp).ThenByDescending(r => r.Played).ThenBy(r => r.m.FirstName)
            .Select((r, i) => new LeaderboardEntryDto(
                r.m.StudentId,
                $"{r.m.FirstName} {r.m.LastName}",
                Ar(r.m.FirstNameAr, r.m.LastNameAr),
                r.Xp,
                XpRules.Level(r.Xp),
                i + 1,
                r.Played,
                r.m.StudentId == myStudentId))
            .ToList();

        return new GroupLeaderboardDto(group.Id, group.Name, group.CourseTitle, ranked);
    }

    private async Task<StudentXpDto> BuildAsync(Student student, CancellationToken ct)
    {
        var events = await xpEvents.Query()
            .Where(x => x.StudentId == student.Id)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(ct);

        var total = events.Sum(e => e.Points);
        var level = XpRules.Level(total);
        var badges = XpRules.Badges(events.Select(e => (e.Source, e.CreatedAtUtc)).ToList());

        var history = await players.Query()
            .Where(p => p.StudentId == student.Id && p.Arena!.Status == ArenaStatus.Finished && p.FinalRank != null)
            .OrderByDescending(p => p.Arena!.FinishedAtUtc)
            .Take(20)
            .Select(p => new ArenaHistoryItemDto(
                p.ArenaId, p.Arena!.Title, p.Arena.FinishedAtUtc, p.FinalRank!.Value,
                p.Arena.Players.Count, p.Score, p.CorrectCount, p.Arena.Questions.Count, p.XpAwarded))
            .ToListAsync(ct);

        // Rank inside every active group: sum the ledger of each classmate.
        var myGroups = await enrollments.Query()
            .Where(e => e.StudentId == student.Id && e.Status == GroupStudentStatus.Active)
            .Select(e => new { e.GroupId, e.Group!.Name })
            .ToListAsync(ct);
        var ranks = new List<GroupRankDto>();
        foreach (var g in myGroups)
        {
            var memberIds = await enrollments.Query()
                .Where(e => e.GroupId == g.GroupId && e.Status == GroupStudentStatus.Active)
                .Select(e => e.StudentId)
                .ToListAsync(ct);
            var sums = await xpEvents.Query()
                .Where(x => memberIds.Contains(x.StudentId))
                .GroupBy(x => x.StudentId)
                .Select(grp => new { StudentId = grp.Key, Xp = grp.Sum(x => x.Points) })
                .ToListAsync(ct);
            var rank = 1 + sums.Count(s => s.Xp > total && s.StudentId != student.Id);
            ranks.Add(new GroupRankDto(g.GroupId, g.Name, rank, memberIds.Count));
        }

        return new StudentXpDto(
            student.Id,
            student.FullName,
            Ar(student.FirstNameAr, student.LastNameAr),
            total,
            level,
            XpRules.LevelFloor(level),
            XpRules.NextLevelXp(level),
            events.Count(e => e.Source == XpSource.ArenaPlayed),
            events.Count(e => e.Source is XpSource.ArenaChampion or XpSource.ArenaPodium),
            badges,
            ranks,
            history,
            events.Take(15).Select(e => new XpEventDto(e.Source, e.Points, e.Label, e.ReferenceId, e.CreatedAtUtc)).ToList());
    }

    private async Task<Student> RequireMyStudentAsync(CancellationToken ct) =>
        await students.Query().FirstOrDefaultAsync(s => s.UserId == currentUser.UserId, ct)
        ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "No student profile is linked to this account.", "لا يوجد ملف طالب مرتبط بهذا الحساب."));

    private static string? Ar(string? first, string? last)
    {
        var name = $"{first} {last}".Trim();
        return name.Length == 0 ? null : name;
    }
}
