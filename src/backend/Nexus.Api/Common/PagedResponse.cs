using Nexus.Application.Common;

namespace Nexus.Api.Common;

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public static PagedResponse<T> From<TModel>(PagedResult<TModel> result, Func<TModel, T> map) =>
        new([.. result.Items.Select(map)], result.Page, result.PageSize, result.TotalCount);
}
