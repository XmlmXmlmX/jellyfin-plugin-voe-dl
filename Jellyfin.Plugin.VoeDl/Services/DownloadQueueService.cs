using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Jellyfin.Plugin.VoeDl.Configuration;
using Jellyfin.Plugin.VoeDl.Models;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.VoeDl.Services;

/// <summary>
/// Manages a single-worker download queue and the current download status.
/// </summary>
public sealed class DownloadQueueService : BackgroundService
{
    private const int BufferSize = 81_920;

    private static readonly char[] InvalidFilenameCharacters = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    private readonly ConcurrentDictionary<Guid, DownloadJob> _jobs = new();
    private readonly Channel<DownloadJob> _pendingJobs = Channel.CreateUnbounded<DownloadJob>(new UnboundedChannelOptions
    {
        AllowSynchronousContinuations = false,
        SingleReader = true
    });

    private readonly ILibraryManager _libraryManager;
    private readonly VoeSourceResolver _resolver;
    private readonly TmdbMetadataService _tmdbMetadataService;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly ILogger<DownloadQueueService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DownloadQueueService"/> class.
    /// </summary>
    /// <param name="libraryManager">Jellyfin's configured libraries.</param>
    /// <param name="resolver">The VOE source resolver.</param>
    /// <param name="tmdbMetadataService">The TMDB metadata service.</param>
    /// <param name="httpClientFactory">The HTTP client factory.</param>
    /// <param name="mediaEncoder">Jellyfin's media encoder and configured FFmpeg path.</param>
    /// <param name="logger">The logger.</param>
    public DownloadQueueService(
        ILibraryManager libraryManager,
        VoeSourceResolver resolver,
        TmdbMetadataService tmdbMetadataService,
        IHttpClientFactory httpClientFactory,
        IMediaEncoder mediaEncoder,
        ILogger<DownloadQueueService> logger)
    {
        _libraryManager = libraryManager;
        _resolver = resolver;
        _tmdbMetadataService = tmdbMetadataService;
        _httpClientFactory = httpClientFactory;
        _mediaEncoder = mediaEncoder;
        _logger = logger;
    }

    /// <summary>
    /// Gets the latest download jobs.
    /// </summary>
    /// <returns>Download jobs, newest first.</returns>
    public DownloadJobDto[] GetJobs()
    {
        return _jobs.Values
            .OrderByDescending(job => job.CreatedAt)
            .Select(job => job.ToDto())
            .ToArray();
    }

    /// <summary>
    /// Adds a VOE URL to the download queue.
    /// </summary>
    /// <param name="url">The VOE page or direct media URL.</param>
    /// <param name="title">An optional filename override.</param>
    /// <param name="destinationId">The selected destination identifier.</param>
    /// <param name="mediaType">The media category for the download.</param>
    /// <returns>The new queued job.</returns>
    public DownloadJob Enqueue(string url, string? title, string destinationId, DownloadMediaType mediaType)
    {
        var destination = ResolveDownloadDestination(destinationId, mediaType);
        var job = new DownloadJob(
            url,
            title,
            destinationId,
            destination.Name,
            mediaType,
            destination.Path,
            destination.CreateTitleSubfolder);
        if (!_jobs.TryAdd(job.Id, job))
        {
            job.Dispose();
            throw new InvalidOperationException("Could not create a unique download job.");
        }

        if (!_pendingJobs.Writer.TryWrite(job))
        {
            _jobs.TryRemove(job.Id, out _);
            job.Dispose();
            throw new InvalidOperationException("The download queue is shutting down and cannot accept new jobs.");
        }

        return job;
    }

    /// <summary>
    /// Cancels a queued or running download.
    /// </summary>
    /// <param name="id">The download identifier.</param>
    /// <returns>True when the download was cancelled.</returns>
    public bool Cancel(Guid id)
    {
        if (!_jobs.TryGetValue(id, out var job) || !job.Cancel())
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Removes completed, failed and cancelled jobs from the queue view.
    /// </summary>
    public void ClearInactive()
    {
        foreach (var job in _jobs.Values.Where(job => job.IsInactive))
        {
            _jobs.TryRemove(job.Id, out _);
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in _pendingJobs.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            await ProcessAsync(job, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        _pendingJobs.Writer.TryComplete();
        while (_pendingJobs.Reader.TryRead(out var job))
        {
            job.Cancel();
            job.DisposeCancellation();
        }
    }

    private async Task ProcessAsync(DownloadJob job, CancellationToken stoppingToken)
    {
        using var stoppingRegistration = stoppingToken.Register(() => job.Cancel());
        try
        {
            if (!job.TryStart())
            {
                return;
            }

            var completionMessage = await ProcessJobAsync(job).ConfigureAwait(false);
            job.Complete(completionMessage);
        }
        catch (OperationCanceledException) when (job.CancellationToken.IsCancellationRequested)
        {
            job.Cancel();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "VOE download {DownloadId} failed for {Url}", job.Id, job.Url);
            job.Fail(exception.Message);
        }
        finally
        {
            job.DisposeCancellation();
        }
    }

    private async Task<string?> ProcessJobAsync(DownloadJob job)
    {
        job.SetMessage("Resolving VOE source.");
        var source = await _resolver.ResolveAsync(job.Url, job.CancellationToken).ConfigureAwait(false);
        var title = string.IsNullOrWhiteSpace(job.TitleOverride) ? source.Title : job.TitleOverride.Trim();
        var downloadDirectory = job.CreateTitleSubfolder
            ? Path.Combine(job.DownloadDirectory, SanitizeFilename(title))
            : job.DownloadDirectory;
        var fileTitle = SanitizeFilename(title);
        var seriesDirectory = (string?)null;
        TmdbMetadata? metadata = null;
        var configuration = Plugin.Instance?.Configuration;
        if (!string.IsNullOrWhiteSpace(configuration?.TmdbApiAccessToken))
        {
            job.SetMessage("Looking up TMDB metadata.");
            metadata = await _tmdbMetadataService.LookupAsync(
                title,
                configuration.TmdbApiAccessToken,
                configuration.TmdbLanguage,
                job.CancellationToken).ConfigureAwait(false);
            if (metadata is null)
            {
                job.SetMessage("No reliable TMDB match; using the VOE title.");
            }
            else if (metadata.Kind == TmdbMediaKind.Movie)
            {
                fileTitle = SanitizeFilename(FormatTitleWithYear(metadata.Title, metadata.ReleaseDate));
                downloadDirectory = Path.Combine(job.DownloadDirectory, fileTitle);
            }
            else
            {
                var showTitle = metadata.ShowTitle ?? metadata.Title;
                var formattedShowTitle = SanitizeFilename(FormatTitleWithYear(showTitle, metadata.ReleaseDate));
                seriesDirectory = Path.Combine(job.DownloadDirectory, formattedShowTitle);
                var seasonNumber = metadata.SeasonNumber ?? 1;
                var episodeNumber = metadata.EpisodeNumber ?? 1;
                downloadDirectory = Path.Combine(seriesDirectory, $"Season {seasonNumber:00}");
                fileTitle = SanitizeFilename(
                    $"{showTitle} S{seasonNumber:00}E{episodeNumber:00} - {metadata.EpisodeTitle ?? $"Episode {episodeNumber:00}"}");
            }
        }

        Directory.CreateDirectory(downloadDirectory);

        var extension = source.MediaType == "hls" ? ".mkv" : GetExtension(source.MediaUri, source.MediaType);
        var outputPath = GetUniquePath(downloadDirectory, fileTitle, extension);
        var temporaryPath = Path.Combine(downloadDirectory, "." + Guid.NewGuid().ToString("N") + ".partial" + extension);
        job.SetTitle(Path.GetFileNameWithoutExtension(outputPath));
        string? completionMessage = null;
        if (metadata is not null)
        {
            job.SetMessage("Downloading video with TMDB metadata.");
        }
        else
        {
            job.SetMessage("Downloading video.");
        }

        try
        {
            if (source.MediaType == "hls")
            {
                await DownloadHlsAsync(source, temporaryPath, job).ConfigureAwait(false);
            }
            else
            {
                await DownloadFileAsync(source, temporaryPath, job).ConfigureAwait(false);
            }

            File.Move(temporaryPath, outputPath);
            job.SetFilePath(outputPath);
            if (metadata is not null)
            {
                try
                {
                    await _tmdbMetadataService.WriteNfoAsync(
                        outputPath,
                        seriesDirectory,
                        metadata,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(exception, "Could not write TMDB metadata for download {DownloadId}.", job.Id);
                    completionMessage = "Video downloaded, but TMDB metadata could not be saved.";
                }
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }

        return completionMessage;
    }

    private (string Name, string Path, bool CreateTitleSubfolder) ResolveDownloadDestination(
        string destinationId,
        DownloadMediaType mediaType)
    {
        var configuration = Plugin.Instance?.Configuration
            ?? throw new InvalidOperationException("The plugin configuration is unavailable.");
        if (mediaType == DownloadMediaType.Library
            && TryParseLibraryDestinationId(destinationId, out var libraryId, out var locationIndex))
        {
            var library = _libraryManager.GetVirtualFolders()
                .FirstOrDefault(folder => Guid.TryParse(folder.ItemId, out var itemId) && itemId == libraryId)
                ?? throw new InvalidOperationException("The selected Jellyfin library no longer exists.");
            return ResolveLibraryLocation(library, locationIndex, configuration);
        }

        if (mediaType is DownloadMediaType.Movie or DownloadMediaType.Series)
        {
            if (!string.Equals(destinationId, mediaType.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The selected download destination is invalid.");
            }

            var collectionType = mediaType == DownloadMediaType.Movie ? "movies" : "tvshows";
            var library = _libraryManager.GetVirtualFolders()
                .FirstOrDefault(folder => string.Equals(
                    folder.CollectionType?.ToString(),
                    collectionType,
                    StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"No Jellyfin {mediaType.ToString().ToLowerInvariant()} library is configured.");
            return ResolveLibraryLocation(library, 0, configuration);
        }

        if (mediaType == DownloadMediaType.Custom
            && destinationId.StartsWith("Custom:", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(destinationId["Custom:".Length..], out var customPathId))
        {
            var customPath = configuration.CustomDownloadPaths
                .FirstOrDefault(path => path.Id == customPathId);
            if (customPath is null || string.IsNullOrWhiteSpace(customPath.Name))
            {
                throw new InvalidOperationException("The selected custom download destination no longer exists.");
            }

            if (string.IsNullOrWhiteSpace(customPath.Path))
            {
                throw new InvalidOperationException($"Set a folder for the '{customPath.Name.Trim()}' destination in plugin settings.");
            }

            return CreateDestination(customPath.Name.Trim(), customPath.Path, createTitleSubfolder: false);
        }

        throw new InvalidOperationException("The selected download destination is invalid.");
    }

    private static (string Name, string Path, bool CreateTitleSubfolder) ResolveLibraryLocation(
        VirtualFolderInfo library,
        int locationIndex,
        PluginConfiguration configuration)
    {
        if (locationIndex < 0 || library.Locations is null || locationIndex >= library.Locations.Length)
        {
            throw new InvalidOperationException("The selected folder is no longer configured in the Jellyfin library.");
        }

        var path = library.Locations[locationIndex];
        var name = library.Locations.Length > 1
            ? $"{library.Name} ({path})"
            : library.Name;
        var createTitleSubfolder = configuration.CreateMovieSubfolder
            && string.Equals(library.CollectionType?.ToString(), "movies", StringComparison.OrdinalIgnoreCase);
        return CreateDestination(name, path, createTitleSubfolder);
    }

    private static (string Name, string Path, bool CreateTitleSubfolder) CreateDestination(
        string destinationName,
        string? configuredPath,
        bool createTitleSubfolder)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            throw new InvalidOperationException("The selected download destination has no folder configured.");
        }

        if (!Path.IsPathFullyQualified(configuredPath))
        {
            throw new InvalidOperationException("The download directory must be an absolute path.");
        }

        try
        {
            return (destinationName, Path.GetFullPath(configuredPath), createTitleSubfolder);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            throw new InvalidOperationException("The configured download directory path is invalid.", exception);
        }
    }

    private static bool TryParseLibraryDestinationId(string destinationId, out Guid libraryId, out int locationIndex)
    {
        libraryId = Guid.Empty;
        locationIndex = -1;
        if (!destinationId.StartsWith("Library:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = destinationId["Library:".Length..].Split(':');
        return parts.Length == 2
            && Guid.TryParse(parts[0], out libraryId)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out locationIndex)
            && locationIndex >= 0;
    }

    private async Task DownloadFileAsync(ResolvedVoeSource source, string destinationPath, DownloadJob job)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, source.MediaUri);
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0 Safari/537.36");
        request.Headers.Referrer = source.ReferrerUri;
        using var response = await _httpClientFactory.CreateClient("VoeDownloader")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, job.CancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength;
        var input = await response.Content.ReadAsStreamAsync(job.CancellationToken).ConfigureAwait(false);
        await using (input.ConfigureAwait(false))
        {
            var output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true);
            await using (output.ConfigureAwait(false))
            {
                var buffer = new byte[BufferSize];
                long downloadedBytes = 0;
                int bytesRead;
                while ((bytesRead = await input.ReadAsync(buffer.AsMemory(), job.CancellationToken).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, bytesRead), job.CancellationToken).ConfigureAwait(false);
                    downloadedBytes += bytesRead;
                    job.SetProgress(totalBytes is > 0 ? (double)downloadedBytes / totalBytes.Value * 100 : null);
                    job.SetMessage(totalBytes is > 0
                        ? $"{downloadedBytes / 1_048_576d:F1} / {totalBytes.Value / 1_048_576d:F1} MB"
                        : $"{downloadedBytes / 1_048_576d:F1} MB downloaded");
                }

                if (downloadedBytes == 0)
                {
                    throw new InvalidOperationException("The video source returned an empty file.");
                }
            }
        }
    }

    private async Task DownloadHlsAsync(ResolvedVoeSource source, string destinationPath, DownloadJob job)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = GetFfmpegPath(),
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-nostdin");
        startInfo.ArgumentList.Add("-y");
        startInfo.ArgumentList.Add("-user_agent");
        startInfo.ArgumentList.Add("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0 Safari/537.36");
        startInfo.ArgumentList.Add("-headers");
        startInfo.ArgumentList.Add("Referer: " + source.ReferrerUri.AbsoluteUri + "\r\n");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(source.MediaUri.AbsoluteUri);
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("copy");
        startInfo.ArgumentList.Add(destinationPath);

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        if (!process.Start())
        {
            throw new InvalidOperationException("FFmpeg could not be started.");
        }

        using var cancellationRegistration = job.CancellationToken.Register(() =>
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        });

        var outputTask = DrainProcessOutputAsync(process.StandardOutput, job);
        var errorTask = DrainProcessOutputAsync(process.StandardError, job);
        await process.WaitForExitAsync(job.CancellationToken).ConfigureAwait(false);
        await Task.WhenAll(outputTask, errorTask).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"FFmpeg exited with code {process.ExitCode}. Check the FFmpeg path and server logs.");
        }
    }

    private string GetFfmpegPath()
    {
        var configuredPath = Plugin.Instance?.Configuration.FfmpegPath?.Trim();
        if (!string.IsNullOrWhiteSpace(configuredPath)
            && !string.Equals(configuredPath, "ffmpeg", StringComparison.OrdinalIgnoreCase))
        {
            return configuredPath;
        }

        return string.IsNullOrWhiteSpace(_mediaEncoder.EncoderPath)
            ? "ffmpeg"
            : _mediaEncoder.EncoderPath;
    }

    private static async Task DrainProcessOutputAsync(StreamReader reader, DownloadJob job)
    {
        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                job.SetMessage(line.Length > 240 ? line[^240..] : line);
            }
        }
    }

    private static string GetExtension(Uri mediaUri, string mediaType)
    {
        var extension = Path.GetExtension(mediaUri.AbsolutePath);
        return string.IsNullOrWhiteSpace(extension) ? "." + mediaType : extension.ToLowerInvariant();
    }

    private static string FormatTitleWithYear(string title, string? date)
    {
        if (date is not { Length: >= 4 }
            || !int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            return title;
        }

        return $"{title} ({year.ToString(CultureInfo.InvariantCulture)})";
    }

    private static string GetUniquePath(string directory, string title, string extension)
    {
        var path = Path.Combine(directory, title + extension);
        for (var index = 1; File.Exists(path); index++)
        {
            path = Path.Combine(directory, $"{title} ({index}){extension}");
        }

        return path;
    }

    private static string SanitizeFilename(string title)
    {
        var safeTitle = new string(title
            .Select(character => char.IsControl(character) || InvalidFilenameCharacters.Contains(character) ? '_' : character)
            .ToArray()).Trim(' ', '.');
        if (safeTitle.Length > 150)
        {
            safeTitle = safeTitle[..150].TrimEnd(' ', '.');
        }

        return string.IsNullOrWhiteSpace(safeTitle) ? "voe-video" : safeTitle;
    }
}
