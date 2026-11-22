using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeacherOS.Application.Common;
using TeacherOS.Application.Notifications;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Identity;

namespace TeacherOS.Api.Controllers;

[ApiController]
[Route("api/v1/payments")]
[Authorize(Roles = $"{RoleNames.Teacher},{RoleNames.CenterAdmin},{RoleNames.PlatformAdmin}")]
public sealed class PaymentsController(
    IPaymentService paymentService,
    INotificationService notificationService) : ControllerBase
{
    [HttpGet("plans")]
    public async Task<ActionResult<IReadOnlyList<PlanDto>>> GetPlans(CancellationToken ct) =>
        Ok(await paymentService.GetPlansAsync(ct));

    [HttpPost("plans")]
    public async Task<ActionResult<PlanDto>> CreatePlan(CreatePlanRequest request, CancellationToken ct) =>
        Ok(await paymentService.CreatePlanAsync(request, ct));

    [HttpDelete("plans/{planId:guid}")]
    public async Task<IActionResult> DeletePlan(Guid planId, CancellationToken ct)
    {
        await paymentService.DeletePlanAsync(planId, ct);
        return NoContent();
    }

    [HttpPost("plans/{planId:guid}/subscribe-all")]
    public async Task<ActionResult<BulkSubscribeResultDto>> SubscribeAll(Guid planId, CancellationToken ct) =>
        Ok(await paymentService.SubscribeAllAsync(planId, ct));

    /// <summary>Assigns the plan to one group's active students or to an explicit student list.</summary>
    [HttpPost("plans/{planId:guid}/subscribe-bulk")]
    public async Task<ActionResult<BulkSubscribeResultDto>> SubscribeBulk(
        Guid planId, BulkSubscribeRequest request, CancellationToken ct) =>
        Ok(await paymentService.SubscribeBulkAsync(planId, request, ct));

    [HttpPost("record-bulk")]
    public async Task<ActionResult<BulkRecordResultDto>> RecordBulk(RecordBulkPaymentRequest request, CancellationToken ct) =>
        Ok(await paymentService.RecordBulkAsync(request, ct));

    [HttpPost("record")]
    public async Task<ActionResult<PaymentTransactionDto>> Record(RecordPaymentRequest request, CancellationToken ct) =>
        Ok(await paymentService.RecordAsync(request, ct));

    [HttpGet]
    public async Task<ActionResult<PagedResult<PaymentTransactionDto>>> GetTransactions(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] Guid? studentId = null,
        CancellationToken ct = default) =>
        Ok(await paymentService.GetTransactionsAsync(page, pageSize, studentId, ct));

    [HttpGet("overdue")]
    public async Task<ActionResult<IReadOnlyList<StudentPaymentStatusDto>>> GetOverdue(CancellationToken ct) =>
        Ok(await paymentService.GetOverdueAsync(ct));

    /// <summary>Notifies every overdue family (in-app; other channels via the dispatcher).</summary>
    [HttpPost("send-reminders")]
    public async Task<ActionResult<ReminderResultDto>> SendReminders(CancellationToken ct) =>
        Ok(await notificationService.SendPaymentRemindersAsync(ct));
}
