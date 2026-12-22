namespace Nexus.Application.Common;

/// <summary>A page of a list. Values outside the range are reported as errors and never silently changed.</summary>
public sealed record PageRequest(int Page = 1, int PageSize = PageRequest.DefaultPageSize)
{
    public const int DefaultPageSize = 50;
    public const int MaximumPageSize = 200;

    /// <summary>How many records to skip. A very large page number cannot overflow into a negative value.</summary>
    public int Skip => (int)Math.Min(((long)Page - 1) * PageSize, int.MaxValue);

    public void Validate(ValidationErrors errors)
    {
        if (Page < 1)
        {
            errors.Add("page", "The page must be at least 1.");
        }

        if (PageSize is < 1 or > MaximumPageSize)
        {
            errors.Add("pageSize", $"The page size must be between 1 and {MaximumPageSize}.");
        }
    }
}

/// <summary>One page of results, and how many results there are on all pages.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public enum SortDirection
{
    Ascending,
    Descending,
}
