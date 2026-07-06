using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Academics;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/courses")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class CoursesController(ICourseService courseService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<CourseDto>>> GetPaged(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] Guid? subjectId = null,
        CancellationToken ct = default) =>
        Ok(await courseService.GetPagedAsync(page, pageSize, search, subjectId, ct));

    [HttpGet("{courseId:guid}")]
    public async Task<ActionResult<CourseDto>> GetById(Guid courseId, CancellationToken ct) =>
        Ok(await courseService.GetByIdAsync(courseId, ct));

    [HttpPost]
    public async Task<ActionResult<CourseDto>> Create(CreateCourseRequest request, CancellationToken ct)
    {
        var course = await courseService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { courseId = course.Id }, course);
    }

    [HttpPut("{courseId:guid}")]
    public async Task<ActionResult<CourseDto>> Update(Guid courseId, UpdateCourseRequest request, CancellationToken ct) =>
        Ok(await courseService.UpdateAsync(courseId, request, ct));

    [HttpDelete("{courseId:guid}")]
    public async Task<IActionResult> Delete(Guid courseId, CancellationToken ct)
    {
        await courseService.DeleteAsync(courseId, ct);
        return NoContent();
    }
}
