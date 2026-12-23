namespace Nexus.Application.Common;

/// <summary>
/// The outcome of a use case that returns a value. Expected outcomes are results, not exceptions: a service throws
/// only for a bug or an infrastructure failure. Exactly one of the shapes below applies.
/// </summary>
public abstract record ServiceResult<T>
{
    public sealed record Ok(T Value) : ServiceResult<T>;

    /// <summary>No record of the current user has that identifier. Another user's record is reported the same way.</summary>
    public sealed record NotFound : ServiceResult<T>;

    /// <summary>The input broke a rule. Errors are keyed by camel-case field name and never echo the input.</summary>
    public sealed record Invalid(IReadOnlyDictionary<string, string[]> Errors) : ServiceResult<T>;

    /// <summary>
    /// The request does not fit the record as it is now. Without a code, the record changed since the caller read it.
    /// </summary>
    public sealed record Conflict(string? Code = null, string? Detail = null) : ServiceResult<T>;

    /// <summary>The caller's own record, which a policy does not let them change in this way.</summary>
    public sealed record Forbidden(string Code, string Detail) : ServiceResult<T>;
}

/// <summary>The outcome of a use case that returns no value.</summary>
public abstract record ServiceResult
{
    public sealed record Ok : ServiceResult;

    public sealed record NotFound : ServiceResult;

    /// <summary>The change lost a race, for example a task was linked to a project while the project was being deleted.</summary>
    public sealed record Conflict(string? Code = null, string? Detail = null) : ServiceResult;

    public sealed record Forbidden(string Code, string Detail) : ServiceResult;
}
