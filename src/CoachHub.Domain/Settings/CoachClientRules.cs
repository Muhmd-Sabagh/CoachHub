using CoachHub.Domain.Clients;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.Settings;

/// <summary>
/// A coach's own rules for their clients (P29, D8): what a client may open without a running subscription, automatic
/// suspension for overdue invoices, and the usual subscription lengths. Only what differs from the Administrator's
/// default is stored, so everything else keeps following it. A coach without a row uses the default.
/// </summary>
public sealed class CoachClientRules : Entity, ITenantOwned
{
    private readonly List<CoachAccessRule> _accessRules = [];

    private CoachClientRules() { }

    public Guid CoachId { get; private set; }

    /// <summary>The coach's own subscription lengths, as "1,3,6,12"; null follows the default.</summary>
    public string? DurationPresetList { get; private set; }

    /// <summary>Whether <see cref="OverdueSuspensionDays"/> is the coach's own choice, because null means "never".</summary>
    public bool HasOwnOverdueSuspension { get; private set; }
    public int? OverdueSuspensionDays { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public IReadOnlyCollection<CoachAccessRule> AccessRules => _accessRules;

    /// <summary>Whether nothing differs from the default, so the row says nothing.</summary>
    public bool IsEmpty => DurationPresetList is null && !HasOwnOverdueSuspension && _accessRules.Count == 0;

    public static CoachClientRules Create(Guid coachId, DateTimeOffset now) => new() { CoachId = TenantKey.Required(coachId), UpdatedAt = now };

    /// <summary>Keeps what differs from the Administrator's settings; cells left out follow them.</summary>
    public void Set(
        PlatformSettings defaults,
        IReadOnlyCollection<int> durationPresets,
        IReadOnlyCollection<(SubscriptionStatus Status, ClientFeature Feature, FeatureAccess Access)> rules,
        int? overdueSuspensionDays,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        var presets = PlatformSettings.PresetList(durationPresets);
        PlatformSettings.ValidateRules(rules);
        var days = PlatformSettings.ValidOverdueDays(overdueSuspensionDays);

        DurationPresetList = presets == defaults.DurationPresetList ? null : presets;
        HasOwnOverdueSuspension = days != defaults.OverdueSuspensionDays;
        OverdueSuspensionDays = HasOwnOverdueSuspension ? days : null;
        var own = rules.Where(x => x.Access != defaults.AccessFor(x.Status, x.Feature)).ToArray();
        _accessRules.RemoveAll(existing => !own.Contains((existing.Status, existing.Feature, existing.Access)));
        foreach (var rule in own.Where(x => !_accessRules.Any(existing => (existing.Status, existing.Feature) == (x.Status, x.Feature))))
            _accessRules.Add(CoachAccessRule.Create(Id, rule.Status, rule.Feature, rule.Access));
        UpdatedAt = now;
    }
}

/// <summary>One cell a coach set differently from the Administrator's default.</summary>
public sealed class CoachAccessRule : Entity
{
    private CoachAccessRule() { }

    public Guid CoachClientRulesId { get; private set; }
    public SubscriptionStatus Status { get; private set; }
    public ClientFeature Feature { get; private set; }
    public FeatureAccess Access { get; private set; }

    internal static CoachAccessRule Create(Guid rulesId, SubscriptionStatus status, ClientFeature feature, FeatureAccess access) =>
        new() { CoachClientRulesId = rulesId, Status = status, Feature = feature, Access = access };
}

/// <summary>The rules in force for a coach's clients: the coach's own over the Administrator's default.</summary>
public sealed record ClientRules(PlatformSettings Default, CoachClientRules? Own)
{
    public IReadOnlyList<int> DurationPresets => Own?.DurationPresetList is { } list ? list.Split(',').Select(int.Parse).ToArray() : Default.DurationPresets;

    public int? OverdueSuspensionDays => Own is { HasOwnOverdueSuspension: true } ? Own.OverdueSuspensionDays : Default.OverdueSuspensionDays;

    public FeatureAccess AccessFor(SubscriptionStatus status, ClientFeature feature) =>
        status == SubscriptionStatus.Active ? FeatureAccess.Full : OwnRule(status, feature)?.Access ?? Default.AccessFor(status, feature);

    public CoachAccessRule? OwnRule(SubscriptionStatus status, ClientFeature feature) =>
        Own?.AccessRules.FirstOrDefault(x => x.Status == status && x.Feature == feature);
}
