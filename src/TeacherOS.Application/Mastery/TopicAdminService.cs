using Microsoft.EntityFrameworkCore;
using TeacherOS.Application.Abstractions;
using TeacherOS.Application.Common;
using TeacherOS.Domain.Academics;
using TeacherOS.Domain.Arena;
using TeacherOS.Domain.Assessments;
using TeacherOS.Domain.Practice;
using TeacherOS.Domain.QuestionBank;

namespace TeacherOS.Application.Mastery;

/// <summary>How much a topic is used: tagged bank, exam and Arena questions, assignments and
/// Rematch questions. A topic in use carries students' results, so it is merged, never deleted.</summary>
public sealed record TopicUsageDto(
    Guid Id, string Name, int BankQuestions, int ExamQuestions, int ArenaQuestions, int Assignments, int RematchQuestions,
    /// <summary>Another topic of the subject whose name looks like the same topic, if any.</summary>
    Guid? LikelyDuplicateOf)
{
    public int Total => BankQuestions + ExamQuestions + ArenaQuestions + Assignments + RematchQuestions;
}

public sealed record SubjectTopicsDto(Guid SubjectId, string SubjectName, IReadOnlyList<TopicUsageDto> Topics);

public sealed record RenameTopicRequest(string Name);

public sealed record MergeTopicRequest(Guid IntoTopicId);

public interface ITopicAdminService
{
    Task<SubjectTopicsDto> ListAsync(Guid subjectId, CancellationToken ct = default);
    Task<TopicUsageDto> RenameAsync(Guid topicId, RenameTopicRequest request, CancellationToken ct = default);
    /// <summary>Moves everything tagged with the topic onto <see cref="MergeTopicRequest.IntoTopicId"/>
    /// (same subject) and removes it; students' results on both now count as one topic.</summary>
    Task<TopicUsageDto> MergeAsync(Guid topicId, MergeTopicRequest request, CancellationToken ct = default);
    /// <summary>Removes a topic nothing is tagged with.</summary>
    Task DeleteAsync(Guid topicId, CancellationToken ct = default);
}

/// <summary>
/// The "Manage topics" page. Because the mastery map is worked out from tagged answers on every
/// read, a rename shows everywhere at once and a merge combines both topics' history — no
/// stored scores to rebuild.
/// </summary>
public sealed class TopicAdminService(
    IRepository<Topic> topics,
    IRepository<Subject> subjects,
    IRepository<Question> bankQuestions,
    IRepository<ExamQuestion> examQuestions,
    IRepository<Exam> exams,
    IRepository<ArenaQuestion> arenaQuestions,
    IRepository<Domain.Arena.Arena> arenas,
    IRepository<Assignment> assignments,
    IRepository<RematchQuestion> rematchQuestions,
    IRepository<RematchSet> rematchSets,
    IUnitOfWork unitOfWork) : ITopicAdminService
{
    public async Task<SubjectTopicsDto> ListAsync(Guid subjectId, CancellationToken ct = default)
    {
        var subject = await subjects.GetByIdAsync(subjectId, ct) ?? throw new NotFoundException(nameof(Subject), subjectId);
        var list = await topics.Query().Where(t => t.SubjectId == subjectId).OrderBy(t => t.Name).ToListAsync(ct);
        var usage = await UsageAsync(list.Select(t => t.Id).ToList(), ct);

        var rows = list.Select(t =>
        {
            // Point the less-used twin at the more-used one, so "merge into" reads the right way round.
            var twin = list.Where(o => o.Id != t.Id && TopicNames.LikelySame(t.Name, o.Name))
                .OrderByDescending(o => usage.Total(o.Id)).ThenBy(o => o.Name)
                .FirstOrDefault();
            var duplicateOf = twin is not null && (usage.Total(twin.Id) > usage.Total(t.Id)
                || (usage.Total(twin.Id) == usage.Total(t.Id) && string.CompareOrdinal(twin.Name, t.Name) < 0))
                ? twin.Id : (Guid?)null;
            return usage.Row(t, duplicateOf);
        }).ToList();

        return new SubjectTopicsDto(subject.Id, subject.Name, rows);
    }

    public async Task<TopicUsageDto> RenameAsync(Guid topicId, RenameTopicRequest request, CancellationToken ct = default)
    {
        var topic = await RequireAsync(topicId, ct);
        var name = (request.Name ?? "").Trim();
        if (name.Length == 0 || name.Length > TopicService.MaxNameLength)
            throw new ConflictException(ValidationMessages.L(
                $"A topic name needs 1 to {TopicService.MaxNameLength} characters.",
                $"يجب أن يكون اسم الموضوع من 1 إلى {TopicService.MaxNameLength} حرف."));

        var taken = await topics.Query()
            .AnyAsync(t => t.SubjectId == topic.SubjectId && t.Id != topic.Id && t.Name.ToLower() == name.ToLower(), ct);
        if (taken)
            throw new ConflictException(ValidationMessages.L(
                "Another topic of this subject already has that name. Merge the two instead.",
                "يوجد موضوع آخر في هذه المادة بنفس الاسم. ادمج الموضوعين بدلًا من ذلك."));

        topic.Name = name;
        await unitOfWork.SaveChangesAsync(ct);
        return (await UsageAsync([topic.Id], ct)).Row(topic, null);
    }

    public async Task<TopicUsageDto> MergeAsync(Guid topicId, MergeTopicRequest request, CancellationToken ct = default)
    {
        var source = await RequireAsync(topicId, ct);
        var target = await RequireAsync(request.IntoTopicId, ct);
        if (source.Id == target.Id)
            throw new ConflictException(ValidationMessages.L("Pick a different topic to merge into.", "اختر موضوعًا آخر للدمج فيه."));
        if (source.SubjectId != target.SubjectId)
            throw new ConflictException(ValidationMessages.L(
                "Only topics of the same subject can be merged.", "لا يمكن دمج إلا موضوعات المادة نفسها."));

        // The topic ids belong to this center (checked above), so these rows are its own even
        // where the row type itself is not tenant-filtered.
        foreach (var q in await bankQuestions.Query().Where(q => q.TopicId == source.Id).ToListAsync(ct)) q.TopicId = target.Id;
        foreach (var q in await examQuestions.Query().Where(q => q.TopicId == source.Id).ToListAsync(ct)) q.TopicId = target.Id;
        foreach (var q in await arenaQuestions.Query().Where(q => q.TopicId == source.Id).ToListAsync(ct)) q.TopicId = target.Id;
        foreach (var a in await assignments.Query().Where(a => a.TopicId == source.Id).ToListAsync(ct)) a.TopicId = target.Id;
        foreach (var q in await rematchQuestions.Query().Where(q => q.TopicId == source.Id).ToListAsync(ct)) q.TopicId = target.Id;

        Retire(source);
        await unitOfWork.SaveChangesAsync(ct);
        return (await UsageAsync([target.Id], ct)).Row(target, null);
    }

    public async Task DeleteAsync(Guid topicId, CancellationToken ct = default)
    {
        var topic = await RequireAsync(topicId, ct);
        if ((await UsageAsync([topic.Id], ct)).Total(topic.Id) > 0)
            throw new ConflictException(ValidationMessages.L(
                "Questions or results still use this topic. Merge it into another topic instead.",
                "ما زالت أسئلة أو نتائج تستخدم هذا الموضوع. ادمجه في موضوع آخر بدلًا من حذفه."));
        Retire(topic);
        await unitOfWork.SaveChangesAsync(ct);
    }

    // -----------------------------------------------------------------------

    /// <summary>
    /// Soft-deletes the topic. The unique (tenant, subject, name) index still sees deleted rows,
    /// so the name is freed first: a teacher can create (or rename another topic to) it later.
    /// </summary>
    private void Retire(Topic topic)
    {
        var tombstone = $" ~{topic.Id:N}";
        var keep = Math.Max(0, TopicService.MaxNameLength - tombstone.Length);
        topic.Name = (topic.Name.Length <= keep ? topic.Name : topic.Name[..keep]) + tombstone;
        topics.Remove(topic);
    }

    private async Task<Topic> RequireAsync(Guid topicId, CancellationToken ct) =>
        await topics.GetByIdAsync(topicId, ct) ?? throw new NotFoundException(nameof(Topic), topicId);

    private sealed class Usage(
        Dictionary<Guid, int> bank, Dictionary<Guid, int> exam, Dictionary<Guid, int> arena,
        Dictionary<Guid, int> assignment, Dictionary<Guid, int> rematch)
    {
        public int Total(Guid id) =>
            bank.GetValueOrDefault(id) + exam.GetValueOrDefault(id) + arena.GetValueOrDefault(id)
            + assignment.GetValueOrDefault(id) + rematch.GetValueOrDefault(id);

        public TopicUsageDto Row(Topic t, Guid? duplicateOf) => new(
            t.Id, t.Name, bank.GetValueOrDefault(t.Id), exam.GetValueOrDefault(t.Id), arena.GetValueOrDefault(t.Id),
            assignment.GetValueOrDefault(t.Id), rematch.GetValueOrDefault(t.Id), duplicateOf);
    }

    private async Task<Usage> UsageAsync(List<Guid> ids, CancellationToken ct)
    {
        // Counted through the tenant-filtered parents (and skipping deleted exams and games).
        async Task<Dictionary<Guid, int>> Count(IQueryable<Guid?> topicIds) =>
            (await topicIds.Where(t => t != null && ids.Contains(t.Value))
                .GroupBy(t => t!.Value)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync(ct))
            .ToDictionary(x => x.Key, x => x.Count);

        return new Usage(
            await Count(bankQuestions.Query().Select(q => q.TopicId)),
            await Count(exams.Query().SelectMany(e => e.Questions).Select(q => q.TopicId)),
            await Count(arenas.Query().SelectMany(a => a.Questions).Select(q => q.TopicId)),
            await Count(assignments.Query().Select(a => a.TopicId)),
            await Count(rematchSets.Query().SelectMany(s => s.Questions).Select(q => (Guid?)q.TopicId)));
    }
}
