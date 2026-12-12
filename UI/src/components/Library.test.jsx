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

import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { toast } from 'react-toastify';
import { Library } from './Library';

vi.mock('react-toastify', () => ({
    toast: { success: vi.fn(), error: vi.fn(), info: vi.fn(), update: vi.fn(), dismiss: vi.fn() },
}));

const sort = {
    fields: [{ id: 0, name: "Name", value: "name", active: true }],
    direction: "asc",
};

function makeInstance({ pathname = '/photos/', search = '', items = [] } = {}) {
    const instance = new Library({
        location: { pathname, search },
        searchParams: new URLSearchParams(search),
        search: { sort },
        settings: {},
        dispatch: vi.fn(),
    });
    instance.state.items = items;
    // the instance isn't mounted, so apply state updates synchronously
    instance.setState = (state, callback) => {
        Object.assign(instance.state, typeof state === 'function' ? state(instance.state) : state);
        callback?.();
    };
    instance.refresh = vi.fn();
    instance.scrollToItem = vi.fn();
    return instance;
}

function mockFetch(ok, body) {
    const fetch = vi.fn().mockResolvedValue({ ok, json: () => Promise.resolve(body) });
    vi.stubGlobal('fetch', fetch);
    return fetch;
}

function createFolder(instance, name) {
    return new Promise((resolve) => instance.createFolder(name, (source, succeeded) => resolve({ source, succeeded })));
}

// ─── createFolder ─────────────────────────────────────────────────────────────

describe('createFolder', () => {
    beforeEach(() => { vi.clearAllMocks(); });
    afterEach(() => { vi.unstubAllGlobals(); });

    it('posts to the folder endpoint of the current path', async () => {
        const fetch = mockFetch(true, { id: '1', name: 'New Folder' });
        await createFolder(makeInstance({ pathname: '/my photos/#1/' }));
        const [url, options] = fetch.mock.calls[0];
        expect(url).toBe('/api/library/folder/my%20photos/%231/');
        expect(options.method).toBe('POST');
        expect(JSON.parse(options.body)).toEqual({});
    });

    it('sends the name when one is given', async () => {
        const fetch = mockFetch(true, { id: '1', name: 'Holiday' });
        await createFolder(makeInstance(), 'Holiday');
        expect(JSON.parse(fetch.mock.calls[0][1].body)).toEqual({ name: 'Holiday' });
    });

    it('inserts the new folder in sorted order and scrolls to it', async () => {
        mockFetch(true, { id: '2', name: 'Beta' });
        const instance = makeInstance({ items: [{ id: '1', name: 'Alpha' }, { id: '3', name: 'Gamma' }] });
        const { source, succeeded } = await createFolder(instance);
        expect(succeeded).toBe(true);
        expect(source).toMatchObject({ id: '2', name: 'Beta', children: [], duplicates: 0 });
        expect(instance.state.items.map(item => item.id)).toEqual(['1', '2', '3']);
        expect(instance.scrollToItem).toHaveBeenCalledWith(1, true);
        expect(instance.refresh).not.toHaveBeenCalled();
        expect(toast.success).toHaveBeenCalled();
    });

    it.each([
        ['searching',  '?query=cats'],
        ['duplicates', '?duplicates=true'],
    ])('refreshes instead of inserting while %s', async (_, search) => {
        mockFetch(true, { id: '2', name: 'New Folder' });
        const instance = makeInstance({ search, items: [{ id: '1', name: 'Alpha' }] });
        const { succeeded } = await createFolder(instance);
        expect(succeeded).toBe(true);
        expect(instance.refresh).toHaveBeenCalled();
        expect(instance.state.items).toHaveLength(1);
    });

    it('shows the server error and leaves the items untouched on failure', async () => {
        mockFetch(false, { title: 'Already Exists', detail: 'A file or folder with the same name already exists.' });
        const instance = makeInstance({ items: [{ id: '1', name: 'Alpha' }] });
        const { source, succeeded } = await createFolder(instance, 'Alpha');
        expect(succeeded).toBe(false);
        expect(source).toBeNull();
        expect(toast.error).toHaveBeenCalledWith('A file or folder with the same name already exists.');
        expect(instance.state.items).toHaveLength(1);
    });

    it('shows an error when the request fails', async () => {
        vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new Error('network error')));
        const { succeeded } = await createFolder(makeInstance());
        expect(succeeded).toBe(false);
        expect(toast.error).toHaveBeenCalledWith('network error');
    });
});

// ─── delete ───────────────────────────────────────────────────────────────────

describe('delete', () => {
    beforeEach(() => { vi.clearAllMocks(); });
    afterEach(() => { vi.unstubAllGlobals(); });

    function deleteSelected(ok) {
        vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok, text: () => Promise.resolve(''), json: () => Promise.resolve({}) }));
        const instance = makeInstance({ items: [
            { id: '1', name: 'Alpha', fullPath: '/photos/Alpha.jpg' },
            { id: '2', name: 'Beta', fullPath: '/photos/Beta.jpg' },
        ] });
        instance.selected.add('1');
        instance.selected.add('2');
        instance.forceUpdate = vi.fn();
        return new Promise((resolve) => instance.delete(undefined, resolve)).then(() => {
            return instance.props.dispatch.mock.calls.map(([action]) => action).filter(action => action.type === 'activity/reportJob').map(action => action.payload);
        });
    }

    it('reports the progress to the activity panel instead of a toast', async () => {
        const jobs = await deleteSelected(true);
        expect(toast.info).not.toHaveBeenCalled();
        expect(new Set(jobs.map(job => job.id)).size).toBe(1);
        expect(jobs[0]).toMatchObject({ kind: 'delete', state: 'active', progress: 0, detail: 'Alpha' });
        expect(jobs.some(job => (job.detail === 'Beta') && (job.progress === 0.5))).toBe(true);
    });

    it('finishes the job with the outcome', async () => {
        const jobs = await deleteSelected(true);
        expect(jobs.at(-1)).toMatchObject({ state: 'succeeded', progress: 1, title: 'Deleted 2 of 2 Items', detail: null });
        expect(toast.success).toHaveBeenCalledWith('Deleted 2 items successfully.');
    });

    it('goes on deleting the selection after another folder has been opened', async () => {
        const urls = [];
        let instance;
        vi.stubGlobal('fetch', vi.fn((url) => {
            urls.push(url);
            // the files of another folder are listed by the time the first one is deleted
            instance.state.items = [{ id: '9', name: 'Other', fullPath: '/videos/Other.mp4' }];
            return Promise.resolve({ ok: true, text: () => Promise.resolve(''), json: () => Promise.resolve({}) });
        }));
        instance = makeInstance({ items: [
            { id: '1', name: 'Alpha', fullPath: '/photos/Alpha.jpg' },
            { id: '2', name: 'Beta', fullPath: '/photos/Beta.jpg' },
            { id: '3', name: 'Gamma', fullPath: '/photos/Gamma.jpg' },
        ] });
        ['1', '2', '3'].forEach(id => instance.selected.add(id));
        instance.forceUpdate = vi.fn();
        const [succeeded, failed] = await new Promise((resolve) => instance.delete(undefined, (...counts) => resolve(counts)));
        expect(urls).toEqual(['/api/library/photos/Alpha.jpg', '/api/library/photos/Beta.jpg', '/api/library/photos/Gamma.jpg']);
        expect([succeeded, failed]).toEqual([3, 0]);
        // and the files of the folder that's open now are left as they are
        expect(instance.state.items).toEqual([{ id: '9', name: 'Other', fullPath: '/videos/Other.mp4' }]);
    });

    // a group of two photos that look alike, of which the smaller one is the favorite
    function deleteFavorite(search, patched = true) {
        const requests = [];
        vi.stubGlobal('fetch', vi.fn((url, options = {}) => {
            requests.push({ method: options.method, url, body: options.body ? JSON.parse(options.body) : undefined });
            const ok = (options.method !== 'PATCH') || patched;
            return Promise.resolve({ ok, text: () => Promise.resolve(''), json: () => Promise.resolve(options.body ? JSON.parse(options.body) : {}) });
        }));
        const instance = makeInstance({ search, items: [
            { id: 'small', name: 'small.jpg', fullPath: '/photos/small.jpg', group: 'g', checksum: 'x', width: 10, height: 10, flags: ['Favorite'] },
            { id: 'large', name: 'large.jpg', fullPath: '/photos/large.jpg', group: 'g', checksum: 'y', width: 90, height: 90, flags: [] },
        ] });
        instance.selected.add('small');
        instance.forceUpdate = vi.fn();
        return new Promise((resolve) => instance.delete(undefined, (succeeded, failed) => resolve({ instance, requests, succeeded, failed })));
    }

    it('makes the file that stays a favorite before deleting the favorite that looks like it', async () => {
        const { instance, requests, succeeded } = await deleteFavorite('?similar=true');
        expect(requests.map(request => [request.method, request.url])).toEqual([['PATCH', '/api/library/photos/large.jpg'], ['DELETE', '/api/library/photos/small.jpg']]);
        expect(requests[0].body.flags).toEqual(['Favorite']);
        expect(succeeded).toBe(1);
        expect(instance.state.items).toHaveLength(1);
        expect(instance.state.items[0]).toMatchObject({ id: 'large', flags: ['Favorite'], group: 'g' });
        expect(toast.info).toHaveBeenCalledWith('Kept 1 favorite by marking the file that stayed.');
    });

    it('leaves the favorite as it is when the file that stays could not become one', async () => {
        const { instance, requests, succeeded, failed } = await deleteFavorite('?similar=true', false);
        expect(requests.map(request => request.method)).toEqual(['PATCH']);
        expect([succeeded, failed]).toEqual([0, 1]);
        expect(instance.state.items).toHaveLength(2);
    });

    it('goes by the checksums among the duplicates, where these two are no group', async () => {
        const { requests } = await deleteFavorite('?duplicates=true');
        expect(requests.map(request => request.method)).toEqual(['DELETE']);
    });

    it('leaves the favorites alone where the files are in no groups', async () => {
        const { requests } = await deleteFavorite('');
        expect(requests.map(request => request.method)).toEqual(['DELETE']);
    });

    it('marks the job as failed when an item could not be deleted', async () => {
        const jobs = await deleteSelected(false);
        expect(jobs.at(-1)).toMatchObject({ state: 'failed', title: 'Deleted 0 of 2 Items', detail: '2 failed' });
        expect(toast.error).toHaveBeenCalledWith('Failed to delete 2 items.');
    });
});

// ─── viewer navigation ────────────────────────────────────────────────────────

describe('viewer navigation', () => {
    const items = [
        { id: '0', type: 'Folder', name: 'Albums', fullPath: '/photos/Albums/' },
        { id: '1', type: 'Photo', name: 'a.jpg', fullPath: '/photos/a.jpg' },
        { id: '2', type: 'Audio', name: 'b.mp3', fullPath: '/photos/b.mp3' },
        { id: '3', type: 'Video', name: 'c.mp4', fullPath: '/photos/c.mp4' },
        { id: '4', type: 'Photo', name: 'd.jpg', fullPath: '/photos/d.jpg' },
    ];

    // an instance whose location follows its own navigations, the way the router would update it
    function makeViewer(options) {
        const instance = makeInstance({ items, ...options });
        instance.mediaViewer = { current: { view: vi.fn(), hide: vi.fn() } };
        instance.reload = vi.fn();
        instance.props.navigate = vi.fn((url, { state } = {}) => {
            const [pathname, search = ''] = url.split('?');
            instance.props.location = { pathname, search: search ? '?' + search : '', state };
        });
        return instance;
    }

    function open(instance, index) {
        instance.view(items[index], index);
        instance.onMediaViewerShow();
    }

    it('plays a video from a chapter of its details, in its place among the items', () => {
        const instance = makeViewer();
        instance.seek(items[3], 312.5);
        expect(instance.mediaViewer.current.view).toHaveBeenCalledWith([items[3]], 0, 312.5);
        expect(instance.current).toBe(3);
        expect(instance.props.location.pathname).toBe('/photos/c.mp4');
    });

    it('steps through the items one at a time in both directions', () => {
        const instance = makeViewer();
        open(instance, 3);
        instance.next();
        expect(instance.current).toBe(4);
        expect(instance.props.location.pathname).toBe('/photos/d.jpg');
        instance.previous();
        expect(instance.current).toBe(3);
        expect(instance.props.location.pathname).toBe('/photos/c.mp4');
    });

    it('skips the items the viewer cannot show', () => {
        const instance = makeViewer();
        open(instance, 3);
        instance.previous();
        expect(instance.current).toBe(1);
        expect(instance.props.location.pathname).toBe('/photos/a.jpg');
    });

    it('stays on the item when there is nothing to show in that direction', () => {
        const instance = makeViewer();
        open(instance, 1);
        instance.previous();
        expect(instance.current).toBe(1);
        expect(instance.props.location.pathname).toBe('/photos/a.jpg');
        open(instance, 4);
        instance.next();
        expect(instance.current).toBe(4);
    });

    it('returns to where the first item was opened from when the viewer is closed', () => {
        const instance = makeViewer({ search: '?query=beach' });
        open(instance, 1);
        instance.next();
        instance.next();
        expect(instance.props.location.pathname).toBe('/photos/d.jpg');
        instance.onMediaViewerHide();
        expect(instance.props.navigate).toHaveBeenLastCalledWith('/photos/?query=beach');
    });

    it('returns to the folder of an item that was opened by its link', () => {
        const instance = makeViewer({ pathname: '/photos/a.jpg' });
        instance.current = 1;
        instance.onMediaViewerShow();
        instance.next();
        instance.onMediaViewerHide();
        expect(instance.props.navigate).toHaveBeenLastCalledWith('/photos/');
    });

    it('finds the item of the location by its path when names repeat', () => {
        const duplicates = [
            { id: '1', type: 'Photo', name: 'a.jpg', fullPath: '/photos/x/a.jpg' },
            { id: '2', type: 'Photo', name: 'a.jpg', fullPath: '/photos/y/a.jpg' },
        ];
        const instance = makeInstance({ pathname: '/photos/y/a.jpg', items: duplicates });
        expect(instance.indexOf('a.jpg')).toBe(1);
    });

    it('scrolls the grid by the keys unless a slider has them', () => {
        const instance = makeInstance();
        instance.grid = { current: { element: { scrollTop: 400 } } };
        instance.layout = { columnCount: 3, rowCount: 20, rowHeight: 200, height: 600 };
        const press = (target) => {
            const event = { code: 'ArrowDown', target, preventDefault: vi.fn(), stopPropagation: vi.fn() };
            instance.onKeyDown(event);
            return event;
        };
        expect(press(document.body).preventDefault).toHaveBeenCalled();
        expect(instance.scrollToItem).toHaveBeenLastCalledWith(null, true, "start", 3);
        instance.scrollToItem.mockClear();
        const slider = Object.assign(document.createElement('input'), { type: 'range' });
        expect(press(slider).preventDefault).not.toHaveBeenCalled();
        expect(instance.scrollToItem).not.toHaveBeenCalled();
    });

    it('removes the very key listener it installed', () => {
        const instance = makeInstance();
        const add = vi.spyOn(document, 'addEventListener');
        const remove = vi.spyOn(document, 'removeEventListener');
        instance.componentDidMount();
        instance.componentWillUnmount();
        const installed = add.mock.calls.find(([type]) => type === 'keydown')[1];
        const removed = remove.mock.calls.find(([type]) => type === 'keydown')[1];
        expect(removed).toBe(installed);
        add.mockRestore();
        remove.mockRestore();
    });
});

// ─── tile entrance ────────────────────────────────────────────────────────────

describe('tile entrance', () => {
    const items = [{ id: '1', name: 'a.jpg', fullPath: '/photos/a.jpg' }, { id: '2', name: 'b.jpg', fullPath: '/photos/b.jpg' }];
    const style = { position: 'absolute', top: 0, left: 0 };
    const cell = (instance, columnIndex = 1, rowIndex = 0) => instance.cell({ columnIndex, rowIndex, style, columnCount: 2, view: 'card' });

    it('staggers the tiles there when the items arrive, by how far they are from the first', () => {
        const instance = makeInstance({ items });
        instance.entered = Date.now();
        expect(cell(instance).props.style).toEqual({ ...style, '--i': 1, '--rise': '0.75rem' });
    });

    it('hands the style on untouched once the items have been there for a while', () => {
        const instance = makeInstance({ items });
        instance.entered = Date.now() - 5000;
        expect(cell(instance).props.style).toBe(style);
    });

    it('does not stagger the tiles of a grid that is scrolled down', () => {
        const instance = makeInstance({ items });
        instance.entered = Date.now();
        instance.grid = { current: { element: { scrollTop: 400 } } };
        expect(cell(instance).props.style).toBe(style);
    });
});

// ─── duplicates ───────────────────────────────────────────────────────────────

describe('duplicates', () => {
    afterEach(() => { vi.unstubAllGlobals(); });

    const file = (id, checksum, extra = {}) => ({ id, name: `${id}.jpg`, type: 'Photo', fullPath: `/photos/${id}.jpg`, checksum, ...extra });

    // an index answering the way Solr does, first with the shared checksums and then with their files
    function mockSolr({ buckets = [], docs = [], numFound = docs.length } = {}) {
        const requests = [];
        vi.stubGlobal('fetch', vi.fn((url, options = {}) => {
            const params = options.body ?? new URL(url, 'http://localhost').searchParams;
            requests.push({ url, method: options.method ?? 'GET', params });
            const body = params.has('json.facet')
                ? { response: { numFound: 0, docs: [] }, facets: { checksums: { buckets } } }
                : { response: { numFound, docs: docs.map(doc => ({ ...doc })) } };
            return Promise.resolve({ ok: true, json: () => Promise.resolve(body) });
        }));
        return requests;
    }

    function makeLibrary(search = '?duplicates=true') {
        const instance = makeInstance({ search });
        instance.props.settings.Solr = { URL: '/solr/Library' };
        instance.props.ui = { scrollPosition: {} };
        instance.showScrollToTop = vi.fn();
        return instance;
    }

    const search = (instance, parameters = {}) => new Promise((resolve) => instance.search({ ...parameters, callback: resolve }));

    it('asks the index for the checksums shared among the very files it lists', async () => {
        const requests = mockSolr({ buckets: [{ val: 'aa', count: 2 }], docs: [file('1', 'aa'), file('2', 'aa')] });
        await search(makeLibrary('?duplicates=true&flags=2&values=2'));
        const [groups, files] = requests;
        expect(groups.method).toBe('GET');
        expect(groups.params.get('rows')).toBe('0');
        expect(JSON.parse(groups.params.get('json.facet'))).toEqual({ checksums: { type: 'terms', field: 'checksum', mincount: 2, limit: -1 } });
        expect(groups.params.getAll('fq')).toEqual(['flags:Favorite', '-flags:Deleted', 'path:"/photos/"', 'checksum:[* TO *]']);
        // the files are those of the same folder, narrowed down to the shared checksums
        expect(files.params.getAll('fq')).toEqual([...groups.params.getAll('fq'), '{!terms f=checksum}aa']);
        expect(files.params.get('q')).toBe(groups.params.get('q'));
    });

    it('finds the duplicates among the results of a search as well', async () => {
        const requests = mockSolr({ buckets: [{ val: 'aa', count: 2 }], docs: [file('1', 'aa'), file('2', 'aa')] });
        await search(makeLibrary('?duplicates=true&query=beach'));
        expect(requests.map(request => request.params.get('q'))).toEqual(['beach', 'beach']);
    });

    it('includes the subfolders in both when asked to', async () => {
        const requests = mockSolr({ buckets: [{ val: 'aa', count: 2 }], docs: [file('1', 'aa'), file('2', 'aa')] });
        await search(makeLibrary('?duplicates=true&recursive=true'));
        expect(requests[0].params.getAll('fq')).toContain('path:\\/photos\\/*');
        expect(requests[1].params.getAll('fq')).toContain('path:\\/photos\\/*');
    });

    it('sends the checksums in the body of the requests, in batches the index takes', async () => {
        const buckets = Array.from({ length: 45000 }, (_, index) => ({ val: `checksum${index}`, count: 2 }));
        const requests = mockSolr({ buckets });
        await search(makeLibrary());
        const files = requests.slice(1);
        expect(files.map(request => request.method)).toEqual(['POST', 'POST', 'POST']);
        expect(files.map(request => request.url)).toEqual(Array(3).fill('/solr/Library/select'));
        expect(files.map(request => request.params.getAll('fq').at(-1).split(',').length)).toEqual([20000, 20000, 5000]);
    });

    it('lists the files grouped by their checksum, each with the count of the others sharing it', async () => {
        mockSolr({
            buckets: [{ val: 'bb', count: 3 }, { val: 'aa', count: 2 }],
            docs: [file('1', 'bb'), file('2', 'aa'), file('3', 'bb'), file('4', 'aa'), file('5', 'bb')],
        });
        const instance = makeLibrary();
        expect(await search(instance)).toBe(true);
        expect(instance.state.items.map(item => [item.id, item.duplicates])).toEqual([['2', 1], ['4', 1], ['1', 2], ['3', 2], ['5', 2]]);
    });

    it('does not look the duplicates up again for every file', async () => {
        const requests = mockSolr({ buckets: [{ val: 'aa', count: 2 }], docs: [file('1', 'aa'), file('2', 'aa')] });
        await search(makeLibrary());
        expect(requests[1].params.get('fl')).not.toContain('duplicates');
        expect(requests[1].params.has('duplicates.q')).toBe(false);
    });

    it('asks for nothing more when no checksum is shared', async () => {
        const requests = mockSolr();
        const instance = makeLibrary();
        expect(await search(instance)).toBe(true);
        expect(requests).toHaveLength(1);
        expect(instance.state.items).toEqual([]);
        expect(instance.state.status).toBe('No Results');
        expect(instance.state.loading).toBe(false);
    });

    it('finds the checksums once however many requests the files take', async () => {
        const docs = Array.from({ length: 10002 }, (_, index) => file(String(index), 'aa'));
        const requests = [];
        vi.stubGlobal('fetch', vi.fn((url, options = {}) => {
            const params = options.body ?? new URL(url, 'http://localhost').searchParams;
            requests.push(params);
            const start = Number(params.get('start') ?? 0);
            const body = params.has('json.facet')
                ? { facets: { checksums: { buckets: [{ val: 'aa', count: docs.length }] } } }
                : { response: { numFound: docs.length, docs: docs.slice(start, start + 10000) } };
            return Promise.resolve({ ok: true, json: () => Promise.resolve(body) });
        }));
        const instance = makeLibrary();
        await search(instance);
        expect(requests.filter(params => params.has('json.facet'))).toHaveLength(1);
        expect(requests.slice(1).map(params => params.get('start'))).toEqual(['0', '10000']);
        expect(requests[2].getAll('fq')).toContain('{!terms f=checksum}aa');
        expect(instance.state.items).toHaveLength(10002);
        expect(instance.state.items[0].duplicates).toBe(10001);
    });

    it('drops the answer of a search another one has replaced', async () => {
        let answer;
        vi.stubGlobal('fetch', vi.fn(() => new Promise((resolve) => { answer = resolve; })));
        const instance = makeLibrary();
        instance.search({});
        const fetch = globalThis.fetch;
        instance.controller.abort();
        answer({ ok: true, json: () => Promise.resolve({ facets: { checksums: { buckets: [{ val: 'aa', count: 2 }] } } }) });
        await new Promise(resolve => setTimeout(resolve, 0));
        expect(fetch).toHaveBeenCalledTimes(1);
    });

    it('leaves the deleted files out of the duplicates counted for the files of a folder', async () => {
        const requests = mockSolr({ docs: [file('1', 'aa', { duplicates: { numFound: 2, docs: [] } })] });
        const instance = makeLibrary('');
        await search(instance);
        expect(requests).toHaveLength(1);
        expect(requests[0].method).toBe('GET');
        expect(requests[0].params.getAll('duplicates.fq')).toEqual(['-id:{!term f=id v=$row.id}', '-flags:Deleted']);
        expect(instance.state.items[0].duplicates).toBe(2);
    });

    it('shows a file with all of its duplicates wherever they are, but for the deleted ones', async () => {
        const requests = mockSolr({ docs: [file('1', 'aa', { duplicates: { numFound: 1, docs: [file('9', 'aa', { fullPath: '/elsewhere/9.jpg' })] } })] });
        const instance = makeLibrary();
        await search(instance, { name: '1.jpg' });
        expect(requests).toHaveLength(1);
        expect(requests[0].params.getAll('fq')).toEqual(['fullPath:"/photos/1.jpg"']);
        expect(requests[0].params.getAll('duplicates.fq')).toContain('-flags:Deleted');
        expect(instance.state.items.map(item => [item.id, item.duplicates])).toEqual([['1', 1], ['9', 1]]);
    });
});

// ─── similar photos ───────────────────────────────────────────────────────────

describe('similar photos', () => {
    afterEach(() => { vi.unstubAllGlobals(); });

    const A = 'ef7f1f43c1f1f0f0';
    const NEAR = 'ef7f1f43c1f1f0f1';
    const OTHER = '800080808dccc8e0';

    const photo = (id, fingerprint, extra = {}) => ({ id, name: `${id}.jpg`, type: 'Photo', fullPath: `/photos/${id}.jpg`, fingerprint, width: 100, height: 100, ...extra });

    // an index answering first with the fingerprints and then with the photos asked for by their ids
    function mockSolr(photos) {
        const requests = [];
        vi.stubGlobal('fetch', vi.fn((url, options = {}) => {
            const params = options.body ?? new URL(url, 'http://localhost').searchParams;
            requests.push({ method: options.method ?? 'GET', params });
            let docs;
            if (params.get('fl') === 'id,fingerprint,type,duration') {
                docs = photos.map(({ id, fingerprint, type, duration }) => ({ id, fingerprint, type, duration }));
            } else {
                const ids = (params.getAll('fq').find(fq => fq.startsWith('{!terms f=id}')) ?? '').slice('{!terms f=id}'.length).split(',');
                docs = photos.filter(item => ids.includes(item.id)).map(item => ({ ...item }));
            }
            return Promise.resolve({ ok: true, json: () => Promise.resolve({ response: { numFound: docs.length, docs } }) });
        }));
        return requests;
    }

    function makeLibrary(search = '?similar=true') {
        const instance = makeInstance({ search });
        instance.props.settings.Solr = { URL: '/solr/Library' };
        instance.props.ui = { scrollPosition: {} };
        instance.showScrollToTop = vi.fn();
        return instance;
    }

    const search = (instance) => new Promise((resolve) => instance.search({ callback: resolve }));

    it('asks for the fingerprints of the photos listed and then only for the photos that look alike', async () => {
        const requests = mockSolr([photo('1', A), photo('2', NEAR), photo('3', OTHER)]);
        await search(makeLibrary('?similar=true&recursive=true'));
        expect(requests).toHaveLength(2);
        expect(requests[0].params.get('fl')).toBe('id,fingerprint,type,duration');
        expect(requests[0].params.getAll('fq')).toEqual(['-flags:Deleted', 'path:\\/photos\\/*', 'fingerprint:[* TO *]', '-fingerprint:none']);
        expect(requests[1].method).toBe('POST');
        expect(requests[1].params.getAll('fq').at(-1)).toBe('{!terms f=id}1,2');
        expect(requests[1].params.get('fl')).not.toContain('duplicates');
    });

    it('lists them group by group with the largest first and the count of the others', async () => {
        mockSolr([
            photo('small', NEAR, { width: 200, height: 150 }),
            photo('alone', OTHER),
            photo('large', A, { width: 1600, height: 1200 }),
            photo('same', '0123456789abcdef'), photo('too', '0123456789abcdef'),
        ]);
        const instance = makeLibrary();
        expect(await search(instance)).toBe(true);
        expect(instance.state.items.map(item => [item.id, item.similar])).toEqual([['same', 1], ['too', 1], ['large', 1], ['small', 1]]);
    });

    it('asks for how sharp the photos are, lists the one to keep first and tells the less sharp ones', async () => {
        const requests = mockSolr([photo('blurred', A, { sharpness: 60, size: 9000 }), photo('crisp', NEAR, { sharpness: 100, size: 1000 }), photo('fine', A, { sharpness: 96, size: 5000 })]);
        const instance = makeLibrary();
        expect(await search(instance)).toBe(true);
        expect(requests[1].params.get('fl')).toContain(',sharpness,');
        expect(instance.state.items.map(item => [item.id, item.blurred])).toEqual([['fine', false], ['crisp', false], ['blurred', true]]);
        instance.selectDuplicates();
        expect([...instance.selected].sort()).toEqual(['blurred', 'crisp']);
    });

    it('asks for nothing more when no photos look alike', async () => {
        const requests = mockSolr([photo('1', A), photo('2', OTHER)]);
        const instance = makeLibrary();
        expect(await search(instance)).toBe(true);
        expect(requests).toHaveLength(1);
        expect(instance.state.status).toBe('No Results');
    });

    it('selects all but the largest of each group', async () => {
        mockSolr([
            photo('small', NEAR, { width: 200, height: 150 }),
            photo('large', A, { width: 1600, height: 1200 }),
            photo('middle', A, { width: 800, height: 600 }),
        ]);
        const instance = makeLibrary();
        instance.forceUpdate = vi.fn();
        await search(instance);
        instance.selectDuplicates();
        expect([...instance.selected].sort()).toEqual(['middle', 'small']);
    });

    it('lists only the group of the one file asked for', async () => {
        const requests = mockSolr([photo('1', A), photo('2', NEAR), photo('3', OTHER), photo('4', OTHER), photo('5', '0123456789abcdef')]);
        const instance = makeLibrary('?similar=true&like=3');
        expect(instance.like).toBe('3');
        expect(await search(instance)).toBe(true);
        expect(requests[1].params.getAll('fq').at(-1)).toBe('{!terms f=id}3,4');
        expect(instance.state.items.map(item => item.id).sort()).toEqual(['3', '4']);
        expect(instance.state.items.every(item => item.similar === 1)).toBe(true);
    });

    it('lists nothing when the one file asked for looks like no other', async () => {
        mockSolr([photo('1', A), photo('2', NEAR), photo('5', '0123456789abcdef')]);
        const instance = makeLibrary('?similar=true&like=5');
        await search(instance);
        expect(instance.state.items).toEqual([]);
        expect(instance.state.status).toBe('No Results');
    });

    it('asks for no one file unless it is those that look alike that are listed', () => {
        expect(makeLibrary('?like=3').like).toBe(null);
        expect(makeLibrary('?duplicates=true&similar=true&like=3').like).toBe(null);
    });

    it('groups the fingerprints it has again when how alike the files have to look changes', async () => {
        const requests = mockSolr([photo('1', A), photo('2', NEAR), photo('3', OTHER)]);
        const instance = makeLibrary();
        await search(instance);
        expect(instance.state.items.map(item => item.id).sort()).toEqual(['1', '2']);
        // the two that look alike differ in a bit, which is still within the tolerance of the level
        instance.props.ui.similar = { sensitivity: 2 };
        requests.length = 0;
        await new Promise((resolve) => instance.search({ regroup: true, callback: resolve }));
        expect(requests.map(request => request.params.get('fl'))).not.toContain('id,fingerprint,type,duration');
        expect(instance.state.items.map(item => item.id).sort()).toEqual(['1', '2']);
    });

    it('retrieves the fingerprints again when it is not the sensitivity that changed', async () => {
        const requests = mockSolr([photo('1', A), photo('2', NEAR)]);
        const instance = makeLibrary();
        await search(instance);
        await search(instance);
        expect(requests.filter(request => request.params.get('fl') === 'id,fingerprint,type,duration')).toHaveLength(2);
    });

    it('narrows the files compared down by the filters of the address', async () => {
        const requests = mockSolr([photo('1', A), photo('2', NEAR)]);
        await search(makeLibrary('?similar=true&type=photo&size=small'));
        expect(requests[0].params.getAll('fq')).toEqual(['-flags:Deleted', 'path:"/photos/"', 'fingerprint:[* TO *]', '-fingerprint:none', 'type:Photo', 'size:[* TO 10485760}']);
        expect(requests[1].params.getAll('fq')).toContain('type:Photo');
    });

    it('says so when none of the photos has a fingerprint yet', async () => {
        mockSolr([]);
        const instance = makeLibrary();
        await search(instance);
        expect(instance.state.status).toBe('Nothing Fingerprinted Yet');
    });

    it('gives way to the duplicates when both are asked for', async () => {
        const instance = makeLibrary('?similar=true&duplicates=true');
        expect(instance.similar).toBe(false);
        expect(instance.duplicates).toBe(true);
    });
});

// ─── location ─────────────────────────────────────────────────────────────────

describe('location', () => {
    const items = [{ id: '1', name: 'a.jpg', path: '/photos/old/', fullPath: '/photos/old/a.jpg' }];
    const container = (instance, located) => instance.cell({ columnIndex: 0, rowIndex: 0, style: {}, columnCount: 1, view: 'card', located }).props.children;

    it('tells the tiles to say where they are located, as the grid sized its rows for', () => {
        const instance = makeInstance({ items });
        expect(container(instance, true).props.located).toBe(true);
        expect(container(instance, false).props.located).toBe(false);
    });

    it('opens the folder of an item, out of the listing it was found in', () => {
        const instance = makeInstance({ search: '?recursive=true&similar=true&like=1&query=beach&duplicates=true', items });
        instance.props.navigate = vi.fn();
        container(instance, true).props.onLocate('/photos/old #1/');
        expect(instance.props.navigate).toHaveBeenCalledWith('/photos/old%20%231/?recursive=true');
    });
});

// ─── bands ────────────────────────────────────────────────────────────────────

describe('bands', () => {
    const file = (id, checksum, group) => ({ id, name: `${id}.jpg`, path: '/photos/', fullPath: `/photos/${id}.jpg`, checksum, group });
    const items = [file('1', 'aa', 'x'), file('2', 'aa', 'x'), file('3', 'aa', 'y'), file('4', 'bb', 'y'), file('5', 'bb', 'y')];
    const classes = (instance) => instance.state.items.map((item, index) => instance.cell({ columnIndex: index, rowIndex: 0, style: {}, columnCount: 5, view: 'card' }).props.className);

    it('joins the duplicates of each other on a band, in a tint the next group does not share', () => {
        expect(classes(makeInstance({ search: '?duplicates=true', items }))).toEqual([
            'grid-item band band-odd band-first',
            'grid-item band band-odd',
            'grid-item band band-odd band-last',
            'grid-item band band-even band-first',
            'grid-item band band-even band-last',
        ]);
    });

    it('goes by the groups of the files that look alike', () => {
        expect(classes(makeInstance({ search: '?similar=true', items }))).toEqual([
            'grid-item band band-odd band-first',
            'grid-item band band-odd band-last',
            'grid-item band band-even band-first',
            'grid-item band band-even',
            'grid-item band band-even band-last',
        ]);
    });

    it('leaves the tiles as they are when there are no groups to tell apart', () => {
        expect(classes(makeInstance({ items }))).toEqual(Array(5).fill('grid-item'));
        expect(classes(makeInstance({ search: '?duplicates=true', items: items.slice(0, 3) }))).toEqual(Array(3).fill('grid-item'));
    });
});

// ─── scrolling ────────────────────────────────────────────────────────────────

describe('scrolling', () => {
    let root;

    // an instance with a grid of 20 rows of 3, which it's taken to the rows of for real
    function makeScrolling({ paged = false, scrollTop = 0 } = {}) {
        const instance = makeInstance();
        instance.scrollToItem = Library.prototype.scrollToItem.bind(instance);
        instance.showScrollToTop = vi.fn();
        instance.storeScrollPosition = vi.fn();
        instance.scrollToTopButton = { current: {} };
        instance.grid = { current: { element: { scrollTop }, scrollToRow: vi.fn() } };
        instance.layout = { columnCount: 3, rowCount: 20, rowHeight: 200 };
        instance.state.paged = paged;
        return instance;
    }

    beforeEach(() => {
        root = document.createElement('div');
        root.id = 'root';
        root.scrollTo = vi.fn();
        document.body.appendChild(root);
        vi.stubGlobal('requestAnimationFrame', (callback) => { callback(); return 0; });
    });

    afterEach(() => {
        root.remove();
        vi.unstubAllGlobals();
        vi.useRealTimers();
    });

    it('takes the grid to the row of an item, and to none beyond its first and last', async () => {
        const instance = makeScrolling();
        const scrollToRow = instance.grid.current.scrollToRow;
        await instance.scrollToItem(7);
        expect(scrollToRow).toHaveBeenLastCalledWith({ align: "start", behavior: "instant", index: 2 });
        await instance.scrollToItem(null, true, "end", 20);
        expect(scrollToRow).toHaveBeenLastCalledWith({ align: "end", behavior: "instant", index: 19 });
        await instance.scrollToItem(null, true, "start", -1);
        expect(scrollToRow).toHaveBeenLastCalledWith({ align: "start", behavior: "instant", index: 0 });
    });

    it('leaves a grid that has no rows where it is', async () => {
        const instance = makeScrolling();
        instance.layout = { columnCount: 3, rowCount: 0, rowHeight: 0 };
        await instance.scrollToItem(0);
        expect(instance.grid.current.scrollToRow).not.toHaveBeenCalled();
    });

    it('takes a page to its top for its first row, where the bars above the grid are', async () => {
        const instance = makeScrolling({ paged: true });
        await instance.scrollToItem(2, true);
        expect(root.scrollTo).toHaveBeenCalledWith({ top: 0, behavior: "instant" });
        expect(instance.grid.current.scrollToRow).not.toHaveBeenCalled();
        await instance.scrollToItem(3, true);
        expect(instance.grid.current.scrollToRow).toHaveBeenCalledWith({ align: "start", behavior: "instant", index: 1 });
    });

    it('tells being taken to an item from being scrolled to it by hand', async () => {
        const instance = makeScrolling({ scrollTop: 400 });
        await instance.scrollToItem(6);
        instance.onScroll();
        expect(instance.storeScrollPosition).not.toHaveBeenCalled();
        instance.grid.current.element.scrollTop = 450;
        instance.onScroll();
        expect(instance.storeScrollPosition).toHaveBeenLastCalledWith(450);
        // nor is it left alone where it was taken to, once it has been scrolled away from there
        instance.grid.current.element.scrollTop = 400;
        instance.onScroll();
        expect(instance.storeScrollPosition).toHaveBeenLastCalledWith(400);
    });

    it('stores where it is taken to when asked to', async () => {
        const instance = makeScrolling({ scrollTop: 400 });
        await instance.scrollToItem(6, true);
        instance.onScroll();
        expect(instance.storeScrollPosition).toHaveBeenLastCalledWith(400);
    });

    it('shows the way back to the top of a page that is scrolled, and of nothing else', () => {
        vi.useFakeTimers();
        const instance = makeScrolling();
        instance.storeScrollPosition = Library.prototype.storeScrollPosition.bind(instance);
        instance.storeScrollPosition(300);
        expect(instance.showScrollToTop).toHaveBeenLastCalledWith(false);
        instance.state.paged = true;
        instance.storeScrollPosition(300);
        expect(instance.showScrollToTop).toHaveBeenLastCalledWith(true);
        instance.storeScrollPosition(0);
        expect(instance.showScrollToTop).toHaveBeenLastCalledWith(false);
        vi.clearAllTimers();
    });

    it('stays at the item it is at when what scrolls it changes', () => {
        const instance = makeScrolling({ scrollTop: 900 });
        instance.scrollToItem = vi.fn();
        instance.onPaged({ matches: true });
        expect(instance.state.paged).toBe(true);
        expect(root.classList.contains('paged')).toBe(true);
        expect(instance.showScrollToTop).toHaveBeenLastCalledWith(false);
        expect(instance.scrollToItem).toHaveBeenLastCalledWith(12, true);
        // as a page it's scrolled by as much of it as is above the window
        instance.grid.current.element.getBoundingClientRect = () => ({ top: -700 });
        instance.onPaged({ matches: false });
        expect(instance.state.paged).toBe(false);
        expect(root.classList.contains('paged')).toBe(false);
        expect(instance.scrollToItem).toHaveBeenLastCalledWith(9, true);
    });
});
