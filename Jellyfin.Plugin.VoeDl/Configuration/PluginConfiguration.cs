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

    /// <summary>
    /// Gets or sets the TMDB API v4 read access token.
    /// </summary>
    public string TmdbApiAccessToken { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the language used for TMDB metadata.
    /// </summary>
    public string TmdbLanguage { get; set; } = "de-DE";
}
