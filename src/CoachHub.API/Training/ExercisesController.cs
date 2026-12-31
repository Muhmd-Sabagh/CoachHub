using CoachHub.API.Common.Routing;
using CoachHub.API.Media;
using CoachHub.Application.Auth;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Media;
using CoachHub.Application.Training;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoachHub.API.Training;

[ApiController]
[Authorize(Policy = AuthPolicies.CoachOrAdmin)]
[Route(ApiRoutes.V1 + "/training/exercises")]
// Writes: administrators manage platform exercises; coaches their own custom ones and their version
// of a default one (P28, ExerciseService).
public sealed class ExercisesController(
    ExerciseService exerciseService,
    LegacyExerciseImportService importService) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<ExerciseResponse>> List(
        [FromQuery] ExerciseQuery query,
        CancellationToken cancellationToken) =>
        exerciseService.ListAsync(query, cancellationToken);

    [HttpGet("{id:guid}")]
    public Task<ExerciseResponse> Get(Guid id, CancellationToken cancellationToken) =>
        exerciseService.GetAsync(id, cancellationToken);

    [HttpPost]
    public async Task<ActionResult<ExerciseResponse>> Create(
        ExerciseInput input,
        CancellationToken cancellationToken)
    {
        var created = await exerciseService.CreateAsync(input, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    public Task<ExerciseResponse> Update(
        Guid id,
        ExerciseInput input,
        CancellationToken cancellationToken) =>
        exerciseService.UpdateAsync(id, input, cancellationToken);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await exerciseService.DeleteAsync(id, cancellationToken);
        return NoContent();
    }

    /// <summary>Uploads the exercise's video (MP4, WebM or MOV, up to 50 MB), replacing the previous one.</summary>
    [HttpPut("{id:guid}/video")]
    [UploadLimit(MediaService.MaximumSharedFileSizeBytes)]
    public async Task<ExerciseResponse> SetVideo(Guid id, [FromForm] IFormFile file, CancellationToken cancellationToken)
    {
        await using var content = file.OpenReadStream();
        return await exerciseService.SetVideoAsync(id, new MediaUpload(content, file.FileName, file.ContentType, file.Length), cancellationToken);
    }

    [HttpDelete("{id:guid}/video")]
    public Task<ExerciseResponse> RemoveVideo(Guid id, CancellationToken cancellationToken) =>
        exerciseService.RemoveVideoAsync(id, cancellationToken);

    /// <summary>Goes back to the default exercise: removes what the coach changed for their workspace (P28).</summary>
    [HttpDelete("{id:guid}/changes")]
    [Authorize(Policy = AuthPolicies.CoachOnly)]
    public Task<ExerciseResponse> Reset(Guid id, CancellationToken cancellationToken) =>
        exerciseService.ResetAsync(id, cancellationToken);

    [HttpPost("legacy-import")]
    [Authorize(Policy = AuthPolicies.AdminOnly)]
    public Task<LegacyExerciseImportResult> ImportLegacy(
        IReadOnlyCollection<LegacyExerciseImportRow> rows,
        CancellationToken cancellationToken)
    {
        if (rows.Count is 0 or > 5000)
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["rows"] = ["Supply between 1 and 5000 legacy exercise rows."]
            });
        }
        return importService.ImportAsync(rows, cancellationToken);
    }
}