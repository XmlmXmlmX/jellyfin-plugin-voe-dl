'use strict';

var frame = document.querySelector('#preview');
var pageUrl = '../Jellyfin.Plugin.Template/Configuration/configPage.html';
var themeStylesheets = [
    'https://media.sebastianhoesl.online/web/themes/dark/theme.css',
    'https://cdn.jsdelivr.net/gh/nemesbak/jellyfin-nebula@main/nebula.css'
];

var mockStyles = `
    :root {
        color-scheme: dark;
        font-family: Arial, sans-serif;
        color: #eee;
        background: #101010;
    }
    body {
        margin: 0;
        padding: 1.5rem;
        background: #101010;
        color: #eee;
    }
    .page {
        max-width: 1000px;
        margin: 0 auto;
    }
    .content-primary {
        padding: 1rem;
    }
    h1, h2 {
        font-weight: 400;
    }
    h2 {
        margin-top: 2rem;
    }
    .emby-tabs-slider {
        display: flex;
        gap: .5rem;
        border-bottom: 1px solid #444;
        margin: 1.5rem 0;
    }
    .emby-tab-button {
        border: 0;
        border-bottom: 3px solid transparent;
        color: #bbb;
        background: transparent;
        padding: .8rem 1rem;
        cursor: pointer;
    }
    .emby-tab-button-active {
        color: #fff;
        border-bottom-color: #00a4dc;
    }
    .tabContent:not(.is-active) {
        display: none;
    }
    .inputContainer {
        margin: 1rem 0;
    }
    .inputLabel, .fieldDescription {
        display: block;
        margin-bottom: .4rem;
    }
    .fieldDescription, .secondaryText {
        color: #aaa;
        font-size: .9rem;
    }
    input, select {
        box-sizing: border-box;
        width: 100%;
        border: 1px solid #555;
        border-radius: 4px;
        background: #252525;
        color: #eee;
        padding: .7rem;
    }
    button {
        color: #eee;
    }
    .emby-button {
        border: 1px solid #555;
        border-radius: 4px;
        background: #292929;
        padding: .65rem .9rem;
        cursor: pointer;
    }
    .raised {
        background: #00a4dc;
        color: #07151b;
        border: 0;
    }
    .card {
        background: #202020;
        border: 1px solid #383838;
        border-radius: 6px;
        margin: 1rem 0;
    }
    .padded {
        padding: 1rem;
    }
    .emby-checkbox-label {
        display: block;
        margin: 1.5rem 0;
    }
    .emby-checkbox-label input {
        width: auto;
    }
    [hidden] {
        display: none !important;
    }
    .mock-dialog-backdrop {
        position: fixed;
        inset: 0;
        z-index: 10000;
        display: grid;
        place-items: center;
        background: rgb(0 0 0 / 75%);
        padding: 1rem;
    }
    .mock-directory-dialog {
        width: min(760px, 100%);
        max-height: 85vh;
        display: flex;
        flex-direction: column;
        background: #202020;
        border-radius: 6px;
        box-shadow: 0 8px 32px rgb(0 0 0 / 60%);
    }
    .mock-dialog-header, .mock-dialog-footer {
        display: flex;
        align-items: center;
        gap: .75rem;
        padding: 1rem;
        border-bottom: 1px solid #444;
    }
    .mock-dialog-footer {
        justify-content: flex-end;
        border-top: 1px solid #444;
        border-bottom: 0;
    }
    .mock-directory-results {
        overflow: auto;
        padding: .5rem 1rem;
    }
    .mock-directory-item {
        display: block;
        width: 100%;
        text-align: left;
        padding: .8rem;
        border: 0;
        border-bottom: 1px solid #444;
        background: transparent;
        cursor: pointer;
    }
    .mock-directory-item:hover {
        background: #303030;
    }
    @media (max-width: 600px) {
        body {
            padding: .5rem;
        }
        .content-primary {
            padding: .5rem;
        }
    }
`;

var mockRuntime = function() {
    'use strict';

    var config = {
        CreateMovieSubfolder: false,
        FfmpegPath: '',
        TmdbApiAccessToken: '',
        TmdbLanguage: 'de-DE',
        CustomDownloadPaths: [
            {
                Id: '7f705c29-4456-4d18-80c2-876a60a96330',
                Name: 'Archive',
                Path: '/media/archive'
            }
        ]
    };
    var libraries = [
        {
            ItemId: '35a06d13-f59c-4c8e-9af7-19d6fb8f3201',
            Name: 'Movies',
            CollectionType: 'movies',
            Locations: ['/media/movies', '/media/classics']
        },
        {
            ItemId: 'e0d06722-2810-4d12-8d0b-a8c0c31874b9',
            Name: 'Series',
            CollectionType: 'tvshows',
            Locations: ['/media/series']
        }
    ];
    var jobs = [];
    var directories = {
        '/': ['media', 'tmp'],
        '/media': ['archive', 'classics', 'downloads', 'movies', 'series'],
        '/media/archive': [],
        '/media/classics': [],
        '/media/downloads': [],
        '/media/movies': ['Action', 'Drama'],
        '/media/series': ['Comedy', 'Documentary'],
        '/media/movies/Action': [],
        '/media/movies/Drama': [],
        '/media/series/Comedy': [],
        '/media/series/Documentary': [],
        '/tmp': []
    };

    function clone(value) {
        return JSON.parse(JSON.stringify(value));
    }

    function getDestinationName(destinationId) {
        if (destinationId === 'Movie') {
            return 'Movies';
        }

        if (destinationId === 'Series') {
            return 'Series';
        }

        var libraryParts = destinationId.split(':');
        if (libraryParts[0] === 'Library') {
            var library = libraries.find(function(candidate) {
                return candidate.ItemId.toLowerCase() === libraryParts[1].toLowerCase();
            });
            var locationIndex = Number(libraryParts[2]);
            if (library && library.Locations[locationIndex]) {
                return library.Locations.length > 1
                    ? library.Name + ' (' + library.Locations[locationIndex] + ')'
                    : library.Name;
            }
        }

        var id = destinationId.replace(/^Custom:/, '');
        var custom = config.CustomDownloadPaths.find(function(destination) {
            return destination.Id.toLowerCase() === id.toLowerCase();
        });
        return custom ? custom.Name : 'Custom destination';
    }

    function renderMockDirectoryList(dialog, path) {
        var pathInput = dialog.querySelector('.mock-directory-path');
        var resultList = dialog.querySelector('.mock-directory-results');
        pathInput.value = path;
        resultList.innerHTML = '';

        (directories[path] || []).forEach(function(name) {
            var item = document.createElement('button');
            item.type = 'button';
            item.className = 'mock-directory-item';
            item.textContent = '📁  ' + name;
            item.addEventListener('click', function() {
                renderMockDirectoryList(dialog, (path === '/' ? '' : path) + '/' + name);
            });
            resultList.appendChild(item);
        });

        if (!resultList.children.length) {
            resultList.textContent = 'No subfolders in this mock directory.';
        }
    }

    function MockDirectoryBrowser() {
        this.dialog = null;
    }

    MockDirectoryBrowser.prototype.show = function(options) {
        var self = this;
        var backdrop = document.createElement('div');
        backdrop.className = 'mock-dialog-backdrop';
        backdrop.innerHTML = [
            '<section class="mock-directory-dialog" role="dialog" aria-modal="true" aria-label="Mock folder picker">',
            '  <header class="mock-dialog-header">',
            '    <button type="button" class="emby-button mock-parent">←</button>',
            '    <strong></strong>',
            '  </header>',
            '  <div style="padding: 1rem 1rem 0;">',
            '    <label>Folder path</label>',
            '    <input class="mock-directory-path" type="text">',
            '  </div>',
            '  <div class="mock-directory-results"></div>',
            '  <footer class="mock-dialog-footer">',
            '    <button type="button" class="emby-button mock-cancel">Cancel</button>',
            '    <button type="button" class="emby-button raised mock-choose">Use this folder</button>',
            '  </footer>',
            '</section>'
        ].join('');
        document.body.appendChild(backdrop);
        this.dialog = backdrop;
        backdrop.querySelector('header strong').textContent = options.header || 'Select a folder';

        var initialPath = options.path || '/media';
        renderMockDirectoryList(backdrop, initialPath);
        backdrop.querySelector('.mock-directory-path').addEventListener('change', function(event) {
            renderMockDirectoryList(backdrop, event.target.value || '/');
        });
        backdrop.querySelector('.mock-parent').addEventListener('click', function() {
            var current = backdrop.querySelector('.mock-directory-path').value || '/';
            var parent = current.replace(/\/+$/, '').replace(/\/[^/]*$/, '') || '/';
            renderMockDirectoryList(backdrop, parent);
        });
        backdrop.querySelector('.mock-cancel').addEventListener('click', function() {
            self.close();
        });
        backdrop.querySelector('.mock-choose').addEventListener('click', function() {
            var selectedPath = backdrop.querySelector('.mock-directory-path').value.trim();
            if (selectedPath) {
                options.callback(selectedPath);
            }
        });
    };

    MockDirectoryBrowser.prototype.close = function() {
        if (this.dialog) {
            this.dialog.remove();
            this.dialog = null;
        }
    };

    window.Dashboard = {
        DirectoryBrowser: MockDirectoryBrowser,
        showLoadingMsg: function() {},
        hideLoadingMsg: function() {},
        processPluginConfigurationUpdateResult: function() {
            var message = document.querySelector('#VoeDlMessage');
            message.textContent = 'Settings saved in this preview only.';
        }
    };
    window.ApiClient = {
        getUrl: function(path) {
            return path;
        },
        getPluginConfiguration: function() {
            return Promise.resolve(clone(config));
        },
        updatePluginConfiguration: function(pluginId, updatedConfig) {
            config = clone(updatedConfig);
            return Promise.resolve({});
        },
        ajax: function(request) {
            var method = request.type.toUpperCase();
            if (method === 'GET') {
                if (request.dataType !== 'json') {
                    return Promise.reject(new Error('Mock JSON endpoints require dataType: json.'));
                }
                if (request.url === 'Library/VirtualFolders') {
                    return Promise.resolve(clone(libraries));
                }

                return Promise.resolve(clone(jobs));
            }
            if (method === 'POST') {
                if (request.dataType !== 'json') {
                    return Promise.reject(new Error('Mock JSON endpoints require dataType: json.'));
                }
                var body = JSON.parse(request.data);
                var destinationId = body.destinationId || body.mediaType || 'Movie';
                var job = {
                    Id: String(Date.now()) + '-' + Math.random().toString(16).slice(2),
                    Url: body.url,
                    Title: body.title,
                    DestinationName: getDestinationName(destinationId),
                    MediaType: destinationId,
                    Status: 'Queued',
                    ProgressPercent: null,
                    Message: 'Mock only: this preview does not download videos.'
                };
                jobs.unshift(job);
                return Promise.resolve(job);
            }
            if (method === 'DELETE') {
                var suffix = request.url.split('/').pop();
                if (suffix === 'Inactive') {
                    jobs = jobs.filter(function(job) {
                        return job.Status === 'Queued' || job.Status === 'Running';
                    });
                } else {
                    jobs = jobs.filter(function(job) {
                        return job.Id !== suffix;
                    });
                }
                return Promise.resolve();
            }
            return Promise.reject(new Error('Unsupported mock request: ' + method));
        }
    };
};

fetch(pageUrl)
    .then(function(response) {
        if (!response.ok) {
            throw new Error('Could not load the plugin page: ' + response.status);
        }
        return response.text();
    })
    .then(function(pluginHtml) {
        var injected = [
            '<style>', mockStyles, '</style>',
            themeStylesheets.map(function(stylesheet) {
                return '<link rel="stylesheet" href="' + stylesheet + '">';
            }).join(''),
            '<script>(', mockRuntime.toString(), ')();</script>'
        ].join('');
        var controllerUrl = new URL('../Jellyfin.Plugin.Template/Configuration/configPage.js', location.href).href;
        var controller = '<script type="module">import Controller from ' + JSON.stringify(controllerUrl)
            + '; const page = document.querySelector("#VoeDlPage"); new Controller(page); page.dispatchEvent(new Event("viewshow"));</script>';
        var html = pluginHtml.replace('</head>', injected + '</head>').replace('</body>', controller + '</body>');
        frame.addEventListener('load', function() {
            var page = frame.contentDocument.querySelector('#VoeDlPage');
            if (page) {
                page.dataset.mock = 'true';
            }
        }, { once: true });
        frame.srcdoc = html;
    })
    .catch(function(error) {
        frame.replaceWith(document.createTextNode(error.message));
    });
