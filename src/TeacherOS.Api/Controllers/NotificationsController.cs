using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/notifications")]
[Authorize] // every signed-in role has a notification inbox
public sealed class NotificationsController(INotificationService notificationService) : ControllerBase
{
    [HttpGet("my")]
    public async Task<ActionResult<PagedResult<MyNotificationDto>>> GetMy(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        Ok(await notificationService.GetMyAsync(page, pageSize, ct));

    [HttpGet("my/unread-count")]
    public async Task<ActionResult<int>> GetUnreadCount(CancellationToken ct) =>
        Ok(await notificationService.GetMyUnreadCountAsync(ct));

    [HttpPost("{notificationId:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid notificationId, CancellationToken ct)
    {
        await notificationService.MarkReadAsync(notificationId, ct);
        return NoContent();
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
    {
        await notificationService.MarkAllReadAsync(ct);
        return NoContent();
    }

    [HttpPost("announcements")]
    [Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
    public async Task<ActionResult<ReminderResultDto>> Announce(AnnouncementRequest request, CancellationToken ct) =>
        Ok(await notificationService.AnnounceAsync(request, ct));
}
