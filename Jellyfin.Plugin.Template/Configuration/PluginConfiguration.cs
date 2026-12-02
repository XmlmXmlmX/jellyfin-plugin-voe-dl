using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.VoeDl.Configuration;

/// <summary>
/// Plugin configuration.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets the fallback directory for downloads without a media type path.
    /// </summary>
    public string DownloadPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the default directory for movie downloads.
    /// </summary>
    public string MovieDownloadPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the default directory for series downloads.
    /// </summary>
    public string SeriesDownloadPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether movie downloads are stored in a title-named subfolder.
    /// </summary>
    public bool CreateMovieSubfolder { get; set; }

    /// <summary>
    /// Gets or sets an optional FFmpeg path override. When empty, the path configured in Jellyfin is used.
    /// </summary>
    public string FfmpegPath { get; set; } = string.Empty;
}
