using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp;
using AngleSharp.Html.Dom;
using Jellyfin.Plugin.VoeDl.Models;

namespace Jellyfin.Plugin.VoeDl.Services;

/// <summary>
/// Resolves a VOE page to its media URL using the extraction patterns from the original VOE downloader.
/// </summary>
public sealed class VoeSourceResolver
{
    private const int MaximumPageDepth = 5;

    private static readonly string[] BaitVideoNames = ["BigBuckBunny", "Big_Buck_Bunny_1080_10s_5MB", "bbb.mp4"];

    private static readonly string[] BaitHosts = ["test-videos.co.uk", "sample-videos.com", "commondatastorage.googleapis.com"];

    private static readonly string[] ObfuscationPatterns = ["@$", "^^", "~@", "%?", "*~", "!!", "#&"];

    private static readonly Regex MediaUrlRegex = new(
        @"(https?://[^""'\s<>]+?\.(?:mp4|m3u8|webm|mkv|mov|avi)(?:\?[^""'\s<>]*)?)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex ClientRedirectRegex = new(
        @"(?:window\.)?location(?:\.href)?\s*(?:=\s*|\.replace\(\s*|\.assign\(\s*)['""](?<url>[^'"";]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly HttpClient _httpClient;

    /// <summary>
    /// Initializes a new instance of the <see cref="VoeSourceResolver"/> class.
    /// </summary>
    /// <param name="httpClient">The configured VOE HTTP client.</param>
    public VoeSourceResolver(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    /// <summary>
    /// Resolves a supported VOE URL to its media URL and suggested title.
    /// </summary>
    /// <param name="inputUrl">The page or direct media URL supplied by the administrator.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The media URL and suggested title.</returns>
    public async Task<ResolvedVoeSource> ResolveAsync(string inputUrl, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(inputUrl, UriKind.Absolute, out var inputUri) ||
            (inputUri.Scheme != Uri.UriSchemeHttps && inputUri.Scheme != Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException("Enter a valid HTTP or HTTPS URL.");
        }

        if (TryGetMediaType(inputUri, out var directType))
        {
            EnsureSafeUri(inputUri);
            if (IsBaitSource(inputUri.AbsoluteUri))
            {
                throw new InvalidOperationException("The video URL matches a known sample video and was rejected.");
            }

            var directTitle = Uri.UnescapeDataString(System.IO.Path.GetFileNameWithoutExtension(inputUri.AbsolutePath));
            return new ResolvedVoeSource(
                inputUri,
                directType,
                string.IsNullOrWhiteSpace(directTitle) ? "voe-video" : directTitle,
                GetReferrerUri(inputUri));
        }

        return await ResolvePageAsync(inputUri, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ResolvedVoeSource> ResolvePageAsync(Uri pageUri, CancellationToken cancellationToken, int pageDepth = 0)
    {
        if (pageDepth >= MaximumPageDepth)
        {
            throw new InvalidOperationException("The video page contains too many nested player pages.");
        }

        EnsureSafeUri(pageUri);
        using var request = new HttpRequestMessage(HttpMethod.Get, pageUri);
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120.0 Safari/537.36");
        request.Headers.Referrer = new Uri(pageUri.GetLeftPart(UriPartial.Authority) + "/");

        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is > 8_388_608)
        {
            throw new InvalidOperationException("The VOE page exceeds the allowed size limit.");
        }

        var pageHtml = await ReadLimitedAsync(response.Content, 8_388_608, cancellationToken).ConfigureAwait(false);
        var finalUri = response.RequestMessage?.RequestUri ?? pageUri;

        using var context = BrowsingContext.New(AngleSharp.Configuration.Default);
        var document = await context.OpenAsync(requestContext => requestContext.Content(pageHtml), cancellationToken).ConfigureAwait(false) as IHtmlDocument
            ?? throw new InvalidOperationException("Could not read the VOE page.");
        var title = GetTitle(document, finalUri);

        var redirectUri = GetClientRedirect(document, finalUri);
        if (redirectUri is not null)
        {
            EnsureSafeUri(redirectUri);
            if (TryGetMediaType(redirectUri, out var redirectMediaType))
            {
                if (IsBaitSource(redirectUri.AbsoluteUri))
                {
                    throw new InvalidOperationException("The page resolved to a known sample video and was rejected.");
                }

                return new ResolvedVoeSource(redirectUri, redirectMediaType, title, GetReferrerUri(finalUri));
            }

            return await ResolvePageAsync(redirectUri, cancellationToken, pageDepth + 1).ConfigureAwait(false);
        }

        var source = FilterBaitSource(ExtractFromSources(pageHtml));
        if (source is null)
        {
            source = FilterBaitSource(ExtractFromScripts(document));
        }

        if (source is null)
        {
            source = FilterBaitSource(ExtractFromVideoTags(document));
        }

        if (source is null)
        {
            source = FilterBaitSource(ExtractDirectUrl(pageHtml));
        }

        if (source is null)
        {
            source = FilterBaitSource(ExtractBase64Url(pageHtml));
        }

        if (source is null)
        {
            source = FilterBaitSource(ExtractA168c(pageHtml));
        }

        if (source is null)
        {
            source = FilterBaitSource(ExtractMkgma(pageHtml));
        }

        if (source is null)
        {
            source = FilterBaitSource(ExtractObfuscatedJson(document));
        }

        if (source is not null)
        {
            var mediaUri = ResolveMediaUri(source.Value.Url, finalUri);
            EnsureSafeUri(mediaUri);
            if (IsBaitSource(mediaUri.AbsoluteUri))
            {
                throw new InvalidOperationException("The page resolved to a known sample video and was rejected.");
            }

            return new ResolvedVoeSource(mediaUri, source.Value.Type, title, GetReferrerUri(finalUri));
        }

        var iframe = document.QuerySelector("iframe")?.GetAttribute("src");
        if (!string.IsNullOrWhiteSpace(iframe))
        {
            var iframeUri = ResolveMediaUri(iframe, finalUri);
            EnsureSafeUri(iframeUri);
            if (TryGetMediaType(iframeUri, out var iframeType))
            {
                if (IsBaitSource(iframeUri.AbsoluteUri))
                {
                    throw new InvalidOperationException("The player iframe resolved to a known sample video and was rejected.");
                }

                return new ResolvedVoeSource(iframeUri, iframeType, title, GetReferrerUri(finalUri));
            }

            return await ResolvePageAsync(iframeUri, cancellationToken, pageDepth + 1).ConfigureAwait(false);
        }

        throw new InvalidOperationException("No supported video source was found on the VOE page.");
    }

    private static Uri? GetClientRedirect(IHtmlDocument document, Uri baseUri)
    {
        foreach (var script in document.Scripts)
        {
            var redirect = ClientRedirectRegex.Match(script.InnerHtml);
            if (redirect.Success)
            {
                return ResolveMediaUri(redirect.Groups["url"].Value, baseUri);
            }
        }

        return null;
    }

    private static async Task<string> ReadLimitedAsync(HttpContent content, int maximumBytes, CancellationToken cancellationToken)
    {
        var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var output = new System.IO.MemoryStream();
            var buffer = new byte[16_384];
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (output.Length + read > maximumBytes)
                {
                    throw new InvalidOperationException("The VOE page exceeds the allowed size limit.");
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            return Encoding.UTF8.GetString(output.ToArray());
        }
    }

    private static (string Url, string Type)? ExtractFromSources(string html)
    {
        var start = html.IndexOf("var sources", StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var end = html.IndexOf(';', start);
        if (end < 0)
        {
            return null;
        }

        var sourceText = html[start..end].Replace("var sources = ", string.Empty, StringComparison.Ordinal)
            .Replace("'", "\"", StringComparison.Ordinal)
            .Replace("\\n", string.Empty, StringComparison.Ordinal)
            .Replace("\\", string.Empty, StringComparison.Ordinal);
        var parsed = ExtractFromJson(sourceText);
        return parsed;
    }

    private static (string Url, string Type)? ExtractFromScripts(IHtmlDocument document)
    {
        string[] patterns = ["var sources", "sources =", "sources:", "\"sources\":", "'sources':"];
        foreach (var script in document.Scripts)
        {
            var text = script.InnerHtml;
            foreach (var pattern in patterns)
            {
                var index = text.IndexOf(pattern, StringComparison.Ordinal);
                var start = index < 0 ? -1 : text.IndexOf('{', index);
                if (start < 0)
                {
                    continue;
                }

                int depth = 1;
                int position = start + 1;
                while (depth > 0 && position < text.Length)
                {
                    if (text[position] == '{')
                    {
                        depth++;
                    }
                    else if (text[position] == '}')
                    {
                        depth--;
                    }

                    position++;
                }

                if (depth == 0)
                {
                    var result = ExtractFromJson(text[start..position].Replace("'", "\"", StringComparison.Ordinal));
                    if (result is not null && !IsBaitSource(result.Value.Url))
                    {
                        return result;
                    }
                }
            }
        }

        return null;
    }

    private static (string Url, string Type)? ExtractFromVideoTags(IHtmlDocument document)
    {
        foreach (var video in document.QuerySelectorAll("video"))
        {
            var videoSource = video.GetAttribute("src");
            if (!string.IsNullOrWhiteSpace(videoSource) && !IsBaitSource(videoSource))
            {
                return (videoSource, GuessType(videoSource));
            }

            foreach (var source in video.QuerySelectorAll("source"))
            {
                var url = source.GetAttribute("src");
                if (!string.IsNullOrWhiteSpace(url) && !IsBaitSource(url))
                {
                    return (url, GuessType(url + " " + source.GetAttribute("type")));
                }
            }
        }

        return null;
    }

    private static (string Url, string Type)? ExtractDirectUrl(string html)
    {
        foreach (Match match in MediaUrlRegex.Matches(html))
        {
            if (!IsBaitSource(match.Value))
            {
                return (match.Value, GuessType(match.Value));
            }
        }

        return null;
    }

    private static (string Url, string Type)? ExtractBase64Url(string html)
    {
        foreach (Match match in Regex.Matches(html, @"base64[,:]([A-Za-z0-9+/=]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(match.Groups[1].Value));
                var mediaMatch = MediaUrlRegex.Match(decoded);
                if (mediaMatch.Success && !IsBaitSource(mediaMatch.Value))
                {
                    return (mediaMatch.Value, GuessType(mediaMatch.Value));
                }
            }
            catch (FormatException)
            {
                // This candidate is not valid base64; continue searching the page.
            }
        }

        return null;
    }

    private static (string Url, string Type)? ExtractA168c(string html)
    {
        var match = Regex.Match(html, @"a168c\s*=\s*'([^']+)'", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return null;
        }

        try
        {
            var encoded = match.Groups[1].Value.Replace("\\", string.Empty, StringComparison.Ordinal);
            var padding = encoded.Length % 4;
            if (padding != 0)
            {
                encoded += new string('=', 4 - padding);
            }

            var decoded = new string(Encoding.UTF8.GetString(Convert.FromBase64String(encoded)).Reverse().ToArray());
            return ParseDecodedMedia(decoded);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static (string Url, string Type)? ExtractMkgma(string html)
    {
        var match = Regex.Match(html, "MKGMa=\"(.*?)\"", RegexOptions.Singleline | RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return null;
        }

        try
        {
            var decoded = Rot13(match.Groups[1].Value).Replace("_", string.Empty, StringComparison.Ordinal);
            decoded = Encoding.UTF8.GetString(Convert.FromBase64String(decoded));
            decoded = new string(decoded.Select(character => (char)(character - 3)).ToArray());
            decoded = new string(decoded.Reverse().ToArray());
            decoded = Encoding.UTF8.GetString(Convert.FromBase64String(decoded));
            return ParseDecodedMedia(decoded);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static (string Url, string Type)? ExtractObfuscatedJson(IHtmlDocument document)
    {
        foreach (var script in document.QuerySelectorAll("script[type='application/json']"))
        {
            try
            {
                using var json = JsonDocument.Parse(script.InnerHtml.Trim());
                if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() == 0)
                {
                    continue;
                }

                var obfuscated = json.RootElement[0].GetString();
                if (obfuscated is null)
                {
                    continue;
                }

                var decoded = Rot13(obfuscated);
                foreach (var pattern in ObfuscationPatterns)
                {
                    decoded = decoded.Replace(pattern, string.Empty, StringComparison.Ordinal);
                }

                var first = SafeBase64Decode(decoded);
                if (first is null)
                {
                    continue;
                }

                first = new string(first.Select(character => (char)(character - 3)).ToArray());
                var second = SafeBase64Decode(new string(first.Reverse().ToArray()));
                if (second is null)
                {
                    continue;
                }

                var source = ParseDecodedMedia(second);
                if (source is not null && !IsBaitSource(source.Value.Url))
                {
                    return source;
                }
            }
            catch (JsonException)
            {
                // Ignore unrelated JSON scripts.
            }
        }

        return null;
    }

    private static (string Url, string Type)? ParseDecodedMedia(string value)
    {
        try
        {
            using var json = JsonDocument.Parse(value);
            var source = ExtractFromElement(json.RootElement);
            if (source is not null && !IsBaitSource(source.Value.Url))
            {
                return source;
            }
        }
        catch (JsonException)
        {
            // Some VOE responses contain a URL rather than JSON.
        }

        foreach (Match match in MediaUrlRegex.Matches(value))
        {
            if (!IsBaitSource(match.Value))
            {
                return (match.Value, GuessType(match.Value));
            }
        }

        return null;
    }

    private static (string Url, string Type)? ExtractFromJson(string value)
    {
        try
        {
            using var json = JsonDocument.Parse(value);
            return ExtractFromElement(json.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static (string Url, string Type)? ExtractFromElement(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var (property, type) in new[] { ("direct_access_url", "mp4"), ("mp4", "mp4"), ("source", "hls"), ("hls", "hls") })
        {
            if (element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String)
            {
                var url = DecodeIfBase64(value.GetString());
                if (!string.IsNullOrWhiteSpace(url))
                {
                    return (url.StartsWith("//", StringComparison.Ordinal) ? "https:" + url : url, type);
                }
            }
        }

        return null;
    }

    private static string? DecodeIfBase64(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Regex.IsMatch(value, @"^[A-Za-z0-9+/=]+$", RegexOptions.CultureInvariant))
        {
            return value;
        }

        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value));
        }
        catch (FormatException)
        {
            return value;
        }
    }

    private static string? SafeBase64Decode(string value)
    {
        var padding = value.Length % 4;
        if (padding != 0)
        {
            value += new string('=', 4 - padding);
        }

        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(value));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string Rot13(string value)
    {
        return new string(value.Select(character =>
        {
            if (character is >= 'A' and <= 'Z')
            {
                return (char)(((character - 'A' + 13) % 26) + 'A');
            }

            if (character is >= 'a' and <= 'z')
            {
                return (char)(((character - 'a' + 13) % 26) + 'a');
            }

            return character;
        }).ToArray());
    }

    private static Uri ResolveMediaUri(string url, Uri baseUri)
    {
        if (url.StartsWith("//", StringComparison.Ordinal))
        {
            url = baseUri.Scheme + ":" + url;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var absolute) ? absolute : new Uri(baseUri, url);
    }

    private static string GetTitle(IHtmlDocument document, Uri pageUri)
    {
        var title = document.QuerySelector("meta[property='og:title']")?.GetAttribute("content")
            ?? document.QuerySelector("meta[name='twitter:title']")?.GetAttribute("content")
            ?? document.Title;
        return string.IsNullOrWhiteSpace(title)
            ? Uri.UnescapeDataString(System.IO.Path.GetFileNameWithoutExtension(pageUri.AbsolutePath))
            : title.Trim();
    }

    private static Uri GetReferrerUri(Uri uri)
    {
        return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
    }

    private static (string Url, string Type)? FilterBaitSource((string Url, string Type)? source)
    {
        return source is not null && IsBaitSource(source.Value.Url) ? null : source;
    }

    private static bool IsBaitSource(string source)
    {
        if (BaitVideoNames.Any(name => source.Contains(name, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return BaitHosts.Any(host => uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase));
    }

    private static bool TryGetMediaType(Uri uri, out string mediaType)
    {
        var extension = System.IO.Path.GetExtension(uri.AbsolutePath);
        mediaType = extension.Equals(".m3u8", StringComparison.OrdinalIgnoreCase) ? "hls" : extension.TrimStart('.').ToLowerInvariant();
        return extension.Equals(".m3u8", StringComparison.OrdinalIgnoreCase)
            || new[] { ".mp4", ".mkv", ".avi", ".mov", ".webm", ".m4v", ".ts" }.Contains(extension, StringComparer.OrdinalIgnoreCase);
    }

    private static string GuessType(string value)
    {
        return value.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) || value.Contains("application/vnd.apple.mpegurl", StringComparison.OrdinalIgnoreCase)
            ? "hls"
            : "mp4";
    }

    private static void EnsureSafeUri(Uri uri)
    {
        if ((uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            uri.IsLoopback)
        {
            throw new InvalidOperationException("The resolved video URL is invalid or not allowed.");
        }
    }
}
