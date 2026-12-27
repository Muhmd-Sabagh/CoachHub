namespace CoachHub.Application.Common.Models;

public sealed record PagedRequest
{
    public const int MaximumPageSize = 100;

    /// <summary>Keeps the number of skipped rows within an int; a page past the end is empty anyway.</summary>
    public const int MaximumPageNumber = int.MaxValue / MaximumPageSize;

    public int PageNumber { get; init; } = 1;

    public int PageSize { get; init; } = 20;

    public string? SearchTerm { get; init; }

    public string? SortBy { get; init; }

    public bool SortDescending { get; init; }

    public PagedRequest Normalize()
    {
        return this with
        {
            PageNumber = Math.Clamp(PageNumber, 1, PagedRequest.MaximumPageNumber),
            PageSize = Math.Clamp(PageSize, 1, MaximumPageSize),
            SearchTerm = string.IsNullOrWhiteSpace(SearchTerm) ? null : SearchTerm.Trim()
        };
    }
}
