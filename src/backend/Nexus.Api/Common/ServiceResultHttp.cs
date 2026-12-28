using Nexus.Application.Common;

namespace Nexus.Api.Common;

/// <summary>Turns the outcome of a use case into an HTTP answer, the same way for every module.</summary>
public static class ServiceResultHttp
{
    /// <summary>The <c>code</c> of the Problem Details answer to a change that lost against another one.</summary>
    public const string ConflictCode = "concurrency_conflict";

    public static IResult ToHttp<T, TResponse>(this ServiceResult<T> result, Func<T, TResponse> map) => result switch
    {
        ServiceResult<T>.Ok ok => TypedResults.Ok(map(ok.Value)),
        _ => Failure(result),
    };

    /// <summary>As <see cref="ToHttp{T, TResponse}"/>, with <c>201 Created</c> and a <c>Location</c> for success.</summary>
    public static IResult ToCreated<T, TResponse>(
        this ServiceResult<T> result, Func<T, TResponse> map, Func<T, string> location) => result switch
        {
            ServiceResult<T>.Ok ok => TypedResults.Created(location(ok.Value), map(ok.Value)),
            _ => Failure(result),
        };

    public static IResult ToNoContent(this ServiceResult result) => result switch
    {
        ServiceResult.Ok => TypedResults.NoContent(),
        ServiceResult.NotFound => TypedResults.NotFound(),
        ServiceResult.Conflict { Code: null } => Conflict(),
        ServiceResult.Conflict refused => Refused(refused.Code, refused.Detail),
        ServiceResult.Forbidden forbidden => Forbidden(forbidden.Code, forbidden.Detail),
        _ => throw new InvalidOperationException($"Unknown result {result.GetType().Name}."),
    };

    private static IResult Failure<T>(ServiceResult<T> result) => result switch
    {
        ServiceResult<T>.NotFound => TypedResults.NotFound(),
        ServiceResult<T>.Invalid invalid => TypedResults.ValidationProblem(invalid.Errors),
        ServiceResult<T>.Conflict { Code: null } => Conflict(),
        ServiceResult<T>.Conflict refused => Refused(refused.Code, refused.Detail),
        ServiceResult<T>.Forbidden forbidden => Forbidden(forbidden.Code, forbidden.Detail),
        _ => throw new InvalidOperationException($"Unknown result {result.GetType().Name}."),
    };

    private static IResult Refused(string code, string? detail) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "The request does not fit the record as it is now",
            detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    private static IResult Forbidden(string code, string detail) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "This is not allowed",
            detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    private static IResult Conflict() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "The record was changed elsewhere",
            detail: "Reload it to see the latest version, then try again.",
            extensions: new Dictionary<string, object?> { ["code"] = ConflictCode });
}
