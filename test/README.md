# Local plugin UI mock

This preview loads the actual embedded plugin configuration page and provides mock Jellyfin dashboard APIs, sample libraries (including one with multiple folders), an in-memory queue, and a simulated folder picker. It also injects the configured dark and Nebula theme stylesheets into the preview iframe, so an internet connection is required to see those themes. It does not connect to Jellyfin or download videos.

From the repository root, start a local static server:

```powershell
py -m http.server 8000
```

Then open [http://127.0.0.1:8000/test/mock.html](http://127.0.0.1:8000/test/mock.html) in a browser. Keep the server running while testing. Mock settings and queued jobs are kept only in the page session and reset when it is reloaded.

## Automated UI tests

With pnpm 10 installed, run `pnpm --dir test install --frozen-lockfile && pnpm --dir test test` from the repository root.
The DOM tests cover queue rendering and filtering, safe text rendering, cancellation,
submission, clearing finished jobs, draft destinations, token preservation, keyboard tabs,
and the single polling loop. They do not replace integration testing inside Jellyfin.

The production page uses Jellyfin's `data-controller` ES-module loader. The mock imports
that same controller directly and dispatches the equivalent `viewshow` lifecycle event.
