using System.Text.Json;
using TeacherOS.Application.Academics;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Common;
using TeacherOS.Application.Dashboard;
using TeacherOS.Application.Lessons;
using TeacherOS.Application.Notifications;
using TeacherOS.Application.Payments;
using TeacherOS.Application.Students;
using TeacherOS.Domain.Assessments;
using static TeacherOS.Application.Ai.Assistant.AssistantJson;
using static TeacherOS.Application.Common.ValidationMessages;

namespace TeacherOS.Application.Ai.Assistant;

/* ------------------------------------------------------------------------- *
 * Academics: subjects, courses, groups, lessons                             *
 * ------------------------------------------------------------------------- */

public sealed class ListSubjectsTool(ISubjectService subjects) : IAssistantTool
{
    public string Name => "list_subjects";
    public string Description => "List all subjects with their ids. Call before creating a course.";
    public string ParametersJsonSchema => """{"type":"object","properties":{}}""";
    public string Summarize(JsonElement args) => L("List subjects", "عرض المواد");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var list = await subjects.ListAsync(ct);
        return new(Result(list.Select(s => new { s.Id, s.Name })), Summarize(args));
    }
}

public sealed class CreateSubjectTool(ISubjectService subjects) : IAssistantTool
{
    public string Name => "create_subject";
    public string Description => "Create a subject (e.g. Physics). Check list_subjects first to avoid duplicates.";
    public string ParametersJsonSchema => """
        {"type":"object","required":["name"],"properties":{
          "name":{"type":"string"},
          "description":{"type":"string"}}}
        """;
    public string Summarize(JsonElement args) =>
        L($"Create subject \"{GetString(args, "name")}\"", $"إنشاء مادة \"{GetString(args, "name")}\"");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var dto = await subjects.CreateAsync(
            new CreateSubjectRequest(RequireString(args, "name"), GetString(args, "description")), ct);
        return new(Result(dto), L($"Created subject \"{dto.Name}\"", $"تم إنشاء مادة \"{dto.Name}\""));
    }
}

public sealed class ListCoursesTool(ICourseService courses) : IAssistantTool
{
    public string Name => "list_courses";
    public string Description => "List courses (optionally filtered by a search term) with ids, subject and group count.";
    public string ParametersJsonSchema => """
        {"type":"object","properties":{"search":{"type":"string"}}}
        """;
    public string Summarize(JsonElement args) => L("List courses", "عرض الكورسات");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var page = await courses.GetPagedAsync(1, 50, GetString(args, "search"), null, ct);
        return new(Result(page.Items), Summarize(args));
    }
}

public sealed class CreateCourseTool(ICourseService courses) : IAssistantTool
{
    public string Name => "create_course";
    public string Description =>
        "Create a course under a subject. subjectId must come from list_subjects (create_subject if missing).";
    public string ParametersJsonSchema => """
        {"type":"object","required":["subjectId","title"],"properties":{
          "subjectId":{"type":"string","description":"Subject id (uuid)"},
          "title":{"type":"string"},
          "description":{"type":"string"},
          "gradeLevel":{"type":"string"}}}
        """;
    public string Summarize(JsonElement args) =>
        L($"Create course \"{GetString(args, "title")}\"", $"إنشاء كورس \"{GetString(args, "title")}\"");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var dto = await courses.CreateAsync(new CreateCourseRequest(
            RequireGuid(args, "subjectId"),
            RequireString(args, "title"),
            GetString(args, "description"),
            GetString(args, "gradeLevel")), ct);
        return new(Result(dto),
            L($"Created course \"{dto.Title}\"", $"تم إنشاء كورس \"{dto.Title}\""),
            "/courses");
    }
}

public sealed class ListGroupsTool(IGroupService groups) : IAssistantTool
{
    public string Name => "list_groups";
    public string Description => "List groups (class sections), optionally for one course, with ids and student counts.";
    public string ParametersJsonSchema => """
        {"type":"object","properties":{
          "courseId":{"type":"string","description":"Optional course id (uuid)"},
          "search":{"type":"string"}}}
        """;
    public string Summarize(JsonElement args) => L("List groups", "عرض المجموعات");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var page = await groups.GetPagedAsync(1, 50, GetGuid(args, "courseId"), GetString(args, "search"), ct);
        return new(Result(page.Items), Summarize(args));
    }
}

public sealed class CreateGroupTool(IGroupService groups) : IAssistantTool
{
    public string Name => "create_group";
    public string Description => "Create a group (class section) in a course. courseId must come from list_courses.";
    public string ParametersJsonSchema => """
        {"type":"object","required":["courseId","name"],"properties":{
          "courseId":{"type":"string"},
          "name":{"type":"string"},
          "capacity":{"type":"integer"},
          "scheduleSummary":{"type":"string","description":"e.g. Sat/Tue 5pm"}}}
        """;
    public string Summarize(JsonElement args) =>
        L($"Create group \"{GetString(args, "name")}\"", $"إنشاء مجموعة \"{GetString(args, "name")}\"");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var dto = await groups.CreateAsync(new CreateGroupRequest(
            RequireGuid(args, "courseId"),
            RequireString(args, "name"),
            GetInt(args, "capacity"),
            GetString(args, "scheduleSummary")), ct);
        return new(Result(dto),
            L($"Created group \"{dto.Name}\"", $"تم إنشاء مجموعة \"{dto.Name}\""),
            $"/groups/{dto.Id}");
    }
}

public sealed class CreateLessonTool(ILessonService lessons) : IAssistantTool
{
    public string Name => "create_lesson";
    public string Description =>
        "Create a lesson in a course (whole course, or one group via groupId). Always created UNPUBLISHED — " +
        "the teacher reviews and publishes from the lessons page.";
    public string ParametersJsonSchema => """
        {"type":"object","required":["courseId","title"],"properties":{
          "courseId":{"type":"string"},
          "groupId":{"type":"string"},
          "title":{"type":"string"},
          "description":{"type":"string"},
          "topic":{"type":"string"},
          "lessonDateUtc":{"type":"string","description":"ISO date-time"}}}
        """;
    public string Summarize(JsonElement args) =>
        L($"Create lesson \"{GetString(args, "title")}\"", $"إنشاء درس \"{GetString(args, "title")}\"");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var dto = await lessons.CreateAsync(new CreateLessonRequest(
            RequireGuid(args, "courseId"),
            GetGuid(args, "groupId"),
            RequireString(args, "title"),
            GetString(args, "description"),
            null,
            GetString(args, "topic"),
            GetUtcDate(args, "lessonDateUtc"),
            // Model-authored content never goes straight to students: unpublished always.
            IsPublished: false), ct);
        return new(Result(dto),
            L($"Created lesson \"{dto.Title}\"", $"تم إنشاء درس \"{dto.Title}\""),
            "/lessons");
    }
}

/* ------------------------------------------------------------------------- *
 * Students                                                                  *
 * ------------------------------------------------------------------------- */

public sealed class SearchStudentsTool(IStudentService students) : IAssistantTool
{
    public string Name => "search_students";
    public string Description => "Search students by name (English or Arabic). Returns ids needed by other tools.";
    public string ParametersJsonSchema => """
        {"type":"object","properties":{"query":{"type":"string"}}}
        """;
    public string Summarize(JsonElement args) => L("Search students", "بحث عن طلاب");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var page = await students.GetPagedAsync(1, 20, GetString(args, "query"), null, ct);
        return new(Result(page.Items.Select(s => new
        {
            s.Id, s.FullName, s.FullNameAr, s.GradeLevel, s.IsActive,
        })), Summarize(args));
    }
}

public sealed class CreateStudentTool(IStudentService students) : IAssistantTool
{
    public string Name => "create_student";
    public string Description =>
        "Create a student. Requires BOTH English and Arabic names. Also provisions a portal login for the student.";
    public string ParametersJsonSchema => """
        {"type":"object","required":["firstName","lastName","firstNameAr","lastNameAr"],"properties":{
          "firstName":{"type":"string","description":"Latin letters"},
          "lastName":{"type":"string","description":"Latin letters"},
          "firstNameAr":{"type":"string","description":"Arabic letters"},
          "lastNameAr":{"type":"string","description":"Arabic letters"},
          "gradeLevel":{"type":"string"},
          "phoneNumber":{"type":"string"}}}
        """;
    public bool RequiresConfirmation => true;
    public string Summarize(JsonElement args) => L(
        $"Create student {GetString(args, "firstName")} {GetString(args, "lastName")} (a portal account will be provisioned)",
        $"إنشاء طالب {GetString(args, "firstNameAr")} {GetString(args, "lastNameAr")} (سيتم إنشاء حساب بوابة له)");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var created = await students.CreateAsync(new CreateStudentRequest(
            RequireString(args, "firstName"),
            RequireString(args, "lastName"),
            RequireString(args, "firstNameAr"),
            RequireString(args, "lastNameAr"),
            GetString(args, "gradeLevel"),
            GetString(args, "phoneNumber"),
            null, null, null, null), ct);
        // The temporary password is deliberately NOT exposed to the chat (it would be
        // persisted in the conversation); the teacher gets it from the student page flow.
        return new(Result(new
        {
            created.Student.Id,
            created.Student.FirstName,
            created.Student.LastName,
            created.LoginEmail,
            created.CredentialsSentWhatsApp,
            note = "Temporary password withheld from chat; visible in the students page flow.",
        }),
        L($"Created student {created.Student.FirstName} {created.Student.LastName}",
          $"تم إنشاء الطالب {created.Student.FirstNameAr} {created.Student.LastNameAr}"),
        $"/students/{created.Student.Id}");
    }
}

public sealed class EnrollStudentsTool(IGroupService groups) : IAssistantTool
{
    public string Name => "enroll_students";
    public string Description =>
        "Enroll one or more students into a group. Ids come from search_students and list_groups. Already-enrolled students are skipped.";
    public string ParametersJsonSchema => """
        {"type":"object","required":["groupId","studentIds"],"properties":{
          "groupId":{"type":"string"},
          "studentIds":{"type":"array","items":{"type":"string"}}}}
        """;
    public bool RequiresConfirmation => true;
    public string Summarize(JsonElement args)
    {
        var count = args.TryGetProperty("studentIds", out var ids) && ids.ValueKind == JsonValueKind.Array
            ? ids.GetArrayLength() : 0;
        return L($"Enroll {count} student(s) into the selected group", $"تسجيل {count} طالب/طلاب في المجموعة المحددة");
    }

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var groupId = RequireGuid(args, "groupId");
        var result = await groups.EnrollStudentsAsync(groupId,
            new EnrollStudentsRequest(RequireGuidList(args, "studentIds")), ct);
        return new(Result(result),
            L($"Enrolled {result.EnrolledCount} (skipped {result.SkippedCount})",
              $"تم تسجيل {result.EnrolledCount} (تم تخطي {result.SkippedCount})"),
            $"/groups/{groupId}");
    }
}

/* ------------------------------------------------------------------------- *
 * Assessments: AI exam draft, assignment draft                              *
 * ------------------------------------------------------------------------- */

public sealed class GenerateExamDraftTool(IAiToolsService aiTools, IExamService exams) : IAssistantTool
{
    public string Name => "generate_exam_draft";
    public string Description =>
        "Generate an exam with AI and save it as a DRAFT the teacher can edit. courseId from list_courses.";
    public string ParametersJsonSchema => """
        {"type":"object","required":["courseId","title","subject","gradeLevel","topic"],"properties":{
          "courseId":{"type":"string"},
          "groupId":{"type":"string"},
          "title":{"type":"string"},
          "subject":{"type":"string","description":"Subject name, e.g. Physics"},
          "gradeLevel":{"type":"string"},
          "topic":{"type":"string"},
          "difficulty":{"type":"string","enum":["Easy","Medium","Hard","Mixed"]},
          "questionCount":{"type":"integer","minimum":1,"maximum":30},
          "durationMinutes":{"type":"integer","minimum":5,"maximum":600},
          "language":{"type":"string","enum":["en","ar","fr"],"description":"Language of the generated questions"}}}
        """;
    public string Summarize(JsonElement args) =>
        L($"Generate a draft exam \"{GetString(args, "title")}\"", $"توليد امتحان مسودة \"{GetString(args, "title")}\"");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var generated = await aiTools.GenerateExamAsync(new GenerateExamRequest(
            RequireString(args, "subject"),
            RequireString(args, "gradeLevel"),
            RequireString(args, "topic"),
            GetString(args, "difficulty") ?? "Mixed",
            GetInt(args, "questionCount") ?? 10,
            ["Mcq", "TrueFalse", "ShortAnswer"],
            GetString(args, "language") ?? "en"), ct);

        var exam = await exams.CreateAsync(new ExamPayload(
            RequireGuid(args, "courseId"),
            GetGuid(args, "groupId"),
            RequireString(args, "title"),
            null,
            GetInt(args, "durationMinutes") ?? 60,
            null, null,
            AssessmentStatus.Draft,
            generated.Questions), ct);

        return new(Result(new { exam.Id, exam.Title, QuestionCount = generated.Questions.Count, generated.ModelName }),
            L($"Created draft exam \"{exam.Title}\" with {generated.Questions.Count} questions",
              $"تم إنشاء امتحان مسودة \"{exam.Title}\" به {generated.Questions.Count} سؤالًا"),
            $"/exams/{exam.Id}/edit");
    }
}

public sealed class CreateAssignmentDraftTool(IAssignmentService assignments) : IAssistantTool
{
    public string Name => "create_assignment_draft";
    public string Description => "Create a homework assignment as a DRAFT the teacher can edit and publish.";
    public string ParametersJsonSchema => """
        {"type":"object","required":["courseId","title"],"properties":{
          "courseId":{"type":"string"},
          "groupId":{"type":"string"},
          "title":{"type":"string"},
          "instructions":{"type":"string"},
          "dueDateUtc":{"type":"string","description":"ISO date-time"},
          "maxScore":{"type":"number"}}}
        """;
    public string Summarize(JsonElement args) =>
        L($"Create draft assignment \"{GetString(args, "title")}\"", $"إنشاء واجب مسودة \"{GetString(args, "title")}\"");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var dto = await assignments.CreateAsync(new AssignmentPayload(
            RequireGuid(args, "courseId"),
            GetGuid(args, "groupId"),
            RequireString(args, "title"),
            GetString(args, "instructions"),
            GetUtcDate(args, "dueDateUtc"),
            GetDecimal(args, "maxScore") ?? 10,
            AssessmentStatus.Draft), ct);
        return new(Result(dto),
            L($"Created draft assignment \"{dto.Title}\"", $"تم إنشاء واجب مسودة \"{dto.Title}\""),
            $"/assignments/{dto.Id}/edit");
    }
}

/* ------------------------------------------------------------------------- *
 * Operations: announcements, payments, statistics                           *
 * ------------------------------------------------------------------------- */

public sealed class SendAnnouncementTool(INotificationService notifications) : IAssistantTool
{
    public string Name => "send_announcement";
    public string Description =>
        "Send an announcement to a group's students and parents, or to the WHOLE center when groupId is omitted.";
    public string ParametersJsonSchema => """
        {"type":"object","required":["title","body"],"properties":{
          "groupId":{"type":"string","description":"Omit to announce to everyone"},
          "title":{"type":"string"},
          "body":{"type":"string"}}}
        """;
    public bool RequiresConfirmation => true;
    public string Summarize(JsonElement args)
    {
        var scoped = GetGuid(args, "groupId") is not null;
        // The body is the blast radius — the teacher must see what will actually be sent.
        var body = GetString(args, "body") ?? "";
        if (body.Length > 300) body = body[..300] + "…";
        var head = scoped
            ? L($"Send announcement \"{GetString(args, "title")}\" to one group",
                $"إرسال إعلان \"{GetString(args, "title")}\" لمجموعة واحدة")
            : L($"Send announcement \"{GetString(args, "title")}\" to EVERYONE in the center",
                $"إرسال إعلان \"{GetString(args, "title")}\" للجميع في السنتر");
        return $"{head}\n«{body}»";
    }

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var result = await notifications.AnnounceAsync(new AnnouncementRequest(
            GetGuid(args, "groupId"),
            RequireString(args, "title"),
            RequireString(args, "body")), ct);
        return new(Result(new { result.NotifiedUsers }),
            L($"Announcement sent to {result.NotifiedUsers} people",
              $"تم إرسال الإعلان إلى {result.NotifiedUsers} شخصًا"));
    }
}

public sealed class RecordPaymentTool(IPaymentService payments) : IAssistantTool
{
    public string Name => "record_payment";
    public string Description => "Record a cash/manual payment received from a student. studentId from search_students.";
    public string ParametersJsonSchema => """
        {"type":"object","required":["studentId","amount"],"properties":{
          "studentId":{"type":"string"},
          "amount":{"type":"number","exclusiveMinimum":0},
          "paymentMethod":{"type":"string","description":"e.g. Cash, BankTransfer"},
          "referenceNumber":{"type":"string"},
          "notes":{"type":"string"}}}
        """;
    public bool RequiresConfirmation => true;
    public string Summarize(JsonElement args) =>
        L($"Record a payment of {GetDecimal(args, "amount")} EGP", $"تسجيل دفعة بمبلغ {GetDecimal(args, "amount")} جنيه");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var dto = await payments.RecordAsync(new RecordPaymentRequest(
            RequireGuid(args, "studentId"),
            null,
            GetDecimal(args, "amount") ?? throw new ArgumentException("Missing required argument 'amount'."),
            GetString(args, "paymentMethod") ?? "Cash",
            GetString(args, "referenceNumber"),
            GetString(args, "notes")), ct);
        return new(Result(dto),
            L($"Recorded {dto.Amount} {dto.CurrencyCode} from {dto.StudentName}",
              $"تم تسجيل {dto.Amount} {dto.CurrencyCode} من {dto.StudentNameAr ?? dto.StudentName}"),
            "/payments");
    }
}

public sealed class GetStudentPaymentStatusTool(IPaymentService payments) : IAssistantTool
{
    public string Name => "get_student_payment_status";
    public string Description => "Get a student's live payment status: expected total, paid, balance, per-subscription detail.";
    public string ParametersJsonSchema => """
        {"type":"object","required":["studentId"],"properties":{"studentId":{"type":"string"}}}
        """;
    public string Summarize(JsonElement args) => L("Check payment status", "الاستعلام عن حالة الدفع");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var dto = await payments.GetStudentStatusAsync(RequireGuid(args, "studentId"), ct);
        return new(Result(dto), Summarize(args));
    }
}

public sealed class ListOverduePaymentsTool(IPaymentService payments) : IAssistantTool
{
    public string Name => "list_overdue_payments";
    public string Description => "List students with outstanding balances (name, expected, paid, balance).";
    public string ParametersJsonSchema => """{"type":"object","properties":{}}""";
    public string Summarize(JsonElement args) => L("List overdue payments", "عرض المتأخرات");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var list = await payments.GetOverdueAsync(ct);
        return new(Result(list.Select(s => new
        {
            s.StudentId, s.StudentName, s.StudentNameAr, s.ExpectedTotal, s.PaidTotal, s.Balance,
        })), Summarize(args));
    }
}

public sealed class GetDashboardStatisticsTool(ITeacherStatisticsService statistics) : IAssistantTool
{
    public string Name => "get_dashboard_statistics";
    public string Description =>
        "Center statistics: revenue today/this month, daily & monthly revenue series, students per course, attendance rate.";
    public string ParametersJsonSchema => """{"type":"object","properties":{}}""";
    public string Summarize(JsonElement args) => L("Get center statistics", "عرض إحصائيات السنتر");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var stats = await statistics.GetAsync(ct);
        // The service already redacts revenue for assistant accounts (zeros + empty series);
        // leave those fields out entirely so the model says "not available" instead of "0".
        object result = stats.RevenueVisible
            ? new
            {
                stats.RevenueToday,
                stats.RevenueThisMonth,
                stats.RevenueLastMonth,
                stats.AttendanceRate30d,
                stats.ActiveGroups,
                stats.NewStudents30d,
                stats.StudentsPerCourse,
                MonthlyRevenue = stats.MonthlyRevenue.Select(m => new { m.Year, m.Month, Total = m.Cash + m.Online }),
            }
            : new
            {
                RevenueHidden = true,
                Note = "Revenue figures are not available to assistant accounts; only the center owner can see them.",
                stats.AttendanceRate30d,
                stats.ActiveGroups,
                stats.NewStudents30d,
                stats.StudentsPerCourse,
            };
        return new(Result(result), Summarize(args), "/dashboard");
    }
}

/* ------------------------------------------------------------------------- *
 * Roster import (.xlsx)                                                     *
 *                                                                           *
 * These two tools are deliberately DATA-FREE: neither schema has a name,    *
 * phone or note field, and no tool ever returns cell text to the model. A   *
 * roster is an untrusted document, so anything written in a spreadsheet     *
 * cell has no lever on what gets created and cannot appear in the           *
 * confirmation card the teacher reads before approving.                     *
 * ------------------------------------------------------------------------- */

public sealed class GetStudentImportTool(IStudentImportService imports) : IAssistantTool
{
    public string Name => "get_student_import";
    public string Description =>
        "Check the status of the student roster (.xlsx) the teacher uploaded to this chat: how many rows " +
        "are ready to create, how many have problems, and which columns were not recognised. " +
        "Call this whenever the teacher mentions an uploaded file, sheet, roster or student list.";
    public string ParametersJsonSchema => """{"type":"object","properties":{}}""";
    public string Summarize(JsonElement args) => L("Check the uploaded roster", "مراجعة ملف الطلاب المرفوع");

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var batch = await imports.GetLatestDraftAsync(ct);
        if (batch is null)
        {
            return new(Result(new
            {
                found = false,
                note = "No roster is awaiting review. Ask the teacher to upload an .xlsx file using the attach button in the chat.",
            }), L("No roster awaiting review", "لا يوجد ملف طلاب في انتظار المراجعة"));
        }

        // Row NUMBERS and counts only — never the names or phone numbers themselves.
        return new(Result(new
        {
            found = true,
            batch.FileName,
            batch.Counts.Total,
            ready = batch.Counts.Ready,
            invalid = batch.Counts.Invalid,
            duplicate = batch.Counts.Duplicate,
            invalidRowNumbers = batch.Rows.Where(r => r.Status == "Invalid").Select(r => r.RowNumber).Take(50),
            duplicateRowNumbers = batch.Rows.Where(r => r.Status == "Duplicate").Select(r => r.RowNumber).Take(50),
            transliteratedNameRows = batch.Rows.Count(r => r.NameEnTransliterated || r.NameArTransliterated),
            repairedPhoneRows = batch.Rows.Count(r => r.PhoneRepaired),
            unmappedHeaders = batch.UnmappedHeaders,
            note = "The teacher reviews and edits rows in the import card before committing. "
                 + "Generated names and repaired phone numbers are flagged there for checking.",
        }), L($"Roster {batch.FileName}: {batch.Counts.Ready} ready, {batch.Counts.Invalid} with problems",
              $"ملف {batch.FileName}: {batch.Counts.Ready} جاهز، {batch.Counts.Invalid} به مشاكل"));
    }
}

public sealed class CommitStudentImportTool(IStudentImportService imports) : IAssistantTool
{
    public string Name => "commit_student_import";
    public string Description =>
        "Create the students from the uploaded roster. Only rows that passed validation are created; " +
        "rows with problems and duplicates are skipped. Portal logins are provisioned with the " +
        "student's phone number (digits only) as the initial password; a row whose phone is " +
        "missing or has fewer than 8 digits gets a random password instead. No WhatsApp messages " +
        "go out — the teacher sends each student's login from their student page.";
    public string ParametersJsonSchema => """
        {"type":"object","properties":{
          "skipRowNumbers":{"type":"array","items":{"type":"integer"},
            "description":"Sheet row numbers the teacher asked to leave out."}}}
        """;
    public bool RequiresConfirmation => true;

    public string Summarize(JsonElement args)
    {
        // Summarize is synchronous and cannot read the batch, so it states the shape of the write
        // rather than a count it cannot obtain. The exact per-row detail is on the import card,
        // which is the surface the teacher actually reviews.
        var skipped = args.TryGetProperty("skipRowNumbers", out var s) && s.ValueKind == JsonValueKind.Array
            ? s.GetArrayLength() : 0;

        return skipped > 0
            ? L($"Create every ready student from the uploaded roster, leaving out {skipped} row(s). Each gets a portal login whose password is their phone number (random if the phone is missing or too short); no messages are sent.",
                $"إنشاء كل الطلاب الجاهزين من الملف المرفوع، باستثناء {skipped} صف. لكل طالب حساب بوابة كلمة مروره هي رقم هاتفه (أو عشوائية إذا كان الرقم ناقصًا أو قصيرًا)، ولن تُرسل أي رسائل.")
            : L("Create every ready student from the uploaded roster. Each gets a portal login whose password is their phone number (random if the phone is missing or too short); no messages are sent.",
                "إنشاء كل الطلاب الجاهزين من الملف المرفوع. لكل طالب حساب بوابة كلمة مروره هي رقم هاتفه (أو عشوائية إذا كان الرقم ناقصًا أو قصيرًا)، ولن تُرسل أي رسائل.");
    }

    public async Task<AssistantToolOutcome> ExecuteAsync(JsonElement args, CancellationToken ct)
    {
        var draft = await imports.GetLatestDraftAsync(ct)
            ?? throw new ConflictException(L(
                "There is no roster awaiting review. Upload an .xlsx file first.",
                "لا يوجد ملف طلاب في انتظار المراجعة. ارفع ملف .xlsx أولًا."));

        var skip = new List<int>();
        if (args.TryGetProperty("skipRowNumbers", out var rows) && rows.ValueKind == JsonValueKind.Array)
            foreach (var row in rows.EnumerateArray())
                if (row.TryGetInt32(out var number)) skip.Add(number);

        var result = await imports.CommitAsync(draft.Id, new CommitStudentImportRequest(skip), ct);

        return new(Result(new
        {
            result.FileName,
            created = result.Counts.Created,
            failed = result.Counts.Failed,
            skipped = result.Counts.Skipped,
            notCreated = result.Counts.Invalid + result.Counts.Duplicate,
            note = "Portal logins were provisioned; each student's password is their phone number, "
                 + "digits only (random when the phone is missing or under 8 digits). Nothing was "
                 + "messaged — the teacher can send a student's login over WhatsApp from that "
                 + "student's page.",
        }),
        L($"Created {result.Counts.Created} students from {result.FileName}",
          $"تم إنشاء {result.Counts.Created} طالبًا من {result.FileName}"),
        "/students");
    }
}
