using System.Text.Json.Nodes;
using Apm.Application.Common;
using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Modules.ImportModules;

/// <summary>
/// <c>importModules</c> (ansible-integration.md §3.3): configuration check → tooling → match check → normalization →
/// all-or-nothing upsert under a transaction-scoped advisory lock, with the audit events in the same transaction. Also
/// used by the development seeding with <c>actorId = null</c> (database.md §9).
/// </summary>
public sealed class ImportModulesHandler(
    IModuleCatalogConfigSource configSource,
    IAnsibleTooling tooling,
    IModuleRepository modules,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    /// <summary>
    /// The Admin import (<c>POST /modules/import</c>). The role is checked here as well as by the endpoint policy
    /// (defence in depth, like the other Admin use cases), before the configuration is read or the tooling is called.
    /// </summary>
    public async Task<ModuleImportResultDto> HandleAsync(ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        if (!currentUser.HasRole(AppRoles.Admin))
        {
            throw new AppException(ErrorCodes.Forbidden, "Only an Admin can import modules.");
        }

        return (await ImportAsync(currentUser.Id, onlyIfEmpty: false, cancellationToken))!;
    }

    /// <summary>
    /// System import of the development seeding (<c>actor_id NULL</c>): runs only while the catalog is empty. Emptiness is
    /// re-checked after the import lock is taken, so an Admin import that committed meanwhile is never repeated.
    /// Returns <c>null</c> (nothing changed) when the catalog is not empty.
    /// </summary>
    public Task<ModuleImportResultDto?> HandleAsSystemIfEmptyAsync(CancellationToken cancellationToken)
        => ImportAsync(actorId: null, onlyIfEmpty: true, cancellationToken);

    private async Task<ModuleImportResultDto?> ImportAsync(Guid? actorId, bool onlyIfEmpty, CancellationToken cancellationToken)
    {
        // 1. Configuration – checked before the tooling is called.
        var raw = await configSource.LoadAsync(cancellationToken);
        if (!ModuleCatalogConfigValidator.TryValidate(raw, out var config, out var problem))
        {
            throw Failed($"The module catalog configuration is invalid: {problem}");
        }

        // 2. Tooling (unavailable / timeout are thrown by the client as 503 errors).
        var fqcns = config!.Modules.Select(m => m.Fqcn).ToList();
        var docs = await tooling.GetModuleDocsAsync(fqcns, cancellationToken);

        // 3. Does the configuration match the installed Ansible?
        var prepared = Prepare(config, docs);

        // 4.–6. One transaction: lock, upsert, disable removed modules, audit.
        var now = timeProvider.GetUtcNow();
        try
        {
            await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
            await modules.AcquireImportLockAsync(cancellationToken);

            var existing = (await modules.ListAllTrackedAsync(cancellationToken)).ToDictionary(m => m.Fqcn, StringComparer.Ordinal);
            if (onlyIfEmpty && existing.Count > 0)
            {
                // Imported by someone else while this import waited for the lock: change nothing (rollback on dispose).
                return null;
            }

            foreach (var (fqcn, data) in prepared)
            {
                if (existing.TryGetValue(fqcn, out var module))
                {
                    module.Refresh(data, now);
                }
                else
                {
                    modules.Add(ModuleDefinition.Import(fqcn, data, now));
                }
            }

            var configured = prepared.Select(p => p.Fqcn).ToHashSet(StringComparer.Ordinal);
            foreach (var module in existing.Values.Where(m => !configured.Contains(m.Fqcn)).OrderBy(m => m.Fqcn, StringComparer.Ordinal))
            {
                // Not deleted (tasks may reference it): disabled, with an event only when it was enabled.
                if (module.SetEnabled(false))
                {
                    auditLog.Add(AuditEvent.Create(now, actorId, AuditActions.ModuleDisabled, AuditEntityTypes.Module, module.Fqcn));
                }
            }

            var result = new ModuleImportResultDto(prepared.Count, docs.AnsibleCore);
            auditLog.Add(AuditEvent.Create(
                now,
                actorId,
                AuditActions.ModuleImported,
                AuditEntityTypes.Module,
                AuditEntityTypes.AllModules,
                new JsonObject { ["imported"] = result.Imported, ["ansibleCore"] = result.AnsibleCore }));

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (UniqueConstraintViolationException)
        {
            // Any 23505 during the import: the transaction was rolled back (disposed without commit) – nothing changed.
            throw Failed("The module import conflicted with existing data and was rolled back; nothing was changed.");
        }
    }

    private static List<(string Fqcn, ModuleImportData Data)> Prepare(ValidModuleCatalogConfig config, ModuleDocs docs)
    {
        if (!string.Equals(docs.AnsibleCore, config.AnsibleCore, StringComparison.Ordinal))
        {
            throw Failed(
                $"The configuration was checked against ansible-core {config.AnsibleCore}, but the tooling service runs ansible-core {docs.AnsibleCore}.");
        }

        if (docs.Missing.Count > 0)
        {
            throw Failed($"ansible-core {docs.AnsibleCore} does not know the configured module(s): {string.Join(", ", docs.Missing)}.");
        }

        var prepared = new List<(string, ModuleImportData)>();
        foreach (var module in config.Modules)
        {
            if (!docs.Docs.TryGetValue(module.Fqcn, out var doc))
            {
                throw Failed($"The tooling service returned no documentation for '{module.Fqcn}'.");
            }

            // Canonical names only: aliases do not count.
            var known = ModuleDocNormalizer.OptionNames(doc).ToHashSet(StringComparer.Ordinal);
            var unknown = module.BasicOptions.Concat(module.DeniedOptions).Concat(module.ConstraintOptions)
                .Where(o => !known.Contains(o))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (unknown.Count > 0)
            {
                throw Failed(
                    $"Module '{module.Fqcn}' references option(s) that ansible-core {docs.AnsibleCore} does not document: {string.Join(", ", unknown)}.");
            }

            JsonObject options;
            try
            {
                options = ModuleDocNormalizer.Options(doc, module.DeniedOptions);
            }
            catch (ModuleDocFormatException ex)
            {
                throw Failed($"The documentation of '{module.Fqcn}' has an unexpected format: {ex.Message}");
            }

            prepared.Add((module.Fqcn, new ModuleImportData(
                ModuleDocNormalizer.ShortDescription(doc),
                options,
                module.Constraints,
                module.BasicOptions,
                module.DeniedOptions,
                docs.AnsibleCore)));
        }

        return prepared;
    }

    private static AppException Failed(string detail) => new(ErrorCodes.ModuleImportFailed, detail);
}

/// <summary>
/// Development seeding of the module catalog (database.md §9): runs the same import use case as
/// <c>POST /modules/import</c>, as a system action, only while the catalog is empty.
/// </summary>
public sealed class SeedModuleCatalogHandler(IModuleRepository modules, ImportModulesHandler import)
{
    /// <summary>The import result, or <c>null</c> when the catalog was not empty (nothing done).</summary>
    public async Task<ModuleImportResultDto?> ImportIfEmptyAsync(CancellationToken cancellationToken)
    {
        if (await modules.AnyAsync(cancellationToken))
        {
            return null;
        }

        // Cheap pre-check (avoids the tooling call); the authoritative check runs inside the import lock.
        return await import.HandleAsSystemIfEmptyAsync(cancellationToken);
    }
}
