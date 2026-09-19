using TeacherOS.Application.Dashboard;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;
using Xunit;

namespace TeacherOS.UnitTests;

public class TeacherStatisticsServiceTests : IDisposable
{
    private readonly TestDb _db;
    private readonly FakeClock _clock = new(); // 2026-07-05 12:00 UTC
    private readonly FakeCurrentUser _currentUser;
    private readonly TeacherStatisticsService _service;
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Student _student;

    public TeacherStatisticsServiceTests()
    {
        _db = new TestDb(new FakeTenantProvider { TenantId = _tenantId });
        _student = NewStudent("Ali");
        _db.Context.Add(_student);
        _db.Context.SaveChanges();

        _currentUser = new FakeCurrentUser { TenantId = _tenantId, Roles = [RoleNames.Teacher, RoleNames.CenterAdmin] };
        _service = new TeacherStatisticsService(
            _db.Repo<PaymentTransaction>(), _db.Repo<Course>(), _db.Repo<Group>(),
            _db.Repo<Student>(), _db.Repo<AttendanceRecord>(), _currentUser, _clock);
    }

    private Student NewStudent(string name, DateTime? enrolledUtc = null) => new()
    {
        TenantId = _tenantId,
        FirstName = name,
        LastName = "T",
        EnrollmentDateUtc = enrolledUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    private void AddTransaction(decimal amount, DateTime dateUtc, bool online = false)
    {
        _db.Context.Add(new PaymentTransaction
        {
            TenantId = _tenantId,
            StudentId = _student.Id,
            Amount = amount,
            PaymentDateUtc = dateUtc,
            PaymentIntentId = online ? Guid.NewGuid() : null,
        });
        _db.Context.SaveChanges();
    }

    private static DateTime Utc(int year, int month, int day, int hour = 10) =>
        new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task EmptyTenant_ReturnsZeroFilledWindows()
    {
        var stats = await _service.GetAsync();

        Assert.Equal(30, stats.DailyRevenue.Count);
        Assert.Equal(12, stats.MonthlyRevenue.Count);
        Assert.All(stats.DailyRevenue, p => Assert.Equal(0, p.Cash + p.Online));
        Assert.Equal(new DateOnly(2026, 7, 5), stats.DailyRevenue[^1].Date);
        Assert.Equal(new DateOnly(2026, 6, 6), stats.DailyRevenue[0].Date);
        Assert.Equal((2026, 7), (stats.MonthlyRevenue[^1].Year, stats.MonthlyRevenue[^1].Month));
        Assert.Equal((2025, 8), (stats.MonthlyRevenue[0].Year, stats.MonthlyRevenue[0].Month));
        Assert.Equal(0, stats.RevenueToday);
        Assert.Equal(0, stats.AttendanceRate30d);
        Assert.Empty(stats.StudentsPerCourse);
    }

    [Fact]
    public async Task DailyRevenue_SplitsCashAndOnline_PerDay()
    {
        AddTransaction(200, Utc(2026, 7, 5));                 // today, cash
        AddTransaction(300, Utc(2026, 7, 5), online: true);   // today, online
        AddTransaction(150, Utc(2026, 7, 4));                 // yesterday, cash

        var stats = await _service.GetAsync();

        var today = stats.DailyRevenue[^1];
        Assert.Equal(200, today.Cash);
        Assert.Equal(300, today.Online);
        Assert.Equal(500, stats.RevenueToday);
        Assert.Equal(150, stats.RevenueYesterday);
    }

    [Fact]
    public async Task Refunds_NetIntoTheirOwnDay()
    {
        AddTransaction(1000, Utc(2026, 7, 4));
        AddTransaction(-400, Utc(2026, 7, 5)); // refund recorded today

        var stats = await _service.GetAsync();

        Assert.Equal(1000, stats.RevenueYesterday);
        Assert.Equal(-400, stats.RevenueToday);
        Assert.Equal(600, stats.RevenueThisMonth);
    }

    [Fact]
    public async Task MonthlyRevenue_AggregatesAndZeroFillsTwelveMonths()
    {
        AddTransaction(1200, Utc(2026, 7, 1));
        AddTransaction(800, Utc(2026, 6, 15), online: true);
        AddTransaction(500, Utc(2025, 8, 20));
        AddTransaction(999, Utc(2025, 7, 20)); // outside the 12-month window

        var stats = await _service.GetAsync();

        Assert.Equal(1200, stats.RevenueThisMonth);
        Assert.Equal(800, stats.RevenueLastMonth);
        var june = stats.MonthlyRevenue.Single(m => m is { Year: 2026, Month: 6 });
        Assert.Equal(0, june.Cash);
        Assert.Equal(800, june.Online);
        var aug25 = stats.MonthlyRevenue.Single(m => m is { Year: 2025, Month: 8 });
        Assert.Equal(500, aug25.Cash);
        Assert.DoesNotContain(stats.MonthlyRevenue, m => m is { Year: 2025, Month: 7 });
    }

    [Fact]
    public async Task StudentsPerCourse_CountsDistinctActiveEnrollmentsAcrossGroups()
    {
        var course = new Course { TenantId = _tenantId, SubjectId = Guid.NewGuid(), Title = "Physics" };
        var groupA = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "A" };
        var groupB = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "B" };
        var other = NewStudent("Mona");
        var dropped = NewStudent("Omar");
        var deactivated = NewStudent("Hala");
        deactivated.IsActive = false;
        var deleted = NewStudent("Sami");
        deleted.IsDeleted = true;
        _db.Context.AddRange(course, groupA, groupB, other, dropped, deactivated, deleted);
        // _student in both groups (counts once), other active in one; dropped, deactivated,
        // and soft-deleted students are all excluded even though their enrollment rows remain.
        _db.Context.AddRange(
            new GroupStudent { GroupId = groupA.Id, StudentId = _student.Id },
            new GroupStudent { GroupId = groupB.Id, StudentId = _student.Id },
            new GroupStudent { GroupId = groupA.Id, StudentId = other.Id },
            new GroupStudent { GroupId = groupB.Id, StudentId = dropped.Id, Status = GroupStudentStatus.Dropped },
            new GroupStudent { GroupId = groupA.Id, StudentId = deactivated.Id },
            new GroupStudent { GroupId = groupA.Id, StudentId = deleted.Id });
        _db.Context.SaveChanges();

        var stats = await _service.GetAsync();

        var row = Assert.Single(stats.StudentsPerCourse);
        Assert.Equal("Physics", row.CourseTitle);
        Assert.Equal(2, row.ActiveStudents);
    }

    [Fact]
    public async Task StudentsPerCourse_ExcludesInactiveCourses()
    {
        var inactive = new Course { TenantId = _tenantId, SubjectId = Guid.NewGuid(), Title = "Old", IsActive = false };
        _db.Context.Add(inactive);
        _db.Context.SaveChanges();

        var stats = await _service.GetAsync();

        Assert.Empty(stats.StudentsPerCourse);
    }

    [Fact]
    public async Task AttendanceRate_UsesPresentPlusLateOverAllMarked()
    {
        var course = new Course { TenantId = _tenantId, SubjectId = Guid.NewGuid(), Title = "Math" };
        var group = new Group { TenantId = _tenantId, CourseId = course.Id, Name = "G1" };
        var session = new AttendanceSession { TenantId = _tenantId, GroupId = group.Id, SessionDateUtc = Utc(2026, 7, 1) };
        _db.Context.AddRange(course, group, session);
        _db.Context.AddRange(
            new AttendanceRecord { AttendanceSessionId = session.Id, StudentId = _student.Id, Status = AttendanceStatus.Present, RecordedAtUtc = _clock.UtcNow },
            new AttendanceRecord { AttendanceSessionId = session.Id, StudentId = Guid.NewGuid(), Status = AttendanceStatus.Late, RecordedAtUtc = _clock.UtcNow },
            new AttendanceRecord { AttendanceSessionId = session.Id, StudentId = Guid.NewGuid(), Status = AttendanceStatus.Absent, RecordedAtUtc = _clock.UtcNow },
            new AttendanceRecord { AttendanceSessionId = session.Id, StudentId = Guid.NewGuid(), Status = AttendanceStatus.Excused, RecordedAtUtc = _clock.UtcNow });
        _db.Context.SaveChanges();

        var stats = await _service.GetAsync();

        Assert.Equal(50.0, stats.AttendanceRate30d); // (1 present + 1 late) / 4
    }

    [Fact]
    public async Task NewStudentsAndActiveGroups_AreCounted()
    {
        _db.Context.AddRange(
            NewStudent("New", Utc(2026, 6, 20)),
            new Group { TenantId = _tenantId, CourseId = Guid.NewGuid(), Name = "Active" },
            new Group { TenantId = _tenantId, CourseId = Guid.NewGuid(), Name = "Stopped", IsActive = false });
        _db.Context.SaveChanges();

        var stats = await _service.GetAsync();

        Assert.Equal(1, stats.NewStudents30d); // _student enrolled 2026-01-01 is outside 30d
        Assert.Equal(1, stats.ActiveGroups);
    }

    [Fact]
    public async Task OtherTenantMoney_IsInvisible()
    {
        _db.Context.Add(new PaymentTransaction
        {
            TenantId = Guid.NewGuid(), // different tenant
            StudentId = Guid.NewGuid(),
            Amount = 5000,
            PaymentDateUtc = Utc(2026, 7, 5),
        });
        _db.Context.SaveChanges();

        var stats = await _service.GetAsync();

        Assert.Equal(0, stats.RevenueToday);
    }

    [Fact]
    public async Task AssistantAccount_GetsOperationalStats_ButNoRevenue()
    {
        AddTransaction(200, Utc(2026, 7, 5));
        AddTransaction(300, Utc(2026, 7, 5), online: true);
        _db.Context.Add(NewStudent("Mona", enrolledUtc: Utc(2026, 7, 1)));
        _db.Context.SaveChanges();

        // The owner sees the money…
        var owner = await _service.GetAsync();
        Assert.True(owner.RevenueVisible);
        Assert.Equal(500, owner.RevenueToday);

        // …an assistant (Teacher + Assistant) sees everything else, with revenue zeroed and
        // the series empty rather than merely hidden in the UI.
        _currentUser.Roles = [RoleNames.Teacher, RoleNames.Assistant];
        var assistant = await _service.GetAsync();
        Assert.False(assistant.RevenueVisible);
        Assert.Equal(0, assistant.RevenueToday);
        Assert.Equal(0, assistant.RevenueThisMonth);
        Assert.Equal(0, assistant.RevenueLastMonth);
        Assert.Empty(assistant.DailyRevenue);
        Assert.Empty(assistant.MonthlyRevenue);
        Assert.Equal(owner.NewStudents30d, assistant.NewStudents30d);
        Assert.Equal(owner.AttendanceRate30d, assistant.AttendanceRate30d);
        Assert.Equal(owner.ActiveGroups, assistant.ActiveGroups);
    }

    public void Dispose() => _db.Dispose();
}
