using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Live lessons. Video never passes through this API: the host broadcasts to the provider
/// (or to YouTube) and students play from there — these endpoints only decide who may.
/// </summary>
[ApiController]
[Route("api/v1")]
[Authorize] // per-action roles below; join/heartbeat are open to students (service checks access)
public sealed class LiveSessionsController(ILiveSessionService liveSessions) : ControllerBase
{
    private const string Staff = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}";

    /// <summary>Which ways of going live this center has (a YouTube link always works).</summary>
    [HttpGet("live/options")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LiveOptionsDto>> Options(CancellationToken ct) =>
        Ok(await liveSessions.GetOptionsAsync(ct));

    /// <summary>
    /// The lesson's live session, or 204 when there is none to show. Staff get the most
    /// recent one in any state; students only one that is running now.
    /// </summary>
    [HttpGet("lessons/{lessonId:guid}/live")]
    public async Task<ActionResult<LiveSessionDto>> ForLesson(Guid lessonId, CancellationToken ct) =>
        await liveSessions.GetForLessonAsync(lessonId, ct) is { } session ? Ok(session) : NoContent();

    [HttpPost("lessons/{lessonId:guid}/live")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LiveSessionDto>> Start(
        Guid lessonId, StartLiveSessionRequest request, CancellationToken ct) =>
        Ok(await liveSessions.StartAsync(lessonId, request, ct));

    /// <summary>The RTMPS server and stream key for the host's streaming software.</summary>
    [HttpGet("live/{sessionId:guid}/ingest")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LiveIngestDto>> Ingest(Guid sessionId, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await liveSessions.GetIngestAsync(sessionId, ct));
    }

    [HttpPost("live/{sessionId:guid}/end")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<LiveSessionDto>> End(Guid sessionId, CancellationToken ct) =>
        Ok(await liveSessions.EndAsync(sessionId, ct));

    /// <summary>
    /// Admits the caller and returns how to play the broadcast. Like the resource grant,
    /// this is the only door to a protected stream.
    /// </summary>
    [HttpPost("live/{sessionId:guid}/join")]
    public async Task<ActionResult<LivePlaybackDto>> Join(Guid sessionId, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await liveSessions.JoinAsync(sessionId, ct));
    }

    /// <summary>The player's periodic "still watching"; the answer says whether the session is still live.</summary>
    [HttpPost("live/{sessionId:guid}/heartbeat")]
    public async Task<ActionResult<LiveHeartbeatDto>> Heartbeat(Guid sessionId, CancellationToken ct) =>
        Ok(await liveSessions.HeartbeatAsync(sessionId, ct));

    /// <summary>Broadcasts the signed-in student can join right now.</summary>
    [HttpGet("live/mine")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<IReadOnlyList<LiveNowDto>>> Mine(CancellationToken ct) =>
        Ok(await liveSessions.GetMyLiveNowAsync(ct));
}
