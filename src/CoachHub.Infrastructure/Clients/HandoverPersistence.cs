using CoachHub.Application.Clients;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Coaches;
using CoachHub.Infrastructure.Auth.Persistence;
using CoachHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoachHub.Infrastructure.Clients;

public sealed class ClientHandoverConfiguration : IEntityTypeConfiguration<ClientHandover>
{
    public void Configure(EntityTypeBuilder<ClientHandover> builder)
    {
        builder.ToTable("ClientHandovers");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.FromCoachName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.ToCoachName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.ClientName).HasMaxLength(255).IsRequired();
        builder.Property(x => x.Message).HasMaxLength(ClientHandover.MaximumMessageLength);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(30).IsRequired();
        // Accepting, declining and cancelling at the same moment: one of them wins.
        builder.Property<byte[]>("RowVersion").IsRowVersion();
        builder.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Coach>().WithMany().HasForeignKey(x => x.ToCoachId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.ClientId).IsUnique().HasFilter("[ClosedAt] IS NULL");
    }
}

public sealed class HandoverRepository(CoachHubDbContext dbContext, ILookupNormalizer normalizer) : IHandoverRepository
{
    public async Task<HandoverTarget?> FindCoachByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var normalized = normalizer.NormalizeEmail(email);
        return await dbContext.Set<User>().AsNoTracking()
            .Where(user => user.NormalizedEmail == normalized && user.IsActive && user.ClientId == null)
            .Join(dbContext.Set<Coach>().Where(coach => coach.IsActive), user => user.CoachId, coach => coach.Id,
                (user, coach) => new HandoverTarget(coach.Id, coach.DisplayName))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ClientHandover>> ListUnclosedAsync(Guid? clientId, CancellationToken cancellationToken) =>
        await dbContext.Set<ClientHandover>().Where(x => x.ClosedAt == null && (clientId == null || x.ClientId == clientId))
            .OrderBy(x => x.OfferedAt).ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<ClientHandover>> ListForReceiverAsync(Guid toCoachId, CancellationToken cancellationToken) =>
        await dbContext.Set<ClientHandover>().AsNoTracking()
            .Where(x => x.ToCoachId == toCoachId && x.ClosedAt == null && x.Status == HandoverStatus.AwaitingCoach)
            .OrderBy(x => x.OfferedAt).ToArrayAsync(cancellationToken);

    public Task<ClientHandover?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<ClientHandover>().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public void Add(ClientHandover handover) => dbContext.Set<ClientHandover>().Add(handover);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);
}
