using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.QuestionBank;

public interface IDocumentIngestionService
{
    /// <summary>Runs the full extraction pipeline for one uploaded document: parse → extract →
    /// validate → save as pending-review, updating status (and pushing progress) at each stage.
    /// Designed to be invoked from a background job; relies only on the ambient tenant scope.</summary>
    Task ProcessAsync(Guid documentUploadId, CancellationToken ct = default);
}

public sealed class DocumentIngestionService(
    IRepository<DocumentUpload> documents,
    IFileStorage fileStorage,
    IDocumentTextExtractor textExtractor,
    IQuestionExtractionService extractionService,
    IQuestionClassificationService classificationService,
    IQuestionValidationService validationService,
    IQuestionSemanticService semanticService,
    IQuestionBankService questionBank,
    IUnitOfWork unitOfWork,
    IDocumentProcessingNotifier notifier) : IDocumentIngestionService
{
    public async Task ProcessAsync(Guid documentUploadId, CancellationToken ct = default)
    {
        var document = await documents.GetByIdAsync(documentUploadId, ct)
            ?? throw new NotFoundException(nameof(DocumentUpload), documentUploadId);

        try
        {
            await SetStatusAsync(document, DocumentProcessingStatus.Parsing, "Reading the document…", ct);
            string text;
            await using (var stream = File.OpenRead(fileStorage.GetPhysicalPath(document.StoragePath)))
                text = await textExtractor.ExtractTextAsync(stream, document.DocumentType, document.FileName, ct);

            await SetStatusAsync(document, DocumentProcessingStatus.Extracting, "Extracting questions…", ct);
            var extraction = await extractionService.ExtractFromTextAsync(text, ct);

            await SetStatusAsync(document, DocumentProcessingStatus.Classifying, "Classifying questions…", ct);
            var context = document.GradeLevel is { Length: > 0 } grade ? $"Grade level: {grade}" : null;
            var questions = await classificationService.ClassifyAsync(extraction.Questions, context, ct);

            await SetStatusAsync(document, DocumentProcessingStatus.Validating, "Validating questions…", ct);
            var validation = validationService.Validate(questions);

            var subjectId = document.SubjectId
                ?? throw new ConflictException(ValidationMessages.L(
                    "Choose a subject for the document before extracting questions.",
                    "اختر المادة للمستند قبل استخراج الأسئلة."));

            await SetStatusAsync(document, DocumentProcessingStatus.Embedding, "Generating embeddings…", ct);
            var embeddings = await semanticService.EmbedQuestionsAsync(questions, ct);

            await SetStatusAsync(document, DocumentProcessingStatus.Deduplicating, "Checking for duplicates…", ct);
            var screened = await semanticService.ScreenAsync(questions, embeddings, subjectId, document.Id, ct);

            var result = await questionBank.SaveScreenedAsync(document.Id, screened, ct);

            if (result.Saved == 0)
            {
                var reason = result.Duplicates > 0
                    ? $"All {result.Duplicates} extracted question(s) already exist in the bank."
                    : "No questions were found in this document.";
                await SetStatusAsync(document, DocumentProcessingStatus.Completed, reason, ct);
                return;
            }

            var parts = new List<string> { $"{result.Saved} question(s) ready for review" };
            if (result.Duplicates > 0) parts.Add($"{result.Duplicates} duplicate(s) skipped");
            if (!validation.IsValid) parts.Add($"{validation.Issues.Count} to double-check");
            await SetStatusAsync(document, DocumentProcessingStatus.ReadyForReview, string.Join(", ", parts) + ".", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Drop any half-saved batch so the failure-status write below (same DbContext)
            // doesn't re-flush entities from the save that just threw; then re-load the
            // document fresh to record the failure.
            unitOfWork.DiscardChanges();
            var fresh = await documents.GetByIdAsync(documentUploadId, ct);
            if (fresh is not null)
                await SetStatusAsync(fresh, DocumentProcessingStatus.Failed, ex.Message, ct);
            throw;
        }
    }

    private async Task SetStatusAsync(DocumentUpload document, DocumentProcessingStatus status, string? detail, CancellationToken ct)
    {
        document.Status = status;
        document.StatusDetail = detail;
        await unitOfWork.SaveChangesAsync(ct);
        await notifier.NotifyAsync(
            document.TenantId,
            new DocumentProcessingUpdate(document.Id, status, detail, document.ExtractedQuestionCount),
            ct);
    }
}
