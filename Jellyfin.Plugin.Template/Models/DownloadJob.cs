using System;
using System.Threading;

namespace Jellyfin.Plugin.VoeDl.Models;

/// <summary>
/// Represents one queued VOE download.
/// </summary>
public sealed class DownloadJob : IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();
    private readonly object _stateLock = new();
    private bool _cancellationDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="DownloadJob"/> class.
    /// </summary>
    /// <param name="url">The submitted source URL.</param>
    /// <param name="titleOverride">An optional output filename.</param>
    /// <param name="destinationId">The selected destination identifier.</param>
    /// <param name="destinationName">The selected destination display name.</param>
    /// <param name="mediaType">The media category for the download.</param>
    /// <param name="downloadDirectory">The resolved output directory.</param>
    /// <param name="createTitleSubfolder">Whether to create a title-named subfolder.</param>
    public DownloadJob(
        string url,
        string? titleOverride,
        string destinationId,
        string destinationName,
        DownloadMediaType mediaType,
        string downloadDirectory,
        bool createTitleSubfolder)
    {
        Url = url;
        TitleOverride = titleOverride;
        DestinationId = destinationId;
        DestinationName = destinationName;
        MediaType = mediaType;
        DownloadDirectory = downloadDirectory;
        CreateTitleSubfolder = createTitleSubfolder;
        CreatedAt = DateTimeOffset.UtcNow;
        Status = "Queued";
    }

    /// <summary>
    /// Gets the job identifier.
    /// </summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>
    /// Gets the submitted URL.
    /// </summary>
    public string Url { get; }

    /// <summary>
    /// Gets the optional title override.
    /// </summary>
    public string? TitleOverride { get; }

    /// <summary>
    /// Gets the media category.
    /// </summary>
    public DownloadMediaType MediaType { get; }

    /// <summary>
    /// Gets the selected destination identifier.
    /// </summary>
    public string DestinationId { get; }

    /// <summary>
    /// Gets the selected destination name.
    /// </summary>
    public string DestinationName { get; }

    /// <summary>
    /// Gets the resolved output directory.
    /// </summary>
    internal string DownloadDirectory { get; }

    /// <summary>
    /// Gets a value indicating whether to create a title subfolder.
    /// </summary>
    internal bool CreateTitleSubfolder { get; }

    /// <summary>
    /// Gets the display title.
    /// </summary>
    public string? Title { get; private set; }

    /// <summary>
    /// Gets the job status.
    /// </summary>
    public string Status { get; private set; }

    /// <summary>
    /// Gets the creation time.
    /// </summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// Gets the download progress percentage, when known.
    /// </summary>
    public double? ProgressPercent { get; private set; }

    /// <summary>
    /// Gets the current status message.
    /// </summary>
    public string Message { get; private set; } = string.Empty;

    /// <summary>
    /// Gets the resulting file path.
    /// </summary>
    public string? FilePath { get; private set; }

    /// <summary>
    /// Gets the job cancellation token.
    /// </summary>
    public CancellationToken CancellationToken => _cancellation.Token;

    /// <summary>
    /// Gets a value indicating whether the job is in a terminal state.
    /// </summary>
    public bool IsInactive
    {
        get
        {
            lock (_stateLock)
            {
                return Status is "Completed" or "Failed" or "Cancelled";
            }
        }
    }

    /// <summary>
    /// Marks the job as running unless it has already been cancelled.
    /// </summary>
    /// <returns>True when the job can run.</returns>
    public bool TryStart()
    {
        lock (_stateLock)
        {
            if (Status != "Queued" || _cancellation.IsCancellationRequested || _cancellationDisposed)
            {
                return false;
            }

            Status = "Running";
            return true;
        }
    }

    /// <summary>
    /// Requests cancellation and marks the job cancelled.
    /// </summary>
    /// <returns>True if cancellation was requested.</returns>
    public bool Cancel()
    {
        lock (_stateLock)
        {
            if (_cancellationDisposed || Status is "Completed" or "Failed" or "Cancelled")
            {
                return false;
            }

            Status = "Cancelled";
            Message = "Download cancelled.";
            _cancellation.Cancel();
            return true;
        }
    }

    /// <summary>
    /// Marks the job as completed.
    /// </summary>
    /// <param name="message">An optional completion message.</param>
    public void Complete(string? message = null)
    {
        lock (_stateLock)
        {
            if (Status != "Running")
            {
                return;
            }

            Status = "Completed";
            ProgressPercent = 100;
            Message = string.IsNullOrWhiteSpace(message) ? "Download completed." : message;
        }
    }

    /// <summary>
    /// Marks the job as failed.
    /// </summary>
    /// <param name="message">The failure reason.</param>
    public void Fail(string message)
    {
        lock (_stateLock)
        {
            if (Status != "Running")
            {
                return;
            }

            Status = "Failed";
            Message = message;
        }
    }

    /// <summary>
    /// Sets the display title.
    /// </summary>
    /// <param name="title">The title.</param>
    public void SetTitle(string title)
    {
        lock (_stateLock)
        {
            if (Status == "Running")
            {
                Title = title;
            }
        }
    }

    /// <summary>
    /// Sets the current message.
    /// </summary>
    /// <param name="message">The message.</param>
    public void SetMessage(string message)
    {
        lock (_stateLock)
        {
            if (Status == "Running")
            {
                Message = message;
            }
        }
    }

    /// <summary>
    /// Sets download progress.
    /// </summary>
    /// <param name="progressPercent">The percentage or null when unknown.</param>
    public void SetProgress(double? progressPercent)
    {
        lock (_stateLock)
        {
            if (Status == "Running")
            {
                ProgressPercent = progressPercent;
            }
        }
    }

    /// <summary>
    /// Sets the resulting output file.
    /// </summary>
    /// <param name="filePath">The output path.</param>
    public void SetFilePath(string filePath)
    {
        lock (_stateLock)
        {
            if (Status == "Running")
            {
                FilePath = filePath;
            }
        }
    }

    /// <summary>
    /// Releases the cancellation token source.
    /// </summary>
    public void DisposeCancellation() => Dispose();

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_stateLock)
        {
            if (!_cancellationDisposed)
            {
                _cancellation.Dispose();
                _cancellationDisposed = true;
            }
        }
    }

    /// <summary>
    /// Creates an API-safe snapshot of the job.
    /// </summary>
    /// <returns>The job data transfer object.</returns>
    public DownloadJobDto ToDto()
    {
        lock (_stateLock)
        {
            return new DownloadJobDto
            {
                Id = Id,
                Url = Url,
                Title = Title ?? TitleOverride,
                MediaType = MediaType.ToString(),
                DestinationName = DestinationName,
                Status = Status,
                CreatedAt = CreatedAt,
                ProgressPercent = ProgressPercent,
                Message = Message,
                FilePath = FilePath
            };
        }
    }
}
