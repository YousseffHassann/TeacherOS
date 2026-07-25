using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.QuestionBank;

public interface IQuestionBankService
{
    /// <summary>Stores an uploaded document and records it as pending processing.</summary>
    Task<DocumentUploadDto> CreateUploadAsync(
        Stream content, string fileName, DocumentType documentType, long sizeBytes,
        Guid subjectId, string? gradeLevel, CancellationToken ct = default);

    /// <summary>Adds a teacher-authored question straight to the bank, already approved (no review
    /// gate — the teacher wrote it). Resolves/creates the topic and tags and embeds the question so
    /// it joins semantic search; a failed embed degrades gracefully and doesn't block the save.</summary>
    Task<QuestionDetailDto> CreateManualAsync(CreateQuestionRequest request, CancellationToken ct = default);

    /// <summary>Persists the non-duplicate screened questions for a document as pending-review
    /// bank entries (with embeddings). Idempotent: replaces any questions a prior run saved for
    /// the same document. Resolves/creates topics and tags.</summary>
    Task<SaveScreenedResult> SaveScreenedAsync(Guid documentUploadId, IReadOnlyList<ScreenedQuestion> screened, CancellationToken ct = default);

    Task<PagedResult<QuestionSummaryDto>> SearchAsync(QuestionSearchRequest request, CancellationToken ct = default);
    Task<QuestionDetailDto> GetAsync(Guid questionId, CancellationToken ct = default);

    /// <summary>Approves or rejects a pending question (the teacher-review gate).</summary>
    Task ReviewAsync(Guid questionId, bool approve, CancellationToken ct = default);

    Task<PagedResult<DocumentUploadDto>> ListDocumentsAsync(int page, int pageSize, CancellationToken ct = default);
    Task<DocumentUploadDto> GetDocumentAsync(Guid documentId, CancellationToken ct = default);
}

public sealed class QuestionBankService(
    IRepository<Question> questions,
    IRepository<Topic> topics,
    IRepository<Tag> tags,
    IRepository<DocumentUpload> documents,
    IRepository<Subject> subjects,
    IFileStorage fileStorage,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IValidator<CreateQuestionRequest> createValidator,
    IQuestionSemanticService semantic,
    ILogger<QuestionBankService> logger) : IQuestionBankService
{
    public async Task<DocumentUploadDto> CreateUploadAsync(
        Stream content, string fileName, DocumentType documentType, long sizeBytes,
        Guid subjectId, string? gradeLevel, CancellationToken ct = default)
    {
        var tenantId = currentUser.TenantId
            ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));

        // Tenant-scoped: a subject from another center is invisible here and rejected.
        if (await subjects.GetByIdAsync(subjectId, ct) is null)
            throw new NotFoundException(nameof(Subject), subjectId);

        var extension = Path.GetExtension(fileName);
        var storedPath = await fileStorage.SaveAsync(
            "question-docs", string.IsNullOrWhiteSpace(extension) ? ".bin" : extension, content, ct);

        var document = new DocumentUpload
        {
            TenantId = tenantId,
            FileName = fileName,
            StoragePath = storedPath,
            DocumentType = documentType,
            FileSizeBytes = sizeBytes,
            Status = DocumentProcessingStatus.Uploaded,
            SubjectId = subjectId,
            GradeLevel = gradeLevel,
        };
        await documents.AddAsync(document, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return new DocumentUploadDto(
            document.Id, document.FileName, document.DocumentType, document.FileSizeBytes,
            document.Status, document.StatusDetail, document.ExtractedQuestionCount,
            document.SubjectId, document.GradeLevel, document.CreatedAtUtc);
    }

    public async Task<SaveScreenedResult> SaveScreenedAsync(Guid documentUploadId, IReadOnlyList<ScreenedQuestion> screened, CancellationToken ct = default)
    {
        var tenantId = currentUser.TenantId
            ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));

        var document = await documents.GetByIdAsync(documentUploadId, ct)
            ?? throw new NotFoundException(nameof(DocumentUpload), documentUploadId);

        if (document.SubjectId is not { } subjectId)
            throw new ConflictException(ValidationMessages.L(
                "Choose a subject for the document before saving its questions.",
                "اختر المادة للمستند قبل حفظ أسئلته."));

        // Idempotent: a Hangfire retry re-runs the whole pipeline, so drop any questions a
        // previous attempt saved for this document before re-inserting — never duplicate.
        var previouslySaved = await questions.Query().Where(q => q.DocumentUploadId == document.Id).ToListAsync(ct);
        foreach (var stale in previouslySaved) questions.Remove(stale);

        var toSave = screened.Where(s => !s.IsDuplicate).ToList();
        var duplicates = screened.Count - toSave.Count;
        var questionsToSave = toSave.Select(s => s.Question).ToList();

        var topicMap = await ResolveTopicsAsync(tenantId, subjectId, questionsToSave.Select(q => q.Topic), ct);
        var tagMap = await ResolveTagsAsync(tenantId, questionsToSave.SelectMany(q => q.Tags), ct);

        foreach (var s in toSave)
        {
            var q = s.Question;
            var entity = new Question
            {
                TenantId = tenantId,
                SubjectId = subjectId,
                LessonId = null,
                TopicId = q.Topic is { } topicName ? topicMap[Key(topicName)].Id : null,
                GradeLevel = document.GradeLevel,
                QuestionText = Clamp(q.QuestionText, MaxQuestionText)!,
                QuestionType = q.QuestionType,
                Difficulty = q.Difficulty,
                Marks = q.Marks,
                BloomLevel = q.BloomLevel,
                CorrectAnswer = Clamp(q.CorrectAnswer, MaxCorrectAnswer),
                Explanation = Clamp(q.Explanation, MaxExplanation),
                EstimatedTimeSeconds = q.EstimatedTimeSeconds,
                Source = QuestionSource.Extracted,
                ReviewStatus = QuestionReviewStatus.PendingReview,
                DocumentUploadId = document.Id,
                Embedding = QuestionSemanticService.Pack(s.Embedding),
                EmbeddingModel = s.EmbeddingModel,
                EmbeddingDimensions = s.Embedding.Length,
                Choices = q.Choices
                    .Select((c, i) => new QuestionChoice { ChoiceText = Clamp(c.Text, MaxChoiceText)!, IsCorrect = c.IsCorrect, DisplayOrder = i })
                    .ToList(),
                // Distinct tag ids: case-variant names ("OOP"/"oop") collapse to one Tag, so
                // dedup here or the (QuestionId, TagId) unique index would reject the save.
                Tags = q.Tags
                    .Select(t => tagMap[Key(t)].Id)
                    .Distinct()
                    .Select(id => new QuestionTag { TagId = id })
                    .ToList(),
            };
            await questions.AddAsync(entity, ct);
        }

        document.ExtractedQuestionCount = toSave.Count;
        await unitOfWork.SaveChangesAsync(ct);
        return new SaveScreenedResult(toSave.Count, duplicates);
    }

    public async Task<QuestionDetailDto> CreateManualAsync(CreateQuestionRequest request, CancellationToken ct = default)
    {
        var tenantId = currentUser.TenantId
            ?? throw new ForbiddenAccessException(ValidationMessages.L("A tenant context is required.", "هذه العملية تتطلب حسابًا مرتبطًا بسنتر."));

        await createValidator.ValidateAndThrowAsync(request, ct);

        // Tenant-scoped: a subject from another center is invisible here and rejected.
        if (await subjects.GetByIdAsync(request.SubjectId, ct) is null)
            throw new NotFoundException(nameof(Subject), request.SubjectId);

        var topicName = string.IsNullOrWhiteSpace(request.TopicName) ? null : request.TopicName.Trim();
        var tagNames = (request.Tags ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .ToList();
        var choices = ChoicesFor(request);

        var topicMap = await ResolveTopicsAsync(tenantId, request.SubjectId, topicName is null ? [] : [topicName], ct);
        var tagMap = await ResolveTagsAsync(tenantId, tagNames, ct);

        var entity = new Question
        {
            TenantId = tenantId,
            SubjectId = request.SubjectId,
            TopicId = topicName is null ? null : topicMap[Key(topicName)].Id,
            GradeLevel = string.IsNullOrWhiteSpace(request.GradeLevel) ? null : request.GradeLevel.Trim(),
            QuestionText = Clamp(request.QuestionText.Trim(), MaxQuestionText)!,
            QuestionType = request.QuestionType,
            Difficulty = request.Difficulty,
            Marks = request.Marks,
            BloomLevel = request.BloomLevel,
            CorrectAnswer = NormalizeCorrectAnswer(request),
            Explanation = Clamp(string.IsNullOrWhiteSpace(request.Explanation) ? null : request.Explanation.Trim(), MaxExplanation),
            EstimatedTimeSeconds = request.EstimatedTimeSeconds,
            // A teacher authored it, so it skips the review gate the extracted path enforces.
            Source = QuestionSource.Manual,
            ReviewStatus = QuestionReviewStatus.Approved,
            Choices = choices
                .Select((c, i) => new QuestionChoice { ChoiceText = Clamp(c.Text.Trim(), MaxChoiceText)!, IsCorrect = c.IsCorrect, DisplayOrder = i })
                .ToList(),
            // Distinct tag ids: case-variant names ("OOP"/"oop") collapse to one Tag, so dedup here
            // or the (QuestionId, TagId) unique index would reject the save.
            Tags = tagNames
                .Select(t => tagMap[Key(t)].Id)
                .Distinct()
                .Select(id => new QuestionTag { TagId = id })
                .ToList(),
        };

        await EmbedManualAsync(entity, choices, ct);

        await questions.AddAsync(entity, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return await GetAsync(entity.Id, ct);
    }

    /// <summary>Choices only apply to the option-based types; for the rest the answer lives in
    /// <see cref="Question.CorrectAnswer"/>, so any options sent alongside them are dropped.</summary>
    private static IReadOnlyList<CreateQuestionChoiceDto> ChoicesFor(CreateQuestionRequest request) =>
        request.QuestionType is BankQuestionType.Mcq or BankQuestionType.Matching or BankQuestionType.Ordering
            ? request.Choices ?? []
            : [];

    private static string? NormalizeCorrectAnswer(CreateQuestionRequest request) => request.QuestionType switch
    {
        // Stored lower-cased so grading's string compare matches however it was typed.
        BankQuestionType.TrueFalse => request.CorrectAnswer?.Trim().ToLowerInvariant(),
        // Choice-based types carry the answer in Choices, not here.
        BankQuestionType.Mcq or BankQuestionType.Matching or BankQuestionType.Ordering => null,
        _ => Clamp(string.IsNullOrWhiteSpace(request.CorrectAnswer) ? null : request.CorrectAnswer.Trim(), MaxCorrectAnswer),
    };

    /// <summary>Best-effort embedding so the manual question joins semantic search and dedup exactly
    /// like an extracted one. An AI outage must not block plain question entry, so a failure is logged
    /// and the question saves without a vector (still searchable by text until it's re-embedded).</summary>
    private async Task EmbedManualAsync(Question entity, IReadOnlyList<CreateQuestionChoiceDto> choices, CancellationToken ct)
    {
        try
        {
            var forEmbedding = new ExtractedQuestionDto(
                entity.QuestionText, entity.QuestionType, entity.Difficulty, entity.Marks,
                entity.CorrectAnswer, entity.Explanation, entity.EstimatedTimeSeconds, entity.BloomLevel,
                null, null, null, [],
                choices.Select(c => new ExtractedChoiceDto(c.Text, c.IsCorrect)).ToList());

            var embeddings = await semantic.EmbedQuestionsAsync([forEmbedding], ct);
            if (embeddings.Count > 0)
            {
                entity.Embedding = QuestionSemanticService.Pack(embeddings[0].Vector);
                entity.EmbeddingModel = embeddings[0].Model;
                entity.EmbeddingDimensions = embeddings[0].Vector.Length;
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not embed manually-created question; saving it without a vector.");
        }
    }

    private const int MaxQuestionText = 4000;
    private const int MaxExplanation = 4000;
    private const int MaxCorrectAnswer = 2000;
    private const int MaxChoiceText = 2000;
    private const int MaxTopicName = 200;
    private const int MaxTagName = 100;

    /// <summary>Trims model output to the column limit so an over-long value can't turn a
    /// whole extraction into a hard SQL truncation failure.</summary>
    private static string? Clamp(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength];

    public async Task<PagedResult<QuestionSummaryDto>> SearchAsync(QuestionSearchRequest request, CancellationToken ct = default)
    {
        var query = questions.Query();

        if (request.SubjectId is { } subjectId) query = query.Where(q => q.SubjectId == subjectId);
        if (request.TopicId is { } topicId) query = query.Where(q => q.TopicId == topicId);
        if (request.QuestionType is { } type) query = query.Where(q => q.QuestionType == type);
        if (request.Difficulty is { } difficulty) query = query.Where(q => q.Difficulty == difficulty);
        if (request.ReviewStatus is { } status) query = query.Where(q => q.ReviewStatus == status);
        if (request.TagId is { } tagId) query = query.Where(q => q.Tags.Any(t => t.TagId == tagId));
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            query = query.Where(q => q.QuestionText.Contains(term));
        }

        return await query
            .OrderByDescending(q => q.CreatedAtUtc)
            .Select(q => new QuestionSummaryDto(
                q.Id, q.QuestionText, q.QuestionType, q.Difficulty, q.Marks, q.ReviewStatus,
                q.SubjectId, q.Subject!.Name, q.Topic!.Name,
                q.Tags.Select(t => t.Tag!.Name).ToList()))
            .ToPagedResultAsync(request.Page, request.PageSize, ct);
    }

    public async Task<QuestionDetailDto> GetAsync(Guid questionId, CancellationToken ct = default)
    {
        var dto = await questions.Query()
            .Where(q => q.Id == questionId)
            .Select(q => new QuestionDetailDto(
                q.Id, q.QuestionText, q.QuestionType, q.Difficulty, q.Marks, q.BloomLevel,
                q.CorrectAnswer, q.Explanation, q.EstimatedTimeSeconds, q.ReviewStatus, q.Source,
                q.SubjectId, q.Subject!.Name, q.TopicId, q.Topic!.Name, q.GradeLevel, q.DocumentUploadId,
                q.Choices.OrderBy(c => c.DisplayOrder)
                    .Select(c => new QuestionChoiceDto(c.Id, c.ChoiceText, c.IsCorrect, c.DisplayOrder)).ToList(),
                q.Tags.Select(t => t.Tag!.Name).ToList()))
            .FirstOrDefaultAsync(ct);

        return dto ?? throw new NotFoundException(nameof(Question), questionId);
    }

    public async Task ReviewAsync(Guid questionId, bool approve, CancellationToken ct = default)
    {
        var question = await questions.GetByIdAsync(questionId, ct)
            ?? throw new NotFoundException(nameof(Question), questionId);
        question.ReviewStatus = approve ? QuestionReviewStatus.Approved : QuestionReviewStatus.Rejected;
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<DocumentUploadDto>> ListDocumentsAsync(int page, int pageSize, CancellationToken ct = default) =>
        await documents.Query()
            .OrderByDescending(d => d.CreatedAtUtc)
            .Select(d => new DocumentUploadDto(
                d.Id, d.FileName, d.DocumentType, d.FileSizeBytes, d.Status, d.StatusDetail,
                d.ExtractedQuestionCount, d.SubjectId, d.GradeLevel, d.CreatedAtUtc))
            .ToPagedResultAsync(page, pageSize, ct);

    public async Task<DocumentUploadDto> GetDocumentAsync(Guid documentId, CancellationToken ct = default)
    {
        var dto = await documents.Query()
            .Where(d => d.Id == documentId)
            .Select(d => new DocumentUploadDto(
                d.Id, d.FileName, d.DocumentType, d.FileSizeBytes, d.Status, d.StatusDetail,
                d.ExtractedQuestionCount, d.SubjectId, d.GradeLevel, d.CreatedAtUtc))
            .FirstOrDefaultAsync(ct);

        return dto ?? throw new NotFoundException(nameof(DocumentUpload), documentId);
    }

    private async Task<Dictionary<string, Topic>> ResolveTopicsAsync(
        Guid tenantId, Guid subjectId, IEnumerable<string?> topicNames, CancellationToken ct)
    {
        var wanted = topicNames
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t!.Trim())
            .GroupBy(Key)
            .Select(g => g.First())
            .ToList();

        var map = new Dictionary<string, Topic>();
        if (wanted.Count == 0) return map;

        var existing = await topics.Query().Where(t => t.SubjectId == subjectId).ToListAsync(ct);
        foreach (var name in wanted)
        {
            var topic = existing.FirstOrDefault(t => Key(t.Name) == Key(name));
            if (topic is null)
            {
                topic = new Topic { TenantId = tenantId, SubjectId = subjectId, Name = Clamp(name, MaxTopicName)! };
                await topics.AddAsync(topic, ct);
            }
            map[Key(name)] = topic;
        }
        return map;
    }

    private async Task<Dictionary<string, Tag>> ResolveTagsAsync(
        Guid tenantId, IEnumerable<string> tagNames, CancellationToken ct)
    {
        var wanted = tagNames
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .GroupBy(Key)
            .Select(g => g.First())
            .ToList();

        var map = new Dictionary<string, Tag>();
        if (wanted.Count == 0) return map;

        var existing = await tags.Query().ToListAsync(ct);
        foreach (var name in wanted)
        {
            var tag = existing.FirstOrDefault(t => Key(t.Name) == Key(name));
            if (tag is null)
            {
                tag = new Tag { TenantId = tenantId, Name = Clamp(name, MaxTagName)! };
                await tags.AddAsync(tag, ct);
            }
            map[Key(name)] = tag;
        }
        return map;
    }

    private static string Key(string name) => name.Trim().ToLowerInvariant();
}
