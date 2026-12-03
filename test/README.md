# Local plugin UI mock

This preview loads the actual embedded plugin configuration page and provides mock Jellyfin dashboard APIs, sample libraries (including one with multiple folders), an in-memory queue, and a simulated folder picker. It also injects the configured dark and Nebula theme stylesheets into the preview iframe, so an internet connection is required to see those themes. It does not connect to Jellyfin or download videos.

From the repository root, start a local static server:

```powershell
py -m http.server 8000
```

Then open [http://127.0.0.1:8000/test/mock.html](http://127.0.0.1:8000/test/mock.html) in a browser. Keep the server running while testing. Mock settings and queued jobs are kept only in the page session and reset when it is reloaded.
