using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/notifications")]
[Authorize] // every signed-in role has a notification inbox
public sealed class NotificationsController(
    INotificationService notificationService,
    IPushSubscriptionService pushSubscriptions) : ControllerBase
{
    /// <summary>Whether this server sends Web Push, and the key a browser subscribes with.</summary>
    [HttpGet("push/config")]
    public ActionResult<PushConfigDto> GetPushConfig() => Ok(pushSubscriptions.GetConfig());

    /// <summary>Registers this device for the signed-in user. Idempotent — the app calls it on every start.</summary>
    [HttpPost("push/subscriptions")]
    public async Task<IActionResult> SubscribePush(PushSubscribeRequest request, CancellationToken ct)
    {
        await pushSubscriptions.SubscribeAsync(request, ct);
        return NoContent();
    }

    /// <summary>Anonymous like logout: it runs as the session ends, when the access token
    /// may already be dead, and the unguessable endpoint is the credential.</summary>
    [HttpPost("push/unsubscribe")]
    [AllowAnonymous]
    public async Task<IActionResult> UnsubscribePush(PushUnsubscribeRequest request, CancellationToken ct)
    {
        await pushSubscriptions.UnsubscribeAsync(request, ct);
        return NoContent();
    }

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
