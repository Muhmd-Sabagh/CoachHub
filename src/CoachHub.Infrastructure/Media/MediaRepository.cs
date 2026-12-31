using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Media;
using CoachHub.Domain.Assessments;
using CoachHub.Domain.FitnessTests;
using CoachHub.Domain.Media;
using CoachHub.Domain.Settings;
using CoachHub.Domain.Training;
using CoachHub.Infrastructure.Auth.Persistence;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Media;

public sealed class MediaRepository(CoachHubDbContext dbContext) : IMediaRepository
{
    public async Task<IReadOnlyList<ClientFeature>> OwningFeaturesAsync(Guid id, CancellationToken cancellationToken)
    {
        // Every link counts: the caller refuses the file if any feature holding it is refused.
        var features = new List<ClientFeature>();
        if (await dbContext.Set<CoachHub.Domain.Progress.ProgressPhoto>().AnyAsync(x => x.MediaId == id, cancellationToken))
            features.Add(ClientFeature.Progress);
        if (await dbContext.Set<CoachHub.Domain.Chat.ChatAttachment>().AnyAsync(x => x.MediaId == id, cancellationToken)) features.Add(ClientFeature.Chat);
        if (await dbContext.Set<CoachHub.Domain.ClientFiles.ClientFile>().AnyAsync(x => x.MediaId == id, cancellationToken))
            features.Add(ClientFeature.Files);
        if (await dbContext.Set<FormAnswer>().AnyAsync(x => x.MediaId == id, cancellationToken)) features.Add(ClientFeature.FormsAndCheckIns);
        return features;
    }

    public async Task AddAsync(MediaAsset media, CancellationToken cancellationToken)
    {
        dbContext.Set<MediaAsset>().Add(media);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task<MediaAsset?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        return dbContext.Set<MediaAsset>().SingleOrDefaultAsync(
            media => media.Id == id,
            cancellationToken);
    }

    public async Task DeleteAsync(MediaAsset media, CancellationToken cancellationToken)
    {
        if (await dbContext.Set<FormAnswer>()
                .AnyAsync(answer => answer.MediaId == media.Id, cancellationToken))
        {
            throw new ConflictException(
                "Media referenced by a submitted assessment cannot be deleted.");
        }
        // Brands and profile pictures are checked across tenants: the reference may be anyone's.
        if (await dbContext.Set<Brand>().IgnoreQueryFilters().AnyAsync(brand =>
                brand.LogoMediaId == media.Id || brand.FaviconMediaId == media.Id || brand.DefaultAvatarMediaId == media.Id,
                cancellationToken) ||
            await dbContext.Set<User>().AnyAsync(user => user.AvatarMediaId == media.Id, cancellationToken))
        {
            throw new ConflictException("Media used as a brand image or profile picture cannot be deleted here.");
        }
        // Videos of exercises and tests (P20), also across tenants: standalone reads that return only a yes or no.
        if (await dbContext.Set<Exercise>().IgnoreQueryFilters().AnyAsync(exercise => exercise.VideoMediaId == media.Id, cancellationToken) ||
            await dbContext.Set<ExerciseChange>().IgnoreQueryFilters().AnyAsync(change => change.VideoMediaId == media.Id, cancellationToken) ||
            await dbContext.Set<TestDefinition>().IgnoreQueryFilters().AnyAsync(test => test.VideoMediaId == media.Id, cancellationToken))
        {
            throw new ConflictException("Media used as an exercise or test video cannot be deleted here.");
        }
        dbContext.Set<MediaAsset>().Remove(media);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
