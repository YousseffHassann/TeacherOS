using TeacherOS.Application.Academics;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class GroupServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new();
    private readonly GroupService _service;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Group _group;
    private readonly List<Student> _students = [];

    public GroupServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });

        var subject = new Subject { TenantId = _tenantId, Name = "Physics" };
        var course = new Course { TenantId = _tenantId, SubjectId = subject.Id, Title = "Grade 11 Physics" };
        _group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "Group A", Capacity = 3 };
        _db.Context.AddRange(subject, course, _group);

        for (var i = 0; i < 4; i++)
        {
            var student = new Student
            {
                TenantId = _tenantId,
                FirstName = $"Student{i}",
                LastName = "Test",
                EnrollmentDateUtc = _clock.UtcNow
            };
            _students.Add(student);
            _db.Context.Students.Add(student);
        }
        _db.Context.SaveChanges();

        _service = new GroupService(
            _db.Repo<Group>(), _db.Repo<Course>(), _db.Repo<GroupStudent>(), _db.Repo<Student>(),
            _db.UnitOfWork, new FakeCurrentUser { TenantId = _tenantId }, _clock,
            new CreateGroupRequestValidator(), new UpdateGroupRequestValidator(),
            new EnrollStudentsRequestValidator());
    }

    private Guid[] Ids(params int[] indexes) => indexes.Select(i => _students[i].Id).ToArray();

    [Fact]
    public async Task Enroll_AddsActiveEnrollments()
    {
        var result = await _service.EnrollStudentsAsync(_group.Id, new EnrollStudentsRequest(Ids(0, 1)));

        Assert.Equal(2, result.EnrolledCount);
        Assert.Equal(0, result.SkippedCount);

        var roster = await _service.GetStudentsAsync(_group.Id);
        Assert.Equal(2, roster.Count);
        Assert.All(roster, s => Assert.Equal(GroupStudentStatus.Active, s.Status));
    }

    [Fact]
    public async Task Enroll_IsIdempotent_DuplicatesAreSkipped()
    {
        await _service.EnrollStudentsAsync(_group.Id, new EnrollStudentsRequest(Ids(0)));
        var second = await _service.EnrollStudentsAsync(_group.Id, new EnrollStudentsRequest(Ids(0, 1)));

        Assert.Equal(1, second.EnrolledCount);
        Assert.Equal(1, second.SkippedCount);
        Assert.Equal(2, (await _service.GetStudentsAsync(_group.Id)).Count);
    }

    [Fact]
    public async Task Enroll_OverCapacity_IsRejected()
    {
        await _service.EnrollStudentsAsync(_group.Id, new EnrollStudentsRequest(Ids(0, 1, 2)));

        var ex = await Assert.ThrowsAsync<ConflictException>(
            () => _service.EnrollStudentsAsync(_group.Id, new EnrollStudentsRequest(Ids(3))));
        Assert.Contains("capacity", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Enroll_StudentFromAnotherTenant_IsNotFound()
    {
        var foreignStudent = new Student
        {
            TenantId = Guid.NewGuid(), // different tenant
            FirstName = "Foreign",
            LastName = "Student",
            EnrollmentDateUtc = _clock.UtcNow
        };
        _db.Context.Students.Add(foreignStudent);
        _db.Context.SaveChanges();

        await Assert.ThrowsAsync<NotFoundException>(
            () => _service.EnrollStudentsAsync(_group.Id, new EnrollStudentsRequest([foreignStudent.Id])));
    }

    [Fact]
    public async Task RemoveStudent_MarksDropped_AndReenrollReactivates()
    {
        await _service.EnrollStudentsAsync(_group.Id, new EnrollStudentsRequest(Ids(0)));
        await _service.RemoveStudentAsync(_group.Id, _students[0].Id);

        var roster = await _service.GetStudentsAsync(_group.Id);
        Assert.Equal(GroupStudentStatus.Dropped, roster.Single().Status);

        var result = await _service.EnrollStudentsAsync(_group.Id, new EnrollStudentsRequest(Ids(0)));
        Assert.Equal(1, result.EnrolledCount);

        roster = await _service.GetStudentsAsync(_group.Id);
        Assert.Equal(GroupStudentStatus.Active, roster.Single().Status);
        Assert.Single(roster); // reactivated, not duplicated
    }

    [Fact]
    public async Task GroupCounts_OnlyActiveEnrollments()
    {
        await _service.EnrollStudentsAsync(_group.Id, new EnrollStudentsRequest(Ids(0, 1)));
        await _service.RemoveStudentAsync(_group.Id, _students[0].Id);

        var dto = await _service.GetByIdAsync(_group.Id);
        Assert.Equal(1, dto.ActiveStudentCount);
    }

    public void Dispose() => _db.Dispose();
}
