using CoachHub.Application.Common.Models;
using CoachHub.Domain.Coaches;
using CoachHub.Domain.CoachPlans;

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
    DateTimeOffset? LastLoginAt,
    bool InvitationPending,
    CoachPlanStatus PlanStatus,
    string? PlanNameEn,
    string? PlanNameAr,
    DateOnly? PlanEndsOn);

/// <summary>
/// Creates a coach (tenant) with their login and emails them an invitation to choose a password (P26). Without a plan
/// the coach works without limits; with a plan and no trial days, they have the days of grace to pay.
/// </summary>
public sealed record CoachCreateInput(string DisplayName, string Email, string? UserName, Guid? PlanId = null, int TrialDays = 0);

public sealed record CoachUpdateInput(string DisplayName, bool IsActive);

public sealed record CoachQuery
{
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public string? SearchTerm { get; init; }
    public bool? IsActive { get; init; }
    public CoachPlanStatus? PlanStatus { get; init; }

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
    /// <summary>Emails the invitation again, while the coach has no password yet.</summary>
    Task<CoachResponse> InviteAsync(Guid id, CancellationToken cancellationToken);
    Task<CoachResponse> UpdateAsync(Guid id, CoachUpdateInput input, CancellationToken cancellationToken);

    /// <summary>Every coach with their totals, as CSV; recorded in the audit trail (§51).</summary>
    Task<Exports.ExportFile> ExportAsync(CancellationToken cancellationToken);
}
