namespace Apm.Application.Common.Exceptions;

/// <summary>A save violated a unique index or constraint (SQLSTATE 23505). The transaction was rolled back.</summary>
public sealed class UniqueConstraintViolationException(string? constraintName, Exception? innerException = null)
    : Exception($"Unique constraint '{constraintName}' was violated.", innerException)
{
    /// <summary>Name of the violated index or constraint, e.g. <c>user_identities_issuer_subject_uq</c>.</summary>
    public string? ConstraintName { get; } = constraintName;
}
