using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Mastery;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// The mastery map: how well each student knows each topic, worked out from every graded
/// exam answer, assignment and Arena answer whose question carries a topic. Staff only for
/// now; the student and parent views come later.
/// </summary>
[ApiController]
[Route("api/v1/mastery")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class MasteryController(
    IMasteryService masteryService, ITopicService topicService, IParentReportService parentReports) : ControllerBase
{
    /// <summary>One student's topics, weakest first; <paramref name="courseId"/> limits it to one course's work.</summary>
    [HttpGet("students/{studentId:guid}")]
    public async Task<ActionResult<StudentMasteryDto>> GetStudent(Guid studentId, [FromQuery] Guid? courseId, CancellationToken ct) =>
        Ok(await masteryService.GetStudentAsync(studentId, courseId, ct));

    /// <summary>The group × topic heatmap, topics weakest first.</summary>
    [HttpGet("groups/{groupId:guid}")]
    public async Task<ActionResult<GroupMasteryDto>> GetGroup(Guid groupId, CancellationToken ct) =>
        Ok(await masteryService.GetGroupAsync(groupId, ct));

    /// <summary>The topics of a course's subject, for the topic pickers on exams, games and assignments.</summary>
    [HttpGet("courses/{courseId:guid}/topics")]
    public async Task<ActionResult<IReadOnlyList<TopicDto>>> ListTopics(Guid courseId, CancellationToken ct) =>
        Ok(await topicService.ListForCourseAsync(courseId, ct));

    // --- Weekly parent reports ---

    /// <summary>Each active student of the group with the report their parents would get now.</summary>
    [HttpGet("groups/{groupId:guid}/parent-reports")]
    public async Task<ActionResult<GroupParentReportsDto>> PreviewParentReports(Guid groupId, CancellationToken ct) =>
        Ok(await parentReports.PreviewGroupAsync(groupId, ct));

    /// <summary>Sends the group's ready reports (at most one per student a week).</summary>
    [HttpPost("groups/{groupId:guid}/parent-reports")]
    public async Task<ActionResult<SendParentReportsResultDto>> SendParentReports(
        Guid groupId, SendParentReportsRequest request, CancellationToken ct) =>
        Ok(await parentReports.SendGroupAsync(groupId, request, ct));

    [HttpGet("parent-report-settings")]
    public async Task<ActionResult<ParentReportSettingsDto>> GetParentReportSettings(CancellationToken ct) =>
        Ok(await parentReports.GetSettingsAsync(ct));

    /// <summary>Turns the automatic Friday report on or off and picks its language.</summary>
    [HttpPut("parent-report-settings")]
    public async Task<ActionResult<ParentReportSettingsDto>> UpdateParentReportSettings(
        ParentReportSettingsDto settings, CancellationToken ct) =>
        Ok(await parentReports.UpdateSettingsAsync(settings, ct));
}
