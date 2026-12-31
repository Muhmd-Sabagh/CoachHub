using CoachHub.Domain.Clients;
using CoachHub.Domain.Settings;

namespace CoachHub.Domain.Tests.Settings;

public sealed class CoachClientRulesTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 9, 0, 0, TimeSpan.Zero);

    private static PlatformSettings Platform(FeatureAccess chat, int? days = 7, params int[] presets)
    {
        var settings = PlatformSettings.CreateDefault(Now);
        settings.SetSubscriptionRules(presets.Length == 0 ? [1, 3] : presets, [(SubscriptionStatus.Expired, ClientFeature.Chat, chat)], Now);
        settings.SetOverdueSuspension(days, Now);
        return settings;
    }

    [Fact]
    public void A_coach_keeps_only_what_differs_and_follows_the_rest()
    {
        var own = CoachClientRules.Create(Guid.NewGuid(), Now);
        own.Set(Platform(FeatureAccess.ReadOnly), [3, 1],
            [(SubscriptionStatus.Expired, ClientFeature.Chat, FeatureAccess.ReadOnly), (SubscriptionStatus.Expired, ClientFeature.Files, FeatureAccess.Blocked)], 7, Now);
        Assert.Equal(ClientFeature.Files, Assert.Single(own.AccessRules).Feature);
        Assert.False(own.IsEmpty);

        // The Administrator changes everything: only the coach's own cell stays.
        var rules = new ClientRules(Platform(FeatureAccess.Blocked, 20, 6), own);
        Assert.Equal((FeatureAccess.Blocked, FeatureAccess.Blocked), (rules.AccessFor(SubscriptionStatus.Expired, ClientFeature.Chat), rules.AccessFor(SubscriptionStatus.Expired, ClientFeature.Files)));
        Assert.Equal((20, 6), (rules.OverdueSuspensionDays, Assert.Single(rules.DurationPresets)));
        Assert.Equal(FeatureAccess.Full, rules.AccessFor(SubscriptionStatus.Active, ClientFeature.Files));
    }

    [Fact]
    public void Never_suspending_is_a_choice_of_its_own()
    {
        var own = CoachClientRules.Create(Guid.NewGuid(), Now);
        own.Set(Platform(FeatureAccess.Full), [1, 3], [], null, Now);
        Assert.Null(new ClientRules(Platform(FeatureAccess.Full, 20), own).OverdueSuspensionDays);
        own.Set(Platform(FeatureAccess.Full), [1, 3], [], 7, Now);
        Assert.True(own.IsEmpty);
    }

    [Fact]
    public void Invalid_rules_are_refused()
    {
        var own = CoachClientRules.Create(Guid.NewGuid(), Now);
        Assert.Throws<ArgumentException>(() => own.Set(Platform(FeatureAccess.Full), [], [], null, Now));
        Assert.Throws<ArgumentException>(() => own.Set(Platform(FeatureAccess.Full), [1], [(SubscriptionStatus.Active, ClientFeature.Chat, FeatureAccess.Blocked)], null, Now));
    }
}
