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
import uiReducer, { setReupload, setConflict, updateUpload, switchUploadState } from '../features/ui/slice';
import UploadZone from './UploadZone';

vi.mock('react-toastify', () => ({
    toast: { info: vi.fn(() => 'toast-id'), update: vi.fn(), isActive: vi.fn(() => false), dismiss: vi.fn() },
}));

vi.mock('axios', () => ({ default: { post: vi.fn(), get: vi.fn() } }));

// the checksum of the content "same", as the server and the UI calculate it
let SAME;

let root;
let container;
let store;
let zone;
let index;

const item = (name) => store.getState().ui.uploads.items.find(item => item.name === name);
const file = (name, content) => Object.assign(new File([content], name), { webkitRelativePath: '' });
const posted = () => vi.mocked(axios.post).mock.calls.map(([, data]) => data.get('files').name);

// the checksums are calculated in WebAssembly, off the faked timers
async function settle() {
    for (let i = 0; i < 10; i++) {
        await act(async () => vi.advanceTimersByTimeAsync(200));
        await act(async () => new Promise(resolve => setImmediate(resolve)));
    }
}

async function upload(...files) {
    await act(async () => zone.current.upload(files));
    await settle();
}

beforeEach(async () => {
    const { checksum } = await import('../checksum');
    SAME = await checksum(new Blob(['same']));
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'Date'] });
    index = [];
    // the uploads are held open
    vi.mocked(axios.post).mockReset().mockImplementation(() => new Promise(() => {}));
    vi.stubGlobal('fetch', vi.fn((url) => {
        if (!String(url).startsWith('/solr/')) return Promise.resolve({ ok: false });
        if (index === null) return Promise.resolve({ ok: false });
        const size = Number(new URL(url, 'http://localhost').searchParams.getAll('fq')[0].split(':')[1]);
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ response: { docs: index.filter(doc => doc.size === size) } }) });
    }));
    document.cookie = `SessionStarted=${encodeURIComponent(new Date(Date.now() - 60000).toISOString())}`;
    store = configureStore({
        reducer: { ui: uiReducer, settings: () => ({ current: { Solr: { URL: '/solr/Library' } } }) },
        middleware: (getDefaultMiddleware) => getDefaultMiddleware({ serializableCheck: false }),
    });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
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
});

afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.useRealTimers();
    vi.unstubAllGlobals();
});

describe('skipping the files that are in the library already', () => {
    it('uploads a file the library has nothing of the size of', async () => {
        await upload(file('new.jpg', 'same'));
        expect(posted()).toEqual(['/photos/new.jpg']);
        expect(item('new.jpg').state).toBe('active');
    });

    it('leaves out a file whose content is in the library, whatever it is called there', async () => {
        index = [{ size: 4, checksum: SAME, name: 'old.jpg', path: '/elsewhere/', fullPath: '/elsewhere/old.jpg' }];
        await upload(file('new.jpg', 'same'));
        expect(posted()).toEqual([]);
        expect(item('new.jpg').state).toBe('skipped');
        expect(item('new.jpg').existing).toEqual({ name: 'old.jpg', path: '/elsewhere/', fullPath: '/elsewhere/old.jpg' });
    });

    it('uploads a file that only has the size of one in the library', async () => {
        index = [{ size: 4, checksum: SAME, name: 'old.jpg', path: '/elsewhere/', fullPath: '/elsewhere/old.jpg' }];
        await upload(file('new.jpg', 'else'));
        expect(posted()).toEqual(['/photos/new.jpg']);
    });

    it('uploads only the first of the files of the same content dropped together', async () => {
        let complete;
        vi.mocked(axios.post).mockImplementationOnce(() => new Promise(resolve => { complete = resolve; }));
        await upload(file('a.jpg', 'same'), file('b.jpg', 'same'), file('c.jpg', 'else'));
        expect(item('b.jpg').state).toBe('active');
        await act(async () => complete({ data: [{ name: 'a.jpg', path: '/photos/', fullPath: '/photos/a.jpg' }] }));
        await settle();
        expect(posted().sort()).toEqual(['/photos/a.jpg', '/photos/c.jpg']);
        expect(item('b.jpg').state).toBe('skipped');
        expect(item('b.jpg').existing.fullPath).toBe('/photos/a.jpg');
    });

    it('uploads the waiting duplicate when the first upload fails later', async () => {
        let fail;
        vi.mocked(axios.post).mockImplementationOnce(() => new Promise((_, reject) => { fail = reject; }));
        await upload(file('a.jpg', 'same'), file('b.jpg', 'same'));
        expect(posted()).toEqual(['/photos/a.jpg']);
        expect(item('b.jpg').state).toBe('active');
        await act(async () => fail(new Error('disk full')));
        await settle();
        expect(posted()).toEqual(['/photos/a.jpg', '/photos/b.jpg']);
        expect(item('b.jpg').state).toBe('active');
    });

    it('does not report an empty successful response as an uploaded file', async () => {
        vi.mocked(axios.post).mockResolvedValueOnce({ data: [] });
        await upload(file('a.jpg', 'same'));
        expect(item('a.jpg').state).toBe('failed');
    });

    it('goes on with the queue after leaving one out', async () => {
        index = [{ size: 4, checksum: SAME, name: 'old.jpg', path: '/elsewhere/', fullPath: '/elsewhere/old.jpg' }];
        const files = [file('dup.jpg', 'same'), ...Array.from({ length: 5 }, (_, i) => file(`new${i}.jpg`, `content number ${i}`))];
        await upload(...files);
        // the one left out doesn't take the place of an upload
        expect(posted()).toHaveLength(4);
        expect(item('dup.jpg').state).toBe('skipped');
    });

    it('does not leave a file out for one that failed to upload', async () => {
        vi.mocked(axios.post).mockReset().mockImplementationOnce(() => Promise.reject(new Error('network error'))).mockImplementation(() => new Promise(() => {}));
        await upload(file('a.jpg', 'same'));
        expect(item('a.jpg').state).toBe('failed');
        await upload(file('b.jpg', 'same'));
        expect(posted()).toEqual(['/photos/a.jpg', '/photos/b.jpg']);
        expect(item('b.jpg').state).toBe('active');
    });

    it('uploads it anyway when told to', async () => {
        index = [{ size: 4, checksum: SAME, name: 'old.jpg', path: '/elsewhere/', fullPath: '/elsewhere/old.jpg' }];
        await upload(file('new.jpg', 'same'));
        // what the Upload Anyway button of the Uploads dialog does
        const key = item('new.jpg').key;
        await act(async () => store.dispatch(updateUpload({ key, value: { force: true } })));
        await act(async () => store.dispatch(switchUploadState({ key, to: 'queued' })));
        await act(async () => zone.current.upload(null, true));
        await settle();
        expect(posted()).toEqual(['/photos/new.jpg']);
        expect(item('new.jpg').state).toBe('active');
        expect(item('new.jpg').existing).toBeUndefined();
    });

    it('uploads everything when the setting is off, without looking anything up', async () => {
        index = [{ size: 4, checksum: SAME, name: 'old.jpg', path: '/elsewhere/', fullPath: '/elsewhere/old.jpg' }];
        await act(async () => store.dispatch(setReupload(true)));
        await upload(file('new.jpg', 'same'));
        expect(posted()).toEqual(['/photos/new.jpg']);
        expect(vi.mocked(fetch).mock.calls.filter(([url]) => String(url).startsWith('/solr/'))).toEqual([]);
    });

    it('uploads the file when the index cannot be asked', async () => {
        index = null;
        await upload(file('new.jpg', 'same'));
        expect(posted()).toEqual(['/photos/new.jpg']);
    });
});

describe('skipping the URLs whose content is in the library already', () => {
    const existing = { name: 'old.mp4', path: '/elsewhere/', fullPath: '/elsewhere/old.mp4' };
    const url = 'https://example.com/video';

    // what the server sends while it downloads a URL
    function mockDownload(...lines) {
        const requests = [];
        vi.stubGlobal('fetch', vi.fn((target) => {
            if (!String(target).includes('/api/library/upload')) return Promise.resolve({ ok: false });
            requests.push(new URL(target).searchParams);
            const chunks = lines.map(line => new TextEncoder().encode(line + '\n'));
            return Promise.resolve({ body: { getReader: () => ({ read: () => Promise.resolve(chunks.length ? { done: false, value: chunks.shift() } : { done: true }) }) } });
        }));
        return requests;
    }

    const upload = async (item) => {
        await act(async () => zone.current.upload([item]));
        await settle();
    };

    const download = () => store.getState().ui.uploads.items.find(item => item.url === url);

    it('asks the server to leave out what is in the library already', async () => {
        const requests = mockDownload('Name: video.mp4', 'Result: {}');
        await upload(url);
        expect(requests[0].get('reupload')).toBe('false');
        expect(requests[0].get('conflict')).toBe('rename');
        expect(download().state).toBe('succeeded');
    });

    it('lists the URL as skipped with the file the server found', async () => {
        mockDownload('Name: video.mp4', 'Downloading: 1.0', `Skipped: ${JSON.stringify(existing)}`);
        await upload(url);
        expect(download().state).toBe('skipped');
        expect(download().existing).toEqual(existing);
    });

    it('does not ask for it when the setting is off', async () => {
        await act(async () => store.dispatch(setReupload(true)));
        const requests = mockDownload('Name: video.mp4', 'Result: {}');
        await upload(url);
        expect(requests[0].get('reupload')).toBe('true');
    });

    it('asks to overwrite a file of the same name when set to', async () => {
        await act(async () => store.dispatch(setConflict('overwrite')));
        const requests = mockDownload('Name: video.mp4', 'Result: {}');
        await upload(url);
        expect(requests[0].get('conflict')).toBe('overwrite');
    });

    it('keeps the file when told to upload it anyway', async () => {
        mockDownload('Name: video.mp4', `Skipped: ${JSON.stringify(existing)}`);
        await upload(url);
        const requests = mockDownload('Name: video.mp4', 'Result: {}');
        const key = download().key;
        await act(async () => store.dispatch(updateUpload({ key, value: { force: true } })));
        await act(async () => store.dispatch(switchUploadState({ key, to: 'queued' })));
        await act(async () => zone.current.upload(null, true));
        await settle();
        expect(requests[0].get('reupload')).toBe('true');
        expect(download().state).toBe('succeeded');
        expect(download().existing).toBeUndefined();
    });
});
