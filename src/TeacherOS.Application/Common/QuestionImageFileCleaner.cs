using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;

namespace TeacherOS.Application.Common;

/// <summary>
/// Ref-counted deletion of stored question-figure files. Image rows are copies (extraction may
/// attach one stored file to several bank questions, and exam generation copies bank images
/// into <see cref="Domain.Assessments.ExamQuestionImage"/> snapshots), so a file may be pinned
/// by rows on either side; it is deleted only when no row anywhere references its path.
/// IgnoreQueryFilters: rows under soft-deleted or other-scope parents still pin the file.
/// </summary>
public sealed class QuestionImageFileCleaner(
    IRepository<Domain.QuestionBank.QuestionImage> bankImages,
    IRepository<Domain.Assessments.ExamQuestionImage> examImages,
    IFileStorage fileStorage)
{
    public async Task DeleteFileIfUnreferencedAsync(string storagePath, CancellationToken ct = default)
    {
        var stillReferenced =
            await bankImages.Query().IgnoreQueryFilters()
                .AnyAsync(i => i.StoragePath == storagePath, ct) ||
            await examImages.Query().IgnoreQueryFilters()
                .AnyAsync(i => i.StoragePath == storagePath, ct);
        if (!stillReferenced)
            fileStorage.Delete(storagePath);
    }
}
