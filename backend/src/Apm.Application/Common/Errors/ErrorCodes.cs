namespace Apm.Application.Common.Errors;

/// <summary>Machine-readable error codes of the API contract (<c>ErrorCode</c> in openapi.yaml, api.md §6).</summary>
public static class ErrorCodes
{
    public const string ValidationFailed = "validation_failed";
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string SelfReviewForbidden = "self_review_forbidden";
    public const string NotFound = "not_found";
    public const string MethodNotAllowed = "method_not_allowed";
    public const string UnsupportedMediaType = "unsupported_media_type";
    public const string ConcurrencyConflict = "concurrency_conflict";
    public const string DraftAlreadyExists = "draft_already_exists";
    public const string VersionNotDraft = "version_not_draft";
    public const string VersionNotInReview = "version_not_in_review";
    public const string ValidationRequired = "validation_required";
    public const string FirstVersionNotDeletable = "first_version_not_deletable";
    public const string PlaybookArchived = "playbook_archived";
    public const string PlaybookHasVersionInReview = "playbook_has_version_in_review";
    public const string HostGroupArchived = "host_group_archived";
    public const string HostGroupNameTaken = "host_group_name_taken";
    public const string ModuleImportFailed = "module_import_failed";
    public const string AnsibleServiceUnavailable = "ansible_service_unavailable";
    public const string AnsibleServiceTimeout = "ansible_service_timeout";
    public const string RateLimited = "rate_limited";
    public const string PayloadTooLarge = "payload_too_large";
    public const string InternalError = "internal_error";
}
