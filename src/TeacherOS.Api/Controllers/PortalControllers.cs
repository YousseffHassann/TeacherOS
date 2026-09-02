using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Portal;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/student-portal")]
[Authorize(Roles = RoleNames.Student)]
public sealed class StudentPortalController(IStudentPortalQueries queries) : ControllerBase
{
    [HttpGet("me")]
    public async Task<ActionResult<StudentPortalProfileDto>> Me(CancellationToken ct) =>
        Ok(await queries.GetMyProfileAsync(ct));

    [HttpGet("dashboard")]
    public async Task<ActionResult<StudentDashboardDto>> Dashboard(CancellationToken ct) =>
        Ok(await queries.GetDashboardAsync(ct));

    [HttpGet("lessons")]
    public async Task<ActionResult<IReadOnlyList<LessonListItemDto>>> Lessons(CancellationToken ct) =>
        Ok(await queries.GetMyLessonsAsync(ct));

    [HttpGet("lessons/{lessonId:guid}")]
    public async Task<ActionResult<LessonDto>> Lesson(Guid lessonId, CancellationToken ct) =>
        Ok(await queries.GetMyLessonAsync(lessonId, ct));

    [HttpGet("assignments")]
    public async Task<ActionResult<IReadOnlyList<MyAssignmentDto>>> Assignments(CancellationToken ct) =>
        Ok(await queries.GetMyAssignmentsAsync(ct));

    [HttpGet("exams")]
    public async Task<ActionResult<IReadOnlyList<MyExamDto>>> Exams(CancellationToken ct) =>
        Ok(await queries.GetMyExamsAsync(ct));

    [HttpGet("qr-code")]
    public async Task<ActionResult<TeacherOS.Application.Students.StudentQrCodeDto>> MyQrCode(CancellationToken ct) =>
        Ok(await queries.GetMyQrCodeAsync(ct));

    [HttpGet("grades")]
    public async Task<ActionResult<StudentGradeSummaryDto>> Grades(CancellationToken ct) =>
        Ok(await queries.GetMyGradesAsync(ct));
}

[ApiController]
[Route("api/v1/parent-portal")]
[Authorize(Roles = RoleNames.Parent)]
public sealed class ParentPortalController(IParentPortalQueries queries) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<ActionResult<ParentDashboardDto>> Dashboard(CancellationToken ct) =>
        Ok(await queries.GetDashboardAsync(ct));
}
