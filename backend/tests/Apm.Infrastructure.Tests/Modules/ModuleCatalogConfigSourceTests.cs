using Apm.Application.Common.Errors;
using Apm.Application.Common.Exceptions;
using Apm.Infrastructure.Modules;
using Apm.Infrastructure.Persistence.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Apm.Infrastructure.Tests.Modules;

public sealed class ModuleCatalogConfigSourceTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("apm-modules-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Reads_the_committed_configuration()
    {
        var path = Path.Combine(FindBackendRoot(), "config", "modules.json");

        var config = await Source(path).LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("2.22.0", config.AnsibleCore);
        Assert.Equal(21, config.Modules!.Count);
        Assert.Equal("ansible.builtin.copy", config.Modules[4]!.Fqcn);
        Assert.Equal("""{"mutuallyExclusive":[["content","src"]],"requiredOneOf":[["content","src"]]}""", config.Modules[4]!.Constraints!.ToJsonString());
    }

    [Fact]
    public async Task A_missing_file_is_module_import_failed_without_the_path()
    {
        var path = Path.Combine(_directory, "nope", "modules.json");

        var ex = await Assert.ThrowsAsync<AppException>(() => Source(path).LoadAsync(TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.ModuleImportFailed, ex.Code);
        Assert.Equal("The module catalog configuration was not found.", ex.Message);
        Assert.DoesNotContain(_directory, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("""{"ansibleCore": 2.22, "modules": []}""")]
    [InlineData("""{"ansibleCore": "2.22.0", "modules": {"fqcn": "a.b.c"}}""")]
    public async Task Unparsable_or_mistyped_content_is_module_import_failed(string content)
    {
        var path = Path.Combine(_directory, "modules.json");
        await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<AppException>(() => Source(path).LoadAsync(TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.ModuleImportFailed, ex.Code);
        Assert.Equal("The module catalog configuration is not valid JSON or has values of the wrong type.", ex.Message);
    }

    [Fact]
    public async Task A_json_null_document_is_empty()
    {
        var path = Path.Combine(_directory, "modules.json");
        await File.WriteAllTextAsync(path, "null", TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<AppException>(() => Source(path).LoadAsync(TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.ModuleImportFailed, ex.Code);
        Assert.Equal("The module catalog configuration is empty.", ex.Message);
    }

    [Theory]
    [InlineData("get_url", @"get\_url")]
    [InlineData("100%", @"100\%")]
    [InlineData(@"a\b", @"a\\b")]
    public void Like_wildcards_are_escaped(string input, string expected) => Assert.Equal(expected, ModuleRepository.EscapeLike(input));

    private static ModuleCatalogConfigSource Source(string path) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [ModuleCatalogConfigSource.ConfigPathKey] = path }).Build(),
            NullLogger<ModuleCatalogConfigSource>.Instance);

    private static string FindBackendRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Apm.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("backend/ (Apm.slnx) not found above " + AppContext.BaseDirectory);
    }
}
