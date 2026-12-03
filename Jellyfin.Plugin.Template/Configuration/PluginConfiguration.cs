using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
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
    /// Gets or sets additional named download destinations.
    /// </summary>
    [SuppressMessage("Usage", "CA2227:Collection properties should be read only", Justification = "Jellyfin configuration deserialization requires a public setter.")]
    public Collection<CustomDownloadPath> CustomDownloadPaths { get; set; } = new();

    /// <summary>
    /// Gets or sets a value indicating whether movie downloads are stored in a title-named subfolder.
    /// </summary>
    public bool CreateMovieSubfolder { get; set; }

    /// <summary>
    /// Gets or sets an optional FFmpeg path override. When empty, the path configured in Jellyfin is used.
    /// </summary>
    public string FfmpegPath { get; set; } = string.Empty;
}
