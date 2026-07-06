using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Assessments;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/grades")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class GradesController(IGradeService gradeService) : ControllerBase
{
    [HttpGet("student/{studentId:guid}")]
    public async Task<ActionResult<StudentGradeSummaryDto>> GetStudentSummary(Guid studentId, CancellationToken ct) =>
        Ok(await gradeService.GetStudentSummaryAsync(studentId, ct));
}
