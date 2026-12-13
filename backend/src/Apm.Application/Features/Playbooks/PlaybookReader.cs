using Apm.Application.Features.Playbooks.Validation;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Playbooks;

/// <summary>
/// Read side shared by the playbook and version handlers: builds the response DTOs (incl. <c>allowedActions</c> and
/// <c>validation</c>), generates the YAML of a stored version and loads the level-1 context of a version operation.
/// </summary>
public sealed class PlaybookReader(
    IPlaybookVersionRepository versions,
    IHostGroupRepository hostGroups,
    IModuleRepository modules,
    IUserRepository users,
    IPlaybookYamlGenerator generator,
    ICurrentUser currentUser)
{
    public async Task<IReadOnlyList<PlaybookSummaryDto>> SummariesAsync(IReadOnlyList<Playbook> playbooks, CancellationToken cancellationToken)
    {
        var facts = await LoadFactsAsync(playbooks, cancellationToken);
        return playbooks.Select(p => facts[p.Id].Summary).ToList();
    }

    public async Task<PlaybookDto> DetailsAsync(Playbook playbook, CancellationToken cancellationToken)
    {
        var facts = (await LoadFactsAsync([playbook], cancellationToken))[playbook.Id];
        var s = facts.Summary;
        return new PlaybookDto(
            s.Id,
            s.Name,
            s.Description,
            s.Owner,
            s.TargetGroups,
            s.LatestVersion,
            s.LatestApprovedVersion,
            s.IsArchived,
            s.UpdatedAt,
            playbook.CreatedAt,
            facts.DraftVersionId,
            PlaybookPermissions.AllowedActions(currentUser, playbook, facts.DraftVersionId is not null, facts.HasVersionInReview));
    }

    /// <summary>The <c>PlaybookVersion</c> response of a version loaded with its content.</summary>
    public async Task<PlaybookVersionDto> VersionAsync(PlaybookVersion version, Playbook playbook, CancellationToken cancellationToken)
    {
        var groupIds = version.OrderedGroupIds;
        var groups = await hostGroups.GetByIdsAsync(groupIds, cancellationToken);
        var names = await users.GetDisplayNamesAsync([version.CreatedBy], cancellationToken);
        var review = await versions.GetReviewAsync(version.Id, cancellationToken);
        var validation = await ValidationAsync(version, playbook, cancellationToken);

        return new PlaybookVersionDto(
            version.Id,
            playbook.Id,
            playbook.Name,
            version.VersionNumber,
            version.ParentVersionId,
            version.Status.ToString(),
            groupIds.Where(groups.ContainsKey).Select(id => new GroupRefDto(id, groups[id].Name)).ToList(),
            version.Become,
            version.GatherFacts,
            version.OrderedTasks.Select(ToDto).ToList(),
            UserRef(version.CreatedBy, names),
            version.CreatedAt,
            version.UpdatedAt,
            version.SubmittedAt,
            review,
            validation,
            VersionPermissions.AllowedActions(
                currentUser,
                version,
                playbook,
                validation.Status,
                groupIds.Any(id => groups.TryGetValue(id, out var group) && group.IsArchived)),
            version.RowVersion);
    }

    /// <summary>
    /// YAML of the stored content of a version (loaded with its content) under the <b>current</b> playbook name. Never
    /// throws for stored data (ansible-integration.md §5): a module disabled or changed later still generates.
    /// </summary>
    public async Task<GeneratedPlaybook> GenerateStoredAsync(PlaybookVersion version, Playbook playbook, CancellationToken cancellationToken)
    {
        var tasks = version.OrderedTasks;
        var definitions = await modules.GetByFqcnsAsync(tasks.Select(t => t.ModuleFqcn).Distinct(StringComparer.Ordinal).ToList(), cancellationToken);
        var groupIds = version.OrderedGroupIds;
        var groups = await hostGroups.GetByIdsAsync(groupIds, cancellationToken);

        var input = new PlaybookYamlInput(
            playbook.Id,
            version.VersionNumber,
            playbook.Name,
            groupIds.Where(groups.ContainsKey).Select(id => groups[id].Name).ToList(),
            version.Become,
            version.GatherFacts,
            tasks.Select(t => new TaskYamlInput(
                    t.Position,
                    t.Name,
                    t.ModuleFqcn,
                    t.Params,
                    definitions.TryGetValue(t.ModuleFqcn, out var module) ? module.BasicOptions : [],
                    t.Condition is { } c ? new TaskYamlCondition(c.Fact, c.Operator, c.Value) : null,
                    t.Become,
                    t.ChangedWhen))
                .ToList());
        return generator.Generate(input);
    }

    /// <summary>
    /// Level-1 context of a version operation: the modules and groups the request refers to, and the ids currently stored
    /// in the version (archived groups it already has stay allowed; task ids of a save must belong to it).
    /// </summary>
    public async Task<Level1VersionContext> Level1ContextAsync(
        Playbook playbook,
        PlaybookVersion version,
        VersionContentInput content,
        CancellationToken cancellationToken)
    {
        // Only well-formed FQCNs are looked up: level 1 reports the others, and a raw value may contain text the database
        // cannot take (e.g. NUL), which would turn a level-1 error into a 500.
        var fqcns = content.Tasks
            .Select(t => t?.ModuleFqcn)
            .Where(ModuleFqcn.IsValid)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var definitions = await modules.GetByFqcnsAsync(fqcns, cancellationToken);
        var groups = await hostGroups.GetByIdsAsync(content.TargetGroupIds.Distinct().ToList(), cancellationToken);

        return new Level1VersionContext(
            playbook.Id,
            version.VersionNumber,
            playbook.Name,
            definitions,
            groups,
            version.TargetGroups.Select(g => g.GroupId).ToHashSet(),
            version.Tasks.Select(t => t.Id).ToHashSet());
    }

    /// <summary>
    /// <c>ValidationState</c> of a version loaded with its content (ansible-integration.md §6.5): the latest run per tool
    /// against the hash of the frozen YAML, or of the YAML generated now from the stored Draft.
    /// </summary>
    public async Task<ValidationStateDto> ValidationAsync(PlaybookVersion version, Playbook playbook, CancellationToken cancellationToken)
    {
        var (syntaxCheck, lint) = await versions.GetLatestRunsAsync(version.Id, cancellationToken);
        if (syntaxCheck is null && lint is null)
        {
            // Rule 1 needs no hash, so nothing is generated.
            return ValidationStateCalculator.Compute(null, null, () => string.Empty);
        }

        var hash = version.GeneratedYaml is { } frozen
            ? DownloadFileName.Sha256Hex(System.Text.Encoding.UTF8.GetBytes(frozen))
            : (await GenerateStoredAsync(version, playbook, cancellationToken)).Sha256;
        return ValidationStateCalculator.Compute(syntaxCheck, lint, () => hash);
    }

    private async Task<Dictionary<Guid, PlaybookFacts>> LoadFactsAsync(IReadOnlyList<Playbook> playbooks, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, PlaybookFacts>();
        if (playbooks.Count == 0)
        {
            return result;
        }

        var heads = (await versions.GetHeadsAsync(playbooks.Select(p => p.Id).ToList(), cancellationToken))
            .ToLookup(h => h.PlaybookId);
        var latestByPlaybook = playbooks.ToDictionary(
            p => p.Id,
            p => heads[p.Id].MaxBy(h => h.VersionNumber)
                 ?? throw new InvalidOperationException($"Playbook '{p.Id}' has no version."));
        var groups = await versions.GetTargetGroupsAsync(latestByPlaybook.Values.Select(h => h.VersionId).ToList(), cancellationToken);
        var owners = await users.GetDisplayNamesAsync(playbooks.Select(p => p.OwnerId).Distinct().ToList(), cancellationToken);

        foreach (var playbook in playbooks)
        {
            var all = heads[playbook.Id].ToList();
            var latest = latestByPlaybook[playbook.Id];
            var approved = all.Where(h => h.Status == VersionStatus.Approved).MaxBy(h => h.VersionNumber);
            var summary = new PlaybookSummaryDto(
                playbook.Id,
                playbook.Name,
                playbook.Description,
                UserRef(playbook.OwnerId, owners),
                groups.TryGetValue(latest.VersionId, out var latestGroups) ? latestGroups : [],
                Ref(latest),
                approved is null ? null : Ref(approved),
                playbook.IsArchived,
                playbook.UpdatedAt);
            result[playbook.Id] = new PlaybookFacts(
                summary,
                all.FirstOrDefault(h => h.Status == VersionStatus.Draft)?.VersionId,
                all.Any(h => h.Status == VersionStatus.InReview));
        }

        return result;
    }

    private static VersionRefDto Ref(VersionHead head) => new(head.VersionId, head.VersionNumber, head.Status.ToString());

    private static UserRefDto UserRef(Guid id, IReadOnlyDictionary<Guid, string> names) =>
        new(id, names.TryGetValue(id, out var name) ? name : string.Empty);

    private static PlaybookTaskDto ToDto(PlaybookTask task) =>
        new(
            task.Id,
            task.Position,
            task.Name,
            task.ModuleFqcn,
            task.Params,
            task.Condition is { } c ? new TaskConditionDto(c.Fact, c.Operator, c.Value) : null,
            task.Become,
            task.ChangedWhen);

    private sealed record PlaybookFacts(PlaybookSummaryDto Summary, Guid? DraftVersionId, bool HasVersionInReview);
}
