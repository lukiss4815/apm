using Apm.Api.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Apm.Api.IntegrationTests;

/// <summary>
/// api.md §2: the contract's operationId is the endpoint name of each action (Microsoft.AspNetCore.OpenApi emits it as
/// operationId). Checked from the endpoint metadata; the generated OpenAPI document itself is a B6 topic.
/// </summary>
public sealed class EndpointNameTests(TestHostFixture host) : IClassFixture<TestHostFixture>
{
    public static TheoryData<string, string, string> Operations => new()
    {
        { "GET", "api/v1/me", "getMe" },
        { "GET", "api/v1/host-groups", "listHostGroups" },
        { "POST", "api/v1/host-groups", "createHostGroup" },
        { "PUT", "api/v1/host-groups/{groupId:guid}", "updateHostGroup" },
        { "DELETE", "api/v1/host-groups/{groupId:guid}", "archiveHostGroup" },
        { "GET", "api/v1/modules", "listModules" },
        { "GET", "api/v1/modules/{fqcn:fqcn}", "getModule" },
        { "PATCH", "api/v1/modules/{fqcn:fqcn}", "updateModuleSettings" },
        { "POST", "api/v1/modules/import", "importModules" },
        { "GET", "api/v1/playbooks", "listPlaybooks" },
        { "POST", "api/v1/playbooks", "createPlaybook" },
        { "GET", "api/v1/playbooks/{playbookId:guid}", "getPlaybook" },
        { "PUT", "api/v1/playbooks/{playbookId:guid}", "updatePlaybook" },
        { "DELETE", "api/v1/playbooks/{playbookId:guid}", "archivePlaybook" },
        { "GET", "api/v1/playbooks/{playbookId:guid}/versions", "listVersions" },
        { "POST", "api/v1/playbooks/{playbookId:guid}/versions", "createDraft" },
        { "GET", "api/v1/versions/{versionId:guid}", "getVersion" },
        { "PUT", "api/v1/versions/{versionId:guid}", "updateDraft" },
        { "DELETE", "api/v1/versions/{versionId:guid}", "deleteDraft" },
        { "POST", "api/v1/versions/{versionId:guid}/preview", "previewVersionYaml" },
        { "GET", "api/v1/versions/{versionId:guid}/yaml", "downloadVersionYaml" },
        { "GET", "api/v1/versions/{versionId:guid}/validations", "listValidations" },
        { "POST", "api/v1/versions/{versionId:guid}/validations", "validateVersion" },
        { "POST", "api/v1/versions/{versionId:guid}/submit", "submitVersion" },
        { "POST", "api/v1/versions/{versionId:guid}/reviews", "createReview" },
        { "GET", "api/v1/reviews/pending", "listPendingReviews" },
        { "GET", "api/v1/audit-events", "listAuditEvents" },
    };

    [Theory]
    [MemberData(nameof(Operations))]
    public void Every_operation_has_its_operation_id_as_endpoint_name(string method, string route, string operationId)
    {
        var endpoints = host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();

        var endpoint = Assert.Single(endpoints, e =>
            e.RoutePattern.RawText == route
            && e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains(method) == true);

        Assert.Equal(operationId, endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName);
    }

    [Fact]
    public void Operation_ids_are_unique()
    {
        var names = host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Select(e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName)
            .OfType<string>()
            .ToList();

        Assert.Equal(names.Distinct(StringComparer.Ordinal).Count(), names.Count);
    }
}
