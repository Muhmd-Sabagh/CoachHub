using CoachHub.Application.Coaches;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Tenancy;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Progress;
using CoachHub.Domain.Settings;

namespace CoachHub.Application.Settings;

/// <summary>Platform settings (Administrator) and each coach's calculation defaults (§49).</summary>
public sealed class SettingsService(
    ISettingsRepository settings,
    BrandingService branding,
    ICoachRepository coaches,
    CoachOwnership ownership,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    /// <summary>What every signed-in screen needs: brand name, coach name and language.</summary>
    public async Task<WorkspaceSettingsResponse> GetWorkspaceAsync(CancellationToken cancellationToken)
    {
        var platform = await PlatformAsync(cancellationToken);
        var brand = await branding.EffectiveAsync(currentUser.CoachId, cancellationToken);
        var coach = currentUser.CoachId is { } coachId ? await coaches.FindAsync(coachId, cancellationToken) : null;
        return new(brand.BrandName, coach?.DisplayName, platform.DefaultLanguage);
    }

    public async Task<PlatformSettingsResponse> GetPlatformAsync(CancellationToken cancellationToken)
    {
        var stored = await settings.FindPlatformAsync(cancellationToken);
        return Map(stored ?? PlatformSettings.CreateDefault(timeProvider.GetUtcNow()), stored is not null);
    }

    /// <summary>The platform settings in force; defaults until an Administrator saves them.</summary>
    public async Task<PlatformSettings> PlatformAsync(CancellationToken cancellationToken) =>
        await settings.FindPlatformAsync(cancellationToken) ?? PlatformSettings.CreateDefault(timeProvider.GetUtcNow());

    public async Task<PlatformSettingsResponse> UpdatePlatformAsync(PlatformSettingsInput input, CancellationToken cancellationToken)
    {
        var stored = await settings.FindPlatformAsync(cancellationToken);
        var target = stored ?? PlatformSettings.CreateDefault(timeProvider.GetUtcNow());
        DomainValidation.Run(() => target.Update(
            input.DefaultLanguage, input.EmailNotificationsEnabled, input.WhatsAppNotificationsEnabled,
            input.EmailSenderName, timeProvider.GetUtcNow()), "settings");
        if (stored is null) settings.Add(target);
        await settings.SaveChangesAsync(cancellationToken);
        return Map(target, true);
    }

    /// <summary>The rules in force for a coach's clients (P29): the coach's own over the Administrator's default.</summary>
    public async Task<ClientRules> ClientRulesAsync(Guid coachId, CancellationToken cancellationToken) =>
        new(await PlatformAsync(cancellationToken), await settings.FindClientRulesAsync(coachId, cancellationToken));

    /// <summary>
    /// Duration presets and access rules (§47, §57): the Administrator's are the default for every coach, and a coach
    /// sees and sets their own (P29).
    /// </summary>
    public async Task<SubscriptionSettingsResponse> GetSubscriptionsAsync(CancellationToken cancellationToken) =>
        IsPlatform
            ? MapSubscriptions(await PlatformAsync(cancellationToken))
            : MapSubscriptions(await ClientRulesAsync(ownership.ForNewRecord(), cancellationToken));

    /// <summary>The coach follows the Administrator's default again.</summary>
    public async Task<SubscriptionSettingsResponse> ResetClientRulesAsync(CancellationToken cancellationToken)
    {
        var rules = await ClientRulesAsync(ownership.ForNewRecord(), cancellationToken);
        if (rules.Own is not null)
        {
            settings.Remove(rules.Own);
            await settings.SaveChangesAsync(cancellationToken);
        }
        return MapSubscriptions(rules with { Own = null });
    }

    private bool IsPlatform => currentUser.Scope == TenantScope.Platform;

    private async Task<SubscriptionSettingsResponse> UpdateClientRulesAsync(
        SubscriptionSettingsInput input, (SubscriptionStatus Status, ClientFeature Feature, FeatureAccess Access)[] rules, CancellationToken cancellationToken)
    {
        var coachId = ownership.ForNewRecord();
        var current = await ClientRulesAsync(coachId, cancellationToken);
        var own = current.Own ?? CoachClientRules.Create(coachId, timeProvider.GetUtcNow());
        DomainValidation.Run(() => own.Set(
            current.Default, input.DurationPresets ?? [], rules, input.OverdueSuspensionDays, timeProvider.GetUtcNow()), "rules");
        if (own.IsEmpty)
        {
            if (current.Own is not null) settings.Remove(own);
        }
        else if (current.Own is null) settings.Add(own);
        await settings.SaveChangesAsync(cancellationToken);
        return MapSubscriptions(current with { Own = own });
    }

    /// <summary>Saves the presets and rules; a rule equal to its default is not stored, so later defaults still apply.</summary>
    public async Task<SubscriptionSettingsResponse> UpdateSubscriptionsAsync(SubscriptionSettingsInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var rules = (input.Rules ?? []).Select(x => (x.Status, x.Feature, x.Access)).ToArray();
        if (rules.Select(x => (x.Status, x.Feature)).Distinct().Count() != rules.Length)
            throw new ValidationException(new Dictionary<string, string[]> { ["rules"] = ["Each status and feature has one rule."] });
        if (!IsPlatform) return await UpdateClientRulesAsync(input, rules, cancellationToken);
        var stored = await settings.FindPlatformAsync(cancellationToken);
        var target = stored ?? PlatformSettings.CreateDefault(timeProvider.GetUtcNow());
        DomainValidation.Run(() => target.SetSubscriptionRules(input.DurationPresets ?? [],
            rules.Where(x => SubscriptionAccessDefaults.RestrictableStatuses.Contains(x.Status) ? x.Access != SubscriptionAccessDefaults.For(x.Status, x.Feature) : true).ToArray(),
            timeProvider.GetUtcNow()), "rules");
        DomainValidation.Run(() => target.SetOverdueSuspension(input.OverdueSuspensionDays, timeProvider.GetUtcNow()), "overdueSuspensionDays");
        if (stored is null) settings.Add(target);
        await settings.SaveChangesAsync(cancellationToken);
        return MapSubscriptions(target);
    }

    private static SubscriptionSettingsResponse MapSubscriptions(PlatformSettings platform) => new(
        platform.DurationPresets,
        SubscriptionAccessDefaults.RestrictableStatuses
            .SelectMany(status => Enum.GetValues<ClientFeature>().Select(feature => new SubscriptionAccessRuleItem(status, feature,
                platform.AccessFor(status, feature), !platform.AccessRules.Any(x => x.Status == status && x.Feature == feature))))
            .ToArray(),
        platform.OverdueSuspensionDays);

    private static SubscriptionSettingsResponse MapSubscriptions(ClientRules rules) => new(
        rules.DurationPresets,
        SubscriptionAccessDefaults.RestrictableStatuses
            .SelectMany(status => Enum.GetValues<ClientFeature>().Select(feature => new SubscriptionAccessRuleItem(status, feature,
                rules.AccessFor(status, feature), rules.OwnRule(status, feature) is null)))
            .ToArray(),
        rules.OverdueSuspensionDays,
        rules.Own is { IsEmpty: false });

    /// <summary>A coach reads their own defaults.</summary>
    public async Task<CoachSettingsResponse> GetCoachAsync(CancellationToken cancellationToken)
    {
        var owner = ownership.ForNewRecord();
        var stored = await settings.FindCoachAsync(owner, cancellationToken);
        return Map(stored ?? CoachSettings.CreateDefault(owner, timeProvider.GetUtcNow()), stored is not null);
    }

    /// <summary>The defaults in force for a coach, for the calculation engines (P7, P8, P12).</summary>
    public async Task<CoachSettings> CoachAsync(Guid coachId, CancellationToken cancellationToken) =>
        await settings.FindCoachAsync(coachId, cancellationToken) ?? CoachSettings.CreateDefault(coachId, timeProvider.GetUtcNow());

    public async Task<CoachSettingsResponse> UpdateCoachAsync(CoachSettingsInput input, CancellationToken cancellationToken)
    {
        var owner = ownership.ForNewRecord();
        var stored = await settings.FindCoachAsync(owner, cancellationToken);
        var target = stored ?? CoachSettings.CreateDefault(owner, timeProvider.GetUtcNow());
        if (input.ActivityFactors is null || input.AdherenceWeights is null)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["settings"] = ["Activity factors and adherence weights are required."]
            });
        DomainValidation.Run(() => target.Update(
            input.ActivityFactors, input.DeficitPercent, input.SurplusPercent, input.ProteinGramsPerKg,
            input.FatGramsPerKg, input.DefaultMacroMode, input.AdherenceWeights, input.ReplacementRule,
            timeProvider.GetUtcNow()), "settings");
        DomainValidation.Run(() => target.UpdateTraining(
            input.OneRepMaxFormula, input.SecondaryMuscleWeight, timeProvider.GetUtcNow()), "settings");
        DomainValidation.Run(() => target.UpdateDefaultTargets(
            input.DefaultTargets ?? LifestyleTargetValues.None, timeProvider.GetUtcNow()), "defaultTargets");
        DomainValidation.Run(() => target.UpdateAttention(
            input.EndingSoonDays ?? target.EndingSoonDays, input.QuietDays ?? target.QuietDays, timeProvider.GetUtcNow()), "attention");
        if (stored is null) settings.Add(target);
        await settings.SaveChangesAsync(cancellationToken);
        return Map(target, true);
    }

    private static PlatformSettingsResponse Map(PlatformSettings value, bool saved) => new(
        value.DefaultLanguage, value.EmailNotificationsEnabled, value.WhatsAppNotificationsEnabled,
        value.EmailSenderName, saved ? value.UpdatedAt : null);

    private static CoachSettingsResponse Map(CoachSettings value, bool saved) => new(
        value.CoachId, saved, value.Factors, value.DeficitPercent, value.SurplusPercent, value.ProteinGramsPerKg,
        value.FatGramsPerKg, value.DefaultMacroMode, value.Weights, value.ReplacementRule, saved ? value.UpdatedAt : null,
        value.OneRepMaxFormula, value.SecondaryMuscleWeight, value.DefaultTargets,
        value.EndingSoonDays, value.QuietDays);
}
