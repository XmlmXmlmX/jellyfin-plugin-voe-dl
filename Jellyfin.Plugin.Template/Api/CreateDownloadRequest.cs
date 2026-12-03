using Jellyfin.Plugin.VoeDl.Models;

namespace Jellyfin.Plugin.VoeDl.Api;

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

    /// <summary>
    /// Gets or sets the media category for the download.
    /// </summary>
    public string MediaType { get; set; } = nameof(DownloadMediaType.Movie);

    /// <summary>
    /// Gets or sets the selected download destination identifier.
    /// </summary>
    public string? DestinationId { get; set; }
}
