using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TeacherOS.Application.Arena;
using TeacherOS.Application.Mastery;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>
/// Muthabr Arena — live in-class quiz games and the XP league they feed. Mixed audience:
/// staff build and host, students join and answer, parents read their child's league card.
/// Every transition is authoritative here (the hub only pushes what these calls decide).
/// </summary>
[ApiController]
[Route("api/v1/arena")]
[Authorize] // per-action roles below
public sealed class ArenaController(IArenaService arenaService, IXpService xpService) : ControllerBase
{
    private const string Staff = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}";
    private const string StaffOrStudent = $"{Staff},{RoleNames.Student}";
    private const string Anyone = $"{Staff},{RoleNames.Student},{RoleNames.Parent}";

    // ---- Builder ---------------------------------------------------------

    [HttpGet]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<IReadOnlyList<ArenaListItemDto>>> List(CancellationToken ct) =>
        Ok(await arenaService.ListAsync(ct));

    [HttpPost]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaDto>> Create(CreateArenaRequest request, CancellationToken ct)
    {
        var arena = await arenaService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { arenaId = arena.Id }, arena);
    }

    [HttpGet("{arenaId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaDto>> Get(Guid arenaId, CancellationToken ct) =>
        Ok(await arenaService.GetAsync(arenaId, ct));

    [HttpPut("{arenaId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaDto>> Update(Guid arenaId, UpdateArenaRequest request, CancellationToken ct) =>
        Ok(await arenaService.UpdateAsync(arenaId, request, ct));

    [HttpPut("{arenaId:guid}/questions")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaDto>> ReplaceQuestions(Guid arenaId, ReplaceArenaQuestionsRequest request, CancellationToken ct) =>
        Ok(await arenaService.ReplaceQuestionsAsync(arenaId, request, ct));

    [HttpPost("{arenaId:guid}/questions/from-exam/{examId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaDto>> ImportFromExam(Guid arenaId, Guid examId, CancellationToken ct) =>
        Ok(await arenaService.ImportFromExamAsync(arenaId, examId, ct));

    [HttpPost("{arenaId:guid}/questions/from-bank")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaDto>> ImportFromBank(Guid arenaId, ImportFromBankRequest request, CancellationToken ct) =>
        Ok(await arenaService.ImportFromBankAsync(arenaId, request, ct));

    [HttpPost("{arenaId:guid}/questions/generate")]
    [Authorize(Roles = Staff)]
    [EnableRateLimiting("ai")]
    public async Task<ActionResult<ArenaDto>> Generate(Guid arenaId, GenerateArenaQuestionsRequest request, CancellationToken ct) =>
        Ok(await arenaService.GenerateQuestionsAsync(arenaId, request, ct));

    /// <summary>Retags questions with mastery-map topics, in any game state.</summary>
    [HttpPut("{arenaId:guid}/question-topics")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaDto>> SetQuestionTopics(Guid arenaId, SetQuestionTopicsRequest request, CancellationToken ct) =>
        Ok(await arenaService.SetQuestionTopicsAsync(arenaId, request, ct));

    [HttpDelete("{arenaId:guid}")]
    [Authorize(Roles = Staff)]
    public async Task<IActionResult> Delete(Guid arenaId, CancellationToken ct)
    {
        await arenaService.DeleteAsync(arenaId, ct);
        return NoContent();
    }

    [HttpGet("{arenaId:guid}/results")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaResultsDto>> Results(Guid arenaId, CancellationToken ct) =>
        Ok(await arenaService.GetResultsAsync(arenaId, ct));

    // ---- Host controls ---------------------------------------------------

    [HttpPost("{arenaId:guid}/open")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaStateDto>> Open(Guid arenaId, CancellationToken ct) =>
        Ok(await arenaService.OpenLobbyAsync(arenaId, ct));

    [HttpPost("{arenaId:guid}/next")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaStateDto>> Next(Guid arenaId, CancellationToken ct) =>
        Ok(await arenaService.NextQuestionAsync(arenaId, ct));

    [HttpPost("{arenaId:guid}/reveal")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaStateDto>> Reveal(Guid arenaId, CancellationToken ct) =>
        Ok(await arenaService.RevealAsync(arenaId, ct));

    [HttpPost("{arenaId:guid}/finish")]
    [Authorize(Roles = Staff)]
    public async Task<ActionResult<ArenaStateDto>> Finish(Guid arenaId, CancellationToken ct) =>
        Ok(await arenaService.FinishAsync(arenaId, ct));

    // ---- Players ---------------------------------------------------------

    [HttpGet("open")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<IReadOnlyList<OpenArenaDto>>> MyOpen(CancellationToken ct) =>
        Ok(await arenaService.GetMyOpenArenasAsync(ct));

    [HttpPost("join")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<ArenaStateDto>> Join(JoinArenaRequest request, CancellationToken ct) =>
        Ok(await arenaService.JoinAsync(request, ct));

    [HttpPost("{arenaId:guid}/join")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<ArenaStateDto>> JoinById(Guid arenaId, CancellationToken ct) =>
        Ok(await arenaService.JoinByIdAsync(arenaId, ct));

    [HttpPost("{arenaId:guid}/answer")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<ArenaAnswerAckDto>> Answer(Guid arenaId, SubmitArenaAnswerRequest request, CancellationToken ct) =>
        Ok(await arenaService.AnswerAsync(arenaId, request, ct));

    [HttpGet("{arenaId:guid}/state")]
    [Authorize(Roles = StaffOrStudent)]
    public async Task<ActionResult<ArenaStateDto>> State(Guid arenaId, CancellationToken ct) =>
        Ok(await arenaService.GetStateAsync(arenaId, ct));

    // ---- XP league -------------------------------------------------------

    [HttpGet("xp/me")]
    [Authorize(Roles = RoleNames.Student)]
    public async Task<ActionResult<StudentXpDto>> MyXp(CancellationToken ct) =>
        Ok(await xpService.GetMyXpAsync(ct));

    [HttpGet("xp/students/{studentId:guid}")]
    [Authorize(Roles = Anyone)]
    public async Task<ActionResult<StudentXpDto>> StudentXp(Guid studentId, CancellationToken ct) =>
        Ok(await xpService.GetStudentXpAsync(studentId, ct));

    [HttpGet("xp/groups/{groupId:guid}")]
    [Authorize(Roles = StaffOrStudent)]
    public async Task<ActionResult<GroupLeaderboardDto>> GroupLeaderboard(Guid groupId, CancellationToken ct) =>
        Ok(await xpService.GetGroupLeaderboardAsync(groupId, ct));
}
