import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { JSDOM } from 'jsdom';

const html = readFileSync(new URL('../Jellyfin.Plugin.Template/Configuration/configPage.html', import.meta.url), 'utf8');
const js = readFileSync(new URL('../Jellyfin.Plugin.Template/Configuration/configPage.js', import.meta.url), 'utf8');
const tick = () => new Promise(resolve => setImmediate(resolve));
async function setup() {
    const dom = new JSDOM(html, { runScripts: 'outside-only', url: 'http://localhost/web/' });
    const { window: w } = dom;
    let config = { CustomDownloadPaths: [{ Id: 'custom', Name: 'Archive', Path: '/archive' }], TmdbLanguage: 'de-DE', TmdbApiAccessToken: 'keep-me' };
    let jobs = [
        { Id: 'running', Title: '<img src=x>', Status: 'Running', ProgressPercent: 45, DestinationName: 'Movies' },
        { id: 'queued', title: 'Next', status: 'Queued', destinationName: 'Movies' },
        { Id: 'done', Title: 'Done', Status: 'Completed' }
    ];
    const calls = [];
    w.Dashboard = {};
    w.ApiClient = {
        getUrl: path => path,
        getPluginConfiguration: async () => structuredClone(config),
        updatePluginConfiguration: async (_, next) => { config = structuredClone(next); },
        ajax: async request => {
            calls.push(request);
            if (request.url === 'Library/VirtualFolders') return [{ ItemId: 'lib', Name: 'Movies', Locations: ['/movies', '/classics'] }];
            if (request.type === 'GET') return structuredClone(jobs);
            if (request.type === 'POST') { jobs.push({ Id: 'new', Title: JSON.parse(request.data).title, Status: 'Queued' }); return jobs.at(-1); }
            if (request.url.endsWith('/Inactive')) jobs = jobs.filter(j => ['Running', 'Queued'].includes(j.Status || j.status));
            else jobs = jobs.filter(j => j.Id !== request.url.split('/').at(-1));
        }
    };
    w.eval(js.replace('export default function', 'window.Controller = function'));
    const page = w.document.querySelector('#VoeDlPage');
    new w.Controller(page);
    page.dispatchEvent(new w.Event('viewshow'));
    await tick(); await tick();
    return { w, page, calls, config: () => config, close: () => { page.dispatchEvent(new w.Event('viewhide')); w.close(); } };
}
test('real API queue, filters, safe text and cancellation', async () => {
    const app = await setup();
    try {
        const d = app.w.document;
        assert.equal(d.querySelectorAll('.voe-job').length, 3);
        assert.equal(d.querySelector('progress').value, 45);
        assert.equal(d.querySelector('.voe-job img'), null);
        d.querySelector('[data-filter=Queued]').click();
        assert.equal(d.querySelectorAll('.voe-job').length, 1);
        d.querySelector('[data-filter=All]').click();
        d.querySelector('[data-voe-focus=cancel-running]').click();
        await tick(); await tick();
        assert.equal(d.querySelectorAll('.voe-job').length, 2);
    } finally { app.close(); }
});
test('settings drafts stay out of destination list until saved; token preserved', async () => {
    const app = await setup();
    try {
        const d = app.w.document;
        const name = d.querySelector('#voe-Name-custom');
        name.value = 'Changed'; name.dispatchEvent(new app.w.Event('input', { bubbles: true }));
        assert.match(d.querySelector('#DownloadDestination').textContent, /Archive/);
        d.querySelector('#VoeDlConfigForm').dispatchEvent(new app.w.Event('submit', { cancelable: true }));
        await tick(); await tick();
        assert.match(d.querySelector('#DownloadDestination').textContent, /Changed/);
        assert.equal(app.config().TmdbApiAccessToken, 'keep-me');
        assert.equal(d.querySelector('#VoeDlSave').disabled, true);
    } finally { app.close(); }
});
test('submission uses existing API contract and clear removes finished jobs', async () => {
    const app = await setup();
    try {
        const d = app.w.document;
        d.querySelector('#VoeUrl').value = 'https://voe.sx/example';
        d.querySelector('#VoeTitle').value = 'My video';
        d.querySelector('#VoeDlDownloadForm').dispatchEvent(new app.w.Event('submit', { cancelable: true }));
        await tick(); await tick();
        const post = app.calls.find(c => c.type === 'POST');
        assert.deepEqual(JSON.parse(post.data), { url: 'https://voe.sx/example', title: 'My video', destinationId: 'Library:lib:0' });
        d.querySelector('#VoeDlClear').click();
        await tick(); await tick();
        assert.equal(d.querySelectorAll('.voe-job').length, 3);
        assert.equal(d.querySelector('[data-filter=Finished]').textContent, 'Finished (0)');
    } finally { app.close(); }
});
test('keyboard tabs and page lifecycle use one polling timeout', async () => {
    const app = await setup();
    try {
        const d = app.w.document;
        d.querySelector('#VoeDlDownloadsTab').dispatchEvent(new app.w.KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true }));
        assert.equal(d.querySelector('#VoeDlSettingsTab').getAttribute('aria-selected'), 'true');
        assert.equal(d.querySelector('#VoeDlDownloadsPanel').hidden, true);
        assert.equal((js.match(/setTimeout\(/g) || []).length, 1);
        assert.equal(js.includes('setInterval('), false);
        assert.ok(html.includes('data-controller="__plugin/voe-config.js"'));
    } finally { app.close(); }
});
