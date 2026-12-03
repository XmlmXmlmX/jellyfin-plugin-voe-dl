using System;

namespace Jellyfin.Plugin.VoeDl.Models;

/// <summary>
/// The resolved media source and its suggested filename.
/// </summary>
/// <param name="MediaUri">The direct media URL.</param>
/// <param name="MediaType">The detected media format.</param>
/// <param name="Title">The suggested download title.</param>
/// <param name="ReferrerUri">The page origin to use as the media request referrer.</param>
public sealed record ResolvedVoeSource(Uri MediaUri, string MediaType, string Title, Uri ReferrerUri);
