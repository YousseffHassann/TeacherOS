using ClosedXML.Excel;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Identity;
using TeacherOS.Domain.Parents;
using TeacherOS.Domain.Students;
using TeacherOS.Domain.Tenancy;
using TeacherOS.Infrastructure.Auth;
using TeacherOS.Infrastructure.Documents;
using TeacherOS.Infrastructure.Persistence;
using Xunit;

namespace TeacherOS.UnitTests;

public class StudentImportServiceTests : IDisposable
{
    private readonly string _databaseName = $"teacheros-import-{Guid.NewGuid():N}";
    private readonly Guid _tenantId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly FakeWhatsAppSender _whatsApp = new();
    private readonly FakeTransliterator _transliterator = new();
    private readonly AppDbContext _context;
    private readonly StudentImportService _service;

    /// <summary>Names the child scope should refuse to create, to exercise per-row failure.</summary>
    private readonly HashSet<string> _failCreateFor = new(StringComparer.OrdinalIgnoreCase);

    public StudentImportServiceTests()
    {
        _context = NewContext();
        _context.Tenants.Add(new Tenant { Id = _tenantId, Name = "Nour Center", Slug = "nour-center" });
        _context.Set<Role>().Add(new Role { Name = RoleNames.Student });
        _context.SaveChanges();

        _service = new StudentImportService(
            new ClosedXmlSpreadsheetReader(),
            _transliterator,
            new Repository<StudentImportBatch>(_context),
            new Repository<Student>(_context),
            new UnitOfWork(_context),
            CurrentUser,
            new FakeClock(),
            new StubScopeFactory(this),
            new CreateStudentRequestValidator(),
            NullLogger<StudentImportService>.Instance);
    }

    private FakeCurrentUser CurrentUser => new() { TenantId = _tenantId, UserId = _userId };

    private AppDbContext NewContext() => new(
        new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_databaseName).Options,
        new FakeTenantProvider { TenantId = _tenantId });

    /// <summary>
    /// Each scope gets its OWN DbContext over the same in-memory database — the same isolation
    /// the real per-row child scope provides, so a failed row genuinely cannot poison the
    /// ChangeTracker the outer service is using.
    /// </summary>
    private sealed class StubScopeFactory(StudentImportServiceTests owner) : IServiceScopeFactory, IServiceScope, IServiceProvider
    {
        private AppDbContext? _context;

        public IServiceScope CreateScope() => new StubScopeFactory(owner);
        public IServiceProvider ServiceProvider => this;

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IExecutionContextOverride)) return new NoopExecutionContext();
            if (serviceType != typeof(IStudentService)) return null;

            _context = owner.NewContext();
            var real = new StudentService(
                new Repository<Student>(_context), new Repository<User>(_context),
                new Repository<Role>(_context), new Repository<UserRole>(_context),
                new Repository<Parent>(_context), new Repository<StudentParent>(_context),
                new Repository<Tenant>(_context), new Repository<RefreshToken>(_context),
                new UnitOfWork(_context),
                owner.CurrentUser, new FakeClock(), new PasswordHasherService(),
                new FakeWhatsAppSenderResolver(owner._whatsApp),
                Options.Create(new AppOptions { PublicWebUrl = "https://app.test", DefaultPhoneCountryCode = "20" }),
                NullLogger<StudentService>.Instance,
                new CreateStudentRequestValidator(), new UpdateStudentRequestValidator());

            return new FailableStudentService(real, owner._failCreateFor);
        }

        public void Dispose() => _context?.Dispose();
    }

    private sealed class NoopExecutionContext : IExecutionContextOverride
    {
        public bool IsActive { get; private set; }
        public Guid? TenantId { get; private set; }
        public Guid? UserId { get; private set; }
        public IReadOnlyCollection<string> Roles { get; private set; } = [];

        public void Set(Guid tenantId, Guid? userId, IReadOnlyCollection<string>? roles = null)
        {
            IsActive = true;
            TenantId = tenantId;
            UserId = userId;
            Roles = roles ?? [];
        }
    }

    /// <summary>Wraps the real service so a chosen row can fail at creation time.</summary>
    private sealed class FailableStudentService(IStudentService inner, HashSet<string> failFor) : IStudentService
    {
        public Task<StudentCreatedDto> CreateAsync(CreateStudentRequest r, CancellationToken ct = default) =>
            CreateAsync(r, true, null, ct);

        public Task<StudentCreatedDto> CreateAsync(
            CreateStudentRequest r, bool sendCredentials, string? passwordOverride = null, CancellationToken ct = default) =>
            failFor.Contains(r.FirstName)
                ? throw new ConflictException("Simulated failure for this student.")
                : inner.CreateAsync(r, sendCredentials, passwordOverride, ct);

        public Task<StudentCredentialsDto> SendCredentialsAsync(Guid id, CancellationToken ct = default) =>
            inner.SendCredentialsAsync(id, ct);

        public Task<PagedResult<StudentListItemDto>> GetPagedAsync(int p, int s, string? q, bool? a, CancellationToken ct = default) =>
            inner.GetPagedAsync(p, s, q, a, ct);
        public Task<StudentDto> GetByIdAsync(Guid id, CancellationToken ct = default) => inner.GetByIdAsync(id, ct);
        public Task<StudentDto> UpdateAsync(Guid id, UpdateStudentRequest r, CancellationToken ct = default) => inner.UpdateAsync(id, r, ct);
        public Task DeleteAsync(Guid id, CancellationToken ct = default) => inner.DeleteAsync(id, ct);
    }

    /// <summary>Deterministic stand-in for the model: transliterates via the same table the real
    /// implementation falls back to, and can be told to return nothing.</summary>
    private sealed class FakeTransliterator : INameTransliterator
    {
        /// <summary>Set false to simulate the model being unavailable.</summary>
        public bool Enabled { get; set; } = true;
        public List<TransliterationItem> Requested { get; } = [];

        private static readonly Dictionary<string, string> ToArabicWords = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Ahmed"] = "أحمد", ["Hassan"] = "حسن", ["Mona"] = "منى", ["Ali"] = "علي",
            ["Omar"] = "عمر", ["Khaled"] = "خالد", ["Youssef"] = "يوسف",
        };

        public Task<IReadOnlyDictionary<int, string>> TransliterateAsync(
            IReadOnlyList<TransliterationItem> items, CancellationToken ct = default)
        {
            Requested.AddRange(items);
            var result = new Dictionary<int, string>();
            if (!Enabled) return Task.FromResult<IReadOnlyDictionary<int, string>>(result);

            foreach (var item in items)
            {
                if (item.ToArabic)
                {
                    // Stand in for the model going Latin -> Arabic; unknown words fall back to a
                    // valid Arabic token so the row still exercises the happy path.
                    var words = item.Source.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Select(w => ToArabicWords.TryGetValue(w, out var ar) ? ar : "طالب");
                    result[item.Index] = string.Join(' ', words);
                }
                else if (NameTransliterator.ArabicToLatin(item.Source) is { Length: > 0 } latin)
                {
                    result[item.Index] = latin;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<int, string>>(result);
        }
    }

    /* ------------------------------------------------------------------ fixtures */

    private static FileUpload Sheet(params string[][] rows) => Sheet("roster.xlsx", rows);

    private static FileUpload Sheet(string fileName, params string[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Roster");
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++)
                sheet.Cell(r + 1, c + 1).SetValue(rows[r][c]);

        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return new FileUpload(stream, fileName, null, stream.Length);
    }

    /* --------------------------------------------------------------------- tests */

    [Fact]
    public async Task Arabic_Only_Roster_Is_Staged_With_Transliterated_English_Names()
    {
        var batch = await _service.UploadAsync(Sheet(
            ["الاسم", "الصف", "رقم الهاتف"],
            ["أحمد حسن", "الصف العاشر", "01012345678"]));

        var row = Assert.Single(batch.Rows);
        Assert.Equal("Ready", row.Status);
        Assert.Equal("أحمد", row.FirstNameAr);
        Assert.Equal("حسن", row.LastNameAr);
        // Filled in for them, and flagged so the review table can highlight it.
        Assert.False(string.IsNullOrWhiteSpace(row.FirstName));
        Assert.True(row.NameEnTransliterated);
        Assert.False(row.NameArTransliterated);
        // Nothing is written until commit.
        Assert.Equal(0, await _context.Students.CountAsync());
    }

    [Fact]
    public async Task Commit_Creates_Students_And_Provisions_Logins_Without_Sending_Credentials()
    {
        var batch = await _service.UploadAsync(Sheet(
            ["Name", "Grade", "Phone"],
            ["Ahmed Hassan", "Grade 10", "01012345678"],
            ["Mona Ali", "Grade 10", "01098765432"]));

        var result = await _service.CommitAsync(batch.Id, new CommitStudentImportRequest());

        Assert.Equal("Committed", result.Status);
        Assert.Equal(2, result.Counts.Created);
        Assert.Equal(2, await _context.Students.CountAsync());
        // Portal logins exist...
        Assert.Equal(2, await _context.Users.CountAsync());
        // ...but nothing was messaged. This is the whole point of suppressing on import.
        Assert.Empty(_whatsApp.Sent);
        Assert.All(result.Rows, r => Assert.NotNull(r.CreatedStudentId));

        // Each password is the row's phone number, so the credentials stay knowable
        // even though no message went out.
        var hasher = new PasswordHasherService();
        var users = await _context.Users.ToListAsync();
        Assert.All(users, u => Assert.True(u.MustChangePassword));
        Assert.True(hasher.Verify(users.Single(u => u.PhoneNumber == "01012345678").PasswordHash, "01012345678"));
        Assert.True(hasher.Verify(users.Single(u => u.PhoneNumber == "01098765432").PasswordHash, "01098765432"));
    }

    [Fact]
    public async Task Commit_Preserves_Student_Code_From_The_Roster()
    {
        var batch = await _service.UploadAsync(Sheet(
            ["Name", "Grade", "Student Code"],
            ["Ahmed Hassan", "Grade 10", "STU-0042"]));

        Assert.Equal("STU-0042", Assert.Single(batch.Rows).ExternalCode);

        await _service.CommitAsync(batch.Id, new CommitStudentImportRequest());

        Assert.Equal("STU-0042", Assert.Single(await _context.Students.ToListAsync()).ExternalCode);
    }

    [Fact]
    public async Task Commit_Preserves_Numeric_Code_From_Arabic_External_Code_Header()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Roster");
        sheet.Cell("A1").Value = "Name";
        sheet.Cell("B1").Value = "كود خارجي";
        sheet.Cell("A2").Value = "Ahmed Hassan";
        sheet.Cell("B2").Value = 1890;
        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;

        var batch = await _service.UploadAsync(new FileUpload(stream, "roster.xlsx", null, stream.Length));

        Assert.Empty(batch.UnmappedHeaders);
        Assert.Equal("1890", Assert.Single(batch.Rows).ExternalCode);

        await _service.CommitAsync(batch.Id, new CommitStudentImportRequest());

        Assert.Equal("1890", Assert.Single(await _context.Students.ToListAsync()).ExternalCode);
    }

    [Fact]
    public async Task Import_Uses_Guardian_Phone_Only_When_Student_Phone_Is_Blank()
    {
        var batch = await _service.UploadAsync(Sheet(
            ["Name", "Phone", "رقم ولي الأمر"],
            ["Ahmed Hassan", "01011111111", "01099999999"],
            ["Mona Ali", "", "01022222222"]));

        Assert.Empty(batch.UnmappedHeaders);
        Assert.Equal("01011111111", batch.Rows.Single(r => r.FirstName == "Ahmed").PhoneNumber);
        Assert.Equal("01022222222", batch.Rows.Single(r => r.FirstName == "Mona").PhoneNumber);
    }

    [Fact]
    public async Task Import_Uses_Guardian_Phone_When_Student_Phone_Column_Is_Absent()
    {
        var batch = await _service.UploadAsync(Sheet(
            ["Name", "رقم ولي الأمر"],
            ["Ahmed Hassan", "01033333333"]));

        Assert.Empty(batch.UnmappedHeaders);
        Assert.Equal("01033333333", Assert.Single(batch.Rows).PhoneNumber);
    }

    [Fact]
    public async Task Commit_Normalizes_And_Preserves_Arabic_Gender()
    {
        var batch = await _service.UploadAsync(Sheet(
            ["Name", "النوع"],
            ["Mona Ali", "أنثى"]));

        Assert.Equal("Female", Assert.Single(batch.Rows).Gender);

        await _service.CommitAsync(batch.Id, new CommitStudentImportRequest());

        Assert.Equal("Female", Assert.Single(await _context.Students.ToListAsync()).Gender);
    }

    [Fact]
    public async Task Restores_A_Leading_Zero_Excel_Removed_And_Flags_The_Row()
    {
        // The phone column was General, so Excel stored a number and ate the zero.
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Roster");
        sheet.Cell("A1").Value = "Name";
        sheet.Cell("B1").Value = "Phone";
        sheet.Cell("A2").Value = "Ahmed Hassan";
        sheet.Cell("B2").Value = 1012345678d;
        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;

        var batch = await _service.UploadAsync(new FileUpload(stream, "roster.xlsx", null, stream.Length));

        var row = Assert.Single(batch.Rows);
        Assert.Equal("01012345678", row.PhoneNumber);
        Assert.True(row.PhoneRepaired);
    }

    [Fact]
    public async Task Flags_A_Row_Whose_Name_Has_Only_One_Token_Without_Blocking_The_Others()
    {
        var batch = await _service.UploadAsync(Sheet(
            ["Name", "Grade"],
            ["Ahmed Hassan", "Grade 10"],
            ["Ahmed", "Grade 10"]));

        Assert.Equal(1, batch.Counts.Ready);
        Assert.Equal(1, batch.Counts.Invalid);

        var invalid = Assert.Single(batch.Rows, r => r.Status == "Invalid");
        Assert.Equal(3, invalid.RowNumber); // points at the actual Excel row
        Assert.False(string.IsNullOrWhiteSpace(invalid.ErrorMessage));

        var result = await _service.CommitAsync(batch.Id, new CommitStudentImportRequest());
        Assert.Equal(1, result.Counts.Created);
        Assert.Equal(1, await _context.Students.CountAsync());
    }

    [Fact]
    public async Task Detects_A_Student_Who_Already_Exists()
    {
        _context.Students.Add(new Student
        {
            TenantId = _tenantId,
            FirstName = "Ahmed", LastName = "Hassan",
            FirstNameAr = "أحمد", LastNameAr = "حسن",
            PhoneNumber = "01012345678",
        });
        await _context.SaveChangesAsync();

        var batch = await _service.UploadAsync(Sheet(
            ["Name", "Phone"],
            ["Ahmed Hassan", "01012345678"],
            ["Mona Ali", "01098765432"]));

        Assert.Equal(1, batch.Counts.Duplicate);
        Assert.Equal(1, batch.Counts.Ready);

        var result = await _service.CommitAsync(batch.Id, new CommitStudentImportRequest());
        Assert.Equal(1, result.Counts.Created);
        Assert.Equal(2, await _context.Students.CountAsync()); // the pre-existing one plus Mona
    }

    [Fact]
    public async Task Detects_A_Name_Repeated_Inside_The_Same_Sheet()
    {
        var batch = await _service.UploadAsync(Sheet(
            ["Name", "Phone"],
            ["Ahmed Hassan", "01012345678"],
            ["Ahmed Hassan", "01012345678"]));

        Assert.Equal(1, batch.Counts.Ready);
        Assert.Equal(1, batch.Counts.Duplicate);
    }

    [Fact]
    public async Task Re_Uploading_The_Same_File_Returns_The_Original_Batch()
    {
        // The same bytes, as when a teacher re-drops the file after a timeout or a lost tab.
        // (ClosedXML stamps every save, so two separately-built workbooks would not be identical.)
        var upload = Sheet(["Name"], ["Ahmed Hassan"]);
        var bytes = ((MemoryStream)upload.Content).ToArray();

        FileUpload Again() => new(new MemoryStream(bytes), "roster.xlsx", null, bytes.Length);

        var first = await _service.UploadAsync(Again());
        var second = await _service.UploadAsync(Again());

        Assert.Equal(first.Id, second.Id);
        Assert.True(second.AlreadyUploaded);
        Assert.Equal(1, await _context.Set<StudentImportBatch>().CountAsync());
    }

    [Fact]
    public async Task Re_Uploading_A_Batch_From_An_Older_Mapping_Version_Reparses_It()
    {
        var upload = Sheet(["Name", "النوع"], ["Ahmed Hassan", "ذكر"]);
        var bytes = ((MemoryStream)upload.Content).ToArray();
        var oldBatch = new StudentImportBatch
        {
            TenantId = _tenantId,
            UploadedByUserId = _userId,
            FileName = "roster.xlsx",
            ContentHash = Convert.ToHexString(SHA256.HashData(bytes)),
        };
        _context.Set<StudentImportBatch>().Add(oldBatch);
        await _context.SaveChangesAsync();

        var reparsed = await _service.UploadAsync(
            new FileUpload(new MemoryStream(bytes), "roster.xlsx", null, bytes.Length));

        Assert.NotEqual(oldBatch.Id, reparsed.Id);
        Assert.False(reparsed.AlreadyUploaded);
        Assert.Equal("Male", Assert.Single(reparsed.Rows).Gender);
    }

    [Fact]
    public async Task Committing_Twice_Is_Rejected_Rather_Than_Creating_Everyone_Again()
    {
        var batch = await _service.UploadAsync(Sheet(["Name"], ["Ahmed Hassan"]));
        await _service.CommitAsync(batch.Id, new CommitStudentImportRequest());

        await Assert.ThrowsAsync<ConflictException>(
            () => _service.CommitAsync(batch.Id, new CommitStudentImportRequest()));

        Assert.Equal(1, await _context.Students.CountAsync());
    }

    [Fact]
    public async Task Skipped_Rows_Are_Not_Created()
    {
        var batch = await _service.UploadAsync(Sheet(
            ["Name"],
            ["Ahmed Hassan"],
            ["Mona Ali"]));

        var result = await _service.CommitAsync(batch.Id, new CommitStudentImportRequest([3]));

        Assert.Equal(1, result.Counts.Created);
        Assert.Equal(1, result.Counts.Skipped);
        var student = await _context.Students.SingleAsync();
        Assert.Equal("Ahmed", student.FirstName);
    }

    [Fact]
    public async Task One_Failing_Row_Does_Not_Stop_The_Rest()
    {
        // The defect this guards against: a failed create leaving entities on a shared
        // ChangeTracker, so every subsequent row fails too.
        _failCreateFor.Add("Mona");

        var batch = await _service.UploadAsync(Sheet(
            ["Name"],
            ["Ahmed Hassan"],
            ["Mona Ali"],
            ["Omar Khaled"]));

        var result = await _service.CommitAsync(batch.Id, new CommitStudentImportRequest());

        Assert.Equal(2, result.Counts.Created);
        Assert.Equal(1, result.Counts.Failed);
        Assert.Equal(2, await _context.Students.CountAsync());

        var failed = Assert.Single(result.Rows, r => r.Status == "Failed");
        Assert.Equal("Mona", failed.FirstName);
        Assert.Null(failed.CreatedStudentId);
    }

    [Fact]
    public async Task Editing_A_Row_Clears_Its_Error_And_Makes_It_Ready()
    {
        var batch = await _service.UploadAsync(Sheet(["Name"], ["Ahmed"]));
        var row = Assert.Single(batch.Rows);
        Assert.Equal("Invalid", row.Status);

        var updated = await _service.UpdateRowAsync(batch.Id, row.Id, new UpdateStudentImportRowRequest(
            "Ahmed", "Hassan", "أحمد", "حسن", "Grade 10", "01012345678", null));

        var fixedRow = Assert.Single(updated.Rows);
        Assert.Equal("Ready", fixedRow.Status);
        Assert.Null(fixedRow.ErrorMessage);
        // The teacher owns these values now, so the "generated" flag is gone.
        Assert.False(fixedRow.NameEnTransliterated);
    }

    [Theory]
    // Matched onto the ladder, so an imported roster files under the same value a hand-entered
    // student would — otherwise the same class exists twice under two spellings.
    [InlineData("Grade 10", "Secondary 1")]
    [InlineData("الصف الأول الثانوي", "Secondary 1")]
    [InlineData("prep2", "Preparatory 2")]
    // Not confidently recognized: kept exactly as the sheet had it.
    [InlineData("Nour Center group B", "Nour Center group B")]
    public async Task Matches_The_Grade_Column_Onto_The_School_Ladder(string sheetValue, string expected)
    {
        var batch = await _service.UploadAsync(Sheet(
            ["Name", "Grade"],
            ["Ahmed Hassan", sheetValue]));

        var row = Assert.Single(batch.Rows);
        Assert.Equal(expected, row.GradeLevel);
    }

    [Fact]
    public async Task Created_Student_Carries_The_Normalized_Grade()
    {
        // The review table and the created student must agree — normalizing only for display
        // would show "Secondary 1" and then create "Grade 10".
        var batch = await _service.UploadAsync(Sheet(
            ["Name", "Grade"],
            ["Ahmed Hassan", "Grade 10"]));

        await _service.CommitAsync(batch.Id, new CommitStudentImportRequest());

        var student = await _context.Students.SingleAsync();
        Assert.Equal("Secondary 1", student.GradeLevel);
    }

    [Fact]
    public async Task Reports_Columns_It_Could_Not_Map_So_Nothing_Looks_Silently_Imported()
    {
        var batch = await _service.UploadAsync(Sheet(
            ["Name", "Grade", "Parent National ID"],
            ["Ahmed Hassan", "Grade 10", "29001011234567"]));

        Assert.Contains("Parent National ID", batch.UnmappedHeaders);
    }

    [Fact]
    public async Task Rejects_A_Sheet_With_No_Recognisable_Header()
    {
        var upload = Sheet(["Notes"], ["nothing useful here"]);

        await Assert.ThrowsAsync<ConflictException>(() => _service.UploadAsync(upload));
    }

    [Fact]
    public async Task Rejects_A_File_That_Is_Not_Xlsx_Before_Parsing_It()
    {
        using var stream = new MemoryStream("id,name\n1,Ahmed"u8.ToArray());

        var ex = await Assert.ThrowsAsync<ConflictException>(
            () => _service.UploadAsync(new FileUpload(stream, "roster.csv", null, stream.Length)));

        Assert.Contains(".xlsx", ex.Message);
    }

    [Fact]
    public async Task Row_Missing_Arabic_Name_Is_Flagged_When_Transliteration_Is_Unavailable()
    {
        // Latin -> Arabic has no deterministic fallback on purpose: a wrong Arabic name is worse
        // than telling the teacher to add it.
        _transliterator.Enabled = false;

        var batch = await _service.UploadAsync(Sheet(["Name"], ["Ahmed Hassan"]));

        var row = Assert.Single(batch.Rows);
        Assert.Equal("Invalid", row.Status);
        Assert.Contains("Arabic", row.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Discarding_Removes_The_Staged_Personal_Data()
    {
        var batch = await _service.UploadAsync(Sheet(["Name"], ["Ahmed Hassan"]));

        await _service.DiscardAsync(batch.Id);

        Assert.Equal(0, await _context.Set<StudentImportBatch>().CountAsync());
        Assert.Equal(0, await _context.Set<StudentImportRow>().CountAsync());
    }

    [Fact]
    public async Task Another_Users_Batch_Is_Not_Readable()
    {
        var batch = await _service.UploadAsync(Sheet(["Name"], ["Ahmed Hassan"]));

        var otherUser = new StudentImportService(
            new ClosedXmlSpreadsheetReader(), _transliterator,
            new Repository<StudentImportBatch>(_context), new Repository<Student>(_context),
            new UnitOfWork(_context),
            new FakeCurrentUser { TenantId = _tenantId, UserId = Guid.NewGuid() },
            new FakeClock(), new StubScopeFactory(this),
            new CreateStudentRequestValidator(), NullLogger<StudentImportService>.Instance);

        await Assert.ThrowsAsync<ForbiddenAccessException>(() => otherUser.GetAsync(batch.Id));
    }

    public void Dispose() => _context.Dispose();
}
