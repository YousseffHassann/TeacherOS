using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Ai;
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

        // Figure files this run stores, keyed by their [IMAGE:n] marker. Ownership passes to
        // the saved question rows on success; until then a failure must delete them so a
        // crashed (or retried) pipeline never leaks storage.
        var pendingImageFiles = new Dictionary<int, string>();
        try
        {
            await SetStatusAsync(document, DocumentProcessingStatus.Parsing, "Reading the document…", ct);
            DocumentExtractionResult parsed;
            await using (var stream = File.OpenRead(fileStorage.GetPhysicalPath(document.StoragePath)))
                parsed = await textExtractor.ExtractAsync(stream, document.DocumentType, document.FileName, ct);
            var text = parsed.Text;

            foreach (var image in parsed.Images)
            {
                using var imageContent = new MemoryStream(image.Content);
                pendingImageFiles[image.Marker] = await fileStorage.SaveAsync("question-images", image.Extension, imageContent, ct);
            }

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
            IReadOnlyList<EmbeddingResult> embeddings;
            try
            {
                embeddings = await semanticService.EmbedQuestionsAsync(questions, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Embeddings are best-effort: they power duplicate detection and semantic search,
                // but a provider outage — or a completion-only provider such as Groq that has no
                // embeddings endpoint — must not throw away a document's extracted questions.
                // Fall back to empty vectors: every question is saved (dedup simply finds no
                // matches, since a zero-length vector's cosine is 0 against anything).
                embeddings = [.. questions.Select(_ => new EmbeddingResult([], "none"))];
            }

            await SetStatusAsync(document, DocumentProcessingStatus.Deduplicating, "Checking for duplicates…", ct);
            var screened = await semanticService.ScreenAsync(questions, embeddings, subjectId, document.Id, ct);

            var result = await questionBank.SaveScreenedAsync(document.Id, screened, pendingImageFiles, ct);

            // The save is committed: the rows own their files now. Hand ownership off BEFORE any
            // further cleanup so no later throw can land in the catch blocks with claimed paths
            // still pending (which would delete files committed rows reference).
            // (Duplicates are not saved, so their markers don't count as claims.)
            var claimedMarkers = screened
                .Where(s => !s.IsDuplicate)
                .SelectMany(s => s.Question.ImageMarkers)
                .ToHashSet();
            var unclaimedFiles = pendingImageFiles
                .Where(kv => !claimedMarkers.Contains(kv.Key))
                .Select(kv => kv.Value)
                .ToList();
            pendingImageFiles.Clear();

            // A stored figure no saved question claimed would sit orphaned on disk — delete it,
            // best-effort: an orphan is reaped by a later re-run, and cleanup must never fail a
            // save that already committed.
            foreach (var path in unclaimedFiles)
            {
                try { fileStorage.Delete(path); }
                catch { /* best-effort cleanup */ }
            }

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
        catch (AiQuotaExceededException quota)
        {
            // The AI daily budget is exhausted — a transient-looking failure that is NOT
            // transient. Record a clear, localized status but do NOT rethrow: letting it bubble
            // would trigger the job's automatic retries, each re-running the whole pipeline and
            // burning more tokens against an already-spent quota. The teacher can re-run once it
            // resets (or once the bank pipeline is pointed at a provider with headroom).
            DeletePendingImageFiles(pendingImageFiles);
            unitOfWork.DiscardChanges();
            var fresh = await documents.GetByIdAsync(documentUploadId, ct);
            if (fresh is not null)
                await SetStatusAsync(fresh, DocumentProcessingStatus.Failed, quota.Message, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Drop any half-saved batch so the failure-status write below (same DbContext)
            // doesn't re-flush entities from the save that just threw; then re-load the
            // document fresh to record the failure.
            DeletePendingImageFiles(pendingImageFiles);
            unitOfWork.DiscardChanges();
            var fresh = await documents.GetByIdAsync(documentUploadId, ct);
            if (fresh is not null)
                await SetStatusAsync(fresh, DocumentProcessingStatus.Failed, ex.Message, ct);
            throw;
        }
    }

    /// <summary>Deletes figure files whose ownership never passed to saved rows (the pipeline
    /// failed before or during the save). Nothing references them yet, so plain deletes suffice;
    /// cleanup must never mask the original failure.</summary>
    private void DeletePendingImageFiles(Dictionary<int, string> pendingImageFiles)
    {
        foreach (var path in pendingImageFiles.Values)
        {
            try { fileStorage.Delete(path); }
            catch { /* best-effort cleanup */ }
        }
        pendingImageFiles.Clear();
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
