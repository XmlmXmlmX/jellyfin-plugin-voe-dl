namespace Jellyfin.Plugin.VoeDl.Models;

/// <summary>
/// The media category assigned to a download.
/// </summary>
public enum DownloadMediaType
{
    /// <summary>
    /// A movie.
    /// </summary>
    Movie,

    /// <summary>
    /// A series.
    /// </summary>
    Series,

    /// <summary>
    /// A custom download destination.
    /// </summary>
    Custom
}
