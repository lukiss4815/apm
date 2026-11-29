namespace Apm.AnsibleTooling.Tests;

/// <summary>
/// Tests that need the real Ansible installation run only inside the tooling image (the <c>tests</c> stage of
/// <c>backend/docker/tooling.Dockerfile</c> sets <c>APM_ANSIBLE_TESTS=1</c>). On the host and in the CI backend job they
/// are skipped; the other tests of this project always run.
/// </summary>
public static class AnsibleEnvironment
{
    public const string VariableName = "APM_ANSIBLE_TESTS";

    public const string SkipReason = "Needs the real Ansible installation: runs inside the tooling image (APM_ANSIBLE_TESTS=1, docker.md §6).";

    public static bool Available => Environment.GetEnvironmentVariable(VariableName) == "1";

    public static string FixturePath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "ansible-doc-2.22.0.docs.json");

    /// <summary>The 21 FQCNs of the recorded fixture (= backend/config/modules.json).</summary>
    public static IReadOnlyList<string> FixtureModules()
    {
        using var stream = File.OpenRead(FixturePath);
        using var document = System.Text.Json.JsonDocument.Parse(stream);
        return document.RootElement.EnumerateObject().Select(p => p.Name).ToList();
    }
}
