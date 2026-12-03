using System;

namespace Jellyfin.Plugin.VoeDl.Configuration;

/// <summary>
/// A custom named destination for downloaded videos.
/// </summary>
public sealed class CustomDownloadPath
{
    /// <summary>
    /// Gets or sets the stable identifier for this destination.
    /// </summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>
    /// Gets or sets the display name for this destination.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the absolute destination directory.
    /// </summary>
    public string Path { get; set; } = string.Empty;
}
