// @vitest-environment jsdom

/*
 *  Copyright © 2024 Travelonium AB
 *
 *  This file is part of Arcadeia.
 *
 *  Arcadeia is free software: you can redistribute it and/or modify
 *  it under the terms of the GNU Affero General Public License as published
 *  by the Free Software Foundation, either version 3 of the License, or
 *  (at your option) any later version.
 *
 *  Arcadeia is distributed in the hope that it will be useful,
 *  but WITHOUT ANY WARRANTY; without even the implied warranty of
 *  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 *  GNU Affero General Public License for more details.
 *
 *  You should have received a copy of the GNU Affero General Public License
 *  along with Arcadeia. If not, see <https://www.gnu.org/licenses/>.
 *
 */

import { act, createRef } from 'react';
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { createRoot } from 'react-dom/client';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router';
import { configureStore } from '@reduxjs/toolkit';
import axios from 'axios';
import { toast } from 'react-toastify';
import uiReducer, { queueUpload, startUpload, setReupload, updateUpload, switchUploadState, setSimultaneousUploads } from '../features/ui/slice';
import UploadZone from './UploadZone';

vi.mock('react-toastify', () => ({
    toast: { info: vi.fn(() => 'toast-id'), update: vi.fn(), isActive: vi.fn(() => false), dismiss: vi.fn() },
}));

vi.mock('axios', () => ({ default: { post: vi.fn(), get: vi.fn() } }));

const URL_ = 'https://example.test/video';
const PATH = '/photos/';
const KEY = PATH + URL_;

let root;
let container;
let store;
let zone;
// whether the server says it's still downloading the URL
let running;
// how the server says it ended once it isn't running, null when it knows nothing of it
let ended;
// the files of the library at their full paths, as the index has them
let indexed;
// whether the server can be reached
let online;
// what the download itself streams
let stream;
// how the server answers a cancellation
let cancelled;

async function mount() {
    zone = createRef();
    await act(async () => {
        root.render(
            <Provider store={store}>
                <MemoryRouter initialEntries={['/photos/']}>
                    <UploadZone ref={zone} />
                </MemoryRouter>
            </Provider>
        );
    });
    await act(async () => vi.advanceTimersByTimeAsync(200));
}

function item() {
    return store.getState().ui.uploads.items.find(item => item.key === KEY);
}

// how many times the server was asked where it's at with the download
function heads() {
    return vi.mocked(fetch).mock.calls.filter(([target, options]) => String(target).includes('/api/downloads') && !options?.method).length;
}

beforeEach(() => {
    vi.useFakeTimers();
    running = true;
    ended = null;
    indexed = [];
    online = true;
    stream = [];
    cancelled = 204;
    vi.stubGlobal('fetch', vi.fn((target, options) => {
        if (options?.method === 'DELETE') return Promise.resolve({ ok: cancelled < 300, status: cancelled });
        if (String(target).includes('/api/downloads')) {
            if (!online) return Promise.reject(new Error('offline'));
            const outcome = running ? { state: 'running' } : ended;
            return Promise.resolve({ ok: !!outcome, status: outcome ? 200 : 404, json: () => Promise.resolve(outcome) });
        }
        if (String(target).startsWith('/solr/')) {
            const filters = new URLSearchParams(String(target).split('?')[1]).getAll('fq');
            const term = (field) => filters.find(fq => fq.startsWith(`{!term f=${field}}`))?.slice(`{!term f=${field}}`.length);
            const named = (file) => ({ name: file.fullPath.split('/').pop(), path: PATH, ...file });
            let docs;
            if (term('fullPath')) {
                docs = indexed.filter(file => file.fullPath === term('fullPath')).map(named);
            } else {
                // the files of a folder of a size written since a time
                const size = Number(filters.find(fq => fq.startsWith('size:')).slice('size:'.length));
                const since = Date.parse(filters.find(fq => fq.startsWith('dateModified:[')).slice('dateModified:['.length).split(' TO ')[0]);
                docs = indexed.filter(file => term('path') === PATH && file.size === size && Date.parse(file.dateModified) >= since).map(named);
            }
            return Promise.resolve({ ok: true, json: () => Promise.resolve({ response: { docs } }) });
        }
        // the download itself: what it's given to stream, and then nothing more, unless it's given
        // an error to break with or a null to end with
        const chunks = [...stream];
        const signal = options?.signal;
        return Promise.resolve({ ok: true, body: { getReader: () => ({
            read: () => {
                if (!chunks.length) return new Promise((resolve, reject) => {
                    signal?.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')));
                });
                const chunk = chunks.shift();
                if (chunk instanceof Error) return Promise.reject(chunk);
                if (chunk === null) return Promise.resolve({ done: true });
                return Promise.resolve({ done: false, value: new TextEncoder().encode(chunk) });
            },
        }) } });
    }));
    document.cookie = `SessionStarted=${encodeURIComponent(new Date(Date.now() - 60000).toISOString())}`;
    vi.mocked(axios.post).mockReset();
    vi.mocked(toast.info).mockClear();
    store = configureStore({
        reducer: { ui: uiReducer, settings: () => ({ current: { Solr: { URL: '/solr/library' } } }) },
        middleware: (getDefaultMiddleware) => getDefaultMiddleware({ serializableCheck: false }),
    });
    store.dispatch(setReupload(true));
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
});

afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
    vi.useRealTimers();
});

describe('a URL download whose progress was lost with the page', () => {
    it('is asked after until the server is done with it, rather than left resolving', async () => {
        // started by this session before the page was reloaded
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        store.dispatch({ type: 'ui/updateUpload', payload: { key: KEY, value: { status: 'Resolving...' } } });

        await mount();

        expect(item().state).toBe('active');
        expect(item().status).toBe('Running on the Server...');

        running = false;
        await act(async () => vi.advanceTimersByTimeAsync(5000));

        expect(item().state).toBe('failed');
        expect(item().error).toMatch(/no longer knows how it ended/);
    });

    it('is left succeeded when the server says it made it to the library', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        running = false;
        ended = { state: 'succeeded', name: 'video.mp4', path: PATH, fullPath: PATH + 'video.mp4' };

        await mount();

        expect(item().state).toBe('succeeded');
        expect(item().name).toBe('video.mp4');
    });

    it('is not left as an earlier attempt of it ended', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        running = false;
        ended = { state: 'failed', reason: 'HTTP Error 403', endedAt: new Date(Date.now() - 24 * 60 * 60 * 1000).toISOString() };

        await mount();

        expect(item().state).toBe('failed');
        expect(item().error).toMatch(/no longer knows how it ended/);
    });

    it('is left failed with the reason the server gives', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        running = false;
        ended = { state: 'failed', reason: 'HTTP Error 403' };

        await mount();

        expect(item().state).toBe('failed');
        expect(item().error).toBe('HTTP Error 403');
    });

    it('is left skipped when it was in the library already', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        running = false;
        ended = { state: 'skipped', name: 'video.mp4', path: '/other/', fullPath: '/other/video.mp4' };

        await mount();

        expect(item().state).toBe('skipped');
        expect(item().existing.fullPath).toBe('/other/video.mp4');
    });

    it('no longer shows how far it was when it was last heard of', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        store.dispatch({ type: 'ui/updateUpload', payload: { key: KEY, progress: 0.18, value: { status: 'Downloading...' } } });

        await mount();

        expect(item().status).toBe('Running on the Server...');
        expect(store.getState().ui.uploads.progress[KEY]).toBeUndefined();
    });

    it('is not failed for a moment the server could not be reached', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());

        online = false;
        await mount();
        await act(async () => vi.advanceTimersByTimeAsync(5000));

        expect(item().state).toBe('active');

        // asked again later each time there's no telling
        online = true;
        await act(async () => vi.advanceTimersByTimeAsync(10000));

        expect(item().status).toBe('Running on the Server...');
    });

    it('is given up on once the server could not be reached for long, rather than asked after forever', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());

        online = false;
        await mount();
        await act(async () => vi.advanceTimersByTimeAsync(15 * 60 * 1000));

        expect(item().state).toBe('failed');
        expect(item().error).toMatch(/couldn't be asked/);

        const asked = heads();
        await act(async () => vi.advanceTimersByTimeAsync(15 * 60 * 1000));
        expect(heads()).toBe(asked);
    });

    it('is given up on at once when the session has expired', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());

        vi.mocked(fetch).mockImplementationOnce(() => Promise.resolve({ ok: false, status: 401 }));
        await mount();

        expect(item().state).toBe('failed');
        expect(item().error).toMatch(/couldn't be asked/);
    });

    it('is not asked after while this page still reads its progress, e.g. after visiting the settings', async () => {
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));
        expect(item().state).toBe('active');

        await act(async () => root.render(<></>));
        await mount();
        await act(async () => vi.advanceTimersByTimeAsync(10000));

        expect(heads()).toBe(0);
        expect(item().state).toBe('active');
    });
});

describe('a URL download nothing was learnt of ahead of it', () => {
    it('leaves resolving once the server says it has started', async () => {
        stream = ['Error: Looking the URL up failed or timed out.\nStarting: ' + URL_ + '\n'];
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(item().state).toBe('active');
        expect(item().status).toBe('Starting...');
        expect(item().error).toMatch(/timed out/);
    });
});

describe('cancelling a URL download', () => {
    function deletes() {
        return vi.mocked(fetch).mock.calls.filter(([, options]) => options?.method === 'DELETE');
    }

    it('has the server stop it and leaves it failed saying so', async () => {
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));
        expect(item().state).toBe('active');

        await act(async () => zone.current.cancel(KEY));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        const [[target]] = deletes();
        expect(new URL(target).pathname).toBe('/api/downloads');
        expect(new URL(target).searchParams.get('url')).toBe(URL_);
        expect(new URL(target).searchParams.get('path')).toBe(PATH);
        // the stream it stopped reading doesn't have it fail another way
        expect(item().state).toBe('failed');
        expect(item().error).toBe('Cancelled.');
    });

    it('stops asking after one whose progress was lost with the page', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        await mount();
        expect(heads()).toBe(1);

        await act(async () => zone.current.cancel(KEY));
        await act(async () => vi.advanceTimersByTimeAsync(20000));

        expect(heads()).toBe(1);
        expect(deletes().length).toBe(1);
        expect(item().state).toBe('failed');
        expect(item().error).toBe('Cancelled.');
    });

    it('leaves one the server had just finished as it ended there, rather than cancelled', async () => {
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        // done on the server the moment before, which has nothing left to cancel
        cancelled = 404;
        running = false;
        ended = { state: 'succeeded', name: 'video.mp4', path: PATH, fullPath: PATH + 'video.mp4', endedAt: new Date().toISOString() };
        await act(async () => zone.current.cancel(KEY));

        expect(item().state).toBe('succeeded');
        expect(item().name).toBe('video.mp4');
    });

    it('leaves one the server knows nothing of cancelled', async () => {
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        cancelled = 404;
        running = false;
        await act(async () => zone.current.cancel(KEY));

        expect(item().state).toBe('failed');
        expect(item().error).toBe('Cancelled.');
    });

    it('says so when the server could not be told', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        await mount();

        vi.mocked(fetch).mockImplementationOnce(() => Promise.reject(new Error('offline')));
        await act(async () => zone.current.cancel(KEY));

        expect(item().state).toBe('failed');
        expect(item().error).toMatch(/couldn't be told/);
    });
});

describe('cancelling a URL download too late', () => {
    it('follows it until the server is done adding it to the library, and leaves it as it ended', async () => {
        cancelled = 409;
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        await act(async () => zone.current.cancel(KEY));
        expect(item().state).toBe('active');
        expect(heads()).toBe(1);

        expect(item().status).toBe('Running on the Server...');

        running = false;
        ended = { state: 'succeeded', name: 'video.mp4', path: PATH, fullPath: PATH + 'video.mp4' };
        await act(async () => vi.advanceTimersByTimeAsync(5000));

        expect(item().state).toBe('succeeded');
    });

    it('is asked after once at a time, whatever was still on its way when it was cancelled', async () => {
        cancelled = 409;
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        await mount();
        expect(heads()).toBe(1);

        // the next time it's asked, the answer is still on its way when it's cancelled
        let answer;
        vi.mocked(fetch).mockImplementationOnce(() => new Promise((resolve) => { answer = resolve; }));
        await act(async () => vi.advanceTimersByTimeAsync(5000));
        expect(heads()).toBe(2);

        await act(async () => zone.current.cancel(KEY));
        expect(heads()).toBe(3);

        await act(async () => answer({ ok: true, status: 200, json: () => Promise.resolve({ state: 'running' }) }));
        await act(async () => vi.advanceTimersByTimeAsync(5000));

        expect(heads()).toBe(4);
    });
});

describe('a URL download whose progress is lost on its way to the page', () => {
    it('is asked after rather than failed, as the server carries on with it', async () => {
        stream = ['Downloading: 0.500\n', new TypeError('network error')];
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(item().state).toBe('active');
        expect(item().status).toBe('Running on the Server...');

        running = false;
        ended = { state: 'succeeded', name: 'video.mp4', path: PATH, fullPath: PATH + 'video.mp4', endedAt: new Date().toISOString() };
        await act(async () => vi.advanceTimersByTimeAsync(5000));

        expect(item().state).toBe('succeeded');
    });

    it('is asked after by the page as it is now, when it was read since before e.g. a visit to the settings', async () => {
        let lose;
        vi.mocked(fetch).mockImplementationOnce(() => Promise.resolve({ ok: true, body: { getReader: () => ({
            read: () => new Promise((resolve, reject) => { lose = reject; }),
        }) } }));
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        // it's still read as the upload zone is mounted again, which doesn't ask after it then
        await act(async () => root.render(<></>));
        await mount();
        expect(heads()).toBe(0);

        await act(async () => lose(new TypeError('network error')));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(heads()).toBe(1);
        expect(item().state).toBe('active');
        expect(item().status).toBe('Running on the Server...');
    });

    it('is asked after when it ends without telling how', async () => {
        stream = ['Downloading: 0.500\n', null];
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(item().state).toBe('active');
        expect(heads()).toBe(1);
    });

    it('is left failed saying so when the server knows nothing of it either', async () => {
        stream = [new TypeError('network error')];
        running = false;
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(item().state).toBe('failed');
        expect(item().error).toMatch(/^network error/);
    });
});

describe('a URL download the server fails', () => {
    it('says why the server refused it, rather than the status alone', async () => {
        await mount();
        vi.mocked(fetch).mockImplementationOnce(() => Promise.resolve({ ok: false, status: 429, text: () => Promise.resolve('Failed: Too many downloads are in progress. Try again shortly.\n') }));
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(item().state).toBe('failed');
        expect(item().error).toBe('Too many downloads are in progress. Try again shortly.');
    });

    it('says the status when it was refused another way, e.g. by a proxy', async () => {
        await mount();
        vi.mocked(fetch).mockImplementationOnce(() => Promise.resolve({ ok: false, status: 502, text: () => Promise.resolve('<html><body>Bad Gateway</body></html>') }));
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(item().state).toBe('failed');
        expect(item().error).toBe('Upload request failed (502).');
    });

    it('does not blame what went wrong before its file arrived for what fails after', async () => {
        stream = ['Error: Looking the URL up failed or timed out.\nProcessing: /photos/video.mp4\nFailed: Failed to process the media file.\n'];
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(item().state).toBe('failed');
        expect(item().error).toBe('Failed to process the media file.');
    });

    it('keeps the error yt-dlp gave rather than the failure it ends with', async () => {
        stream = ['Error: Unable to download video: HTTP Error 403\nFailed: Media file downloading failed.\n'];
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(item().state).toBe('failed');
        expect(item().error).toBe('Unable to download video: HTTP Error 403');
    });

    it('keeps the reason it failed', async () => {
        stream = ['Failed: The URL is being downloaded already.\n'];
        await mount();
        await act(async () => zone.current.upload([URL_]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(item().state).toBe('failed');
        expect(item().error).toBe('The URL is being downloaded already.');
    });
});

describe('a file upload lost with the page', () => {
    const FILE_KEY = PATH + 'clip.mp4';

    function file() {
        return store.getState().ui.uploads.items.find(item => item.key === FILE_KEY);
    }

    // what's left of an active upload of a file once the page is opened again: the file is gone
    function lost(size = undefined) {
        store.dispatch(queueUpload({ key: FILE_KEY, value: { name: 'clip.mp4', path: PATH, file: {}, ...(size ? { size } : {}) } }));
        store.dispatch(switchUploadState({ key: FILE_KEY, to: 'active' }));
        store.dispatch(updateUpload({ key: FILE_KEY, value: { status: 'Uploading...' } }));
    }

    it('is left succeeded when the library has it', async () => {
        lost();
        indexed = [{ fullPath: PATH + 'clip.mp4', dateModified: new Date().toISOString() }];

        await mount();

        expect(file().state).toBe('succeeded');
    });

    it('is not taken for a file of its name that was there before', async () => {
        lost();
        indexed = [{ fullPath: PATH + 'clip.mp4', dateModified: new Date(Date.now() - 24 * 60 * 60 * 1000).toISOString() }];

        await mount();
        await act(async () => vi.advanceTimersByTimeAsync(2 * 60 * 1000));

        expect(file().state).toBe('failed');
    });

    it('is left failed saying why when the library does not have it after a while', async () => {
        lost();

        await mount();
        // the server may still be adding it
        expect(file().state).toBe('active');

        await act(async () => vi.advanceTimersByTimeAsync(2 * 60 * 1000));

        expect(file().state).toBe('failed');
        expect(file().error).toMatch(/^The page was closed before it was uploaded/);
    });

    it('is found under the name the server gave it, by its size', async () => {
        lost(5);
        // one of its name was there before it, so it was given another
        indexed = [
            { fullPath: PATH + 'clip.mp4', size: 5, dateModified: new Date(Date.now() - 24 * 60 * 60 * 1000).toISOString() },
            { fullPath: PATH + 'clip (1).mp4', size: 5, dateModified: new Date().toISOString() },
        ];

        await mount();

        expect(file().state).toBe('succeeded');
        expect(file().name).toBe('clip (1).mp4');
    });

    it('is not looked for any longer once it is cancelled', async () => {
        lost(5);
        await mount();
        expect(file().state).toBe('active');

        await act(async () => zone.current.cancel(FILE_KEY));
        expect(file().error).toBe('Cancelled.');

        // there by the time it would have been looked for again
        indexed = [{ fullPath: PATH + 'clip.mp4', size: 5, dateModified: new Date().toISOString() }];
        await act(async () => vi.advanceTimersByTimeAsync(2 * 60 * 1000));

        expect(file().state).toBe('failed');
        expect(file().error).toBe('Cancelled.');
    });

    it('is found once the server is done adding it', async () => {
        lost(5);

        await mount();
        expect(file().state).toBe('active');

        indexed = [{ fullPath: PATH + 'clip.mp4', size: 5, dateModified: new Date().toISOString() }];
        await act(async () => vi.advanceTimersByTimeAsync(5000));

        expect(file().state).toBe('succeeded');
    });

    it('is left failed when still queued, as there is nothing left to send', async () => {
        store.dispatch(queueUpload({ key: FILE_KEY, value: { name: 'clip.mp4', path: PATH, file: {} } }));

        await mount();

        expect(file().state).toBe('failed');
        expect(file().error).toMatch(/picked again/);
    });
});

describe('cancelling a file upload', () => {
    const FILE_KEY = PATH + 'clip.mp4';

    function file() {
        return store.getState().ui.uploads.items.find(item => item.key === FILE_KEY);
    }

    it('stops sending it and leaves it failed saying so', async () => {
        vi.mocked(axios.post).mockImplementation((target, data, config) => new Promise((resolve, reject) => {
            config.signal.addEventListener('abort', () => reject(new Error('canceled')));
        }));
        await mount();
        await act(async () => zone.current.upload([Object.assign(new File(['x'], 'clip.mp4'), { webkitRelativePath: '' })]));
        await act(async () => vi.advanceTimersByTimeAsync(500));
        expect(file().state).toBe('active');

        await act(async () => zone.current.cancel(FILE_KEY));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(vi.mocked(axios.post).mock.calls[0][2].signal.aborted).toBe(true);
        expect(file().state).toBe('failed');
        expect(file().error).toBe('Cancelled.');
    });

    it('is not done once it was sent in whole, as the server is adding it to the library', async () => {
        vi.mocked(axios.post).mockImplementation(() => new Promise(() => {}));
        await mount();
        await act(async () => zone.current.upload([Object.assign(new File(['x'], 'clip.mp4'), { webkitRelativePath: '' })]));
        await act(async () => vi.advanceTimersByTimeAsync(500));
        await act(async () => vi.mocked(axios.post).mock.calls[0][2].onUploadProgress({ progress: 1.0 }));
        expect(file().status).toBe('Processing...');

        await act(async () => zone.current.cancel(FILE_KEY));

        expect(vi.mocked(axios.post).mock.calls[0][2].signal.aborted).toBe(false);
        expect(file().state).toBe('active');
    });

    it('is not done for a remount while it is still being sent', async () => {
        vi.mocked(axios.post).mockImplementation(() => new Promise(() => {}));
        await mount();
        await act(async () => zone.current.upload([Object.assign(new File(['x'], 'clip.mp4'), { webkitRelativePath: '' })]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        await act(async () => root.render(<></>));
        await mount();
        await act(async () => vi.advanceTimersByTimeAsync(15000));

        expect(file().state).toBe('active');
    });
});

describe('taking an upload being added to the library off the list', () => {
    const FILE_KEY = PATH + 'clip.mp4';

    it('leaves its request alone and frees its slot, with nothing of it told to the list after', async () => {
        let respond;
        vi.mocked(axios.post).mockImplementation(() => new Promise((resolve) => { respond = resolve; }));
        store.dispatch(setSimultaneousUploads(1));
        await mount();
        await act(async () => zone.current.upload([Object.assign(new File(['x'], 'clip.mp4'), { webkitRelativePath: '' }), Object.assign(new File(['y'], 'next.mp4'), { webkitRelativePath: '' })]));
        await act(async () => vi.advanceTimersByTimeAsync(500));
        const next = () => store.getState().ui.uploads.items.find(item => item.key === PATH + 'next.mp4');
        expect(next().state).toBe('queued');
        // sent in whole, it's the server's to add to the library
        await act(async () => vi.mocked(axios.post).mock.calls[0][2].onUploadProgress({ progress: 1.0 }));

        await act(async () => zone.current.dismiss(FILE_KEY));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(vi.mocked(axios.post).mock.calls[0][2].signal.aborted).toBe(false);
        expect(store.getState().ui.uploads.items.some(item => item.key === FILE_KEY)).toBe(false);
        expect(next().state).toBe('active');

        await act(async () => respond({ status: 200, data: [{ name: 'clip.mp4', fullPath: '/photos/clip.mp4' }] }));

        expect(store.getState().ui.uploads.items.some(item => item.key === FILE_KEY)).toBe(false);
    });

    it('takes one the server would not cancel off the list', async () => {
        cancelled = 409;
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        await mount();

        await act(async () => zone.current.cancel(KEY));
        expect(item().state).toBe('active');

        await act(async () => zone.current.dismiss(KEY));
        const asked = heads();
        await act(async () => vi.advanceTimersByTimeAsync(20000));

        expect(item()).toBeUndefined();
        expect(heads()).toBe(asked);
    });

    it('stops sending a file that is still on its way', async () => {
        vi.mocked(axios.post).mockImplementation(() => new Promise(() => {}));
        await mount();
        await act(async () => zone.current.upload([Object.assign(new File(['x'], 'clip.mp4'), { webkitRelativePath: '' })]));
        await act(async () => vi.advanceTimersByTimeAsync(500));

        await act(async () => zone.current.dismiss(FILE_KEY));

        expect(vi.mocked(axios.post).mock.calls[0][2].signal.aborted).toBe(true);
        expect(store.getState().ui.uploads.items.some(item => item.key === FILE_KEY)).toBe(false);
    });

    it('stops asking after a download', async () => {
        store.dispatch(queueUpload({ key: KEY, value: { url: URL_, path: PATH } }));
        store.dispatch(startUpload());
        await mount();
        expect(heads()).toBe(1);

        await act(async () => zone.current.dismiss(KEY));
        await act(async () => vi.advanceTimersByTimeAsync(20000));

        expect(item()).toBeUndefined();
        expect(heads()).toBe(1);
    });
});

describe('cancelling all', () => {
    it('cancels every active upload but those being added to the library', async () => {
        vi.mocked(axios.post).mockImplementation(() => new Promise(() => {}));
        await mount();
        await act(async () => zone.current.upload([URL_, Object.assign(new File(['x'], 'clip.mp4'), { webkitRelativePath: '' })]));
        await act(async () => vi.advanceTimersByTimeAsync(500));
        // one whose file is being added to the library, as one whose progress was lost with the page
        store.dispatch(queueUpload({ key: '/photos/https://example.test/other', value: { url: 'https://example.test/other', path: PATH } }));
        store.dispatch(switchUploadState({ key: '/photos/https://example.test/other', to: 'active' }));
        const other = () => store.getState().ui.uploads.items.find(item => item.key === '/photos/https://example.test/other');
        store.dispatch(updateUpload({ key: other().key, value: { status: 'Processing...' } }));
        expect(store.getState().ui.uploads.items.filter(item => item.state === 'active').length).toBe(3);

        await act(async () => zone.current.cancelAll());
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(item().state).toBe('failed');
        expect(store.getState().ui.uploads.items.find(item => item.key === PATH + 'clip.mp4').state).toBe('failed');
        expect(other().state).toBe('active');
    });

    it('pauses the queue so the queued ones do not start in the slots freed', async () => {
        vi.mocked(axios.post).mockImplementation(() => new Promise(() => {}));
        store.dispatch(setSimultaneousUploads(1));
        await mount();
        await act(async () => zone.current.upload([URL_, 'https://example.test/queued']));
        await act(async () => vi.advanceTimersByTimeAsync(500));
        expect(item().state).toBe('active');

        await act(async () => zone.current.cancelAll());
        await act(async () => vi.advanceTimersByTimeAsync(500));

        expect(store.getState().ui.uploads.paused).toBe(true);
        expect(store.getState().ui.uploads.items.find(item => item.url === 'https://example.test/queued').state).toBe('queued');
        // and says so, as what's added after waits behind them
        expect(toast.info).toHaveBeenCalledWith(expect.stringMatching(/paused/), expect.anything());

        vi.mocked(toast.info).mockClear();
        await act(async () => zone.current.upload(['https://example.test/later']));

        expect(toast.info).toHaveBeenCalledWith(expect.stringMatching(/paused/), expect.anything());
        expect(store.getState().ui.uploads.items.find(item => item.url === 'https://example.test/later').state).toBe('queued');
    });
});
