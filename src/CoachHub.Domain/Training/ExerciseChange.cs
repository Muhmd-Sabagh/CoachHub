using CoachHub.Domain.Common;

namespace CoachHub.Domain.Training;

/// <summary>What a coach changed on a default exercise; every other field keeps following the platform's exercise.</summary>
[Flags]
public enum ExerciseFields
{
    None = 0,
    NameEn = 1 << 0,
    NameAr = 1 << 1,
    Category = 1 << 2,
    Media = 1 << 3,
    YouTubeUrl = 1 << 4,
    Video = 1 << 5,
    IsActive = 1 << 6,
    Difficulty = 1 << 7,
    PrimaryMuscle = 1 << 8,
    SecondaryMuscles = 1 << 9,
    Equipment = 1 << 10,
    InstructionsEn = 1 << 11,
    InstructionsAr = 1 << 12,
    CoachingCuesEn = 1 << 13,
    CoachingCuesAr = 1 << 14,
    CommonMistakesEn = 1 << 15,
    CommonMistakesAr = 1 << 16
}

/// <summary>
/// A coach's version of a default exercise (D8, P28): one row per coach and exercise that holds only the changed
/// fields. The exercise keeps its id, so plans, workouts and records point at one exercise whoever reads it.
/// <see cref="Changed"/> tells an emptied field from an unchanged one; a changed list is stored whole.
/// </summary>
public sealed class ExerciseChange : Entity, ITenantOwned
{
    private readonly List<ExerciseChangeMuscle> _secondaryMuscles = [];
    private readonly List<ExerciseChangeEquipment> _equipment = [];

    private ExerciseChange() { }

    public Guid CoachId { get; private set; }
    public Guid ExerciseId { get; private set; }
    public ExerciseFields Changed { get; private set; }
    public string? NameEn { get; private set; }
    public string? NameAr { get; private set; }
    public Guid? ExerciseCategoryId { get; private set; }
    public Guid? MediaId { get; private set; }
    public string? YouTubeUrl { get; private set; }
    /// <summary>The coach's own video, in the coach's library.</summary>
    public Guid? VideoMediaId { get; private set; }
    public bool? IsActive { get; private set; }
    public ExerciseDifficulty? Difficulty { get; private set; }
    public Guid? PrimaryMuscleGroupId { get; private set; }
    public string? InstructionsEn { get; private set; }
    public string? InstructionsAr { get; private set; }
    public string? CoachingCuesEn { get; private set; }
    public string? CoachingCuesAr { get; private set; }
    public string? CommonMistakesEn { get; private set; }
    public string? CommonMistakesAr { get; private set; }
    public IReadOnlyCollection<ExerciseChangeMuscle> SecondaryMuscles => _secondaryMuscles;
    public IReadOnlyCollection<ExerciseChangeEquipment> Equipment => _equipment;

    internal static ExerciseChange Create(Guid coachId, Guid exerciseId) =>
        new() { CoachId = TenantKey.Required(coachId), ExerciseId = exerciseId };

    /// <summary>Keeps the fields where the wanted exercise differs from the default one, and forgets the rest.</summary>
    internal void Record(Exercise original, Exercise wanted)
    {
        Changed = ExerciseFields.None;
        NameEn = Keep(ExerciseFields.NameEn, original.NameEn, wanted.NameEn);
        NameAr = Keep(ExerciseFields.NameAr, original.NameAr, wanted.NameAr);
        ExerciseCategoryId = Keep<Guid?>(ExerciseFields.Category, original.ExerciseCategoryId, wanted.ExerciseCategoryId);
        MediaId = Keep(ExerciseFields.Media, original.MediaId, wanted.MediaId);
        YouTubeUrl = Keep(ExerciseFields.YouTubeUrl, original.YouTubeUrl, wanted.YouTubeUrl);
        VideoMediaId = Keep(ExerciseFields.Video, original.VideoMediaId, wanted.VideoMediaId);
        IsActive = Keep<bool?>(ExerciseFields.IsActive, original.IsActive, wanted.IsActive);
        Difficulty = Keep(ExerciseFields.Difficulty, original.Difficulty, wanted.Difficulty);
        PrimaryMuscleGroupId = Keep(ExerciseFields.PrimaryMuscle, original.PrimaryMuscleGroupId, wanted.PrimaryMuscleGroupId);
        InstructionsEn = Keep(ExerciseFields.InstructionsEn, original.InstructionsEn, wanted.InstructionsEn);
        InstructionsAr = Keep(ExerciseFields.InstructionsAr, original.InstructionsAr, wanted.InstructionsAr);
        CoachingCuesEn = Keep(ExerciseFields.CoachingCuesEn, original.CoachingCuesEn, wanted.CoachingCuesEn);
        CoachingCuesAr = Keep(ExerciseFields.CoachingCuesAr, original.CoachingCuesAr, wanted.CoachingCuesAr);
        CommonMistakesEn = Keep(ExerciseFields.CommonMistakesEn, original.CommonMistakesEn, wanted.CommonMistakesEn);
        CommonMistakesAr = Keep(ExerciseFields.CommonMistakesAr, original.CommonMistakesAr, wanted.CommonMistakesAr);

        // The default list can hold the coach's primary muscle; leaving it out is not a change of the list.
        var muscles = KeepList(ExerciseFields.SecondaryMuscles,
            original.SecondaryMuscleGroupIds.Where(id => id != wanted.PrimaryMuscleGroupId), wanted.SecondaryMuscleGroupIds);
        Exercise.Sync(_secondaryMuscles, muscles, x => x.MuscleGroupId, id => ExerciseChangeMuscle.Create(Id, id));
        var equipment = KeepList(ExerciseFields.Equipment, original.EquipmentIds, wanted.EquipmentIds);
        Exercise.Sync(_equipment, equipment, x => x.EquipmentId, id => ExerciseChangeEquipment.Create(Id, id));
    }

    internal T Pick<T>(ExerciseFields field, T changed, T original) => Changed.HasFlag(field) ? changed : original;

    private T? Keep<T>(ExerciseFields field, T original, T wanted)
    {
        if (EqualityComparer<T>.Default.Equals(original, wanted)) return default;
        Changed |= field;
        return wanted;
    }

    private HashSet<Guid> KeepList(ExerciseFields field, IEnumerable<Guid> original, IEnumerable<Guid> wanted)
    {
        var ids = wanted.ToHashSet();
        if (ids.SetEquals(original)) return [];
        Changed |= field;
        return ids;
    }
}

/// <summary>A secondary muscle group of the coach's version.</summary>
public sealed class ExerciseChangeMuscle : Entity
{
    private ExerciseChangeMuscle() { }
    public Guid ExerciseChangeId { get; private set; }
    public Guid MuscleGroupId { get; private set; }
    internal static ExerciseChangeMuscle Create(Guid changeId, Guid muscleGroupId) =>
        new() { ExerciseChangeId = changeId, MuscleGroupId = muscleGroupId };
}

/// <summary>Equipment of the coach's version.</summary>
public sealed class ExerciseChangeEquipment : Entity
{
    private ExerciseChangeEquipment() { }
    public Guid ExerciseChangeId { get; private set; }
    public Guid EquipmentId { get; private set; }
    internal static ExerciseChangeEquipment Create(Guid changeId, Guid equipmentId) =>
        new() { ExerciseChangeId = changeId, EquipmentId = equipmentId };
}
