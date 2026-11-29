using Apm.Application.Common;
using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Application.Interfaces;
using Apm.Domain;
using Apm.Domain.Entities;

namespace Apm.Application.Features.Modules;

/// <summary><c>listModules</c>: enabled modules; <c>includeDisabled</c> is honoured for Admin and ignored for other roles (api.md §2).</summary>
public sealed class ListModulesHandler(IModuleRepository modules, ICurrentUser currentUser)
{
    public Task<IReadOnlyList<ModuleSummaryDto>> HandleAsync(string? search, bool includeDisabled, CancellationToken cancellationToken)
    {
        var honoured = includeDisabled && currentUser.HasRole(AppRoles.Admin);
        return modules.ListAsync(string.IsNullOrEmpty(search) ? null : search, honoured, cancellationToken);
    }
}

/// <summary><c>getModule</c>: also returns a disabled module (Drafts and submitted versions that use it must render); 404 only when unknown.</summary>
public sealed class GetModuleHandler(IModuleRepository modules)
{
    public async Task<ModuleDefinitionDto> HandleAsync(string fqcn, CancellationToken cancellationToken)
    {
        var module = await modules.GetAsync(fqcn, cancellationToken) ?? throw ModuleErrors.NotFound();
        return ModuleDefinitionDto.From(module);
    }
}

/// <summary><c>updateModuleSettings</c> (Admin): enable/disable. Sending the current value changes nothing and writes no audit event.</summary>
public sealed class UpdateModuleSettingsHandler(
    IModuleRepository modules,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    public async Task<ModuleSummaryDto> HandleAsync(string fqcn, bool isEnabled, CancellationToken cancellationToken)
    {
        if (!currentUser.HasRole(AppRoles.Admin))
        {
            throw new AppException(ErrorCodes.Forbidden, "Only an Admin can enable or disable modules.");
        }

        // The row stays locked until commit: of two concurrent identical PATCHes only the first changes the value (one event).
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var module = await modules.FindForUpdateAsync(fqcn, cancellationToken) ?? throw ModuleErrors.NotFound();
        if (module.SetEnabled(isEnabled))
        {
            var action = isEnabled ? AuditActions.ModuleEnabled : AuditActions.ModuleDisabled;
            auditLog.Add(AuditEvent.Create(timeProvider.GetUtcNow(), currentUser.Id, action, AuditEntityTypes.Module, module.Fqcn));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return ModuleSummaryDto.From(module);
    }
}

internal static class ModuleErrors
{
    public static AppException NotFound() => new(ErrorCodes.NotFound, "The module does not exist.");
}
