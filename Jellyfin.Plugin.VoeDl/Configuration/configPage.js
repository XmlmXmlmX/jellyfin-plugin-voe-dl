/* global ApiClient, Dashboard */
export default function VoeDownloaderPage(page) {
    'use strict';
    if (!page || page.dataset.initialized) return;
    page.dataset.initialized = 'true';
    const $ = selector => page.querySelector(selector);
    const $$ = selector => Array.from(page.querySelectorAll(selector));
    const pluginId = 'd604b54d-6b83-4e95-a6b8-b2cc4a8b183a';
    const root = 'VoeDL/Downloads';
    let libraries = [], saved = [], draft = [], jobs = [];
    let filter = 'All', dirty = false, visible = false, timer, pending, saving = false;
    const expanded = new Set();
    const value = (object, key) => object[key] === undefined ? object[key[0].toUpperCase() + key.slice(1)] : object[key];
    const active = job => ['Running', 'Queued'].includes(value(job, 'status'));
    function node(tag, text, className) {
        const element = document.createElement(tag);
        if (text != null) element.textContent = text;
        if (className) element.className = className;
        return element;
    }
    function button(text, action) {
        const element = node('button', text, 'emby-button voe-button');
        element.type = 'button';
        element.addEventListener('click', action);
        return element;
    }
    function message(text, error = false) {
        $('#VoeDlMessage').textContent = text;
        $('#VoeDlMessage').setAttribute('role', error ? 'alert' : 'status');
    }
    async function failure(error) {
        let text = error.message || String(error);
        if (typeof error.text === 'function') {
            try { text = `HTTP ${error.status}: ${await error.text()}`; }
            catch (_) { text = `HTTP ${error.status}`; }
        }
        if (visible) message(text, true);
    }
    function request(path, method = 'GET', data) {
        const options = { type: method, url: ApiClient.getUrl(path), contentType: 'application/json' };
        if (data !== undefined) options.data = JSON.stringify(data);
        if (method === 'GET' || method === 'POST') options.dataType = 'json';
        return ApiClient.ajax(options);
    }
    function markDirty(state = true) {
        dirty = state;
        $('#VoeDlSave').disabled = !dirty || saving;
        $('#VoeDlSaveState').textContent = dirty ? 'You have unsaved changes' : 'All changes saved';
    }
    function destinations() {
        return libraries.flatMap(library => (value(library, 'locations') || []).map((path, index) => ({
            id: `Library:${value(library, 'itemId')}:${index}`,
            name: value(library, 'name'), path,
            label: (value(library, 'locations') || []).length > 1 ? `${value(library, 'name')} (${path})` : value(library, 'name')
        })));
    }
    function pathHint() {
        const selected = [...destinations(), ...saved.map(d => ({ id: `Custom:${d.Id}`, path: d.Path }))].find(d => d.id === $('#DownloadDestination').value);
        $('#VoeDlDestinationPath').textContent = selected ? selected.path : 'Configure a destination in Settings.';
    }
    function renderDestinations() {
        const select = $('#DownloadDestination'), selected = select.value;
        select.replaceChildren();
        [['Jellyfin libraries', destinations()], ['Custom destinations', saved.map(d => ({ id: `Custom:${d.Id}`, label: d.Name, path: d.Path }))]].forEach(([label, items]) => {
            if (!items.length) return;
            const group = node('optgroup'); group.label = label;
            items.forEach(d => { const option = node('option', d.label); option.value = d.id; group.append(option); });
            select.append(group);
        });
        if (!select.options.length) { const option = node('option', 'No destinations available'); option.value = ''; select.append(option); }
        if (Array.from(select.options).some(o => o.value === selected)) select.value = selected;
        $('#VoeDlAdd').disabled = !select.value;
        pathHint();
    }
    function renderLibraries() {
        const container = $('#VoeDlLibraries'); container.replaceChildren();
        if (!libraries.length) container.textContent = 'No library folders found. Configure libraries in Jellyfin or add a custom destination.';
        destinations().forEach(d => {
            const row = node('div', null, 'voe-library');
            const copy = node('div'); copy.append(node('strong', d.name), node('div', d.path, 'voe-muted voe-path'));
            row.append(copy, node('span', 'Managed in Jellyfin', 'voe-muted')); container.append(row);
        });
    }
    function renderCustom() {
        const container = $('#CustomDownloadPaths'); container.replaceChildren();
        draft.forEach(d => {
            const row = node('div', null, 'voe-custom');
            ['Name', 'Path'].forEach(field => {
                const label = node('label', field === 'Name' ? 'Name' : 'Server folder', 'inputContainer');
                const input = node('input'); input.setAttribute('is', 'emby-input'); input.className = 'emby-input';
                input.id = `voe-${field}-${d.Id}`; input.value = d[field]; input.required = true;
                input.addEventListener('input', () => { d[field] = input.value; markDirty(); });
                label.htmlFor = input.id; label.append(input); row.append(label);
                if (field === 'Path') {
                    const browse = button('Browse', () => {
                        try {
                            if (typeof Dashboard.DirectoryBrowser !== 'function') throw new Error('Folder picker unavailable. Enter the server folder manually.');
                            const picker = new Dashboard.DirectoryBrowser();
                            picker.show({ header: 'Select destination folder', includeDirectories: true, includeFiles: false, path: input.value || undefined, callback(path) {
                                input.value = path; d.Path = path; markDirty(); picker.close(); browse.focus();
                            } });
                        } catch (error) { failure(error); }
                    });
                    row.append(browse);
                }
            });
            const remove = button('Remove', () => { draft = draft.filter(item => item.Id !== d.Id); markDirty(); renderCustom(); $('#AddCustomDownloadPath').focus(); });
            remove.setAttribute('aria-label', `Remove ${d.Name || 'custom destination'}`); row.append(remove); container.append(row);
        });
    }
    function matches(job, name) {
        return name === 'All' || (name === 'Active' ? value(job, 'status') === 'Running' : name === 'Queued' ? value(job, 'status') === 'Queued' : !active(job));
    }
    function renderJobs() {
        const focused = document.activeElement;
        const focusKey = focused && focused.dataset.voeFocus;
        const target = $('#VoeDlJobs'); target.replaceChildren();
        $$('[data-filter]').forEach(b => { b.setAttribute('aria-pressed', String(filter === b.dataset.filter)); b.textContent = `${b.dataset.filter} (${jobs.filter(j => matches(j, b.dataset.filter)).length})`; });
        $('#VoeDlQueueCount').textContent = `${jobs.length} items`;
        $('#VoeDlClear').disabled = !jobs.some(j => !active(j));
        const shown = jobs.filter(j => matches(j, filter));
        if (!shown.length) target.append(node('p', jobs.length ? 'No downloads with this status.' : 'No downloads yet. Add a video link to get started.', 'voe-empty'));
        shown.forEach(job => {
            const id = String(value(job, 'id')), status = value(job, 'status');
            const row = node('article', null, 'voe-job'); row.dataset.status = status;
            const heading = node('div', null, 'voe-between');
            heading.append(node('h3', value(job, 'title') || value(job, 'url') || 'Download'), node('span', status === 'Running' ? 'Downloading' : status || 'Unknown', 'voe-status'));
            row.append(heading, node('p', value(job, 'destinationName') || value(job, 'mediaType') || 'Custom destination', 'voe-muted'));
            if (status === 'Running') {
                const progress = node('progress'); progress.max = 100;
                const percent = value(job, 'progressPercent');
                if (typeof percent === 'number' && Number.isFinite(percent)) progress.value = Math.max(0, Math.min(100, percent));
                progress.setAttribute('aria-label', `Download progress: ${value(job, 'title') || 'Video'}`);
                row.append(progress, node('p', percent == null ? 'Downloading · Progress unavailable' : `${Math.floor(progress.value)}% · One download at a time`, 'voe-muted'));
            }
            if (status === 'Failed') row.append(node('p', value(job, 'message') || 'Download failed.', 'voe-error'));
            const actions = node('div', null, 'voe-between');
            const disclosure = node('details'); disclosure.open = expanded.has(id);
            const summary = node('summary', 'Details'); summary.dataset.voeFocus = `details-${id}`;
            disclosure.append(summary);
            const detail = node('div', null, 'voe-detail');
            [value(job, 'url'), value(job, 'message'), value(job, 'filePath')].filter(Boolean).forEach(text => detail.append(node('p', text)));
            const created = value(job, 'createdAt');
            if (created && !Number.isNaN(Date.parse(created))) detail.append(node('p', new Date(created).toLocaleString()));
            disclosure.append(detail);
            disclosure.addEventListener('toggle', () => { if (!disclosure.isConnected) return; if (disclosure.open) expanded.add(id); else expanded.delete(id); });
            actions.append(disclosure);
            if (active(job)) {
                const cancel = button('Cancel', async () => {
                    cancel.disabled = true;
                    try { await request(`${root}/${encodeURIComponent(id)}`, 'DELETE'); await loadJobs(); }
                    catch (error) { failure(error); cancel.disabled = false; }
                });
                cancel.dataset.voeFocus = `cancel-${id}`; actions.append(cancel);
            }
            row.append(actions); target.append(row);
        });
        if (focusKey) {
            const replacement = Array.from(target.querySelectorAll('[data-voe-focus]')).find(el => el.dataset.voeFocus === focusKey);
            if (replacement) replacement.focus({ preventScroll: true });
            else $('#VoeDlRefresh').focus({ preventScroll: true });
        }
    }
    function loadJobs() {
        if (pending) return pending;
        pending = request(root).then(data => {
            if (!Array.isArray(data)) throw new Error('Invalid download queue response.');
            jobs = data; if (visible) renderJobs();
        }).finally(() => { pending = null; });
        return pending;
    }
    function poll() {
        clearTimeout(timer);
        if (!visible) return;
        timer = setTimeout(async () => {
            try { if (!document.hidden && !$('#VoeDlDownloadsPanel').hidden) await loadJobs(); }
            catch (error) { failure(error); }
            finally { poll(); }
        }, jobs.some(active) ? 3000 : 10000);
    }
    function activate(name, focus = false) {
        $$('[data-voe-tab]').forEach(t => {
            const selected = t.dataset.voeTab === name;
            t.setAttribute('aria-selected', String(selected)); t.tabIndex = selected ? 0 : -1;
            t.classList.toggle('emby-tab-button-active', selected);
            if (selected && focus) t.focus();
        });
        $$('[data-voe-panel]').forEach(p => { p.hidden = p.dataset.voePanel !== name; });
    }
    $$('[data-voe-tab]').forEach((tab, index, tabs) => {
        tab.addEventListener('click', () => activate(tab.dataset.voeTab));
        tab.addEventListener('keydown', e => {
            if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(e.key)) return;
            e.preventDefault();
            const next = e.key === 'Home' ? 0 : e.key === 'End' ? tabs.length - 1 : (index + (e.key === 'ArrowRight' ? 1 : tabs.length - 1)) % tabs.length;
            activate(tabs[next].dataset.voeTab, true);
        });
    });
    $$('[data-filter]').forEach(b => b.addEventListener('click', () => { filter = b.dataset.filter; renderJobs(); }));
    $('#DownloadDestination').addEventListener('change', pathHint);
    $('#VoeDlRefresh').addEventListener('click', () => loadJobs().catch(failure));
    $('#VoeDlClear').addEventListener('click', async () => {
        $('#VoeDlClear').disabled = true;
        try { await request(`${root}/Inactive`, 'DELETE'); await loadJobs(); }
        catch (error) { failure(error); }
        finally { renderJobs(); }
    });
    $('#AddCustomDownloadPath').addEventListener('click', () => {
        const id = crypto.randomUUID(); draft.push({ Id: id, Name: '', Path: '' }); renderCustom(); markDirty(); $(`#voe-Name-${id}`).focus();
    });
    $('#VoeDlConfigForm').addEventListener('input', () => markDirty());
    $('#VoeDlConfigForm').addEventListener('change', () => markDirty());
    $('#VoeDlConfigForm').addEventListener('submit', async e => {
        e.preventDefault();
        if (saving) return;
        if (draft.some(d => !d.Name.trim() || !d.Path.trim())) { message('Enter a name and folder for every destination.', true); return; }
        if ($('#ClearTmdbApiAccessToken').checked && !window.confirm('Remove the saved TMDB token and disable metadata matching?')) return;
        saving = true; markDirty();
        try {
            const config = await ApiClient.getPluginConfiguration(pluginId);
            const next = draft.map(d => ({ Id: d.Id, Name: d.Name.trim(), Path: d.Path.trim() }));
            config.CustomDownloadPaths = next;
            config.CreateMovieSubfolder = $('#CreateMovieSubfolder').checked;
            config.FfmpegPath = $('#FfmpegPath').value.trim();
            config.TmdbLanguage = $('#TmdbLanguage').value.trim() || 'de-DE';
            const token = $('#TmdbApiAccessToken').value.trim();
            if ($('#ClearTmdbApiAccessToken').checked) config.TmdbApiAccessToken = '';
            else if (token) config.TmdbApiAccessToken = token;
            await ApiClient.updatePluginConfiguration(pluginId, config);
            saved = next; draft = next.map(d => ({ ...d }));
            $('#TmdbApiAccessToken').value = ''; $('#ClearTmdbApiAccessToken').checked = false;
            renderDestinations(); renderCustom(); markDirty(false); message('Settings saved.');
        } catch (error) { failure(error); }
        finally { saving = false; $('#VoeDlSave').disabled = !dirty; }
    });
    $('#VoeDlDownloadForm').addEventListener('submit', async e => {
        e.preventDefault();
        const submit = $('#VoeDlAdd'); if (submit.disabled) return; submit.disabled = true;
        try {
            await request(root, 'POST', { url: $('#VoeUrl').value.trim(), title: $('#VoeTitle').value.trim() || null, destinationId: $('#DownloadDestination').value });
            $('#VoeUrl').value = ''; $('#VoeTitle').value = ''; message('Download added to the queue.');
            await loadJobs(); poll(); $('#VoeUrl').focus();
        } catch (error) { failure(error); }
        finally { submit.disabled = !$('#DownloadDestination').value; }
    });
    page.addEventListener('viewshow', async () => {
        visible = true; clearTimeout(timer);
        try {
            if (!dirty) {
                const config = await ApiClient.getPluginConfiguration(pluginId);
                saved = (config.CustomDownloadPaths || []).map(d => ({ ...d }));
                draft = saved.map(d => ({ ...d }));
                $('#CreateMovieSubfolder').checked = !!config.CreateMovieSubfolder;
                $('#TmdbLanguage').value = config.TmdbLanguage || 'de-DE';
                $('#FfmpegPath').value = (config.FfmpegPath || '').toLowerCase() === 'ffmpeg' ? '' : config.FfmpegPath || '';
                $('#TmdbApiAccessToken').value = ''; $('#ClearTmdbApiAccessToken').checked = false;
                renderCustom(); markDirty(false);
            }
            try {
                const data = await request('Library/VirtualFolders');
                if (!Array.isArray(data)) throw new Error('Invalid library response.');
                libraries = data; renderLibraries();
            } catch (error) { libraries = []; $('#VoeDlLibraries').textContent = 'Could not load libraries. Reopen this page to retry.'; failure(error); }
            renderDestinations(); await loadJobs();
        } catch (error) { failure(error); }
        finally { poll(); }
    });
    page.addEventListener('viewhide', () => { visible = false; clearTimeout(timer); });
    window.addEventListener('beforeunload', e => { if (dirty) { e.preventDefault(); e.returnValue = ''; } });
}
