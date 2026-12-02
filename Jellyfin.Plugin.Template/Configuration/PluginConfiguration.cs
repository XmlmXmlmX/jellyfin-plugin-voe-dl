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
    /// Gets or sets the path to FFmpeg used to download HLS streams.
    /// </summary>
    public string FfmpegPath { get; set; } = "ffmpeg";
}
