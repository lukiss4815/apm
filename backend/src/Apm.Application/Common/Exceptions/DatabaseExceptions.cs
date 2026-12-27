using Apm.Application.Common.Errors;

namespace Apm.Application.Common.Exceptions;

/// <summary>
/// The concurrency token (<c>xmin</c> of the version) changed since it was read (<c>DbUpdateConcurrencyException</c>):
/// 409 <c>concurrency_conflict</c> (api.md §6.2). Thrown by the unit of work.
/// </summary>
public sealed class ConcurrencyConflictException(Exception? innerException = null)
    : AppException(ErrorCodes.ConcurrencyConflict, "The version was changed by someone else. Reload it and try again.", innerException);

/// <summary>
/// A database trigger rejected a statement (SQLSTATE 23514 without a constraint name). The transaction was rolled back.
/// A trigger error means the Application check lost a race (or missed a rule): the use case maps the triggers it can
/// reach to a 409 (<see cref="TriggerConflicts"/>); anything it does not map stays this exception and becomes 500.
/// </summary>
public sealed class DatabaseTriggerException(string? triggerFunction, string? triggerMessage = null, Exception? innerException = null)
    : Exception($"Database trigger function '{triggerFunction}' rejected the statement.", innerException)
{
    /// <summary>Trigger function from <c>PostgresException.Where</c>, e.g. <c>trg_pvtg_group_active</c>; <c>null</c> when unknown.</summary>
    public string? TriggerFunction { get; } = triggerFunction;

    /// <summary>
    /// The message the trigger raised (<c>PostgresException.MessageText</c>, texts of reference/schema.sql). One trigger
    /// function guards several rules, so the message tells which branch fired.
    /// </summary>
    public string? TriggerMessage { get; } = triggerMessage;
}

/// <summary>
/// A <c>CHECK</c> constraint rejected a value (SQLSTATE 23514 with a constraint name): level 1 let an invalid value through –
/// a bug, answered with 500 <c>internal_error</c> and logged as an error (api.md §6.2). The transaction was rolled back.
/// </summary>
public sealed class DatabaseCheckViolationException(string constraintName, Exception? innerException = null)
    : Exception($"CHECK constraint '{constraintName}' was violated.", innerException)
{
    public string ConstraintName { get; } = constraintName;
}

/// <summary>
/// A trigger error mapped by the use case to a 409 code (api.md §6.2 trigger table): a race the Application check could not
/// see. The API logs it as a warning.
/// </summary>
public sealed class DatabaseGuardConflictException(string code, string message, string triggerFunction, Exception innerException)
    : AppException(code, message, innerException)
{
    public string TriggerFunction { get; } = triggerFunction;
}

/// <summary>
/// One case of the trigger table of api.md §6.2: the trigger function and the start of the message it raises for that
/// branch (texts of reference/schema.sql), and the 409 code and client message it maps to.
/// </summary>
public sealed record TriggerCase(string Function, string MessageStart, string Code, string Message);

/// <summary>
/// Maps the trigger errors a use case can reach to their 409 codes (api.md §6.2). A case matches on the function
/// <b>and</b> the message, because one function guards several rules – e.g. the role check of
/// <c>trg_playbook_versions_guard</c> is not in the table and must stay a 500. Everything else is rethrown.
/// </summary>
public static class TriggerConflicts
{
    public const string PvtgGroupActive = "trg_pvtg_group_active";
    public const string DraftChildrenGuard = "trg_draft_children_guard";
    public const string PlaybookVersionsGuard = "trg_playbook_versions_guard";
    public const string PlaybooksGuard = "trg_playbooks_guard";
    public const string ValidationRunsCheck = "trg_validation_runs_check";
    public const string ReviewsCheck = "trg_reviews_check";

    /// <summary>The 409 of the first matching case, otherwise <c>null</c> and the caller rethrows.</summary>
    public static DatabaseGuardConflictException? Map(DatabaseTriggerException exception, IReadOnlyList<TriggerCase> cases)
    {
        var match = cases.FirstOrDefault(c =>
            string.Equals(c.Function, exception.TriggerFunction, StringComparison.Ordinal)
            && exception.TriggerMessage is { } message
            && message.StartsWith(c.MessageStart, StringComparison.Ordinal));

        return match is null ? null : new DatabaseGuardConflictException(match.Code, match.Message, match.Function, exception);
    }
}
