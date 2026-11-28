namespace Apm.Domain;

/// <summary>Status of a playbook version; stored as text equal to the member name.</summary>
public enum VersionStatus
{
    Draft,
    InReview,
    Approved,
    Rejected,
}

/// <summary>Decision of a review; stored as text equal to the member name.</summary>
public enum ReviewDecision
{
    Approved,
    Rejected,
}

/// <summary>Validation tool. Stored as <c>syntax-check</c> / <c>ansible-lint</c> (values from schema.sql).</summary>
public enum ValidationTool
{
    SyntaxCheck,
    AnsibleLint,
}
