using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Students;

public interface IStudentImportService
{
    Task<StudentImportBatchDto> UploadAsync(FileUpload upload, CancellationToken ct = default);
    Task<StudentImportBatchDto> GetAsync(Guid batchId, CancellationToken ct = default);

    /// <summary>The caller's most recent roster still awaiting review, or null. Lets the assistant
    /// talk about "the sheet you just uploaded" without a batch id having to travel through the
    /// model — which also means no injected cell text can redirect it at another batch.</summary>
    Task<StudentImportBatchDto?> GetLatestDraftAsync(CancellationToken ct = default);
    Task<StudentImportBatchDto> UpdateRowAsync(
        Guid batchId, Guid rowId, UpdateStudentImportRowRequest request, CancellationToken ct = default);
    Task<StudentImportBatchDto> CommitAsync(
        Guid batchId, CommitStudentImportRequest request, CancellationToken ct = default);
    Task DiscardAsync(Guid batchId, CancellationToken ct = default);
}

/// <summary>
/// Bulk student creation from an .xlsx roster: parse → map → validate → the teacher reviews and
/// edits → commit. Nothing is written until commit, and the rows the teacher approved are the
/// exact rows that get created, which is why they are staged in the database rather than
/// re-parsed from the file at commit time.
/// </summary>
public sealed class StudentImportService(
    ISpreadsheetReader spreadsheet,
    INameTransliterator transliterator,
    IRepository<StudentImportBatch> batches,
    IRepository<Student> students,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IServiceScopeFactory scopeFactory,
    IValidator<CreateStudentRequest> createValidator,
    ILogger<StudentImportService> logger) : IStudentImportService
{
    /// <summary>Rows per import. Commit runs inline, so this is bounded by what completes well
    /// inside one request — comfortably under the 2-minute ANCM timeout on shared hosting.</summary>
    private const int MaxImportRows = 200;

    /// <summary>Upload cap. A roster is tiny; anything larger is a mistake or an attack.</summary>
    public const long MaxUploadBytes = 5L * 1024 * 1024;

    /// <summary>
    /// Part of the deduplication fingerprint. Bump whenever mapping rules change so a workbook
    /// staged by an older parser is reparsed instead of returning stale mapped rows forever.
    /// </summary>
    private const string MappingVersion = "2";

    public async Task<StudentImportBatchDto> UploadAsync(FileUpload upload, CancellationToken ct = default)
    {
        var tenantId = RequireTenant();
        var userId = currentUser.UserId
            ?? throw new ForbiddenAccessException(ValidationMessages.L(
                "A signed-in user is required.", "يجب تسجيل الدخول."));

        var extension = Path.GetExtension(upload.FileName);
        if (!extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase))
            throw new ConflictException(ValidationMessages.L(
                "Only .xlsx files can be imported. Open the file in Excel and save it as .xlsx.",
                "يمكن استيراد ملفات .xlsx فقط. افتح الملف في Excel واحفظه بصيغة .xlsx."));

        if (upload.Length <= 0 || upload.Length > MaxUploadBytes)
            throw new ConflictException(ValidationMessages.L(
                "The file is empty or larger than 5 MB.", "الملف فارغ أو يزيد حجمه عن 5 ميجابايت."));

        // Buffer once: the hash and the parser both need to read from the start.
        var buffer = new MemoryStream();
        await upload.Content.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hasher.AppendData(Encoding.UTF8.GetBytes($"student-import-mapping:{MappingVersion}:"));
        hasher.AppendData(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)));
        var contentHash = Convert.ToHexString(hasher.GetHashAndReset());
        buffer.Position = 0;

        // Re-dropping the same file — the reflex after a timeout or a lost tab — must not create
        // the roster twice. Return the batch that already exists instead.
        var existing = await batches.Query()
            .Include(b => b.Rows)
            .Where(b => b.UploadedByUserId == userId && b.ContentHash == contentHash)
            .OrderByDescending(b => b.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);
        if (existing is not null) return ToDto(existing, alreadyUploaded: true);

        var grid = await spreadsheet.ReadAsync(buffer, ct);
        var located = StudentImportMapper.FindHeader(grid)
            ?? throw new ConflictException(ValidationMessages.L(
                "Could not find a header row. The sheet needs a name column plus at least one of " +
                "grade or phone — for example: Name, Grade, Phone.",
                "تعذّر العثور على صف العناوين. يجب أن تحتوي الورقة على عمود للاسم بالإضافة إلى الصف " +
                "أو رقم الهاتف — مثال: الاسم، الصف، رقم الهاتف."));

        var (headerRow, map) = located;
        var dataRows = grid.Rows.Where(r => r.RowNumber > headerRow.RowNumber).ToList();
        if (dataRows.Count == 0)
            throw new ConflictException(ValidationMessages.L(
                "The sheet has a header but no student rows.",
                "الورقة تحتوي على عناوين فقط بدون بيانات طلاب."));

        if (dataRows.Count > MaxImportRows)
            throw new ConflictException(ValidationMessages.L(
                $"The sheet has {dataRows.Count} rows; up to {MaxImportRows} can be imported at once. Split it into smaller files.",
                $"تحتوي الورقة على {dataRows.Count} صف؛ الحد الأقصى {MaxImportRows} صف في المرة الواحدة. قسّم الملف."));

        var staged = dataRows.Select(row => MapRow(row, map)).ToList();
        await FillMissingNameScriptsAsync(staged, ct);
        await ValidateAndDedupeAsync(staged, ct);

        var batch = new StudentImportBatch
        {
            TenantId = tenantId,
            UploadedByUserId = userId,
            FileName = Path.GetFileName(upload.FileName),
            ContentHash = contentHash,
            Status = StudentImportStatus.Draft,
            UnmappedHeadersJson = map.UnmappedHeaders.Count > 0
                ? JsonSerializer.Serialize(map.UnmappedHeaders)
                : null,
        };
        foreach (var row in staged) batch.Rows.Add(row);

        await batches.AddAsync(batch, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return ToDto(batch, alreadyUploaded: false);
    }

    public async Task<StudentImportBatchDto> GetAsync(Guid batchId, CancellationToken ct = default) =>
        ToDto(await LoadOwnedAsync(batchId, ct), alreadyUploaded: false);

    public async Task<StudentImportBatchDto?> GetLatestDraftAsync(CancellationToken ct = default)
    {
        var userId = currentUser.UserId;
        var batch = await batches.Query()
            .Include(b => b.Rows)
            .Where(b => b.UploadedByUserId == userId && b.Status == StudentImportStatus.Draft)
            .OrderByDescending(b => b.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        return batch is null ? null : ToDto(batch, alreadyUploaded: false);
    }

    public async Task<StudentImportBatchDto> UpdateRowAsync(
        Guid batchId, Guid rowId, UpdateStudentImportRowRequest request, CancellationToken ct = default)
    {
        var batch = await LoadOwnedAsync(batchId, ct);
        if (batch.Status != StudentImportStatus.Draft)
            throw new ConflictException(ValidationMessages.L(
                "This import has already been processed.", "تمت معالجة هذا الاستيراد بالفعل."));

        var row = batch.Rows.FirstOrDefault(r => r.Id == rowId)
            ?? throw new NotFoundException(nameof(StudentImportRow), rowId);

        row.FirstName = Trimmed(request.FirstName);
        row.LastName = Trimmed(request.LastName);
        row.FirstNameAr = Trimmed(request.FirstNameAr);
        row.LastNameAr = Trimmed(request.LastNameAr);
        row.GradeLevel = GradeLevels.Normalize(request.GradeLevel);
        row.Gender = StudentImportMapper.NormalizeGender(request.Gender ?? string.Empty);
        row.PhoneNumber = Trimmed(request.PhoneNumber);
        row.ExternalCode = Trimmed(request.ExternalCode);
        // The teacher has taken ownership of these values, so drop the "we generated this" flags.
        row.NameEnTransliterated = false;
        row.NameArTransliterated = false;
        row.PhoneRepaired = false;

        // A row the teacher fixed must be able to leave Invalid/Duplicate, and one they broke
        // must be able to re-enter it — so re-run the whole check over the batch.
        await ValidateAndDedupeAsync(batch.Rows.ToList(), ct);
        await unitOfWork.SaveChangesAsync(ct);

        return ToDto(batch, alreadyUploaded: false);
    }

    public async Task<StudentImportBatchDto> CommitAsync(
        Guid batchId, CommitStudentImportRequest request, CancellationToken ct = default)
    {
        var batch = await LoadOwnedAsync(batchId, ct);
        if (batch.Status is StudentImportStatus.Committed or StudentImportStatus.Discarded)
            throw new ConflictException(ValidationMessages.L(
                "This import has already been processed.", "تمت معالجة هذا الاستيراد بالفعل."));

        var skip = request.SkipRowNumbers?.ToHashSet() ?? [];
        foreach (var row in batch.Rows.Where(r => r.Status == StudentImportRowStatus.Ready && skip.Contains(r.RowNumber)))
            row.Status = StudentImportRowStatus.Skipped;

        // Claim the batch. Status is an EF concurrency token, so two clicks on Import race here
        // and the loser gets a conflict rather than creating every student twice.
        batch.Status = StudentImportStatus.Committing;
        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            unitOfWork.DiscardChanges();
            throw new ConflictException(ValidationMessages.L(
                "This import is already being processed.", "جارٍ تنفيذ هذا الاستيراد بالفعل."));
        }

        var tenantId = batch.TenantId;
        var userId = batch.UploadedByUserId;
        var roles = currentUser.Roles.ToArray();

        // Rows already created by an earlier, interrupted commit are skipped, so re-running is a
        // no-op for them rather than a second student.
        var pending = batch.Rows
            .Where(r => r.Status == StudentImportRowStatus.Ready && r.CreatedStudentId is null)
            .OrderBy(r => r.RowNumber)
            .ToList();

        var cancelled = false;
        foreach (var row in pending)
        {
            if (ct.IsCancellationRequested) { cancelled = true; break; }

            try
            {
                // One child scope (and one DbContext) per student. Without this a failed row
                // leaves its half-built entities Added on the shared ChangeTracker, and the next
                // row's SaveChanges re-attempts them — turning one bad row into a failed import.
                var created = await CreateInChildScopeAsync(row, tenantId, userId, roles, ct);
                row.Status = StudentImportRowStatus.Created;
                row.CreatedStudentId = created;
                row.ErrorMessage = null;
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                break;
            }
            catch (Exception ex)
            {
                row.Status = StudentImportRowStatus.Failed;
                row.ErrorMessage = Truncate(DescribeFailure(ex), 1000);
                logger.LogWarning(ex, "Roster import row {RowNumber} of batch {BatchId} failed", row.RowNumber, batch.Id);
            }

            // Persist per row: a request abort or a crash then leaves an accurate record of
            // exactly who was created, and re-committing resumes instead of duplicating.
            await SaveRowProgressAsync(ct);
        }

        if (cancelled)
        {
            // Hand the batch back as a draft so the teacher can resume it. Already-created rows
            // carry CreatedStudentId and will be skipped next time.
            batch.Status = StudentImportStatus.Draft;
            await SaveRowProgressAsync(CancellationToken.None);
            return ToDto(batch, alreadyUploaded: false);
        }

        batch.Status = StudentImportStatus.Committed;
        batch.CommittedAtUtc = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(ct);

        return ToDto(batch, alreadyUploaded: false);
    }

    public async Task DiscardAsync(Guid batchId, CancellationToken ct = default)
    {
        var batch = await LoadOwnedAsync(batchId, ct);
        if (batch.Status == StudentImportStatus.Committed)
            throw new ConflictException(ValidationMessages.L(
                "A completed import cannot be discarded.", "لا يمكن إلغاء استيراد تم تنفيذه."));

        // Hard delete: the staged rows hold every student's name and phone, and the teacher
        // discarding the import is the clearest possible signal that the PII should go.
        batches.Remove(batch);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task<Guid> CreateInChildScopeAsync(
        StudentImportRow row, Guid tenantId, Guid userId, string[] roles, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();

        // The child scope has no HTTP principal of its own if this ever runs off-request, so
        // establish tenancy explicitly rather than relying on the ambient context.
        scope.ServiceProvider.GetRequiredService<IExecutionContextOverride>().Set(tenantId, userId, roles);

        // No WhatsApp per row (see IStudentService.CreateAsync), but the password is pinned to
        // the row's phone number so the credentials stay knowable: the teacher can tell the class
        // "your password is your phone number" or send each student's login from their page.
        // A row without a usable phone falls back to a random password.
        var scopedStudents = scope.ServiceProvider.GetRequiredService<IStudentService>();
        var created = await scopedStudents.CreateAsync(
            ToCreateRequest(row), sendCredentials: false,
            passwordOverride: StudentService.PasswordFromPhone(row.PhoneNumber), ct);
        return created.Student.Id;
    }

    private async Task SaveRowProgressAsync(CancellationToken ct)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            // The outer context only ever holds batch/row rows, so this is unexpected; discard
            // so the next iteration can still record its own outcome.
            logger.LogError(ex, "Could not persist roster import progress");
            unitOfWork.DiscardChanges();
        }
    }

    /* ---------------------------------------------------------------- mapping */

    private static StudentImportRow MapRow(SheetRow row, ColumnMap map)
    {
        var staged = new StudentImportRow { RowNumber = row.RowNumber };

        // Explicit per-script columns win over a generic one.
        if (map.IndexOf(StudentColumn.FirstNameEn) is { } firstEn) staged.FirstName = row.Cell(firstEn);
        if (map.IndexOf(StudentColumn.LastNameEn) is { } lastEn) staged.LastName = row.Cell(lastEn);
        if (map.IndexOf(StudentColumn.FirstNameAr) is { } firstAr) staged.FirstNameAr = row.Cell(firstAr);
        if (map.IndexOf(StudentColumn.LastNameAr) is { } lastAr) staged.LastNameAr = row.Cell(lastAr);

        if (map.IndexOf(StudentColumn.NameFullEn) is { } fullEn) ApplyFullName(staged, row.Cell(fullEn), arabic: false);
        if (map.IndexOf(StudentColumn.NameFullAr) is { } fullAr) ApplyFullName(staged, row.Cell(fullAr), arabic: true);

        // A column just headed "Name"/"الاسم" is whichever script its own cell is written in —
        // decided per row, because a sheet can mix them.
        if (map.IndexOf(StudentColumn.NameFull) is { } full)
        {
            var value = row.Cell(full);
            if (!string.IsNullOrWhiteSpace(value))
                ApplyFullName(staged, value, arabic: StudentImportMapper.IsArabic(value));
        }

        // Matched onto the school ladder where that is unambiguous, so an imported "Grade 10" and
        // a hand-entered "Secondary 1" end up as the same value and group together. Anything not
        // confidently recognized passes through untouched, and the teacher sees the result in the
        // review table before a single student is created.
        if (map.IndexOf(StudentColumn.GradeLevel) is { } grade)
            staged.GradeLevel = GradeLevels.Normalize(row.Cell(grade));

        if (map.IndexOf(StudentColumn.Gender) is { } gender)
            staged.Gender = StudentImportMapper.NormalizeGender(row.Cell(gender));

        // Prefer the student's own number. The guardian number is a fallback only when the
        // primary column is absent or blank for this particular row.
        var phoneValue = map.IndexOf(StudentColumn.PhoneNumber) is { } phone
            ? row.Cell(phone)
            : string.Empty;
        if (string.IsNullOrWhiteSpace(phoneValue)
            && map.IndexOf(StudentColumn.ParentPhoneNumber) is { } parentPhone)
            phoneValue = row.Cell(parentPhone);

        if (!string.IsNullOrWhiteSpace(phoneValue))
        {
            var (repaired, wasRepaired) = StudentImportMapper.RepairPhone(phoneValue);
            staged.PhoneNumber = repaired;
            staged.PhoneRepaired = wasRepaired;
        }

        if (map.IndexOf(StudentColumn.ExternalCode) is { } externalCode)
            staged.ExternalCode = Trimmed(row.Cell(externalCode));

        return staged;
    }

    private static void ApplyFullName(StudentImportRow staged, string value, bool arabic)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        // A single-token cell cannot fill both fields; leave them empty so the row is flagged.
        if (StudentImportMapper.SplitFullName(value) is not { } parts) return;
        var (first, last) = parts;

        if (arabic)
        {
            staged.FirstNameAr = first;
            staged.LastNameAr = last;
        }
        else
        {
            staged.FirstName = first;
            staged.LastName = last;
        }
    }

    /// <summary>
    /// Rosters carry one script; the create validator requires both. Fill the missing side in one
    /// batched model call, flagging what was generated so the review table can highlight it.
    /// </summary>
    private async Task FillMissingNameScriptsAsync(List<StudentImportRow> rows, CancellationToken ct)
    {
        var items = new List<TransliterationItem>();
        var targets = new Dictionary<int, (StudentImportRow Row, bool ToArabic)>();

        foreach (var row in rows)
        {
            var hasEn = !string.IsNullOrWhiteSpace(row.FirstName) && !string.IsNullOrWhiteSpace(row.LastName);
            var hasAr = !string.IsNullOrWhiteSpace(row.FirstNameAr) && !string.IsNullOrWhiteSpace(row.LastNameAr);
            if (hasEn == hasAr) continue; // both present, or neither — nothing to derive from

            var index = items.Count;
            var source = hasAr ? $"{row.FirstNameAr} {row.LastNameAr}" : $"{row.FirstName} {row.LastName}";
            items.Add(new TransliterationItem(index, source, ToArabic: hasEn));
            targets[index] = (row, hasEn);
        }

        if (items.Count == 0) return;

        var results = await transliterator.TransliterateAsync(items, ct);
        foreach (var (index, name) in results)
        {
            if (!targets.TryGetValue(index, out var target)) continue;
            if (StudentImportMapper.SplitFullName(name) is not { } parts) continue;
            var (first, last) = parts;

            if (target.ToArabic)
            {
                target.Row.FirstNameAr = first;
                target.Row.LastNameAr = last;
                target.Row.NameArTransliterated = true;
            }
            else
            {
                target.Row.FirstName = first;
                target.Row.LastName = last;
                target.Row.NameEnTransliterated = true;
            }
        }
    }

    /* ------------------------------------------------------- validate + dedupe */

    private async Task ValidateAndDedupeAsync(List<StudentImportRow> rows, CancellationToken ct)
    {
        // Existing roster, projected once. Names are compared folded, which is match-only —
        // the stored name keeps whatever the teacher typed.
        var existing = await students.Query()
            .Select(s => new { s.FirstName, s.LastName, s.FirstNameAr, s.LastNameAr, s.PhoneNumber })
            .ToListAsync(ct);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in existing)
        {
            foreach (var key in DuplicateKeys($"{e.FirstName} {e.LastName}", $"{e.FirstNameAr} {e.LastNameAr}", e.PhoneNumber))
                seen.Add(key);
        }

        foreach (var row in rows.OrderBy(r => r.RowNumber))
        {
            // Rows already written are settled; never re-judge them.
            if (row.Status is StudentImportRowStatus.Created or StudentImportRowStatus.Failed) continue;

            var error = await ValidateRowAsync(row, ct);
            if (error is not null)
            {
                row.Status = StudentImportRowStatus.Invalid;
                row.ErrorMessage = Truncate(error, 1000);
                continue;
            }

            var keys = DuplicateKeys(
                $"{row.FirstName} {row.LastName}",
                $"{row.FirstNameAr} {row.LastNameAr}",
                row.PhoneNumber).ToList();

            if (keys.Any(seen.Contains))
            {
                row.Status = StudentImportRowStatus.Duplicate;
                row.ErrorMessage = ValidationMessages.L(
                    "A student with this name already exists, or the name is repeated in the sheet.",
                    "يوجد طالب بنفس الاسم بالفعل، أو الاسم مكرر داخل الملف.");
                continue;
            }

            foreach (var key in keys) seen.Add(key);
            row.Status = StudentImportRowStatus.Ready;
            row.ErrorMessage = null;
        }
    }

    private async Task<string?> ValidateRowAsync(StudentImportRow row, CancellationToken ct)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(row.FirstName) || string.IsNullOrWhiteSpace(row.LastName))
            missing.Add(ValidationMessages.L("English first and last name", "الاسم الأول واسم العائلة بالإنجليزية"));
        if (string.IsNullOrWhiteSpace(row.FirstNameAr) || string.IsNullOrWhiteSpace(row.LastNameAr))
            missing.Add(ValidationMessages.L("Arabic first and last name", "الاسم الأول واسم العائلة بالعربية"));

        if (missing.Count > 0)
            return ValidationMessages.L($"Missing: {string.Join(", ", missing)}.", $"ناقص: {string.Join("، ", missing)}.");

        // Reuse the exact validator the UI and the create endpoint use, so import can never
        // drift from them and the bilingual script messages come for free.
        var result = await createValidator.ValidateAsync(ToCreateRequest(row), ct);
        return result.IsValid ? null : string.Join(" ", result.Errors.Select(e => e.ErrorMessage).Distinct());
    }

    /// <summary>
    /// Match keys for one student. A phone makes the match specific; without one we fall back to
    /// the name alone, which is deliberately eager — repeated names are common, so these rows are
    /// flagged as duplicates for the teacher to look at rather than silently dropped.
    /// </summary>
    private static IEnumerable<string> DuplicateKeys(string latinName, string arabicName, string? phone)
    {
        var digits = new string((phone ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        var suffix = digits.Length >= 9 ? "|" + digits[^9..] : string.Empty;

        foreach (var name in new[] { latinName, arabicName })
        {
            var folded = StudentImportMapper.NormalizeHeader(name);
            if (folded.Length > 0) yield return folded + suffix;
        }
    }

    /* ------------------------------------------------------------------ shared */

    private async Task<StudentImportBatch> LoadOwnedAsync(Guid batchId, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var batch = await batches.Query()
            .Include(b => b.Rows)
            .FirstOrDefaultAsync(b => b.Id == batchId, ct)
            ?? throw new NotFoundException(nameof(StudentImportBatch), batchId);

        // Tenant scoping is automatic; ownership is not. A roster is the uploader's to review.
        if (batch.UploadedByUserId != userId)
            throw new ForbiddenAccessException(ValidationMessages.L(
                "This import belongs to another user.", "هذا الاستيراد يخص مستخدمًا آخر."));

        return batch;
    }

    private static CreateStudentRequest ToCreateRequest(StudentImportRow row) => new(
        (row.FirstName ?? string.Empty).Trim(),
        (row.LastName ?? string.Empty).Trim(),
        (row.FirstNameAr ?? string.Empty).Trim(),
        (row.LastNameAr ?? string.Empty).Trim(),
        row.GradeLevel,
        row.PhoneNumber,
        null, row.Gender, null, row.ExternalCode);

    /// <summary>Turn an exception into something a teacher can act on, without leaking internals.</summary>
    private static string DescribeFailure(Exception ex) => ex switch
    {
        ValidationException v => string.Join(" ", v.Errors.Select(e => e.ErrorMessage).Distinct()),
        ConflictException or NotFoundException or ForbiddenAccessException => ex.Message,
        _ => ValidationMessages.L(
            "This student could not be created. Try again, or add them manually.",
            "تعذّر إنشاء هذا الطالب. حاول مرة أخرى أو أضفه يدويًا."),
    };

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];

    private Guid RequireTenant() =>
        currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L(
            "A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));

    private static StudentImportBatchDto ToDto(StudentImportBatch batch, bool alreadyUploaded)
    {
        var rows = batch.Rows.OrderBy(r => r.RowNumber).Select(r => new StudentImportRowDto(
            r.Id, r.RowNumber, r.Status.ToString(),
            r.FirstName, r.LastName, r.FirstNameAr, r.LastNameAr,
            r.GradeLevel, r.Gender, r.PhoneNumber, r.ExternalCode,
            r.NameEnTransliterated, r.NameArTransliterated, r.PhoneRepaired,
            r.ErrorMessage, r.CreatedStudentId)).ToList();

        int Count(StudentImportRowStatus status) => rows.Count(r => r.Status == status.ToString());

        var unmapped = batch.UnmappedHeadersJson is null
            ? new List<string>()
            : JsonSerializer.Deserialize<List<string>>(batch.UnmappedHeadersJson) ?? new List<string>();

        return new StudentImportBatchDto(
            batch.Id,
            batch.FileName,
            batch.Status.ToString(),
            new StudentImportCountsDto(
                rows.Count,
                Count(StudentImportRowStatus.Ready),
                Count(StudentImportRowStatus.Invalid),
                Count(StudentImportRowStatus.Duplicate),
                Count(StudentImportRowStatus.Created),
                Count(StudentImportRowStatus.Failed),
                Count(StudentImportRowStatus.Skipped)),
            unmapped,
            rows,
            batch.CreatedAtUtc,
            batch.CommittedAtUtc,
            alreadyUploaded);
    }
}
