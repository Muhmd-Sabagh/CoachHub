using CoachHub.Domain.Clients;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.Settings;

/// <summary>
/// Platform-wide settings (§49), one row. Secrets such as SMTP credentials stay in configuration;
/// this holds what an Administrator decides in the product.
/// </summary>
public sealed class PlatformSettings : Entity
{
    /// <summary>The single row's identifier.</summary>
    public static readonly Guid SingletonId = new("7f0c2a52-1d5e-4b0a-9c39-5a7b1e2f0001");

    public const int MaximumDurationPresets = 8;

    private readonly List<SubscriptionAccessRule> _accessRules = [];

    private PlatformSettings() { }

    /// <summary>"en" or "ar".</summary>
    public string DefaultLanguage { get; private set; } = "en";

    /// <summary>Whether coach workspace messages may be emailed. Account security emails always are.</summary>
    public bool EmailNotificationsEnabled { get; private set; } = true;

    /// <summary>Whether coach workspace messages may be sent by WhatsApp.</summary>
    public bool WhatsAppNotificationsEnabled { get; private set; } = true;

    /// <summary>The display name on platform emails; null uses the platform brand name.</summary>
    public string? EmailSenderName { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>The subscription lengths offered as quick choices (§47), as "1,3,6,12".</summary>
    public string DurationPresetList { get; private set; } = string.Join(',', SubscriptionAccessDefaults.DurationPresets);

    /// <summary>
    /// Days after an invoice's due date when its unpaid subscription is suspended automatically (P22); null (the
    /// default) never suspends. Paying or voiding the invoice resumes it.
    /// </summary>
    public int? OverdueSuspensionDays { get; private set; }

    public const int MaximumOverdueSuspensionDays = 90;

    /// <summary>The Administrator's access rules (§57), the starting point of every coach's (P29); cells without a rule use <see cref="SubscriptionAccessDefaults"/>.</summary>
    public IReadOnlyCollection<SubscriptionAccessRule> AccessRules => _accessRules;

    public IReadOnlyList<int> DurationPresets => DurationPresetList.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();

    /// <summary>A feature's access for a subscription status: full when active, otherwise the rule or its default.</summary>
    public FeatureAccess AccessFor(SubscriptionStatus status, ClientFeature feature) =>
        status == SubscriptionStatus.Active
            ? FeatureAccess.Full
            : _accessRules.FirstOrDefault(x => x.Status == status && x.Feature == feature)?.Access ?? SubscriptionAccessDefaults.For(status, feature);

    /// <summary>Sets the duration presets and the access rules; cells left out return to their default.</summary>
    public void SetSubscriptionRules(
        IReadOnlyCollection<int> durationPresets,
        IReadOnlyCollection<(SubscriptionStatus Status, ClientFeature Feature, FeatureAccess Access)> rules,
        DateTimeOffset now)
    {
        DurationPresetList = PresetList(durationPresets);
        ValidateRules(rules);
        _accessRules.RemoveAll(existing => !rules.Any(x => x.Status == existing.Status && x.Feature == existing.Feature));
        foreach (var rule in rules)
        {
            var existing = _accessRules.FirstOrDefault(x => x.Status == rule.Status && x.Feature == rule.Feature);
            if (existing is null || existing.Access != rule.Access)
            {
                if (existing is not null) _accessRules.Remove(existing);
                _accessRules.Add(SubscriptionAccessRule.Create(Id, rule.Status, rule.Feature, rule.Access));
            }
        }
        UpdatedAt = now;
    }

    /// <summary>Turns automatic suspension for overdue invoices on (days after the due date, 0–90) or off (null).</summary>
    public void SetOverdueSuspension(int? days, DateTimeOffset now)
    {
        OverdueSuspensionDays = ValidOverdueDays(days);
        UpdatedAt = now;
    }

    // Shared with a coach's own rules (CoachClientRules).
    internal static string PresetList(IReadOnlyCollection<int> durationPresets)
    {
        ArgumentNullException.ThrowIfNull(durationPresets);
        if (durationPresets.Count is 0 or > MaximumDurationPresets)
            throw new ArgumentException($"Offer between 1 and {MaximumDurationPresets} durations.", nameof(durationPresets));
        if (durationPresets.Any(x => x is < 1 or > 120) || durationPresets.Distinct().Count() != durationPresets.Count)
            throw new ArgumentException("Durations are distinct numbers of months from 1 to 120.", nameof(durationPresets));
        return string.Join(',', durationPresets.Order());
    }

    internal static void ValidateRules(IReadOnlyCollection<(SubscriptionStatus Status, ClientFeature Feature, FeatureAccess Access)> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        foreach (var rule in rules)
        {
            if (!SubscriptionAccessDefaults.RestrictableStatuses.Contains(rule.Status))
                throw new ArgumentException("Rules apply to expired, suspended, pending or missing subscriptions.", nameof(rules));
            if (!Enum.IsDefined(rule.Feature) || !Enum.IsDefined(rule.Access)) throw new ArgumentException("Unknown feature or access.", nameof(rules));
        }
        if (rules.Select(x => (x.Status, x.Feature)).Distinct().Count() != rules.Count)
            throw new ArgumentException("Each status and feature has one rule.", nameof(rules));
    }

    internal static int? ValidOverdueDays(int? days) => days is < 0 or > MaximumOverdueSuspensionDays
        ? throw new ArgumentException($"Use 0 to {MaximumOverdueSuspensionDays} days, or leave it empty to turn it off.", nameof(days))
        : days;

    public static PlatformSettings CreateDefault(DateTimeOffset now) => new() { Id = SingletonId, UpdatedAt = now };

    public void Update(
        string defaultLanguage,
        bool emailNotificationsEnabled,
        bool whatsAppNotificationsEnabled,
        string? emailSenderName,
        DateTimeOffset now)
    {
        var language = defaultLanguage?.Trim().ToLowerInvariant();
        if (language is not ("en" or "ar")) throw new ArgumentException("Choose English (en) or Arabic (ar).", nameof(defaultLanguage));
        var sender = string.IsNullOrWhiteSpace(emailSenderName) ? null : emailSenderName.Trim();
        if (sender is { Length: > 100 } || sender?.IndexOfAny(['<', '>', '"', '\r', '\n']) >= 0)
            throw new ArgumentException("Use a plain name of at most 100 characters.", nameof(emailSenderName));

        DefaultLanguage = language;
        EmailNotificationsEnabled = emailNotificationsEnabled;
        WhatsAppNotificationsEnabled = whatsAppNotificationsEnabled;
        EmailSenderName = sender;
        UpdatedAt = now;
    }
}
