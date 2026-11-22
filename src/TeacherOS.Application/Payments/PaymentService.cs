using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Attendance;
using TeacherOS.Domain.Payments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Payments;

public sealed record CreatePlanRequest(string Name, decimal Amount, string CurrencyCode, BillingCycle BillingCycle);
public sealed record PlanDto(Guid Id, string Name, decimal Amount, string CurrencyCode, BillingCycle BillingCycle, bool IsAssigned = false);

public sealed record SubscribeRequest(Guid PaymentPlanId, DateTime? StartDateUtc, Guid? GroupId = null);

public sealed record BulkSubscribeResultDto(int SubscribedCount, int SkippedCount);

/// <summary>Targets one group's actively enrolled students, or an explicit student list.
/// Exactly one of the two must be given.</summary>
public sealed record BulkSubscribeRequest(Guid? GroupId, IReadOnlyList<Guid>? StudentIds);

public sealed record RecordBulkPaymentRequest(
    IReadOnlyList<Guid> StudentIds, decimal Amount,
    string? PaymentMethod, string? ReferenceNumber, string? Notes);

public sealed record BulkRecordResultDto(int RecordedCount, decimal TotalAmount);

public sealed record RecordPaymentRequest(
    Guid StudentId, Guid? StudentSubscriptionId, decimal Amount,
    string? PaymentMethod, string? ReferenceNumber, string? Notes);

public sealed record PaymentTransactionDto(
    Guid Id, Guid StudentId, string StudentName, string? StudentNameAr, decimal Amount, string CurrencyCode,
    DateTime PaymentDateUtc, string? PaymentMethod, string? ReferenceNumber,
    // Set when the payment bought a single lesson rather than settling tuition.
    Guid? LessonId = null, string? LessonTitle = null);

/// <summary>Computed live from subscriptions and transactions — never a stale flag.</summary>
public sealed record StudentPaymentStatusDto(
    Guid StudentId,
    string StudentName,
    string? StudentNameAr,
    decimal ExpectedTotal,
    decimal PaidTotal,
    decimal Balance,
    string Status, // Paid | Partial | Unpaid | NoPlan
    IReadOnlyList<SubscriptionStatusDto> Subscriptions);

/// <summary>PeriodsElapsed counts billing periods — for per-session plans it is the
/// number of attended sessions, since that's what accrues the charge. Ended plans stay
/// listed (their accrued charge still counts) with Status = Ended and their EndDateUtc.</summary>
public sealed record SubscriptionStatusDto(
    Guid SubscriptionId, string PlanName, decimal PlanAmount, BillingCycle BillingCycle,
    DateTime StartDateUtc, int PeriodsElapsed, decimal Expected, decimal Paid, decimal Balance,
    SubscriptionStatus Status, DateTime? EndDateUtc);

public interface IPaymentService
{
    Task<IReadOnlyList<PlanDto>> GetPlansAsync(CancellationToken ct = default);
    Task<PlanDto> CreatePlanAsync(CreatePlanRequest request, CancellationToken ct = default);
    Task DeletePlanAsync(Guid planId, CancellationToken ct = default);
    Task SubscribeAsync(Guid studentId, SubscribeRequest request, CancellationToken ct = default);
    /// <summary>Puts every active student without an active subscription onto the plan.</summary>
    Task<BulkSubscribeResultDto> SubscribeAllAsync(Guid planId, CancellationToken ct = default);
    /// <summary>Puts a group's active students, or the listed students, onto the plan.
    /// Students already on this same plan are skipped.</summary>
    Task<BulkSubscribeResultDto> SubscribeBulkAsync(Guid planId, BulkSubscribeRequest request, CancellationToken ct = default);
    Task EndSubscriptionAsync(Guid subscriptionId, CancellationToken ct = default);
    Task<PaymentTransactionDto> RecordAsync(RecordPaymentRequest request, CancellationToken ct = default);
    /// <summary>Records the same payment amount for each listed student in one save.</summary>
    Task<BulkRecordResultDto> RecordBulkAsync(RecordBulkPaymentRequest request, CancellationToken ct = default);
    Task<PagedResult<PaymentTransactionDto>> GetTransactionsAsync(int page, int pageSize, Guid? studentId, CancellationToken ct = default);
    Task<StudentPaymentStatusDto> GetStudentStatusAsync(Guid studentId, CancellationToken ct = default);
    Task<IReadOnlyList<StudentPaymentStatusDto>> GetOverdueAsync(CancellationToken ct = default);
    /// <summary>False when a per-session plan has attended sessions the payments don't
    /// cover, or (for other plans) the paid-through moment is in the past. Students with
    /// no payment footprint are never gated.</summary>
    Task<bool> IsPaymentCurrentAsync(Guid studentId, CancellationToken ct = default);
    /// <summary>Whether the student may be marked present for a session in this group
    /// right now — the same rule as <see cref="IsPaymentCurrentAsync"/> but counting the
    /// session about to be recorded, so a per-session student who has used up their paid
    /// sessions is refused on the new scan rather than one session later. Pass
    /// <paramref name="sessionAlreadyAttended"/> true for a re-scan of a session already
    /// recorded (no extra credit is required).</summary>
    Task<bool> CanAttendSessionAsync(Guid studentId, Guid groupId, bool sessionAlreadyAttended, CancellationToken ct = default);
    /// <summary>The moment the student's lesson materials are paid up to, or null when
    /// unrestricted (a settled one-time plan, or a center student with no plan and no
    /// payments). Materials dated after this moment are locked until a new payment lands.
    /// Everyone on a plan fails closed: with no net-positive payment the result is
    /// <see cref="DateTime.MinValue"/>, locking every lesson until they pay. The door
    /// pass (<see cref="IsPaymentCurrentAsync"/>) keeps its own, more lenient rule.</summary>
    Task<DateTime?> GetPaidThroughUtcAsync(Guid studentId, CancellationToken ct = default);
}

public sealed class PaymentService(
    IRepository<PaymentPlan> plans,
    IRepository<StudentSubscription> subscriptions,
    IRepository<PaymentTransaction> transactions,
    IRepository<Student> students,
    IRepository<AttendanceRecord> attendanceRecords,
    IRepository<Group> groups,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IValidator<CreatePlanRequest> planValidator,
    IValidator<RecordPaymentRequest> recordValidator) : IPaymentService
{
    public async Task<bool> IsPaymentCurrentAsync(Guid studentId, CancellationToken ct = default)
    {
        var details = (await ComputeSubscriptionDetailsAsync(studentId, ct)).Rows;
        return await EvaluateCurrentAsync(studentId, details, ct);
    }

    public async Task<bool> CanAttendSessionAsync(
        Guid studentId, Guid groupId, bool sessionAlreadyAttended, CancellationToken ct = default)
    {
        // A re-scan of a session already recorded needs no fresh credit; a new session
        // is charged up front by modelling it as one more attended session.
        var details = (await ComputeSubscriptionDetailsAsync(
            studentId, ct, pendingSessionGroupId: sessionAlreadyAttended ? null : groupId)).Rows;
        return await EvaluateCurrentAsync(studentId, details, ct);
    }

    private async Task<bool> EvaluateCurrentAsync(
        Guid studentId, IReadOnlyList<SubscriptionBalance> details, CancellationToken ct)
    {
        var activePerSession = details
            .Where(d => d.Subscription.Status == SubscriptionStatus.Active
                        && d.Subscription.Plan!.BillingCycle == BillingCycle.PerSession)
            .ToList();

        // Per-session dues govern the pass: any unpaid attended session suspends it,
        // and it stays open only while every attended session is settled.
        if (activePerSession.Any(d => d.Balance > 0))
            return false;

        // A student whose only active plan is per-session and who owes nothing is
        // current outright — no month-of-silence lapse once the sessions are paid.
        var hasOtherActive = details.Any(d => d.Subscription.Status == SubscriptionStatus.Active
                                              && d.Subscription.Plan!.BillingCycle != BillingCycle.PerSession);
        if (activePerSession.Count > 0 && !hasOtherActive)
            return true;

        var paidThrough = await ComputePaidThroughAsync(studentId, forMaterials: false, ct);
        return paidThrough is not { } limit || clock.UtcNow <= limit;
    }

    /// <summary>Attended (present or late) session count in the window — the accrual
    /// basis for per-session plans. A group scopes the count to the sittings attended
    /// through that group (the record's own group, else its sheet's); null counts center-wide.
    /// A sitting under the student's own lesson enrollment never counts: the lesson was paid
    /// for already. An open end means every session since counts.</summary>
    private Task<int> AttendedSessionCountAsync(Guid studentId, DateTime fromUtc, DateTime? toUtc, Guid? groupId, CancellationToken ct) =>
        attendanceRecords.Query().CountAsync(r =>
            r.StudentId == studentId
            && (r.Status == AttendanceStatus.Present || r.Status == AttendanceStatus.Late)
            && !r.Session!.IsDeleted
            && !r.ViaLessonEnrollment
            && (r.GroupId ?? r.Session.GroupId) != null
            && (groupId == null || (r.GroupId ?? r.Session.GroupId) == groupId)
            && r.Session.SessionDateUtc >= fromUtc
            && (toUtc == null || r.Session.SessionDateUtc <= toUtc), ct);

    /// <summary>One row per subscription with its expected charge, allocated payment,
    /// and floored balance — the single source of truth behind the status screen,
    /// the overdue list, and the QR payment gate, so they can never disagree.
    /// TotalPaid is every transaction on record (including any overpayment).</summary>
    private async Task<(IReadOnlyList<SubscriptionBalance> Rows, decimal TotalPaid)> ComputeSubscriptionDetailsAsync(Guid studentId, CancellationToken ct, Guid? pendingSessionGroupId = null)
    {
        var subs = await subscriptions.Query()
            .Include(s => s.Plan)
            .Where(s => s.StudentId == studentId)
            .ToListAsync(ct);
        if (subs.Count == 0) return ([], 0m);

        // Lesson purchases are not tuition: they never settle a subscription's dues.
        var paidBySubscription = await transactions.Query()
            .Where(t => t.StudentId == studentId && t.LessonId == null)
            .GroupBy(t => t.StudentSubscriptionId)
            .Select(g => new { SubscriptionId = g.Key, Total = g.Sum(t => t.Amount) })
            .ToListAsync(ct);
        var linkedPaid = paidBySubscription
            .Where(p => p.SubscriptionId != null)
            .ToDictionary(p => p.SubscriptionId!.Value, p => p.Total);
        var unlinked = paidBySubscription.FirstOrDefault(p => p.SubscriptionId == null)?.Total ?? 0m;

        var now = clock.UtcNow;
        var rows = new List<(StudentSubscription Sub, int Periods, decimal Expected, decimal Paid)>();
        foreach (var sub in subs)
        {
            // Per-session plans accrue per attended session (scoped to the plan's group),
            // not per elapsed period.
            var periods = sub.Plan!.BillingCycle == BillingCycle.PerSession
                ? await AttendedSessionCountAsync(
                    studentId, sub.StartDateUtc,
                    sub.Status == SubscriptionStatus.Ended ? sub.EndDateUtc : null, sub.GroupId, ct)
                : PeriodsElapsed(sub, now);
            rows.Add((sub, periods, periods * sub.Plan.Amount, linkedPaid.GetValueOrDefault(sub.Id)));
        }

        // Model the session about to be recorded: a session in this group will accrue on
        // EVERY active per-session sub whose scope counts it — its own group AND any
        // center-wide (null-group) per-session plan — exactly mirroring
        // AttendedSessionCountAsync's filter. Bump all of them so the gate's modelled dues
        // equal the post-record accrual; bumping only one would admit a student who owns
        // overlapping per-session subs while they had prepaid just one of the charges.
        if (pendingSessionGroupId is { } pendingGroup)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                if (r.Sub.Status == SubscriptionStatus.Active
                    && r.Sub.Plan!.BillingCycle == BillingCycle.PerSession
                    && (r.Sub.GroupId == pendingGroup || r.Sub.GroupId == null))
                    rows[i] = (r.Sub, r.Periods + 1, r.Expected + r.Sub.Plan.Amount, r.Paid);
            }
        }

        // Unlinked payments — how door/cash payments are recorded — settle outstanding
        // dues, per-session subs first (that is what cash at the door is for), then the
        // rest oldest-start first. Flooring each balance at zero stops an overpayment on
        // one plan from masking a shortfall on another.
        var remaining = unlinked;
        var paid = rows.ToDictionary(r => r.Sub.Id, r => r.Paid);
        foreach (var r in rows
            .OrderBy(r => r.Sub.Plan!.BillingCycle == BillingCycle.PerSession ? 0 : 1)
            .ThenBy(r => r.Sub.StartDateUtc))
        {
            var applied = Math.Min(remaining, Math.Max(0, r.Expected - paid[r.Sub.Id]));
            paid[r.Sub.Id] += applied;
            remaining -= applied;
        }

        var totalPaid = rows.Sum(r => linkedPaid.GetValueOrDefault(r.Sub.Id)) + unlinked;
        var result = rows
            .Select(r => new SubscriptionBalance(r.Sub, r.Periods, r.Expected, paid[r.Sub.Id]))
            .ToList();
        return (result, totalPaid);
    }

    private sealed record SubscriptionBalance(StudentSubscription Subscription, int Periods, decimal Expected, decimal Paid)
    {
        public decimal Balance => Math.Max(0, Expected - Paid);
    }

    public Task<DateTime?> GetPaidThroughUtcAsync(Guid studentId, CancellationToken ct = default) =>
        ComputePaidThroughAsync(studentId, forMaterials: true, ct);

    /// <summary>
    /// Lesson materials fail closed for every student on a plan or with payments on file:
    /// nothing opens (paid-through = <see cref="DateTime.MinValue"/>, so no lesson date can
    /// precede it) until a net-positive payment lands. The door pass
    /// (<paramref name="forMaterials"/> false) keeps the lenient center posture — a new
    /// subscription is covered from its start date — and fails closed only for online-only
    /// students. A student with no plan and no payments is free: unrestricted, unless online-only.
    /// </summary>
    private async Task<DateTime?> ComputePaidThroughAsync(Guid studentId, bool forMaterials, CancellationToken ct)
    {
        var isOnlineOnly = await students.Query()
            .Where(s => s.Id == studentId)
            .Select(s => s.IsOnlineOnly)
            .FirstOrDefaultAsync(ct);
        var failClosed = forMaterials || isOnlineOnly;

        // Anchor the paid-through window on the last POSITIVE payment — a refund/void reversal is a
        // negative transaction and must never push coverage forward — and treat coverage as void
        // when payments net to non-positive, so a refund/chargeback re-locks time-based gating.
        // Lesson purchases buy that lesson only; they must not open a month of materials.
        var studentTx = transactions.Query().Where(t => t.StudentId == studentId && t.LessonId == null);
        var lastPayment = await studentTx
            .Where(t => t.Amount > 0)
            .MaxAsync(t => (DateTime?)t.PaymentDateUtc, ct);
        var netPaid = await studentTx.SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;

        var cycles = await subscriptions.Query()
            .Where(s => s.StudentId == studentId)
            .Select(s => s.Plan!.BillingCycle)
            .ToListAsync(ct);

        // A positive payment that has since been fully reversed (net ≤ 0) revokes coverage now —
        // regardless of plan — instead of the negative row extending the window. Refunded
        // materials are lost entirely, not just recent ones.
        if (lastPayment is not null && netPaid <= 0)
            return failClosed ? DateTime.MinValue : clock.UtcNow.AddSeconds(-1);

        // No plan on file: ad-hoc payers get a rolling month; unpaid+unplanned center
        // students are free (unrestricted), unpaid online-only students are fully locked.
        if (cycles.Count == 0)
            return lastPayment is { } paid ? paid.AddMonths(1)
                : isOnlineOnly ? DateTime.MinValue : null;

        // One-time plans: a single net-positive payment settles everything permanently.
        if (cycles.Contains(BillingCycle.OneTime) && netPaid > 0)
            return null;

        // Window follows the most lenient recurring cycle; for PerSession the real
        // gate is the attended-session balance in IsPaymentCurrentAsync — this window
        // only applies when a per-session plan is mixed with another active plan.
        // A subscription alone opens no materials — only the first payment does — while
        // the door pass covers a center student from the subscription's start date.
        var months = cycles.Contains(BillingCycle.Quarterly) ? 3 : 1;
        var reference = lastPayment
            ?? (failClosed
                ? null
                : await subscriptions.Query()
                    .Where(s => s.StudentId == studentId)
                    .MinAsync(s => (DateTime?)s.StartDateUtc, ct));
        return reference is { } r ? r.AddMonths(months)
            : failClosed ? DateTime.MinValue : null;
    }

    public async Task<IReadOnlyList<PlanDto>> GetPlansAsync(CancellationToken ct = default) =>
        await plans.Query()
            .OrderBy(p => p.Name)
            .Select(p => new PlanDto(p.Id, p.Name, p.Amount, p.CurrencyCode, p.BillingCycle,
                subscriptions.Query().Any(s => s.PaymentPlanId == p.Id)))
            .ToListAsync(ct);

    public async Task DeletePlanAsync(Guid planId, CancellationToken ct = default)
    {
        var plan = await plans.GetByIdAsync(planId, ct)
            ?? throw new NotFoundException(nameof(PaymentPlan), planId);
        // Ended subscriptions still contribute to balances and payment history.
        if (await subscriptions.Query().AnyAsync(s => s.PaymentPlanId == planId, ct))
            throw new ConflictException(ValidationMessages.L(
                "This payment plan has been assigned to students and cannot be deleted, even if the subscriptions have ended.",
                "تم تعيين خطة الدفع لطلاب ولا يمكن حذفها، حتى إذا انتهت الاشتراكات."));

        plans.Remove(plan);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<PlanDto> CreatePlanAsync(CreatePlanRequest request, CancellationToken ct = default)
    {
        await planValidator.ValidateAndThrowAsync(request, ct);
        var plan = new PaymentPlan
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            Name = request.Name.Trim(),
            Amount = request.Amount,
            CurrencyCode = request.CurrencyCode.ToUpperInvariant(),
            BillingCycle = request.BillingCycle
        };
        await plans.AddAsync(plan, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return new PlanDto(plan.Id, plan.Name, plan.Amount, plan.CurrencyCode, plan.BillingCycle);
    }

    public async Task SubscribeAsync(Guid studentId, SubscribeRequest request, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);
        var plan = await plans.GetByIdAsync(request.PaymentPlanId, ct)
            ?? throw new NotFoundException(nameof(PaymentPlan), request.PaymentPlanId);

        var duplicate = await subscriptions.Query().AnyAsync(s =>
            s.StudentId == studentId && s.PaymentPlanId == plan.Id && s.Status == SubscriptionStatus.Active, ct);
        if (duplicate)
            throw new ConflictException(ValidationMessages.L("The student already has an active subscription to this plan.", "لدى الطالب اشتراك نشط في هذه الخطة بالفعل."));

        // A group scopes a per-session plan to that group's sessions; verify it exists
        // (and, via the tenant query filter, belongs to this center).
        if (request.GroupId is { } groupId && await groups.GetByIdAsync(groupId, ct) is null)
            throw new NotFoundException(nameof(Group), groupId);

        await subscriptions.AddAsync(new StudentSubscription
        {
            TenantId = student.TenantId,
            StudentId = student.Id,
            PaymentPlanId = plan.Id,
            GroupId = request.GroupId,
            StartDateUtc = request.StartDateUtc ?? clock.UtcNow
        }, ct);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<BulkSubscribeResultDto> SubscribeAllAsync(Guid planId, CancellationToken ct = default)
    {
        _ = await plans.GetByIdAsync(planId, ct)
            ?? throw new NotFoundException(nameof(PaymentPlan), planId);
        var tenantId = currentUser.TenantId
            ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));

        // Students already on ANY active plan are skipped — bulk assignment must
        // never silently double-bill someone with an individual arrangement.
        var subscribed = await subscriptions.Query()
            .Where(s => s.Status == SubscriptionStatus.Active)
            .Select(s => s.StudentId)
            .Distinct()
            .ToListAsync(ct);

        var targets = await students.Query()
            .Where(s => s.IsActive && !subscribed.Contains(s.Id))
            .Select(s => s.Id)
            .ToListAsync(ct);

        foreach (var studentId in targets)
        {
            await subscriptions.AddAsync(new StudentSubscription
            {
                TenantId = tenantId,
                StudentId = studentId,
                PaymentPlanId = planId,
                StartDateUtc = clock.UtcNow
            }, ct);
        }
        await unitOfWork.SaveChangesAsync(ct);

        var activeStudents = await students.Query().CountAsync(s => s.IsActive, ct);
        return new BulkSubscribeResultDto(targets.Count, activeStudents - targets.Count);
    }

    public async Task<BulkSubscribeResultDto> SubscribeBulkAsync(
        Guid planId, BulkSubscribeRequest request, CancellationToken ct = default)
    {
        var hasStudents = request.StudentIds is { Count: > 0 };
        if (request.GroupId is null == !hasStudents)
            throw new ConflictException(ValidationMessages.L(
                "Choose either a group or at least one student.",
                "اختر مجموعة أو طالبًا واحدًا على الأقل."));

        _ = await plans.GetByIdAsync(planId, ct)
            ?? throw new NotFoundException(nameof(PaymentPlan), planId);
        var tenantId = currentUser.TenantId
            ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));

        List<Guid> candidates;
        if (request.GroupId is { } groupId)
        {
            // The tenant query filter also makes another center's group a 404.
            if (await groups.GetByIdAsync(groupId, ct) is null)
                throw new NotFoundException(nameof(Group), groupId);
            candidates = await groups.Query()
                .Where(g => g.Id == groupId)
                .SelectMany(g => g.Enrollments)
                .Where(e => e.Status == GroupStudentStatus.Active && e.Student!.IsActive)
                .Select(e => e.StudentId)
                .Distinct()
                .ToListAsync(ct);
        }
        else
        {
            var ids = request.StudentIds!.Distinct().ToList();
            candidates = await students.Query()
                .Where(s => ids.Contains(s.Id))
                .Select(s => s.Id)
                .ToListAsync(ct);
            var missing = ids.Except(candidates).ToList();
            if (missing.Count > 0)
                throw new NotFoundException(nameof(Student), missing[0]);
        }

        // Same rule as single-student subscribe: never a second active copy of this plan.
        // Other plans are fine here, since a student in two groups can carry two plans.
        var alreadyOnPlan = await subscriptions.Query()
            .Where(s => s.PaymentPlanId == planId && s.Status == SubscriptionStatus.Active
                        && candidates.Contains(s.StudentId))
            .Select(s => s.StudentId)
            .Distinct()
            .ToListAsync(ct);
        var targets = candidates.Except(alreadyOnPlan).ToList();

        foreach (var studentId in targets)
        {
            await subscriptions.AddAsync(new StudentSubscription
            {
                TenantId = tenantId,
                StudentId = studentId,
                PaymentPlanId = planId,
                // Scopes a per-session plan to this group's sessions; ignored by time-based cycles.
                GroupId = request.GroupId,
                StartDateUtc = clock.UtcNow
            }, ct);
        }
        await unitOfWork.SaveChangesAsync(ct);

        return new BulkSubscribeResultDto(targets.Count, candidates.Count - targets.Count);
    }

    public async Task EndSubscriptionAsync(Guid subscriptionId, CancellationToken ct = default)
    {
        var subscription = await subscriptions.GetByIdAsync(subscriptionId, ct)
            ?? throw new NotFoundException(nameof(StudentSubscription), subscriptionId);

        // A plan can only be removed once it is settled: block ending an active subscription
        // that still carries an outstanding balance (accrued dues exceed payments). Its own
        // balance only — an unrelated plan's debt must not prevent ending this one. Already-
        // ended subscriptions skip the check (re-ending is a harmless no-op).
        if (subscription.Status == SubscriptionStatus.Active)
        {
            var (rows, _) = await ComputeSubscriptionDetailsAsync(subscription.StudentId, ct);
            var balance = rows.FirstOrDefault(r => r.Subscription.Id == subscriptionId)?.Balance ?? 0m;
            if (balance > 0)
                throw new ConflictException(ValidationMessages.L(
                    "Settle the outstanding balance before removing this plan.",
                    "يجب تسوية الرصيد المستحق قبل إزالة هذه الخطة."));
        }

        subscription.Status = SubscriptionStatus.Ended;
        subscription.EndDateUtc = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<BulkRecordResultDto> RecordBulkAsync(RecordBulkPaymentRequest request, CancellationToken ct = default)
    {
        if (request.StudentIds.Count == 0 || request.Amount <= 0)
            throw new ConflictException(ValidationMessages.L(
                "Select at least one student and a positive amount.",
                "اختر طالبًا واحدًا على الأقل ومبلغًا موجبًا."));

        var ids = request.StudentIds.Distinct().ToList();
        var found = await students.Query()
            .Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.TenantId })
            .ToListAsync(ct);
        var missing = ids.Except(found.Select(f => f.Id)).ToList();
        if (missing.Count > 0)
            throw new NotFoundException(nameof(Student), missing[0]);

        var now = clock.UtcNow;
        foreach (var student in found)
        {
            await transactions.AddAsync(new PaymentTransaction
            {
                TenantId = student.TenantId,
                StudentId = student.Id,
                Amount = request.Amount,
                PaymentDateUtc = now,
                PaymentMethod = request.PaymentMethod,
                ReferenceNumber = request.ReferenceNumber,
                Notes = request.Notes
            }, ct);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return new BulkRecordResultDto(found.Count, request.Amount * found.Count);
    }

    public async Task<PaymentTransactionDto> RecordAsync(RecordPaymentRequest request, CancellationToken ct = default)
    {
        await recordValidator.ValidateAndThrowAsync(request, ct);
        var student = await students.GetByIdAsync(request.StudentId, ct)
            ?? throw new NotFoundException(nameof(Student), request.StudentId);

        if (request.StudentSubscriptionId is { } subscriptionId)
        {
            var owns = await subscriptions.Query()
                .AnyAsync(s => s.Id == subscriptionId && s.StudentId == student.Id, ct);
            if (!owns)
                throw new NotFoundException(nameof(StudentSubscription), subscriptionId);
        }

        var transaction = new PaymentTransaction
        {
            TenantId = student.TenantId,
            StudentId = student.Id,
            StudentSubscriptionId = request.StudentSubscriptionId,
            Amount = request.Amount,
            PaymentDateUtc = clock.UtcNow,
            PaymentMethod = request.PaymentMethod,
            ReferenceNumber = request.ReferenceNumber,
            Notes = request.Notes
        };
        await transactions.AddAsync(transaction, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return new PaymentTransactionDto(
            transaction.Id, student.Id, student.FullName, student.FullNameAr, transaction.Amount,
            transaction.CurrencyCode, transaction.PaymentDateUtc,
            transaction.PaymentMethod, transaction.ReferenceNumber);
    }

    public async Task<PagedResult<PaymentTransactionDto>> GetTransactionsAsync(
        int page, int pageSize, Guid? studentId, CancellationToken ct = default)
    {
        var query = transactions.Query();
        if (studentId is not null) query = query.Where(t => t.StudentId == studentId);

        return await query
            .OrderByDescending(t => t.PaymentDateUtc)
            .Select(t => new PaymentTransactionDto(
                t.Id, t.StudentId, t.Student!.FirstName + " " + t.Student.LastName,
                t.Student.FirstNameAr + " " + t.Student.LastNameAr,
                t.Amount, t.CurrencyCode, t.PaymentDateUtc, t.PaymentMethod, t.ReferenceNumber,
                t.LessonId, t.Lesson != null ? t.Lesson.Title : null))
            .ToPagedResultAsync(page, pageSize, ct);
    }

    public async Task<StudentPaymentStatusDto> GetStudentStatusAsync(Guid studentId, CancellationToken ct = default)
    {
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);
        return await ComputeStatusAsync(student.Id, student.FullName, student.FullNameAr, ct);
    }

    public async Task<IReadOnlyList<StudentPaymentStatusDto>> GetOverdueAsync(CancellationToken ct = default)
    {
        var subscribed = await subscriptions.Query()
            .Where(s => s.Status == SubscriptionStatus.Active)
            .Select(s => new { s.StudentId, Name = s.Student!.FirstName + " " + s.Student.LastName, NameAr = s.Student.FirstNameAr + " " + s.Student.LastNameAr })
            .Distinct()
            .ToListAsync(ct);

        var result = new List<StudentPaymentStatusDto>();
        foreach (var entry in subscribed)
        {
            var status = await ComputeStatusAsync(entry.StudentId, entry.Name, entry.NameAr, ct);
            if (status.Balance > 0)
                result.Add(status);
        }
        return result.OrderByDescending(s => s.Balance).ToList();
    }

    private async Task<StudentPaymentStatusDto> ComputeStatusAsync(Guid studentId, string studentName, string? studentNameAr, CancellationToken ct)
    {
        var (rows, paidTotal) = await ComputeSubscriptionDetailsAsync(studentId, ct);

        var details = rows
            .Select(r => new SubscriptionStatusDto(
                r.Subscription.Id, r.Subscription.Plan!.Name, r.Subscription.Plan.Amount,
                r.Subscription.Plan.BillingCycle, r.Subscription.StartDateUtc,
                r.Periods, r.Expected, r.Paid, r.Balance,
                r.Subscription.Status, r.Subscription.EndDateUtc))
            .ToList();

        var expectedTotal = details.Sum(d => d.Expected);
        // Sum the per-subscription balances rather than expected − paid, so an
        // overpayment on one plan cannot cancel out a shortfall on another.
        var balance = rows.Sum(r => r.Balance);
        var status = details.Count == 0 ? "NoPlan"
            : balance <= 0 ? "Paid"
            : paidTotal > 0 ? "Partial"
            : "Unpaid";

        return new StudentPaymentStatusDto(
            studentId, studentName, studentNameAr, expectedTotal, paidTotal, balance, status, details);
    }

    /// <summary>Billing periods from the subscription start through "now" (inclusive).
    /// PerSession never reaches here — its accrual is attendance-based, see
    /// AttendedSessionCountAsync in ComputeSubscriptionDetailsAsync.</summary>
    internal static int PeriodsElapsed(StudentSubscription subscription, DateTime nowUtc)
    {
        var start = subscription.StartDateUtc;
        var end = subscription.Status == SubscriptionStatus.Ended && subscription.EndDateUtc is { } ended && ended < nowUtc
            ? ended
            : nowUtc;
        if (end < start) return 0;

        var months = (end.Year - start.Year) * 12 + end.Month - start.Month + 1;
        return subscription.Plan!.BillingCycle switch
        {
            BillingCycle.Monthly => months,
            BillingCycle.Quarterly => (months + 2) / 3,
            BillingCycle.OneTime => 1,
            _ => months
        };
    }
}

public sealed class CreatePlanRequestValidator : AbstractValidator<CreatePlanRequest>
{
    public CreatePlanRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Amount).GreaterThan(0);
        RuleFor(x => x.CurrencyCode).NotEmpty().Length(3);
    }
}

public sealed class RecordPaymentRequestValidator : AbstractValidator<RecordPaymentRequest>
{
    public RecordPaymentRequestValidator()
    {
        RuleFor(x => x.StudentId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0);
        RuleFor(x => x.PaymentMethod).MaximumLength(50);
        RuleFor(x => x.ReferenceNumber).MaximumLength(100);
        RuleFor(x => x.Notes).MaximumLength(1000);
    }
}
