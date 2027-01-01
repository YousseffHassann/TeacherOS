using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

/// <summary>Staff: selling one lesson as a course of its own — price, buyers, codes.
/// Same roles as the lesson page that hosts it (<see cref="LessonsController"/>).</summary>
[ApiController]
[Route("api/v1/lessons/{lessonId:guid}/sales")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class LessonSalesController(ILessonSalesService sales) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<LessonSalesDto>> Get(Guid lessonId, CancellationToken ct) =>
        Ok(await sales.GetAsync(lessonId, ct));

    [HttpPut]
    public async Task<ActionResult<LessonSalesDto>> Update(Guid lessonId, UpdateLessonSaleRequest request, CancellationToken ct) =>
        Ok(await sales.UpdateAsync(lessonId, request, ct));

    [HttpPost("enrollments")]
    public async Task<ActionResult<LessonSalesDto>> Enroll(Guid lessonId, EnrollInLessonRequest request, CancellationToken ct) =>
        Ok(await sales.EnrollAsync(lessonId, request, ct));

    [HttpDelete("enrollments/{enrollmentId:guid}")]
    public async Task<ActionResult<LessonSalesDto>> Revoke(Guid lessonId, Guid enrollmentId, CancellationToken ct) =>
        Ok(await sales.RevokeAsync(lessonId, enrollmentId, ct));

    [HttpGet("codes")]
    public async Task<ActionResult<IReadOnlyList<LessonCodeDto>>> Codes(Guid lessonId, CancellationToken ct) =>
        Ok(await sales.GetCodesAsync(lessonId, ct));

    [HttpPost("codes")]
    public async Task<ActionResult<IReadOnlyList<LessonCodeDto>>> GenerateCodes(
        Guid lessonId, GenerateLessonCodesRequest request, CancellationToken ct) =>
        Ok(await sales.GenerateCodesAsync(lessonId, request, ct));

    [HttpDelete("codes/{codeId:guid}")]
    public async Task<IActionResult> DeleteCode(Guid lessonId, Guid codeId, CancellationToken ct)
    {
        await sales.DeleteCodeAsync(lessonId, codeId, ct);
        return NoContent();
    }
}

/// <summary>Student: the lessons on sale, enrolling online, and redeeming unlock codes.</summary>
[ApiController]
[Route("api/v1/student-portal/store")]
[Authorize(Roles = RoleNames.Student)]
public sealed class LessonStoreController(ILessonStoreService store, IOnlinePaymentService payments) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<LessonOfferDto>>> Offers(CancellationToken ct) =>
        Ok(await store.GetOffersAsync(ct));

    [HttpGet("{lessonId:guid}")]
    public async Task<ActionResult<LessonOfferDto>> Offer(Guid lessonId, CancellationToken ct) =>
        Ok(await store.GetOfferAsync(lessonId, ct));

    /// <summary>Starts a checkout for the lesson's own price; the verified payment enrolls the student.</summary>
    [HttpPost("{lessonId:guid}/checkout")]
    public async Task<ActionResult<PaymentInitiationDto>> Checkout(Guid lessonId, LessonCheckoutBody body, CancellationToken ct) =>
        Ok(await payments.CreateLessonCheckoutAsync(new CreateLessonCheckoutRequest(
            lessonId, null, body.ConsentAcknowledged, body.Channel, body.MobileNumber), ct));

    /// <summary>Rate-limited like sign-in: a code is a bearer secret, so guessing must stay slow.</summary>
    [HttpPost("redeem")]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<RedeemLessonCodeResultDto>> Redeem(RedeemLessonCodeRequest request, CancellationToken ct) =>
        Ok(await store.RedeemCodeAsync(request, ct));
}

public sealed record LessonCheckoutBody(
    bool ConsentAcknowledged, OnlinePaymentChannel? Channel = null, string? MobileNumber = null);
