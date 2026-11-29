namespace Apm.Domain;

/// <summary>Audit actions (CHECK <c>audit_events_action_valid</c>, workflow.md §7).</summary>
public static class AuditActions
{
    public const string PlaybookCreated = "playbook.created";
    public const string PlaybookUpdated = "playbook.updated";
    public const string PlaybookArchived = "playbook.archived";
    public const string VersionDraftCreated = "version.draft_created";
    public const string VersionDraftSaved = "version.draft_saved";
    public const string VersionDraftDeleted = "version.draft_deleted";
    public const string VersionValidated = "version.validated";
    public const string VersionSubmitted = "version.submitted";
    public const string VersionApproved = "version.approved";
    public const string VersionRejected = "version.rejected";
    public const string VersionDownloaded = "version.downloaded";
    public const string HostGroupCreated = "host_group.created";
    public const string HostGroupUpdated = "host_group.updated";
    public const string HostGroupArchived = "host_group.archived";
    public const string ModuleImported = "module.imported";
    public const string ModuleEnabled = "module.enabled";
    public const string ModuleDisabled = "module.disabled";

    public static IReadOnlyList<string> All { get; } =
    [
        PlaybookCreated, PlaybookUpdated, PlaybookArchived,
        VersionDraftCreated, VersionDraftSaved, VersionDraftDeleted, VersionValidated, VersionSubmitted,
        VersionApproved, VersionRejected, VersionDownloaded,
        HostGroupCreated, HostGroupUpdated, HostGroupArchived,
        ModuleImported, ModuleEnabled, ModuleDisabled,
    ];
}

/// <summary>Audit entity types (CHECK <c>audit_events_entity_type_valid</c>).</summary>
public static class AuditEntityTypes
{
    public const string Playbook = "playbook";
    public const string Version = "version";
    public const string HostGroup = "host_group";
    public const string Module = "module";

    /// <summary>Entity id of <c>module.imported</c> (the import concerns the whole catalog).</summary>
    public const string AllModules = "*";
}
