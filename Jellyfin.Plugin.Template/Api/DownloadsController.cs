using System;
using Jellyfin.Plugin.VoeDl.Models;
using Jellyfin.Plugin.VoeDl.Services;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.VoeDl.Api;

/// <summary>
/// Provides the VOE download queue API.
/// </summary>
[ApiController]
[Route("VoeDL/[controller]")]
[Authorize(Policy = Policies.RequiresElevation)]
public sealed class DownloadsController : ControllerBase
{
    private readonly DownloadQueueService _downloadQueue;

    /// <summary>
    /// Initializes a new instance of the <see cref="DownloadsController"/> class.
    /// </summary>
    /// <param name="downloadQueue">The download queue.</param>
    public DownloadsController(DownloadQueueService downloadQueue)
    {
        _downloadQueue = downloadQueue;
    }

    /// <summary>
    /// Gets the current and recent downloads.
    /// </summary>
    /// <returns>Download jobs, newest first.</returns>
    [HttpGet]
    public ActionResult<DownloadJobDto[]> GetDownloads()
    {
        return Ok(_downloadQueue.GetJobs());
    }

    /// <summary>
    /// Queues a VOE URL for download.
    /// </summary>
    /// <param name="request">The URL, optional title, and media type.</param>
    /// <returns>The newly queued job.</returns>
    [HttpPost]
    public ActionResult<DownloadJobDto> CreateDownload([FromBody] CreateDownloadRequest? request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Url))
        {
            return BadRequest(new { message = "A VOE URL is required." });
        }

        if (!Enum.TryParse<DownloadMediaType>(request.MediaType, true, out var mediaType)
            || !Enum.IsDefined(mediaType)
            || !string.Equals(Enum.GetName(mediaType), request.MediaType, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest(new { message = "Media type must be Movie or Series." });
        }

        try
        {
            var job = _downloadQueue.Enqueue(request.Url.Trim(), request.Title, mediaType);
            return Accepted(job.ToDto());
        }
        catch (InvalidOperationException exception)
        {
            return BadRequest(new { message = exception.Message });
        }
    }

    /// <summary>
    /// Cancels a queued or running download.
    /// </summary>
    /// <param name="id">The download identifier.</param>
    /// <returns>No content when cancellation was requested.</returns>
    [HttpDelete("{id:guid}")]
    public IActionResult CancelDownload(Guid id)
    {
        return _downloadQueue.Cancel(id) ? NoContent() : NotFound();
    }

    /// <summary>
    /// Removes completed, failed and cancelled jobs.
    /// </summary>
    /// <returns>No content.</returns>
    [HttpDelete("Inactive")]
    public IActionResult ClearInactiveDownloads()
    {
        _downloadQueue.ClearInactive();
        return NoContent();
    }
}
