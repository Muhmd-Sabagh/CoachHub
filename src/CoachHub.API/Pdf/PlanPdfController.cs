using CoachHub.API.Common.Routing;
using System.Net.Mime;
using CoachHub.Application.Auth;
using CoachHub.Application.Pdf;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace CoachHub.API.Pdf;

[ApiController]
[Authorize(Policy = AuthPolicies.CoachOrAdmin)]
public sealed class PlanPdfController(PlanPdfService service) : ControllerBase
{
    [HttpGet(ApiRoutes.V1 + "/diet-plans/{id:guid}/pdf/preview")]
    public async Task<IActionResult> PreviewDiet(
        Guid id, [FromQuery] PlanPdfLanguage language = PlanPdfLanguage.English, [FromQuery] int? version = null,
        CancellationToken cancellationToken = default) =>
        Inline(await service.DietAsync(id, version, language, cancellationToken));

    [HttpGet(ApiRoutes.V1 + "/diet-plans/{id:guid}/pdf/download")]
    public async Task<IActionResult> DownloadDiet(
        Guid id, [FromQuery] PlanPdfLanguage language = PlanPdfLanguage.English, [FromQuery] int? version = null,
        CancellationToken cancellationToken = default) =>
        Download(await service.DietAsync(id, version, language, cancellationToken));

    [HttpGet(ApiRoutes.V1 + "/workout-plans/{id:guid}/pdf/preview")]
    public async Task<IActionResult> PreviewWorkout(
        Guid id, [FromQuery] PlanPdfLanguage language = PlanPdfLanguage.English, [FromQuery] int? version = null,
        CancellationToken cancellationToken = default) =>
        Inline(await service.WorkoutAsync(id, version, language, cancellationToken));

    [HttpGet(ApiRoutes.V1 + "/workout-plans/{id:guid}/pdf/download")]
    public async Task<IActionResult> DownloadWorkout(
        Guid id, [FromQuery] PlanPdfLanguage language = PlanPdfLanguage.English, [FromQuery] int? version = null,
        CancellationToken cancellationToken = default) =>
        Download(await service.WorkoutAsync(id, version, language, cancellationToken));

    private IActionResult Inline(GeneratedPlanPdf document)
    {
        // Encodes a name in any language on one line; System.Net.Mime folds it, and the server refuses the line break.
        var disposition = new ContentDispositionHeaderValue("inline");
        disposition.SetHttpFileName(document.FileName);
        Response.Headers[HeaderNames.ContentDisposition] = disposition.ToString();
        return File(document.Content, MediaTypeNames.Application.Pdf, enableRangeProcessing: true);
    }

    private IActionResult Download(GeneratedPlanPdf document) =>
        File(document.Content, MediaTypeNames.Application.Pdf, document.FileName, enableRangeProcessing: true);
}
