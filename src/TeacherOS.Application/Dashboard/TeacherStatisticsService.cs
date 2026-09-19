using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Dashboard;

/// <summary>One day of received money, split by channel. Refund/void rows are negative and net into their own day.</summary>
public sealed record RevenuePointDto(DateOnly Date, decimal Cash, decimal Online);

public sealed record MonthlyRevenuePointDto(int Year, int Month, decimal Cash, decimal Online);

public sealed record CourseEnrollmentDto(Guid CourseId, string CourseTitle, int ActiveStudents);

public sealed record TeacherStatisticsDto(
    decimal RevenueToday,
    decimal RevenueYesterday,
    decimal RevenueThisMonth,
    decimal RevenueLastMonth,
    double AttendanceRate30d,
    int ActiveGroups,
    int NewStudents30d,
    IReadOnlyList<RevenuePointDto> DailyRevenue,
    IReadOnlyList<MonthlyRevenuePointDto> MonthlyRevenue,
    IReadOnlyList<CourseEnrollmentDto> StudentsPerCourse,
    /// <summary>False for assistant accounts: every Revenue* figure is zero and both series
    /// are empty, because the money was never queried. The SPA hides the tiles and charts.</summary>
    bool RevenueVisible = true);

public interface ITeacherStatisticsService
{
    Task<TeacherStatisticsDto> GetAsync(CancellationToken ct = default);
}

/// <summary>
/// Aggregates for the teacher dashboard charts. All day/month boundaries are UTC,
/// matching how <see cref="PaymentTransaction.PaymentDateUtc"/> is stamped.
/// Online money = rows credited from a gateway intent (<see cref="PaymentTransaction.PaymentIntentId"/> set);
/// everything else counts as cash.
/// Assistant accounts (<see cref="RoleNames.Assistant"/>) never see revenue: the redaction
/// lives here rather than in the controller so every consumer — the dashboard endpoint and
/// the AI assistant's statistics tool alike — gets the same revenue-free view.
/// </summary>
public sealed class TeacherStatisticsService(
    IRepository<PaymentTransaction> transactions,
    IRepository<Course> courses,
    IRepository<Group> groups,
    IRepository<Student> students,
    IRepository<AttendanceRecord> attendanceRecords,
    ICurrentUser currentUser,
    IClock clock) : ITeacherStatisticsService
{
    private const int DailyWindowDays = 30;
    private const int MonthlyWindowMonths = 12;

    public async Task<TeacherStatisticsDto> GetAsync(CancellationToken ct = default)
    {
        // Single clock read so the query windows and zero-fill windows agree across a UTC day/month rollover.
        var now = clock.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var thirtyDaysAgoUtc = now.Date.AddDays(-(DailyWindowDays - 1));
        var monthlyStartUtc = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc)
            .AddMonths(-(MonthlyWindowMonths - 1));

        var perCourse = await GetStudentsPerCourseAsync(ct);
        var attendanceRate = await GetAttendanceRate30dAsync(thirtyDaysAgoUtc, ct);
        var activeGroups = await groups.Query().CountAsync(g => g.IsActive, ct);
        var newStudents = await students.Query().CountAsync(s => s.EnrollmentDateUtc >= thirtyDaysAgoUtc, ct);

        // Assistants get the operational numbers only; the money is not queried at all.
        var revenueVisible = !currentUser.IsInRole(RoleNames.Assistant);
        if (!revenueVisible)
            return new TeacherStatisticsDto(
                RevenueToday: 0, RevenueYesterday: 0, RevenueThisMonth: 0, RevenueLastMonth: 0,
                AttendanceRate30d: attendanceRate,
                ActiveGroups: activeGroups,
                NewStudents30d: newStudents,
                DailyRevenue: [],
                MonthlyRevenue: [],
                StudentsPerCourse: perCourse,
                RevenueVisible: false);

        var daily = await GetDailyRevenueAsync(today, thirtyDaysAgoUtc, ct);
        var monthly = await GetMonthlyRevenueAsync(today, monthlyStartUtc, ct);

        var todayPoint = daily[^1];
        var yesterdayPoint = daily[^2];
        var thisMonthPoint = monthly[^1];
        var lastMonthPoint = monthly[^2];

        return new TeacherStatisticsDto(
            RevenueToday: todayPoint.Cash + todayPoint.Online,
            RevenueYesterday: yesterdayPoint.Cash + yesterdayPoint.Online,
            RevenueThisMonth: thisMonthPoint.Cash + thisMonthPoint.Online,
            RevenueLastMonth: lastMonthPoint.Cash + lastMonthPoint.Online,
            AttendanceRate30d: attendanceRate,
            ActiveGroups: activeGroups,
            NewStudents30d: newStudents,
            DailyRevenue: daily,
            MonthlyRevenue: monthly,
            StudentsPerCourse: perCourse);
    }

    private async Task<List<RevenuePointDto>> GetDailyRevenueAsync(DateOnly today, DateTime startUtc, CancellationToken ct)
    {
        var sums = await transactions.Query()
            .Where(t => t.PaymentDateUtc >= startUtc)
            .GroupBy(t => new { t.PaymentDateUtc.Date, IsOnline = t.PaymentIntentId != null })
            .Select(g => new { g.Key.Date, g.Key.IsOnline, Total = g.Sum(t => t.Amount) })
            .ToListAsync(ct);

        var byDay = sums
            .GroupBy(s => DateOnly.FromDateTime(s.Date))
            .ToDictionary(
                g => g.Key,
                g => (Cash: g.Where(s => !s.IsOnline).Sum(s => s.Total),
                      Online: g.Where(s => s.IsOnline).Sum(s => s.Total)));

        // Zero-fill the full window so the chart x-axis is continuous.
        return Enumerable.Range(0, DailyWindowDays)
            .Select(offset => today.AddDays(offset - (DailyWindowDays - 1)))
            .Select(day => byDay.TryGetValue(day, out var v)
                ? new RevenuePointDto(day, v.Cash, v.Online)
                : new RevenuePointDto(day, 0, 0))
            .ToList();
    }

    private async Task<List<MonthlyRevenuePointDto>> GetMonthlyRevenueAsync(DateOnly today, DateTime startUtc, CancellationToken ct)
    {
        var sums = await transactions.Query()
            .Where(t => t.PaymentDateUtc >= startUtc)
            .GroupBy(t => new { t.PaymentDateUtc.Year, t.PaymentDateUtc.Month, IsOnline = t.PaymentIntentId != null })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.IsOnline, Total = g.Sum(t => t.Amount) })
            .ToListAsync(ct);

        var byMonth = sums
            .GroupBy(s => (s.Year, s.Month))
            .ToDictionary(
                g => g.Key,
                g => (Cash: g.Where(s => !s.IsOnline).Sum(s => s.Total),
                      Online: g.Where(s => s.IsOnline).Sum(s => s.Total)));

        var firstMonth = new DateOnly(today.Year, today.Month, 1).AddMonths(-(MonthlyWindowMonths - 1));
        return Enumerable.Range(0, MonthlyWindowMonths)
            .Select(offset => firstMonth.AddMonths(offset))
            .Select(month => byMonth.TryGetValue((month.Year, month.Month), out var v)
                ? new MonthlyRevenuePointDto(month.Year, month.Month, v.Cash, v.Online)
                : new MonthlyRevenuePointDto(month.Year, month.Month, 0, 0))
            .ToList();
    }

    /// <summary>Top courses only — the dashboard chart stays readable; full detail lives in reports.</summary>
    private const int MaxCourses = 12;

    private async Task<List<CourseEnrollmentDto>> GetStudentsPerCourseAsync(CancellationToken ct)
    {
        // Distinct: a student enrolled in two groups of the same course counts once.
        // Touching e.Student applies its global filters (soft delete + tenant), and IsActive
        // keeps the count consistent with the "Active students" tile on the same page.
        var rows = await courses.Query()
            .Where(c => c.IsActive)
            .Select(c => new
            {
                c.Id,
                c.Title,
                Count = c.Groups
                    .Where(g => !g.IsDeleted)
                    .SelectMany(g => g.Enrollments)
                    .Where(e => e.Status == GroupStudentStatus.Active && e.Student!.IsActive)
                    .Select(e => e.StudentId)
                    .Distinct()
                    .Count(),
            })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Title)
            .Take(MaxCourses)
            .ToListAsync(ct);

        return rows.Select(r => new CourseEnrollmentDto(r.Id, r.Title, r.Count)).ToList();
    }

    private async Task<double> GetAttendanceRate30dAsync(DateTime startUtc, CancellationToken ct)
    {
        // Same present+late formula as AttendanceService/ReportService. Tenant scope
        // flows through the Session navigation's global filter.
        var counts = await attendanceRecords.Query()
            .Where(r => !r.Session!.IsDeleted && r.Session.SessionDateUtc >= startUtc)
            .GroupBy(r => r.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var total = counts.Sum(c => c.Count);
        if (total == 0) return 0;
        var attended = counts
            .Where(c => c.Status is AttendanceStatus.Present or AttendanceStatus.Late)
            .Sum(c => c.Count);
        return Math.Round(attended * 100.0 / total, 1);
    }
}
