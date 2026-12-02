using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.VoeDl.Configuration;

/// <summary>
/// Plugin configuration.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>
    /// Gets or sets the directory where downloaded videos are stored.
    /// </summary>
    public string DownloadPath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets an optional FFmpeg path override. When empty, the path configured in Jellyfin is used.
    /// </summary>
    public string FfmpegPath { get; set; } = string.Empty;
}
