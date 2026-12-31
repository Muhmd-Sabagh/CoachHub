using CoachHub.Domain.Common;

namespace CoachHub.Domain.CoachPlans;

/// <summary>What a coach plan costs and allows. A limit that is null means no limit.</summary>
public sealed record PlanTerms(
    decimal Price,
    Guid CurrencyId,
    int BillingMonths,
    int? MaxActiveClients,
    decimal? StorageGigabytes)
{
    public const int MaximumBillingMonths = 24;
    public const int MaximumClients = 100_000;
    public const decimal MaximumStorageGigabytes = 10_000m;

    /// <summary>Checks the values; a plan may be free, so the price may be zero.</summary>
    public PlanTerms Validated()
    {
        if (Price is < 0 or > Money.Maximum) throw new ArgumentException("Enter a price between 0 and 1000000.", nameof(Price));
        if (!Money.HasCents(Price)) throw new ArgumentException("Enter an amount with at most 2 decimals.", nameof(Price));
        if (CurrencyId == Guid.Empty) throw new ArgumentException("A currency is required.", nameof(CurrencyId));
        if (BillingMonths is < 1 or > MaximumBillingMonths)
            throw new ArgumentException($"The billing period is 1 to {MaximumBillingMonths} months.", nameof(BillingMonths));
        if (MaxActiveClients is < 1 or > MaximumClients)
            throw new ArgumentException($"The client limit is 1 to {MaximumClients}, or empty for no limit.", nameof(MaxActiveClients));
        if (StorageGigabytes is <= 0 or > MaximumStorageGigabytes || StorageGigabytes is { } size && decimal.Round(size, 2) != size)
            throw new ArgumentException($"The storage limit is 0.01 to {MaximumStorageGigabytes:0} GB, or empty for no limit.", nameof(StorageGigabytes));
        return this;
    }
}

/// <summary>A plan the platform sells to coaches (D8). Changing it changes new sales only: a coach keeps the terms they have.</summary>
public sealed class PlatformPlan : Entity
{
    public const int MaximumNameLength = 100;

    private PlatformPlan() { }

    public string NameEn { get; private set; } = string.Empty;
    public string? NameAr { get; private set; }
    public decimal Price { get; private set; }
    public Guid CurrencyId { get; private set; }
    public int BillingMonths { get; private set; }
    public int? MaxActiveClients { get; private set; }
    public decimal? StorageGigabytes { get; private set; }

    /// <summary>Whether the plan can be given to a coach; coaches who have it keep it.</summary>
    public bool IsActive { get; private set; }

    public PlanTerms Terms => new(Price, CurrencyId, BillingMonths, MaxActiveClients, StorageGigabytes);

    public static PlatformPlan Create(string nameEn, string? nameAr, PlanTerms terms, bool isActive)
    {
        var plan = new PlatformPlan();
        plan.Update(nameEn, nameAr, terms, isActive);
        return plan;
    }

    public void Update(string nameEn, string? nameAr, PlanTerms terms, bool isActive)
    {
        ArgumentNullException.ThrowIfNull(terms);
        if (string.IsNullOrWhiteSpace(nameEn)) throw new ArgumentException("An English name is required.", nameof(nameEn));
        var english = nameEn.Trim();
        var arabic = string.IsNullOrWhiteSpace(nameAr) ? null : nameAr.Trim();
        if (english.Length > MaximumNameLength || arabic?.Length > MaximumNameLength)
            throw new ArgumentException($"A plan name has at most {MaximumNameLength} characters.", nameof(nameEn));
        terms.Validated();
        NameEn = english;
        NameAr = arabic;
        Price = terms.Price;
        CurrencyId = terms.CurrencyId;
        BillingMonths = terms.BillingMonths;
        MaxActiveClients = terms.MaxActiveClients;
        StorageGigabytes = terms.StorageGigabytes;
        IsActive = isActive;
    }
}
