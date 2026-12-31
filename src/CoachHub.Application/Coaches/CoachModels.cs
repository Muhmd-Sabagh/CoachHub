using CoachHub.Application.Common.Models;
using CoachHub.Domain.Coaches;

namespace CoachHub.Application.Coaches;

/// <summary>A coach as the administrator sees them: the account and totals, never a client (P25).</summary>
public sealed record CoachResponse(
    Guid Id,
    string DisplayName,
    bool IsActive,
    DateTimeOffset CreatedAt,
    Guid? UserId,
    string? Email,
    string? UserName,
    int ClientCount,
    long StorageBytes,
    DateTimeOffset? LastLoginAt);

/// <summary>Creates a coach (tenant) together with its login account.</summary>
public sealed record CoachCreateInput(string DisplayName, string Email, string? UserName, string? Password);

public sealed record CoachUpdateInput(string DisplayName, bool IsActive);

public sealed record CoachQuery
{
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public string? SearchTerm { get; init; }
    public bool? IsActive { get; init; }

    public CoachQuery Normalize() => this with
    {
        PageNumber = Math.Clamp(PageNumber, 1, PagedRequest.MaximumPageNumber),
        PageSize = Math.Clamp(PageSize, 1, 100),
        SearchTerm = string.IsNullOrWhiteSpace(SearchTerm) ? null : SearchTerm.Trim()
    };
}

public interface ICoachRepository
{
    Task<Coach?> FindAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>Coach administration spans the coach tenant and its Identity account, so it lives in Infrastructure.</summary>
public interface ICoachAdministrationService
{
    Task<Common.Models.PagedResult<CoachResponse>> ListAsync(CoachQuery query, CancellationToken cancellationToken);
    Task<CoachResponse> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<CoachResponse> CreateAsync(CoachCreateInput input, CancellationToken cancellationToken);
    Task<CoachResponse> UpdateAsync(Guid id, CoachUpdateInput input, CancellationToken cancellationToken);

    /// <summary>Every coach with their totals, as CSV; recorded in the audit trail (§51).</summary>
    Task<Exports.ExportFile> ExportAsync(CancellationToken cancellationToken);
}
