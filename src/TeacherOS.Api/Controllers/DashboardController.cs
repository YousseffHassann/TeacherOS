using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Dashboard;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/dashboard")]
public sealed class DashboardController(
    ITeacherDashboardService dashboardService,
    ITeacherStatisticsService statisticsService) : ControllerBase
{
    [HttpGet("teacher")]
    [Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
    public async Task<ActionResult<TeacherDashboardDto>> GetTeacherDashboard(CancellationToken ct) =>
        Ok(await dashboardService.GetAsync(ct));

    [HttpGet("teacher/statistics")]
    [Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
    public async Task<ActionResult<TeacherStatisticsDto>> GetTeacherStatistics(CancellationToken ct) =>
        Ok(await statisticsService.GetAsync(ct));
}
