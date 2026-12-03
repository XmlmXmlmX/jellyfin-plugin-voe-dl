# VOE Downloader for Jellyfin

---

![VOE Downloader logo for the Jellyfin plugin](/assets/voe-downloader-gallery.svg)

VOE Downloader is a Jellyfin server plugin intended to let administrators submit VOE video URLs from the Jellyfin dashboard and save the resulting videos on the server.

The plugin is VOE-only. It does not provide YouTube or MediathekViewWeb downloads.

## Current status

The plugin configuration page and in-memory download queue are implemented. The Downloads tab can accept a URL, select a Jellyfin library folder or custom destination, and display queued jobs; the Settings tab configures custom destinations and FFmpeg.

**Downloads are not currently executed.** The source resolver and download routines exist in the code, but no background worker or API action currently starts queued jobs. Submitted jobs therefore remain queued, and no video file is saved. Queue entries are also lost when Jellyfin restarts. This limitation must be addressed before the plugin can be used for actual downloads.

## Compatibility

- Jellyfin 12 or later (tested with Jellyfin 12)
- .NET 10
- Jellyfin's FFmpeg executable configured on the server for HLS stream handling once download execution is connected

## Install from the Jellyfin plugin catalog

Add the VOE Downloader manifest as a plugin repository in the Jellyfin dashboard:

1. Open **Dashboard → Plugins → Repositories**.
2. Add the following repository URL:

   `https://raw.githubusercontent.com/XmlmXmlmX/jellyfin-plugin-manifest/main/manifest.json`

3. Save the repository, open the plugin catalog, and install **VOE Downloader**.
4. Restart Jellyfin if prompted.

The manifest is updated when a GitHub release is published. The plugin repository's release workflow requires a `MANIFEST_REPO_TOKEN` Actions secret with **Contents: Read and write** access to `XmlmXmlmX/jellyfin-plugin-manifest`.

## Configuration

Open **Dashboard → Plugins → VOE Downloader** to configure:

- **Jellyfin libraries**: Each configured library folder is automatically available as a download destination. Libraries with multiple folders provide one destination per folder. Manage these folders in Jellyfin's library settings.
- **Custom destinations**: Add a display name and folder for each additional destination. Saved custom destinations also appear in the Downloads tab's destination list.
- **Movie title subfolders**: Optionally save downloads targeting a Movies library in a subfolder named after the video title.
- **FFmpeg path**: Leave blank to use the FFmpeg path Jellyfin has selected for the server. Enter a path to override it manually. FFmpeg is not bundled with the plugin.

The plugin page is split into **Downloads** and **Settings** tabs. Choose a Jellyfin library folder or a saved custom destination when adding a download. Choose directories writable by the Jellyfin service account and save settings before using a newly added custom destination. These settings are available in the dashboard, but downloads will not begin until queue processing is implemented.

## Build from source

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet), then build the plugin project:

```shell
dotnet build Jellyfin.Plugin.Template/Jellyfin.Plugin.Template.csproj --configuration Release
```

The output is written to:

```text
Jellyfin.Plugin.Template/bin/Release/net10.0/
```

The release package includes `Jellyfin.Plugin.VoeDl.dll` and its `AngleSharp.dll` dependency.

## Releases and versioning

Push a version tag to automatically build the plugin, create and publish a GitHub release with the package and checksums, and update the plugin manifest. Tags must use either:

- `vMAJOR.MINOR.PATCH`, for example `v1.2.3` (normalized to `1.2.3.0`), or
- a four-part numeric version, for example `1.2.3.4`.

For example:

```shell
git tag v1.2.3
git push origin v1.2.3
```

Release notes are generated from commit messages since the previous version tag. Conventional Commit types are grouped into Features (`feat`), Bug Fixes (`fix`), Performance (`perf`), Documentation (`docs`), and Other Changes. Breaking changes (`!` or a `BREAKING CHANGE` footer) get their own section.

The normalized release version is used for the package and assembly version and is written to the manifest. The release workflow requires a `MANIFEST_REPO_TOKEN` Actions secret with **Contents: Read and write** access to `XmlmXmlmX/jellyfin-plugin-manifest`.

## License

This project is licensed under the GNU General Public License v3.0. See [LICENSE](LICENSE) for the full text.
