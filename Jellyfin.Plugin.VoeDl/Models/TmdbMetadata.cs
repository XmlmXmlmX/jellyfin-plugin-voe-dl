using System.Collections.Generic;

namespace Jellyfin.Plugin.VoeDl.Models;

internal enum TmdbMediaKind
{
    Movie,
    Episode
}

internal sealed record TmdbMetadata
{
    public TmdbMediaKind Kind { get; init; }

    public int TmdbId { get; init; }

    public int? ShowTmdbId { get; init; }

    public string Title { get; init; } = string.Empty;

    public string OriginalTitle { get; init; } = string.Empty;

    public string Overview { get; init; } = string.Empty;

    public string? ReleaseDate { get; init; }

    public double VoteAverage { get; init; }

    public int VoteCount { get; init; }

    public int? Runtime { get; init; }

    public string? Tagline { get; init; }

    public string? ImdbId { get; init; }

    public string? PosterPath { get; init; }

    public string? BackdropPath { get; init; }

    public IReadOnlyList<string> Genres { get; init; } = [];

    public IReadOnlyList<string> Studios { get; init; } = [];

    public string? ShowTitle { get; init; }

    public int? SeasonNumber { get; init; }

    public int? EpisodeNumber { get; init; }

    public string? EpisodeTitle { get; init; }

    public string? EpisodeOverview { get; init; }

    public double EpisodeVoteAverage { get; init; }

    public int EpisodeVoteCount { get; init; }

    public string? EpisodeAiredDate { get; init; }

    public string? EpisodeStillPath { get; init; }
}
