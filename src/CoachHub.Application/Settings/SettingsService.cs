using CoachHub.Application.Coaches;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Tenancy;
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

    /// <summary>Duration presets and access rules (§47, §57); coaches read them, the Administrator sets them.</summary>
    public async Task<SubscriptionSettingsResponse> GetSubscriptionsAsync(CancellationToken cancellationToken) =>
        MapSubscriptions(await PlatformAsync(cancellationToken));

    /// <summary>Saves the presets and rules; a rule equal to its default is not stored, so later defaults still apply.</summary>
    public async Task<SubscriptionSettingsResponse> UpdateSubscriptionsAsync(SubscriptionSettingsInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var stored = await settings.FindPlatformAsync(cancellationToken);
        var target = stored ?? PlatformSettings.CreateDefault(timeProvider.GetUtcNow());
        var rules = (input.Rules ?? []).Select(x => (x.Status, x.Feature, x.Access)).ToArray();
        if (rules.Select(x => (x.Status, x.Feature)).Distinct().Count() != rules.Length)
            throw new ValidationException(new Dictionary<string, string[]> { ["rules"] = ["Each status and feature has one rule."] });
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

    /// <summary>A coach reads their own defaults; an Administrator names the coach.</summary>
    public async Task<CoachSettingsResponse> GetCoachAsync(Guid? coachId, CancellationToken cancellationToken)
    {
        var owner = await ownership.ForNewRecordAsync(coachId, cancellationToken);
        var stored = await settings.FindCoachAsync(owner, cancellationToken);
        return Map(stored ?? CoachSettings.CreateDefault(owner, timeProvider.GetUtcNow()), stored is not null);
    }

    /// <summary>The defaults in force for a coach, for the calculation engines (P7, P8, P12).</summary>
    public async Task<CoachSettings> CoachAsync(Guid coachId, CancellationToken cancellationToken) =>
        await settings.FindCoachAsync(coachId, cancellationToken) ?? CoachSettings.CreateDefault(coachId, timeProvider.GetUtcNow());

    public async Task<CoachSettingsResponse> UpdateCoachAsync(Guid? coachId, CoachSettingsInput input, CancellationToken cancellationToken)
    {
        var owner = await ownership.ForNewRecordAsync(coachId, cancellationToken);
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
