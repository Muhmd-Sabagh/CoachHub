using CoachHub.Application.Habits;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Habits;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CoachHub.Infrastructure.Habits;

public sealed class HabitConfiguration : IEntityTypeConfiguration<Habit>
{
    public void Configure(EntityTypeBuilder<Habit> builder)
    {
        builder.ToTable("Habits");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(Habit.MaximumNameLength).IsRequired();
        builder.Property(x => x.Notes).HasMaxLength(Habit.MaximumNotesLength);
        builder.Property(x => x.Unit).HasMaxLength(Habit.MaximumUnitLength);
        builder.Ignore(x => x.IsTracked);
        builder.HasIndex(x => x.ClientId);
        builder.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(x => x.Terms).WithOne().HasForeignKey(x => x.HabitId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class HabitTermsConfiguration : IEntityTypeConfiguration<HabitTerms>
{
    public void Configure(EntityTypeBuilder<HabitTerms> builder)
    {
        builder.ToTable("HabitTerms");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Target).HasPrecision(9, 2);
        builder.Property(x => x.Weekdays).HasConversion<string>().HasMaxLength(100).IsRequired();
        builder.HasIndex(x => new { x.HabitId, x.FromDate }).IsUnique();
    }
}

public sealed class HabitLogConfiguration : IEntityTypeConfiguration<HabitLog>
{
    public void Configure(EntityTypeBuilder<HabitLog> builder)
    {
        builder.ToTable("HabitLogs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Value).HasPrecision(9, 2);
        builder.HasIndex(x => new { x.HabitId, x.Date }).IsUnique();
        builder.HasIndex(x => new { x.ClientId, x.UpdatedAt });
        builder.HasOne<Habit>().WithMany().HasForeignKey(x => x.HabitId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class HabitRepository(CoachHubDbContext dbContext) : IHabitRepository
{
    public async Task<IReadOnlyList<Habit>> ListAsync(Guid clientId, CancellationToken cancellationToken) =>
        await dbContext.Set<Habit>().AsNoTracking().Include(x => x.Terms).Where(x => x.ClientId == clientId).ToArrayAsync(cancellationToken);

    public Task<Habit?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<Habit>().Include(x => x.Terms).SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<IReadOnlyList<HabitLog>> ListLogsAsync(Guid clientId, CancellationToken cancellationToken) =>
        await dbContext.Set<HabitLog>().AsNoTracking().Where(x => x.ClientId == clientId).ToArrayAsync(cancellationToken);

    public Task<HabitLog?> FindLogAsync(Guid habitId, DateOnly date, CancellationToken cancellationToken) =>
        dbContext.Set<HabitLog>().SingleOrDefaultAsync(x => x.HabitId == habitId && x.Date == date, cancellationToken);

    public Task<bool> HasLogsAsync(Guid habitId, CancellationToken cancellationToken) =>
        dbContext.Set<HabitLog>().AnyAsync(x => x.HabitId == habitId, cancellationToken);
}
