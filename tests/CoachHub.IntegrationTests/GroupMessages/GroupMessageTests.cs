using System.Net;
using System.Net.Http.Json;
using CoachHub.Application.Auth;
using CoachHub.Application.Chat;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Dashboards;
using CoachHub.Application.GroupMessages;
using CoachHub.Application.Notifications;
using CoachHub.Domain.Chat;
using CoachHub.Domain.Communications;
using CoachHub.Domain.GroupMessages;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.GroupMessages;

/// <summary>P33 on SQL Server: one message reaches each chosen client once, in their own chat.</summary>
public sealed class GroupMessageTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private const string Api = "/api/v1/group-messages";

    [Fact]
    public async Task Every_chosen_client_gets_their_own_chat_message_at_once()
    {
        var s = await SetUpAsync();
        var (mona, omar, other) = (await AddClientAsync(s, "Mona"), await AddClientAsync(s, "Omar"), await AddClientAsync(s, "Other"));
        var portal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, mona.Id)).Http;

        var response = await s.Coach.PostAsJsonAsync(Api, new GroupMessageInput("Hi {name}, the gym is closed on Friday.", [mona.Id, omar.Id, mona.Id]));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        // The background worker wakes up on its own.
        var sent = await DeliveredAsync(s, 2);
        Assert.Equal((2, 2, 0, 0), (sent.ClientCount, sent.SentCount, sent.NotSentCount, sent.ReadCount));

        // An ordinary message from the coach: nothing says that others got it too, and {name} is the client's own.
        var chat = (await portal.GetFromJsonAsync<MyChatResponse>("/api/v1/me/chat"))!.Current;
        var message = Assert.Single(chat.Messages.Items);
        Assert.Equal(("Hi Mona, the gym is closed on Friday.", ChatParticipant.Coach, 1), (message.Text, message.Sender, chat.UnreadCount));
        var inbox = (await portal.GetFromJsonAsync<PagedResult<InboxItem>>("/api/v1/inbox"))!.Items;
        Assert.Equal("/app/chat", Assert.Single(inbox, x => x.Event == NotificationEvent.NewMessage).Link);
        Assert.Null((await s.Coach.GetFromJsonAsync<ChatThreadResponse>($"/api/v1/clients/{other.Id}/chat"))!.ConversationId);

        // The coach sees who has read it.
        (await portal.PostAsync("/api/v1/me/chat/read", null)).EnsureSuccessStatusCode();
        Assert.Equal(1, (await ListAsync(s)).Single().ReadCount);
        var recipients = await RecipientsAsync(s, sent.Id);
        Assert.Equal([("Mona", GroupMessageStatus.Sent, true), ("Omar", GroupMessageStatus.Sent, false)], recipients.Select(x => (x.Name, x.Status, x.ReadAt is not null)));

        // The dashboard tells it once, not once per client.
        var recent = (await s.Coach.GetFromJsonAsync<CoachDashboard>("/api/v1/dashboard/coach"))!.RecentActivity;
        Assert.Single(recent, x => x.EntityType == nameof(GroupMessage));
        Assert.DoesNotContain(recent, x => x.EntityType is nameof(ChatMessage) or nameof(Conversation) or nameof(GroupMessageRecipient));
    }

    [Fact]
    public async Task Only_the_coachs_own_active_clients_can_be_chosen()
    {
        var s = await SetUpAsync();
        var stranger = await SetUpAsync();
        var mine = await AddClientAsync(s, "Mine");
        var theirs = await AddClientAsync(stranger, "Theirs");
        var inactive = await AddClientAsync(s, "Inactive");
        (await s.Coach.PutAsJsonAsync($"/api/v1/clients/{inactive.Id}", new ClientUpdateInput("Inactive", null, null, false))).EnsureSuccessStatusCode();

        foreach (var ids in new Guid[][] { [mine.Id, theirs.Id], [mine.Id, inactive.Id], [] })
            Assert.Equal(HttpStatusCode.BadRequest, (await s.Coach.PostAsJsonAsync(Api, new GroupMessageInput("Hi", ids))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Coach.PostAsJsonAsync(Api, new GroupMessageInput(" ", [mine.Id]))).StatusCode);
        Assert.Empty(await ListAsync(s));

        (await s.Coach.PostAsJsonAsync(Api, new GroupMessageInput("Hi", [mine.Id]))).EnsureSuccessStatusCode();
        var sent = await DeliveredAsync(s, 1);
        Assert.Empty(await ListAsync(stranger));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Coach.GetAsync($"{Api}/{sent.Id}/recipients")).StatusCode);
        var portal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, mine.Id)).Http;
        using var admin = factory.CreateAdminClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await portal.GetAsync(Api)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(Api)).StatusCode);
    }

    [Fact]
    public async Task What_could_not_go_out_in_time_is_not_sent_and_nobody_gets_it_twice()
    {
        var s = await SetUpAsync();
        var (left, late, ok) = (await AddClientAsync(s, "Left"), await AddClientAsync(s, "Late"), await AddClientAsync(s, "Ok"));
        // Waiting messages as a restart leaves them: nothing wakes the worker.
        var (toLeft, toLate, toOk) = (await WaitingAsync(s, left.Id, 0), await WaitingAsync(s, late.Id, 25), await WaitingAsync(s, ok.Id, 1));
        (await s.Coach.PutAsJsonAsync($"/api/v1/clients/{left.Id}", new ClientUpdateInput("Left", null, null, false))).EnsureSuccessStatusCode();
        await Task.WhenAll(PassAsync(), PassAsync());
        await PassAsync();

        Assert.Equal(GroupMessageStatus.NotSent, Assert.Single(await RecipientsAsync(s, toLeft)).Status);
        Assert.Equal(GroupMessageStatus.NotSent, Assert.Single(await RecipientsAsync(s, toLate)).Status);
        Assert.Equal(GroupMessageStatus.Sent, Assert.Single(await RecipientsAsync(s, toOk)).Status);
        Assert.Empty((await s.Coach.GetFromJsonAsync<ChatThreadResponse>($"/api/v1/clients/{late.Id}/chat"))!.Messages.Items);
        Assert.Single((await s.Coach.GetFromJsonAsync<ChatThreadResponse>($"/api/v1/clients/{ok.Id}/chat"))!.Messages.Items);
    }

    [Fact]
    public async Task A_client_who_leaves_the_coach_disappears_from_the_record()
    {
        var s = await SetUpAsync();
        var (moves, deleted, stays) = (await AddClientAsync(s, "Moves"), await AddClientAsync(s, "Deleted"), await AddClientAsync(s, "Stays"));
        (await s.Coach.PostAsJsonAsync(Api, new GroupMessageInput("Hi", [moves.Id, deleted.Id, stays.Id]))).EnsureSuccessStatusCode();
        var sent = await DeliveredAsync(s, 3);
        var portal = (await factory.CreateSignedInAccountAsync(AuthRoles.Client, s.CoachId, moves.Id)).Http;
        var to = await factory.CreateSignedInAccountAsync(AuthRoles.Coach, await factory.CreateCoachAsync());
        var response = await s.Coach.PostAsJsonAsync($"/api/v1/clients/{moves.Id}/handover", new HandoverOfferInput(to.Email, null));
        response.EnsureSuccessStatusCode();
        var offer = (await response.Content.ReadFromJsonAsync<HandoverResponse>())!;
        (await portal.PostAsync($"/api/v1/me/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();
        (await to.Http.PostAsync($"/api/v1/handovers/{offer.Id}/accept", null)).EnsureSuccessStatusCode();
        (await s.Coach.DeleteAsync($"/api/v1/clients/{deleted.Id}")).EnsureSuccessStatusCode();

        Assert.Equal("Stays", Assert.Single(await RecipientsAsync(s, sent.Id)).Name);
        Assert.Equal(1, Assert.Single(await ListAsync(s)).ClientCount);
    }

    private sealed record Setup(HttpClient Coach, Guid CoachId);

    private async Task<Setup> SetUpAsync()
    {
        var coachId = await factory.CreateCoachAsync();
        return new((await factory.CreateSignedInAccountAsync(AuthRoles.Coach, coachId)).Http, coachId);
    }

    private static async Task<ClientResponse> AddClientAsync(Setup s, string name)
    {
        var response = await s.Coach.PostAsJsonAsync("/api/v1/clients", new ClientCreateInput(name, null, null, null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ClientResponse>())!;
    }

    private static async Task<IReadOnlyList<GroupMessageResponse>> ListAsync(Setup s) =>
        (await s.Coach.GetFromJsonAsync<PagedResult<GroupMessageResponse>>(Api))!.Items;

    private static async Task<IReadOnlyList<GroupMessageRecipientResponse>> RecipientsAsync(Setup s, Guid id) =>
        (await s.Coach.GetFromJsonAsync<GroupMessageRecipientResponse[]>($"{Api}/{id}/recipients"))!;

    private static async Task<GroupMessageResponse> DeliveredAsync(Setup s, int count)
    {
        // Well under the minute between passes, so this also proves the wake-up.
        for (var i = 0; i < 100; i++)
        {
            if (Assert.Single(await ListAsync(s)) is { } message && message.SentCount == count) return message;
            await Task.Delay(200);
        }
        throw new TimeoutException("The group message was not delivered.");
    }

    private async Task<Guid> WaitingAsync(Setup s, Guid clientId, int hoursAgo)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoachHubDbContext>();
        var message = GroupMessage.Create(s.CoachId, "Hi", [clientId], DateTimeOffset.UtcNow.AddHours(-hoursAgo));
        db.Add(message);
        await db.SaveChangesAsync();
        return message.Id;
    }

    private async Task PassAsync()
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<GroupMessageSender>().RunAsync(CancellationToken.None);
    }
}
