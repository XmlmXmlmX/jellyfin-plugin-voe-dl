using System;

namespace Jellyfin.Plugin.VoeDl.Models;

/// <summary>
/// Download status returned to the Jellyfin dashboard.
/// </summary>
public sealed class DownloadJobDto
{
    /// <summary>
    /// Gets or sets the job identifier.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the submitted source URL.
    /// </summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the display title.
    /// </summary>
    public string? Title { get; set; }

    /// <summary>
    /// Gets or sets the media category.
    /// </summary>
    public string MediaType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the selected destination name.
    /// </summary>
    public string DestinationName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the job status.
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the job creation time.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the progress percentage.
    /// </summary>
    public double? ProgressPercent { get; set; }

    /// <summary>
    /// Gets or sets the current status message.
    /// </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the resulting file path.
    /// </summary>
    public string? FilePath { get; set; }
}
