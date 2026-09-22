using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Assessments;
using TeacherOS.Application.Attendance;
using TeacherOS.Application.Common;
using TeacherOS.Application.Payments;
using TeacherOS.Domain.Ai;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Students;

namespace TeacherOS.Application.Ai;

// --- Requests ---

public sealed record GenerateExamRequest(
    string Subject, string GradeLevel, string Topic, string Difficulty,
    int QuestionCount, IReadOnlyList<string> QuestionTypes, string Language);

public sealed record GenerateHomeworkRequest(
    string Subject, string GradeLevel, string Topic, string Difficulty,
    int TaskCount, string Language);

public sealed record GenerateSummaryRequest(
    string Subject, string GradeLevel, string Topic, string LessonText, string Language);

public sealed record GenerateParentMessageRequest(
    Guid StudentId, string MessageType, string Tone, string? ExtraContext, string Language);

public sealed record GenerateInsightRequest(Guid StudentId, string Language);

// --- Results (always editable client-side before use) ---

public sealed record GeneratedExamDto(
    Guid GenerationId, string ModelName, IReadOnlyList<ExamQuestionPayload> Questions, string RawText);

public sealed record GeneratedTextDto(Guid GenerationId, string ModelName, string Text);

public sealed record AiHistoryItemDto(
    Guid Id, AiGenerationType Type, string? OutputText, string? ModelName,
    AiGenerationStatus Status, DateTime CreatedAtUtc);

public interface IAiToolsService
{
    Task<GeneratedExamDto> GenerateExamAsync(GenerateExamRequest request, CancellationToken ct = default);
    Task<GeneratedTextDto> GenerateHomeworkAsync(GenerateHomeworkRequest request, CancellationToken ct = default);
    Task<GeneratedTextDto> GenerateSummaryAsync(GenerateSummaryRequest request, CancellationToken ct = default);
    Task<GeneratedTextDto> GenerateParentMessageAsync(GenerateParentMessageRequest request, CancellationToken ct = default);
    Task<GeneratedTextDto> GenerateInsightAsync(GenerateInsightRequest request, CancellationToken ct = default);
    Task<PagedResult<AiHistoryItemDto>> GetHistoryAsync(int page, int pageSize, CancellationToken ct = default);
}

public sealed class AiToolsService(
    IAiCompletionProvider completionProvider,
    IRepository<AiGeneration> generations,
    IRepository<Student> students,
    IAttendanceService attendanceService,
    IGradeService gradeService,
    IPaymentService paymentService,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    IValidator<GenerateExamRequest> examValidator) : IAiToolsService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<GeneratedExamDto> GenerateExamAsync(GenerateExamRequest request, CancellationToken ct = default)
    {
        await examValidator.ValidateAndThrowAsync(request, ct);

        var types = string.Join(", ", request.QuestionTypes);
        var prompt = new AiPrompt(
            AiPromptKind.ExamJson,
            System: $$"""
                You generate exam questions for private teachers. Respond with STRICT JSON only —
                no markdown fences, no commentary. The JSON shape is:
                {"questions":[{"questionType":"Mcq|TrueFalse|ShortAnswer|Essay|Ordering","questionText":"...","points":2,
                "correctAnswer":"...","explanation":"...","options":[{"optionText":"...","isCorrect":true}]}]}
                Rules: MCQ questions need 4 options with exactly one isCorrect=true and correctAnswer=null.
                TrueFalse questions need correctAnswer "true" or "false" and empty options.
                ShortAnswer questions put the expected answer in correctAnswer, empty options.
                Essay questions put a concise model answer (the key points a full-mark answer must
                contain) in correctAnswer and have empty options.
                Ordering questions ask the student to arrange items (steps, events, sizes…): list
                3 to 6 short items in options IN THE CORRECT ORDER with isCorrect=false and
                correctAnswer=null — the app shuffles them for the student.
                Write any formula as LaTeX between dollar signs, e.g. $x^2+1$; chemistry uses mhchem,
                e.g. $\\ce{2H2 + O2 -> 2H2O}$ — inside JSON strings every backslash is doubled, as shown.
                Write all question text in {{LanguageName(request.Language)}}.
                """,
            User: $"Create {request.QuestionCount} {request.Difficulty} questions about \"{request.Topic}\" " +
                  $"for {request.Subject}, {request.GradeLevel}. Question types to use: {types}.");

        var (generation, completion) = await RunAsync(AiGenerationType.Exam, request, prompt, ct);
        var questions = ParseExamJson(completion.Text);
        return new GeneratedExamDto(generation.Id, completion.ModelName, questions, completion.Text);
    }

    public async Task<GeneratedTextDto> GenerateHomeworkAsync(GenerateHomeworkRequest request, CancellationToken ct = default)
    {
        var prompt = new AiPrompt(
            AiPromptKind.HomeworkText,
            System: $"""
                You write homework for private teachers. Produce a clean, numbered list of tasks a
                student can complete on paper, ready to paste into assignment instructions.
                No preamble, no meta commentary. Write in {LanguageName(request.Language)}.
                """,
            User: $"Write {request.TaskCount} {request.Difficulty} homework tasks about \"{request.Topic}\" " +
                  $"for {request.Subject}, {request.GradeLevel}.");

        var (generation, completion) = await RunAsync(AiGenerationType.Homework, request, prompt, ct);
        return new GeneratedTextDto(generation.Id, completion.ModelName, completion.Text);
    }

    public async Task<GeneratedTextDto> GenerateSummaryAsync(GenerateSummaryRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.LessonText))
            throw new ConflictException(ValidationMessages.L("Paste the lesson text to summarize.", "الصق نص الدرس المراد تلخيصه."));

        var prompt = new AiPrompt(
            AiPromptKind.SummaryText,
            System: $"""
                You create revision material for students. From the provided lesson text produce:
                a short summary, key points as bullets, and 3 suggested revision questions.
                Use clear section headings. Write in {LanguageName(request.Language)}.
                """,
            User: $"Subject: {request.Subject}, {request.GradeLevel}. Topic: {request.Topic}.\n\nLesson text:\n{Truncate(request.LessonText, 20000)}");

        var (generation, completion) = await RunAsync(AiGenerationType.Summary, request, prompt, ct);
        return new GeneratedTextDto(generation.Id, completion.ModelName, completion.Text);
    }

    public async Task<GeneratedTextDto> GenerateParentMessageAsync(GenerateParentMessageRequest request, CancellationToken ct = default)
    {
        var context = await BuildStudentContextAsync(request.StudentId, ct);

        var prompt = new AiPrompt(
            AiPromptKind.ParentMessageText,
            System: $"""
                You draft short messages from a teacher to a student's parent. The teacher will
                review and edit before sending — write a ready-to-send draft, 3-6 sentences,
                {request.Tone} in tone, signed "[Teacher name]". No subject line, no meta commentary.
                Write in {LanguageName(request.Language)}.
                """,
            User: $"Message type: {request.MessageType}.\nStudent facts:\n{context}\n" +
                  (string.IsNullOrWhiteSpace(request.ExtraContext) ? "" : $"Extra context from the teacher: {request.ExtraContext}"));

        var (generation, completion) = await RunAsync(AiGenerationType.ParentMessage, request, prompt, ct);
        return new GeneratedTextDto(generation.Id, completion.ModelName, completion.Text);
    }

    public async Task<GeneratedTextDto> GenerateInsightAsync(GenerateInsightRequest request, CancellationToken ct = default)
    {
        var context = await BuildStudentContextAsync(request.StudentId, ct);

        var prompt = new AiPrompt(
            AiPromptKind.InsightText,
            System: $"""
                You are an assistant for private teachers. Given a student's performance facts,
                write a brief insight: strengths, risks, and 2-3 concrete recommended actions
                for the teacher. Be specific to the data. Write in {LanguageName(request.Language)}.
                """,
            User: $"Student facts:\n{context}");

        var (generation, completion) = await RunAsync(AiGenerationType.Insight, request, prompt, ct);
        return new GeneratedTextDto(generation.Id, completion.ModelName, completion.Text);
    }

    public async Task<PagedResult<AiHistoryItemDto>> GetHistoryAsync(int page, int pageSize, CancellationToken ct = default) =>
        await generations.Query()
            .OrderByDescending(g => g.CreatedAtUtc)
            .Select(g => new AiHistoryItemDto(
                g.Id, g.Type, g.OutputText, g.ModelName, g.Status, g.CreatedAtUtc))
            .ToPagedResultAsync(page, pageSize, ct);

    // --- internals ---

    /// <summary>Calls the provider and records the generation (success or failure) as history.</summary>
    private async Task<(AiGeneration Generation, AiCompletion Completion)> RunAsync(
        AiGenerationType type, object request, AiPrompt prompt, CancellationToken ct)
    {
        var generation = new AiGeneration
        {
            TenantId = currentUser.TenantId ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر.")),
            RequestedByUserId = currentUser.UserId ?? Guid.Empty,
            Type = type,
            InputJson = JsonSerializer.Serialize(request, Json),
            CreatedAtUtc = clock.UtcNow
        };

        try
        {
            var completion = await completionProvider.CompleteAsync(prompt, ct);
            generation.OutputText = completion.Text;
            generation.ModelName = completion.ModelName;
            generation.Status = AiGenerationStatus.Completed;
            await generations.AddAsync(generation, ct);
            await unitOfWork.SaveChangesAsync(ct);
            return (generation, completion);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            generation.Status = AiGenerationStatus.Failed;
            generation.ErrorMessage = ex.Message;
            await generations.AddAsync(generation, ct);
            await unitOfWork.SaveChangesAsync(ct);
            // A spent AI quota already carries a clean, localized "try later" message and its own
            // 429 mapping — surface it as-is rather than reshaping it into a generic 409.
            if (ex is AiQuotaExceededException) throw;
            throw new ConflictException($"AI generation failed: {ex.Message}");
        }
    }

    /// <summary>Parses the model's JSON into the exam builder's payload shape. Public for tests.</summary>
    public static IReadOnlyList<ExamQuestionPayload> ParseExamJson(string text)
    {
        var json = StripFences(text);
        ExamJsonEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<ExamJsonEnvelope>(json, Json);
        }
        catch (JsonException)
        {
            throw new ConflictException(ValidationMessages.L("The AI response was not valid exam JSON. Try again.", "استجابة الذكاء الاصطناعي لم تكن بصيغة امتحان صالحة. حاول مرة أخرى."));
        }
        if (envelope?.Questions is not { Count: > 0 })
            throw new ConflictException(ValidationMessages.L("The AI response contained no questions. Try again.", "استجابة الذكاء الاصطناعي لم تتضمن أي أسئلة. حاول مرة أخرى."));

        return envelope.Questions.Select(q => new ExamQuestionPayload(
            ParseType(q.QuestionType),
            q.QuestionText ?? "",
            q.Points <= 0 ? 1 : q.Points,
            q.CorrectAnswer,
            q.Explanation,
            (q.Options ?? []).Select(o => new ExamOptionPayload(o.OptionText ?? "", o.IsCorrect)).ToList()))
            .Where(q => !string.IsNullOrWhiteSpace(q.QuestionText))
            .Select(UsableOrdering)
            .ToList();
    }

    /// <summary>An ordering question is only gradable with 2–12 distinct, non-blank items. One the
    /// model got wrong must not make the whole draft fail validation later, so it falls back to
    /// an essay with its items kept in the prompt for the teacher to fix.</summary>
    private static ExamQuestionPayload UsableOrdering(ExamQuestionPayload question)
    {
        if (question.QuestionType != QuestionType.Ordering) return question;
        var items = question.Options
            .Where(o => !string.IsNullOrWhiteSpace(o.OptionText))
            .Select(o => new ExamOptionPayload(o.OptionText.Trim(), false))
            .ToList();
        if (items.Count is >= 2 and <= 12 && items.Select(i => i.OptionText).Distinct(StringComparer.Ordinal).Count() > 1)
            return question with { Options = items, CorrectAnswer = null };

        var text = items.Count == 0
            ? question.QuestionText
            : question.QuestionText + "\n\n" + string.Join("\n", items.Select((item, i) => $"{i + 1}. {item.OptionText}"));
        return question with { QuestionType = QuestionType.Essay, QuestionText = text, Options = [], CorrectAnswer = null };
    }

    /// <summary>Models sometimes wrap JSON in ```fences``` despite instructions — tolerate it.</summary>
    public static string StripFences(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0) trimmed = trimmed[(firstNewline + 1)..];
            var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0) trimmed = trimmed[..lastFence];
        }
        return trimmed.Trim();
    }

    private static QuestionType ParseType(string? type) => type?.Trim().ToLowerInvariant() switch
    {
        "mcq" => QuestionType.Mcq,
        "truefalse" or "true_false" or "true/false" => QuestionType.TrueFalse,
        "shortanswer" or "short_answer" => QuestionType.ShortAnswer,
        "ordering" or "order" or "rearrange" => QuestionType.Ordering,
        _ => QuestionType.Essay
    };

    /// <summary>Facts the model needs for personalized outputs — computed live, never stale.</summary>
    private async Task<string> BuildStudentContextAsync(Guid studentId, CancellationToken ct)
    {
        var student = await students.GetByIdAsync(studentId, ct)
            ?? throw new NotFoundException(nameof(Student), studentId);

        var attendance = await attendanceService.GetStudentSummaryAsync(studentId, ct);
        var grades = await gradeService.GetStudentSummaryAsync(studentId, ct);
        var payments = await paymentService.GetStudentStatusAsync(studentId, ct);

        var recentGrades = string.Join("; ", grades.Entries.Take(4)
            .Select(e => $"{e.Title}: {e.Score}/{e.MaxScore}"));

        return $"""
            - Name: {student.FullName}, {student.GradeLevel ?? "grade unknown"}
            - Attendance: {attendance.Present} present, {attendance.Absent} absent, {attendance.Late} late of {attendance.TotalSessions} sessions ({attendance.AttendanceRate}% rate)
            - Grades: average {(grades.AveragePercent is { } avg ? $"{avg}%" : "n/a")} across {grades.Entries.Count} graded items. Recent: {(recentGrades.Length > 0 ? recentGrades : "none")}
            - Payments: {payments.Status}{(payments.Balance > 0 ? $", outstanding balance {payments.Balance:0.##}" : "")}
            """;
    }

    private static string LanguageName(string code) => code?.Trim().ToLowerInvariant() switch
    {
        "ar" => "Arabic",
        "fr" => "French",
        _ => "English"
    };

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max];

    private sealed record ExamJsonEnvelope(List<ExamJsonQuestion>? Questions);
    private sealed record ExamJsonQuestion(
        string? QuestionType, string? QuestionText, decimal Points,
        string? CorrectAnswer, string? Explanation, List<ExamJsonOption>? Options);
    private sealed record ExamJsonOption(string? OptionText, bool IsCorrect);
}

public sealed class GenerateExamRequestValidator : AbstractValidator<GenerateExamRequest>
{
    public GenerateExamRequestValidator()
    {
        RuleFor(x => x.Subject).NotEmpty().MaximumLength(100);
        RuleFor(x => x.GradeLevel).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Topic).NotEmpty().MaximumLength(200);
        RuleFor(x => x.QuestionCount).InclusiveBetween(1, 30);
        RuleFor(x => x.QuestionTypes).NotEmpty().WithMessage(_ => ValidationMessages.L(
            "Pick at least one question type.",
            "اختر نوعًا واحدًا من الأسئلة على الأقل."));
    }
}
