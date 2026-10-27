using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Lessons;
using Xunit;

namespace TeacherOS.UnitTests;

public class LessonServiceTests : IDisposable
{
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly TestDb _db;
    private readonly Course _course;
    private readonly Group _groupA;
    private readonly Group _groupB;
    private readonly Group _groupC;
    private readonly LessonService _service;

    private static readonly DateTime Day1 = new(2026, 11, 1, 16, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Day2 = new(2026, 11, 2, 16, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Day3 = new(2026, 11, 3, 16, 0, 0, DateTimeKind.Utc);

    public LessonServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Physics" };
        _course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Grade 11 Physics" };
        _groupA = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "Group A", Capacity = 30 };
        _groupB = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "Group B", Capacity = 30 };
        _groupC = new Group { TenantId = _tenantId, CourseId = _course.Id, Name = "Group C", Capacity = 30 };
        _db.Context.AddRange(subject, _course, _groupA, _groupB, _groupC);
        _db.Context.SaveChanges();

        _service = new LessonService(
            _db.Repo<Lesson>(), _db.Repo<LessonSession>(), _db.Repo<Course>(), _db.Repo<Group>(),
            _db.UnitOfWork, new FakeCurrentUser { TenantId = _tenantId }, TestImageUrls.Create(),
            new CreateLessonRequestValidator(), new UpdateLessonRequestValidator());
    }

    public void Dispose() => _db.Dispose();

    private static LessonSessionRequest S(Guid groupId, DateTime date) => new(groupId, date);

    private Task<LessonDto> CreateWithSessions(params LessonSessionRequest[] sessions) =>
        _service.CreateAsync(new CreateLessonRequest(
            _course.Id, null, "Newton's laws", null, null, null, null, true, sessions));

    private static UpdateLessonRequest Update(string title, params LessonSessionRequest[] sessions) =>
        new(null, title, null, null, null, null, true, sessions);

    [Fact]
    public async Task Update_LessonWithSessions_ChangesSessionsInPlace()
    {
        var created = await CreateWithSessions(S(_groupA.Id, Day1), S(_groupB.Id, Day2));
        var originalA = created.Sessions!.Single(s => s.GroupId == _groupA.Id);

        var updated = await _service.UpdateAsync(created.Id, Update("Newton's laws (revised)",
            S(_groupA.Id, Day3), S(_groupC.Id, Day2)));

        Assert.Equal("Newton's laws (revised)", updated.Title);
        Assert.Equal(2, updated.Sessions!.Count);
        var a = updated.Sessions!.Single(s => s.GroupId == _groupA.Id);
        Assert.Equal(originalA.Id, a.Id); // kept, not deleted and re-created
        Assert.Equal(Day3, a.SessionDateUtc);
        Assert.Equal(Day2, updated.Sessions!.Single(s => s.GroupId == _groupC.Id).SessionDateUtc);
        Assert.DoesNotContain(updated.Sessions!, s => s.GroupId == _groupB.Id);
    }

    [Fact]
    public async Task Update_LessonWithSessions_SameSessions_Succeeds()
    {
        var created = await CreateWithSessions(S(_groupA.Id, Day1), S(_groupB.Id, Day2));

        var updated = await _service.UpdateAsync(created.Id, Update("Renamed",
            S(_groupA.Id, Day1), S(_groupB.Id, Day2)));

        Assert.Equal("Renamed", updated.Title);
        Assert.Equal(created.Sessions!.Select(s => s.Id).Order(), updated.Sessions!.Select(s => s.Id).Order());
    }

    [Fact]
    public async Task Update_AddsFirstSessions_ToLessonWithoutAny()
    {
        var created = await CreateWithSessions();

        var updated = await _service.UpdateAsync(created.Id, Update("Newton's laws", S(_groupB.Id, Day2)));

        var session = Assert.Single(updated.Sessions!);
        Assert.Equal(_groupB.Id, session.GroupId);
    }

    [Fact]
    public async Task Update_WithEmptySessions_RemovesAll()
    {
        var created = await CreateWithSessions(S(_groupA.Id, Day1));

        var updated = await _service.UpdateAsync(created.Id, Update("Newton's laws"));

        Assert.Empty(updated.Sessions!);
    }

    [Fact]
    public async Task Update_WithoutSessionsField_LeavesSessionsAlone()
    {
        var created = await CreateWithSessions(S(_groupA.Id, Day1));

        var updated = await _service.UpdateAsync(created.Id, new UpdateLessonRequest(
            null, "Renamed", null, null, null, null, true));

        Assert.Equal(created.Sessions!.Single().Id, Assert.Single(updated.Sessions!).Id);
    }
}
