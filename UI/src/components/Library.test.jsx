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
    const cell = (instance, columnIndex = 1, rowIndex = 0) => instance.cell({ columnIndex, rowIndex, style, data: { columnCount: 2, view: 'card' } });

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
        instance.grid = { current: { state: { scrollTop: 400 } } };
        expect(cell(instance).props.style).toBe(style);
    });
});
