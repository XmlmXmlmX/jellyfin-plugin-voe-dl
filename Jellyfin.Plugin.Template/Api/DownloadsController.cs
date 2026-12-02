using System;
using System.Threading;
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
    /// <param name="request">The URL and optional filename.</param>
    /// <returns>The newly queued job.</returns>
    [HttpPost]
    public ActionResult<DownloadJobDto> CreateDownload([FromBody] CreateDownloadRequest? request)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Url))
        {
            return BadRequest(new { message = "Eine VOE-URL ist erforderlich." });
        }

        try
        {
            var job = _downloadQueue.Enqueue(request.Url.Trim(), request.Title);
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

/// <summary>
/// A request to queue a VOE video.
/// </summary>
public sealed class CreateDownloadRequest
{
    /// <summary>
    /// Gets or sets the VOE page or direct media URL.
    /// </summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional output filename without extension.
    /// </summary>
    public string? Title { get; set; }
}
