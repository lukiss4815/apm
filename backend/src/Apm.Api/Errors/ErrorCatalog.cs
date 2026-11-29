using Apm.Application.Common.Errors;

namespace Apm.Api.Errors;

/// <summary>HTTP status, title and status-based default of every contract error code (api.md §6).</summary>
public static class ErrorCatalog
{
    public const string TypeBaseUri = "https://apm.local/errors/";

    /// <summary><c>Retry-After</c> of the 503 tooling errors (the contract does not fix a value; 10 s = the seeding retry interval).</summary>
    public const int ToolingRetryAfterSeconds = 10;

    private static readonly Dictionary<string, (int Status, string Title)> Codes = new(StringComparer.Ordinal)
    {
        [ErrorCodes.ValidationFailed] = (400, "One or more fields are invalid."),
        [ErrorCodes.Unauthorized] = (401, "Authentication is required."),
        [ErrorCodes.Forbidden] = (403, "You are not allowed to perform this action."),
        [ErrorCodes.SelfReviewForbidden] = (403, "You cannot review a version you authored."),
        [ErrorCodes.NotFound] = (404, "The resource does not exist."),
        [ErrorCodes.MethodNotAllowed] = (405, "The HTTP method is not allowed for this resource."),
        [ErrorCodes.UnsupportedMediaType] = (415, "The request content type is not supported."),
        [ErrorCodes.ConcurrencyConflict] = (409, "The resource was changed by someone else."),
        [ErrorCodes.DraftAlreadyExists] = (409, "A draft already exists."),
        [ErrorCodes.VersionNotDraft] = (409, "The version is not a draft."),
        [ErrorCodes.VersionNotInReview] = (409, "The version is not in review."),
        [ErrorCodes.ValidationRequired] = (409, "A successful validation of the current content is required."),
        [ErrorCodes.FirstVersionNotDeletable] = (409, "Version 1 cannot be deleted."),
        [ErrorCodes.PlaybookArchived] = (409, "The playbook is archived."),
        [ErrorCodes.PlaybookHasVersionInReview] = (409, "The playbook has a version in review."),
        [ErrorCodes.HostGroupArchived] = (409, "The host group is archived."),
        [ErrorCodes.HostGroupNameTaken] = (409, "The host group name is already taken."),
        [ErrorCodes.ModuleImportFailed] = (409, "The module import was rejected."),
        [ErrorCodes.RateLimited] = (429, "Too many requests."),
        [ErrorCodes.PayloadTooLarge] = (413, "The request body is too large."),
        [ErrorCodes.AnsibleServiceUnavailable] = (503, "The Ansible tooling service is unavailable."),
        [ErrorCodes.AnsibleServiceTimeout] = (503, "The Ansible tooling service did not respond in time."),
        [ErrorCodes.InternalError] = (500, "An unexpected error occurred."),
    };

    /// <summary>All codes of the catalog (= the contract's ErrorCode enum).</summary>
    public static IReadOnlyCollection<string> KnownCodes => Codes.Keys;

    public static bool IsKnown(string code) => Codes.ContainsKey(code);

    public static int StatusOf(string code) => Codes.TryGetValue(code, out var entry) ? entry.Status : 500;

    public static string TitleOf(string code) => Codes.TryGetValue(code, out var entry) ? entry.Title : Codes[ErrorCodes.InternalError].Title;

    /// <summary>Code for responses produced without an explicit code (status code pages, framework results).</summary>
    public static string DefaultCodeFor(int status) => status switch
    {
        400 => ErrorCodes.ValidationFailed,
        401 => ErrorCodes.Unauthorized,
        403 => ErrorCodes.Forbidden,
        404 => ErrorCodes.NotFound,
        405 => ErrorCodes.MethodNotAllowed,
        413 => ErrorCodes.PayloadTooLarge,
        415 => ErrorCodes.UnsupportedMediaType,
        429 => ErrorCodes.RateLimited,
        503 => ErrorCodes.AnsibleServiceUnavailable,
        // The contract has no code for other client errors; the closest one is "malformed request".
        >= 400 and < 500 => ErrorCodes.ValidationFailed,
        _ => ErrorCodes.InternalError,
    };
}
