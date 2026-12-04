using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Jellyfin.Plugin.VoeDl.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.VoeDl.Services;

/// <summary>
/// Looks up TMDB metadata and writes Jellyfin-compatible NFO sidecars.
/// </summary>
public sealed class TmdbMetadataService
{
    private const string ImageBaseUrl = "https://image.tmdb.org/t/p/original";

    private static readonly Regex ReleaseTagRegex = new(
        @"(?<![A-Za-z])" +
        @"(720p|1080p|2160p|4[Kk]|UHD|SD|" +
        @"WEB[-.]?DL|WEB|BluRay|Blu[-.]Ray|BDRip|BRRip|DVDRip|HDTV|PDTV|AMZN|NF|DSNP|HMAX|ATVP|" +
        @"x264|x265|h264|h265|HEVC|AVC|AV1|XviD|" +
        @"AAC|AC3|DTS|TrueHD|FLAC|Atmos|EAC3|" +
        @"HDR10?|SDR|DoVi|HLG|" +
        @"GERMAN|ENGLISH|FRENCH|SPANISH|ITALIAN|DUTCH|SWEDISH|NORWEGIAN|DANISH|PORTUGUESE|POLISH|CZECH|RUSSIAN|MULTI|" +
        @"DUBBED|SUBBED|Forced|Subs?|" +
        @"EXTENDED|THEATRICAL|REMASTERED|PROPER|REPACK|INTERNAL|LIMITED|COMPLETE)" +
        @"(?![A-Za-z])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex EpisodeRegex = new(
        @"(?:[Ss](?<season>\d{1,2})[Ee](?<episode>\d{1,3})|(?<seasonAlt>\d{1,2})[xX](?<episodeAlt>\d{1,3}))",
        RegexOptions.Compiled);

    private static readonly Regex YearRegex = new(@"\b(?<year>(?:19|20)\d{2})\b", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<TmdbMetadataService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TmdbMetadataService"/> class.
    /// </summary>
    /// <param name="httpClientFactory">The TMDB API client factory.</param>
    /// <param name="logger">The logger.</param>
    public TmdbMetadataService(IHttpClientFactory httpClientFactory, ILogger<TmdbMetadataService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>
    /// Finds TMDB metadata for a release title, or returns null when no reliable match is found.
    /// </summary>
    /// <param name="rawTitle">The title detected from the VOE source.</param>
    /// <param name="accessToken">The TMDB API v4 read access token.</param>
    /// <param name="language">The TMDB language, such as de-DE.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matched media metadata, or null.</returns>
    internal async Task<TmdbMetadata?> LookupAsync(
        string rawTitle,
        string accessToken,
        string language,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return null;
        }

        var parsed = ParseReleaseTitle(rawTitle);
        if (string.IsNullOrWhiteSpace(parsed.Title))
        {
            return null;
        }

        var normalizedLanguage = string.IsNullOrWhiteSpace(language) ? "de-DE" : language.Trim();
        try
        {
            _logger.LogInformation(
                "Looking up TMDB metadata for {Title}; episode marker: {Season}x{Episode}.",
                parsed.Title,
                parsed.Season,
                parsed.Episode);

            return parsed.Season.HasValue && parsed.Episode.HasValue
                ? await LookupEpisodeAsync(parsed.Title, parsed.Year, parsed.Season.Value, parsed.Episode.Value, accessToken, normalizedLanguage, cancellationToken).ConfigureAwait(false)
                : await LookupMovieAsync(parsed.Title, parsed.Year, accessToken, normalizedLanguage, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning(exception, "TMDB lookup failed for title {Title}.", parsed.Title);
            return null;
        }
        catch (JsonException exception)
        {
            _logger.LogWarning(exception, "TMDB returned invalid metadata for title {Title}.", parsed.Title);
            return null;
        }
        catch (InvalidOperationException exception)
        {
            _logger.LogWarning(exception, "TMDB returned incomplete metadata for title {Title}.", parsed.Title);
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("TMDB lookup timed out for title {Title}.", parsed.Title);
            return null;
        }
    }

    /// <summary>
    /// Writes NFO sidecars next to a downloaded video and, for episodes, in the series directory.
    /// Existing sidecars are preserved.
    /// </summary>
    /// <param name="videoPath">The downloaded video path.</param>
    /// <param name="seriesDirectory">The series root directory, when writing an episode.</param>
    /// <param name="metadata">The resolved metadata.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous write operation.</returns>
    internal async Task WriteNfoAsync(
        string videoPath,
        string? seriesDirectory,
        TmdbMetadata metadata,
        CancellationToken cancellationToken)
    {
        var document = metadata.Kind == TmdbMediaKind.Movie
            ? BuildMovieNfo(metadata)
            : BuildEpisodeNfo(metadata);
        await WriteDocumentIfMissingAsync(Path.ChangeExtension(videoPath, ".nfo"), document, cancellationToken).ConfigureAwait(false);

        if (metadata.Kind == TmdbMediaKind.Episode && !string.IsNullOrWhiteSpace(seriesDirectory))
        {
            await WriteDocumentIfMissingAsync(
                Path.Combine(seriesDirectory, "tvshow.nfo"),
                BuildTvShowNfo(metadata),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<TmdbMetadata?> LookupMovieAsync(
        string title,
        int? year,
        string accessToken,
        string language,
        CancellationToken cancellationToken)
    {
        var search = await SearchAsync("search/movie", title, year, "year", accessToken, language, cancellationToken).ConfigureAwait(false);
        if (search is null)
        {
            return null;
        }

        using (search)
        {
            var result = FindBestResult(search.RootElement, title, year, "title", "original_title", "release_date");
            if (result is null)
            {
                return null;
            }

            var searchResult = result.Value;
            var id = GetInt(searchResult, "id");
            using var details = await GetJsonAsync(
                $"movie/{id}?language={Escape(language)}&append_to_response=external_ids",
                accessToken,
                cancellationToken).ConfigureAwait(false);
            var data = details?.RootElement ?? searchResult;
            return new TmdbMetadata
            {
                Kind = TmdbMediaKind.Movie,
                TmdbId = id,
                Title = GetString(data, "title") ?? GetString(searchResult, "title") ?? title,
                OriginalTitle = GetString(data, "original_title") ?? string.Empty,
                Overview = GetString(data, "overview") ?? string.Empty,
                ReleaseDate = GetString(data, "release_date"),
                VoteAverage = GetDouble(data, "vote_average"),
                VoteCount = GetInt(data, "vote_count"),
                Runtime = GetNullableInt(data, "runtime"),
                Tagline = GetString(data, "tagline"),
                ImdbId = GetNestedString(data, "external_ids", "imdb_id"),
                PosterPath = GetString(data, "poster_path"),
                BackdropPath = GetString(data, "backdrop_path"),
                Genres = GetNames(data, "genres"),
                Studios = GetNames(data, "production_companies")
            };
        }
    }

    private async Task<TmdbMetadata?> LookupEpisodeAsync(
        string showTitle,
        int? year,
        int season,
        int episode,
        string accessToken,
        string language,
        CancellationToken cancellationToken)
    {
        var search = await SearchAsync("search/tv", showTitle, year, "first_air_date_year", accessToken, language, cancellationToken).ConfigureAwait(false);
        if (search is null)
        {
            return null;
        }

        using (search)
        {
            var result = FindBestResult(search.RootElement, showTitle, year, "name", "original_name", "first_air_date");
            if (result is null)
            {
                return null;
            }

            var searchResult = result.Value;
            var showId = GetInt(searchResult, "id");
            using var showDetails = await GetJsonAsync(
                $"tv/{showId}?language={Escape(language)}&append_to_response=external_ids",
                accessToken,
                cancellationToken).ConfigureAwait(false);
            var show = showDetails?.RootElement ?? searchResult;
            using var episodeDetails = await GetJsonAsync(
                $"tv/{showId}/season/{season}/episode/{episode}?language={Escape(language)}",
                accessToken,
                cancellationToken).ConfigureAwait(false);
            var episodeData = episodeDetails?.RootElement;

            return new TmdbMetadata
            {
                Kind = TmdbMediaKind.Episode,
                TmdbId = episodeData.HasValue ? GetInt(episodeData.Value, "id") : 0,
                ShowTmdbId = showId,
                Title = GetString(show, "name") ?? GetString(searchResult, "name") ?? showTitle,
                OriginalTitle = GetString(show, "original_name") ?? string.Empty,
                Overview = GetString(show, "overview") ?? string.Empty,
                ReleaseDate = GetString(show, "first_air_date"),
                VoteAverage = GetDouble(show, "vote_average"),
                VoteCount = GetInt(show, "vote_count"),
                ImdbId = GetNestedString(show, "external_ids", "imdb_id"),
                PosterPath = GetString(show, "poster_path"),
                BackdropPath = GetString(show, "backdrop_path"),
                Genres = GetNames(show, "genres"),
                Studios = GetNames(show, "networks"),
                ShowTitle = GetString(show, "name") ?? GetString(searchResult, "name") ?? showTitle,
                SeasonNumber = season,
                EpisodeNumber = episode,
                EpisodeTitle = episodeData.HasValue
                    ? GetString(episodeData.Value, "name") ?? $"Episode {episode:00}"
                    : $"Episode {episode:00}",
                EpisodeOverview = episodeData.HasValue
                    ? GetString(episodeData.Value, "overview") ?? string.Empty
                    : string.Empty,
                EpisodeVoteAverage = episodeData.HasValue ? GetDouble(episodeData.Value, "vote_average") : 0,
                EpisodeVoteCount = episodeData.HasValue ? GetInt(episodeData.Value, "vote_count") : 0,
                EpisodeAiredDate = episodeData.HasValue ? GetString(episodeData.Value, "air_date") : null,
                EpisodeStillPath = episodeData.HasValue ? GetString(episodeData.Value, "still_path") : null
            };
        }
    }

    private async Task<JsonDocument?> SearchAsync(
        string endpoint,
        string title,
        int? year,
        string yearParameter,
        string accessToken,
        string language,
        CancellationToken cancellationToken)
    {
        var yearSuffix = year.HasValue
            ? $"&{yearParameter}={year.Value.ToString(CultureInfo.InvariantCulture)}"
            : string.Empty;
        var query = $"?query={Escape(title)}{yearSuffix}&language={Escape(language)}&include_adult=false";
        var document = await GetJsonAsync(endpoint + query, accessToken, cancellationToken).ConfigureAwait(false);
        if (document is null || !year.HasValue || GetArrayLength(document.RootElement, "results") > 0)
        {
            return document;
        }

        document.Dispose();
        return await GetJsonAsync(
            $"{endpoint}?query={Escape(title)}&language={Escape(language)}&include_adult=false",
            accessToken,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<JsonDocument?> GetJsonAsync(
        string relativeUrl,
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var httpClient = _httpClientFactory.CreateClient("TmdbMetadata");
        using var request = new HttpRequestMessage(HttpMethod.Get, relativeUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    private static JsonElement? FindBestResult(
        JsonElement document,
        string expectedTitle,
        int? expectedYear,
        string titleProperty,
        string originalTitleProperty,
        string dateProperty)
    {
        if (!document.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var expected = NormalizeTitle(expectedTitle);
        JsonElement? best = null;
        var bestScore = int.MinValue;
        foreach (var candidate in results.EnumerateArray())
        {
            var localizedTitle = NormalizeTitle(GetString(candidate, titleProperty) ?? string.Empty);
            var originalTitle = NormalizeTitle(GetString(candidate, originalTitleProperty) ?? string.Empty);
            var score = Math.Max(ScoreTitle(localizedTitle, expected), ScoreTitle(originalTitle, expected));
            if (expectedYear.HasValue)
            {
                var candidateYear = ParseYear(GetString(candidate, dateProperty));
                score += candidateYear == expectedYear ? 20 : candidateYear.HasValue ? -20 : 0;
            }

            score += Math.Min(10, (int)Math.Round(GetDouble(candidate, "popularity"), MidpointRounding.AwayFromZero));
            if (score > bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }

        return bestScore >= 35 ? best : null;
    }

    private static int ScoreTitle(string candidate, string expected)
    {
        if (string.IsNullOrEmpty(candidate) || string.IsNullOrEmpty(expected))
        {
            return 0;
        }

        if (candidate == expected)
        {
            return 100;
        }

        if (candidate.StartsWith(expected, StringComparison.Ordinal) || expected.StartsWith(candidate, StringComparison.Ordinal))
        {
            return 70;
        }

        var expectedWords = expected.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var candidateWords = candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        var overlap = expectedWords.Intersect(candidateWords, StringComparer.Ordinal).Count();
        return expectedWords.Count == 0 ? 0 : (overlap * 60) / expectedWords.Count;
    }

    private static (string Title, int? Year, int? Season, int? Episode) ParseReleaseTitle(string rawTitle)
    {
        var title = Path.GetFileNameWithoutExtension(rawTitle.Trim())
            .Replace('.', ' ')
            .Replace('_', ' ');
        title = Regex.Replace(title, @"^(?:watch|download)\s+", string.Empty, RegexOptions.IgnoreCase);
        title = Regex.Replace(title, @"\s*[-|]\s*(?:VOE|Content Delivery Network).*?$", string.Empty, RegexOptions.IgnoreCase);

        int? season = null;
        int? episode = null;
        var episodeMatch = EpisodeRegex.Match(title);
        if (episodeMatch.Success)
        {
            season = ParseInt(episodeMatch.Groups["season"].Success
                ? episodeMatch.Groups["season"].Value
                : episodeMatch.Groups["seasonAlt"].Value);
            episode = ParseInt(episodeMatch.Groups["episode"].Success
                ? episodeMatch.Groups["episode"].Value
                : episodeMatch.Groups["episodeAlt"].Value);
            title = title[..episodeMatch.Index];
        }
        else
        {
            var releaseTag = ReleaseTagRegex.Match(title);
            if (releaseTag.Success)
            {
                title = title[..releaseTag.Index];
            }
        }

        int? year = null;
        var yearMatch = YearRegex.Match(title);
        if (yearMatch.Success)
        {
            year = ParseInt(yearMatch.Groups["year"].Value);
            title = title[..yearMatch.Index];
        }

        title = WhitespaceRegex.Replace(title, " ").Trim(' ', '-', '.', '_', '(', ')', '[', ']');
        return (title, year, season, episode);
    }

    private static string NormalizeTitle(string title)
    {
        var decomposed = title.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
            }
            else if (builder.Length > 0 && builder[^1] != ' ')
            {
                builder.Append(' ');
            }
        }

        return builder.ToString().Trim();
    }

    private static XDocument BuildMovieNfo(TmdbMetadata metadata)
    {
        var root = new XElement(
            "movie",
            new XElement("title", metadata.Title),
            new XElement("originaltitle", metadata.OriginalTitle),
            new XElement("plot", metadata.Overview),
            new XElement("rating", metadata.VoteAverage.ToString("F1", CultureInfo.InvariantCulture)),
            new XElement("votes", metadata.VoteCount),
            new XElement(
                "uniqueid",
                new XAttribute("type", "tmdb"),
                new XAttribute("default", "true"),
                metadata.TmdbId));

        AddYear(root, metadata.ReleaseDate);
        AddOptionalElement(root, "tagline", metadata.Tagline);
        AddOptionalElement(root, "premiered", metadata.ReleaseDate);
        if (metadata.Runtime.HasValue)
        {
            root.Add(new XElement("runtime", metadata.Runtime.Value));
        }

        AddOptionalElement(root, "uniqueid", metadata.ImdbId, ("type", "imdb"));
        AddCollection(root, "genre", metadata.Genres);
        AddCollection(root, "studio", metadata.Studios);
        AddImageElement(root, "thumb", metadata.PosterPath);
        AddFanartElement(root, metadata.BackdropPath);
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    private static XDocument BuildEpisodeNfo(TmdbMetadata metadata)
    {
        var root = new XElement(
            "episodedetails",
            new XElement("title", metadata.EpisodeTitle ?? $"Episode {metadata.EpisodeNumber:00}"),
            new XElement("showtitle", metadata.ShowTitle ?? metadata.Title),
            new XElement("season", metadata.SeasonNumber),
            new XElement("episode", metadata.EpisodeNumber),
            new XElement("plot", metadata.EpisodeOverview ?? string.Empty),
            new XElement("rating", metadata.EpisodeVoteAverage.ToString("F1", CultureInfo.InvariantCulture)),
            new XElement("votes", metadata.EpisodeVoteCount));

        if (metadata.TmdbId > 0)
        {
            root.Add(new XElement(
                "uniqueid",
                new XAttribute("type", "tmdb"),
                new XAttribute("default", "true"),
                metadata.TmdbId));
        }

        AddOptionalElement(root, "aired", metadata.EpisodeAiredDate);
        AddImageElement(root, "thumb", metadata.EpisodeStillPath);
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    private static XDocument BuildTvShowNfo(TmdbMetadata metadata)
    {
        var root = new XElement(
            "tvshow",
            new XElement("title", metadata.ShowTitle ?? metadata.Title),
            new XElement("originaltitle", metadata.OriginalTitle),
            new XElement("plot", metadata.Overview),
            new XElement("rating", metadata.VoteAverage.ToString("F1", CultureInfo.InvariantCulture)),
            new XElement("votes", metadata.VoteCount),
            new XElement(
                "uniqueid",
                new XAttribute("type", "tmdb"),
                new XAttribute("default", "true"),
                metadata.ShowTmdbId ?? metadata.TmdbId));

        AddYear(root, metadata.ReleaseDate);
        AddOptionalElement(root, "premiered", metadata.ReleaseDate);
        AddOptionalElement(root, "uniqueid", metadata.ImdbId, ("type", "imdb"));
        AddCollection(root, "genre", metadata.Genres);
        AddCollection(root, "studio", metadata.Studios);
        AddImageElement(root, "thumb", metadata.PosterPath);
        AddFanartElement(root, metadata.BackdropPath);
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    private static async Task WriteDocumentIfMissingAsync(
        string path,
        XDocument document,
        CancellationToken cancellationToken)
    {
        if (File.Exists(path))
        {
            return;
        }

        var contents = Encoding.UTF8.GetBytes(document.ToString());
        try
        {
            var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await using (stream.ConfigureAwait(false))
            {
                await stream.WriteAsync(contents, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IOException) when (File.Exists(path))
        {
            // Another download may have created this shared series sidecar first.
        }
    }

    private static void AddYear(XElement root, string? date)
    {
        var year = ParseYear(date);
        if (year.HasValue)
        {
            root.Add(new XElement("year", year.Value));
        }
    }

    private static void AddOptionalElement(XElement root, string name, string? value, (string Name, string Value)? attribute = null)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var element = new XElement(name, value);
        if (attribute.HasValue)
        {
            element.Add(new XAttribute(attribute.Value.Name, attribute.Value.Value));
        }

        root.Add(element);
    }

    private static void AddCollection(XElement root, string name, IReadOnlyList<string> values)
    {
        foreach (var value in values.Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            root.Add(new XElement(name, value));
        }
    }

    private static void AddImageElement(XElement root, string name, string? imagePath)
    {
        if (!string.IsNullOrWhiteSpace(imagePath))
        {
            root.Add(new XElement(name, ImageBaseUrl + imagePath));
        }
    }

    private static void AddFanartElement(XElement root, string? imagePath)
    {
        if (!string.IsNullOrWhiteSpace(imagePath))
        {
            root.Add(new XElement(
                "fanart",
                new XElement("thumb", ImageBaseUrl + imagePath)));
        }
    }

    private static IReadOnlyList<string> GetNames(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var values) || values.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return values.EnumerateArray()
            .Select(value => GetString(value, "name"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToArray();
    }

    private static string? GetNestedString(JsonElement element, string parentProperty, string property)
    {
        return element.TryGetProperty(parentProperty, out var parent)
            ? GetString(parent, property)
            : null;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int GetInt(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 0;
    }

    private static int? GetNullableInt(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : null;
    }

    private static double GetDouble(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : 0;
    }

    private static int GetArrayLength(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.GetArrayLength()
            : 0;
    }

    private static int? ParseYear(string? date)
    {
        if (date is not { Length: >= 4 }
            || !int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            return null;
        }

        return year;
    }

    private static int? ParseInt(string value)
    {
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    }

    private static string Escape(string value)
    {
        return Uri.EscapeDataString(value);
    }
}
