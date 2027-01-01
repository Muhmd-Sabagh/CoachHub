using CoachHub.Application.Common.Models;
using CoachHub.Application.GroupMessages;
using CoachHub.Domain.Chat;
using CoachHub.Domain.Clients;
using CoachHub.Domain.GroupMessages;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoachHub.Infrastructure.GroupMessages;

public sealed class GroupMessageConfiguration : IEntityTypeConfiguration<GroupMessage>
{
    public void Configure(EntityTypeBuilder<GroupMessage> builder)
    {
        builder.ToTable("GroupMessages");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Text).HasMaxLength(GroupMessage.MaximumTextLength).IsRequired();
        builder.HasIndex(x => new { x.CoachId, x.CreatedAt });
        builder.HasMany(x => x.Recipients).WithOne().HasForeignKey(x => x.GroupMessageId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class GroupMessageRecipientConfiguration : IEntityTypeConfiguration<GroupMessageRecipient>
{
    public void Configure(EntityTypeBuilder<GroupMessageRecipient> builder)
    {
        builder.ToTable("GroupMessageRecipients");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10).IsRequired();
        // Two processes reaching the same client: one of them sends the message.
        builder.Property<byte[]>("RowVersion").IsRowVersion();
        builder.HasIndex(x => new { x.GroupMessageId, x.ClientId }).IsUnique();
        builder.HasIndex(x => x.Status).HasFilter("[Status] = 'Pending'");
        builder.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class GroupMessageRepository(CoachHubDbContext dbContext) : IGroupMessageRepository
{
    /// <summary>One pass sends at most this many; the rest follow in the next.</summary>
    private const int MessagesPerPass = 500;

    public async Task<PagedResult<GroupMessageResponse>> ListAsync(PagedRequest request, CancellationToken cancellationToken)
    {
        var messages = dbContext.Set<GroupMessage>().AsNoTracking().SeekCoach(dbContext);
        var total = await messages.LongCountAsync(cancellationToken);
        var page = await messages.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((request.PageNumber - 1) * request.PageSize).Take(request.PageSize)
            .Select(x => new GroupMessageResponse(x.Id, x.Text, x.CreatedAt,
                x.Recipients.Count(),
                x.Recipients.Count(r => r.Status == GroupMessageStatus.Sent),
                x.Recipients.Count(r => r.Status == GroupMessageStatus.NotSent),
                x.Recipients.Count(r => dbContext.Set<ChatMessage>().Any(m => m.Id == r.ChatMessageId && m.ReadAt != null))))
            .ToArrayAsync(cancellationToken);
        return new PagedResult<GroupMessageResponse>(page, request.PageNumber, request.PageSize, total);
    }

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<GroupMessage>().AnyAsync(x => x.Id == id, cancellationToken);

    public async Task<IReadOnlyList<GroupMessageRecipientResponse>> ListRecipientsAsync(Guid id, CancellationToken cancellationToken) =>
        await dbContext.Set<GroupMessageRecipient>().AsNoTracking().Where(x => x.GroupMessageId == id)
            .Join(dbContext.Set<Client>(), x => x.ClientId, client => client.Id, (x, client) => new { Recipient = x, client.Name })
            .OrderBy(x => x.Name).ThenBy(x => x.Recipient.ClientId)
            .Select(x => new GroupMessageRecipientResponse(x.Recipient.ClientId, x.Name, x.Recipient.Status,
                dbContext.Set<ChatMessage>().Where(m => m.Id == x.Recipient.ChatMessageId).Select(m => m.ReadAt).FirstOrDefault()))
            .ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<GroupMessageClient>> ActiveClientsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await dbContext.Set<Client>().Where(x => ids.Contains(x.Id) && x.IsActive)
            .Select(x => new GroupMessageClient(x.Id, x.Name)).ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<WaitingGroupMessage>> ListWaitingAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<GroupMessageRecipient>().Where(x => x.Status == GroupMessageStatus.Pending)
            .Join(dbContext.Set<GroupMessage>(), x => x.GroupMessageId, message => message.Id, (x, message) => new { x.Id, x.CoachId, message.CreatedAt })
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Take(MessagesPerPass)
            .Select(x => new WaitingGroupMessage(x.Id, x.CoachId)).ToArrayAsync(cancellationToken);

    public async Task<(GroupMessageRecipient Recipient, string Text, DateTimeOffset CreatedAt)?> FindRecipientAsync(Guid id, CancellationToken cancellationToken)
    {
        var found = await dbContext.Set<GroupMessageRecipient>().Where(x => x.Id == id)
            .Join(dbContext.Set<GroupMessage>(), x => x.GroupMessageId, message => message.Id, (x, message) => new { Recipient = x, message.Text, message.CreatedAt })
            .SingleOrDefaultAsync(cancellationToken);
        return found is null ? null : (found.Recipient, found.Text, found.CreatedAt);
    }

    public void Add(GroupMessage message) => dbContext.Add(message);
    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);
}

/// <summary>Holds at most one wake-up: a pass takes everything that waits.</summary>
public sealed class GroupMessageSignal : IGroupMessageSignal, IDisposable
{
    private readonly SemaphoreSlim _waiting = new(0, 1);

    public void Wake()
    {
        try { _waiting.Release(); }
        catch (SemaphoreFullException) { /* A wake-up is waiting already. */ }
    }

    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => _waiting.WaitAsync(timeout, cancellationToken);

    public void Dispose() => _waiting.Dispose();
}

/// <summary>
/// Sends waiting group messages (P33): at once when a coach writes one, and every minute for what a restart or a
/// conflict left behind. One process at a time (<see cref="WorkerPass"/>).
/// </summary>
public sealed class GroupMessageWorker(IServiceScopeFactory scopes, GroupMessageSignal signal, ILogger<GroupMessageWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await WorkerPass.RunAsync(scopes, nameof(GroupMessageWorker), logger,
                    (services, token) => services.GetRequiredService<GroupMessageSender>().RunAsync(token), stoppingToken);
            }
            // A timeout inside the pass also surfaces as a cancellation; letting it out would stop the whole API.
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogError(ex, "Group messages pass failed."); }
            await signal.WaitAsync(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
