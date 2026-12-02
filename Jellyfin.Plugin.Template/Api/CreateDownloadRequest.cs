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
}
