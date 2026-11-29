using Apm.Application.Features.Modules.ImportModules;

namespace Apm.Application.Interfaces;

/// <summary>Reads the module catalog configuration (<c>modules.json</c>, <c>Modules:ConfigPath</c>) on every import.</summary>
public interface IModuleCatalogConfigSource
{
    /// <summary>
    /// The parsed file. A missing, unreadable or unparsable file throws <see cref="Common.Exceptions.AppException"/>
    /// <c>module_import_failed</c>; the content rules are checked by <see cref="ModuleCatalogConfigValidator"/>.
    /// </summary>
    Task<ModuleCatalogConfig> LoadAsync(CancellationToken cancellationToken);
}
