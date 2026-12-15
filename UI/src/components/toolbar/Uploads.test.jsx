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

import React, { act, createRef } from 'react';
import { describe, it, expect, vi, afterEach } from 'vitest';
import { createRoot } from 'react-dom/client';
import { Provider } from 'react-redux';
import { configureStore } from '@reduxjs/toolkit';
import uiReducer, { updateUpload, switchUploadState } from '../../features/ui/slice';
import Uploads from './Uploads';

// jsdom has no layout, nor anything to observe it with, so give the virtualized list a size to render its rows into
vi.stubGlobal('ResizeObserver', class {
    constructor(callback) {
        this.callback = callback;
    }
    observe(target) {
        this.callback([{ target, contentRect: { height: 600, width: 800 } }]);
    }
    unobserve() {}
    disconnect() {}
});

const PATH = '/photos/';

function item(key, state, extra = {}) {
    return { key, name: `${key}.mp4`, path: PATH, state, timestamp: Date.now(), ...extra };
}

let root;
let container;

async function render(items, progress = {}, props = {}) {
    const store = configureStore({
        reducer: { ui: uiReducer },
        preloadedState: {
            ui: { ...uiReducer(undefined, { type: '@@init' }), uploads: { ...uiReducer(undefined, { type: '@@init' }).uploads, items, progress } },
        },
    });
    const ref = createRef();
    // without the fade transition there are no timers left to fire after the environment is torn down
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () => {
        root.render(<Provider store={store}><Uploads ref={ref} animation={false} {...props} /></Provider>);
    });
    await act(async () => ref.current.show());
    return store;
}

// how far down the list a row is placed
function offset(row) {
    return parseFloat(row.style.transform.match(/translateY\((.+?)px\)/)[1]);
}

function row(name) {
    return [...document.querySelectorAll('.uploads .list-group-item')].find(element => element.textContent.includes(name));
}

afterEach(() => {
    act(() => root.unmount());
    container.remove();
});

describe('Uploads', () => {
    it('tells why an upload failed', async () => {
        await render([item('download', 'failed', { url: 'https://example.test/video', error: 'Cancelled.' }), item('file', 'failed')]);

        expect(row('download.mp4').querySelector('.error').textContent).toBe('Cancelled.');
        expect(row('file.mp4').querySelector('.error')).toBeNull();
    });

    it('offers to cancel an active upload or download, and only those', async () => {
        const onCancel = vi.fn();
        await render([
            item('download', 'active', { url: 'https://example.test/video' }),
            item('file', 'active', { status: 'Uploading...' }),
            item('queued', 'queued', { url: 'https://example.test/other' }),
        ], {}, { onCancel });

        const cancel = (name) => [...row(name).querySelectorAll('button')].find(button => button.textContent === 'Cancel');
        expect(cancel('queued.mp4')).toBeUndefined();

        await act(async () => cancel('download.mp4').click());
        await act(async () => cancel('file.mp4').click());
        expect(onCancel).toHaveBeenCalledWith('download');
        expect(onCancel).toHaveBeenCalledWith('file');
    });

    it('retries only what can be sent again, not the files lost with the page', async () => {
        const store = await render([item('download', 'failed', { url: 'https://example.test/video' }), item('file', 'failed', { file: {} })]);
        await act(async () => [...document.querySelectorAll('.uploads .nav-link')].find(tab => tab.textContent.startsWith('Failed')).click());

        await act(async () => [...document.querySelectorAll('.uploads .tab-pane.active button')].find(button => button.textContent === 'Retry').click());

        const state = (key) => store.getState().ui.uploads.items.find(item => item.key === key).state;
        expect(state('download')).toBe('queued');
        expect(state('file')).toBe('failed');
    });

    it('offers to cancel all the active uploads instead of clearing them', async () => {
        const onCancelAll = vi.fn();
        await render([item('download', 'active', { url: 'https://example.test/video' })], {}, { onCancel: vi.fn(), onCancelAll });
        // the Active tab
        await act(async () => [...document.querySelectorAll('.uploads .nav-link')].find(tab => tab.textContent.startsWith('Active')).click());

        const buttons = [...document.querySelectorAll('.uploads .tab-pane.active button')].map(button => button.textContent);
        expect(buttons).toContain('Cancel All');
        expect(buttons).not.toContain('Clear');

        await act(async () => [...document.querySelectorAll('.uploads .tab-pane.active button')].find(button => button.textContent === 'Cancel All').click());
        expect(onCancelAll).toHaveBeenCalled();
    });

    it('shows the status and percentage of an active upload', async () => {
        await render([item('clip', 'active', { status: 'Uploading...' })], { clip: { value: 0.42, timestamp: 0 } });

        const element = row('clip.mp4');
        expect(element.querySelector('.status').textContent).toBe('Uploading42%');
        expect(element.querySelector('.status .percentage').textContent).toBe('42%');
        expect(element.querySelector('.status .progress')).not.toBeNull();
    });

    it('caps the progress at 100%', async () => {
        await render([item('clip', 'active', { status: 'Processing...' })], { clip: { value: 3, timestamp: 0 } });

        expect(row('clip.mp4').querySelector('.status .percentage').textContent).toBe('100%');
    });

    it('shows the status of an active upload before any progress is reported', async () => {
        await render([item('clip', 'active', { status: 'Resolving...' })]);

        const element = row('clip.mp4');
        expect(element.querySelector('.status').textContent).toBe('Resolving');
        expect(element.querySelector('.status .progress')).toBeNull();
    });

    it('shows the starting status of an active upload without a status yet', async () => {
        await render([item('clip', 'active')]);

        expect(row('clip.mp4').querySelector('.status').textContent).toBe('Starting');
    });

    it('switches to processing with the bar restarting from zero', async () => {
        const store = await render([item('clip', 'active', { status: 'Uploading...' })], { clip: { value: 0.99, timestamp: 0 } });

        await act(async () => store.dispatch(updateUpload({ key: 'clip', progress: 0, value: { status: 'Processing...' } })));

        const element = row('clip.mp4');
        expect(element.querySelector('.status').textContent).toBe('Processing0%');
        expect(element.querySelector('.status .percentage').textContent).toBe('0%');
    });

    it('keeps the list in place while the progress is updated', async () => {
        const store = await render([item('one', 'active'), item('two', 'active')], { one: { value: 0.1, timestamp: 0 } });

        const element = row('one.mp4');
        const list = element.closest('[role="list"]');
        list.scrollTop = 50;

        await act(async () => store.dispatch(updateUpload({ key: 'one', progress: 0.5, value: { status: 'Uploading...' } })));

        // a remounted list would have lost its scroll position along with its rows
        expect(element.isConnected).toBe(true);
        expect(list.isConnected).toBe(true);
        expect(list.scrollTop).toBe(50);
        expect(element.querySelector('.status .percentage').textContent).toBe('50%');
    });

    it('does not show a status for uploads that are not active', async () => {
        await render([
            item('queued', 'queued'),
            item('done', 'succeeded', { status: 'Upload Complete' }),
            item('broken', 'failed', { status: 'Upload Failed' }),
        ]);

        expect(row('queued.mp4').querySelector('.status')).toBeNull();
        expect(row('done.mp4').querySelector('.status')).toBeNull();
        expect(row('broken.mp4').querySelector('.status')).toBeNull();
    });

    it('gives failed uploads taller rows to fit why they failed', async () => {
        await render([item('reason', 'failed', { url: 'https://example.test/a', error: 'Cancelled.' }), item('plain', 'failed')]);

        expect(parseFloat(row('reason.mp4').style.height)).toBeGreaterThan(parseFloat(row('plain.mp4').style.height));
    });

    it('does not offer to cancel a download being added to the library', async () => {
        await render([item('download', 'active', { url: 'https://example.test/video', status: 'Processing...' })], {}, { onCancel: vi.fn() });

        expect([...row('download.mp4').querySelectorAll('button')].some(button => button.textContent === 'Cancel')).toBe(false);
    });

    it('offers to take any active upload off the list, so none can stay for good', async () => {
        const onDismiss = vi.fn();
        await render([
            item('download', 'active', { url: 'https://example.test/video', status: 'Processing...' }),
            item('file', 'active', { status: 'Uploading...' }),
        ], {}, { onCancel: vi.fn(), onDismiss });

        const remove = (name) => [...row(name).querySelectorAll('button')].find(button => button.textContent === 'Remove');
        await act(async () => remove('download.mp4').click());
        await act(async () => remove('file.mp4').click());
        expect(onDismiss).toHaveBeenCalledWith('download');
        expect(onDismiss).toHaveBeenCalledWith('file');
    });

    it('gives active uploads taller rows to fit the status', async () => {
        await render([item('clip', 'active', { status: 'Uploading...' }), item('queued', 'queued')], { clip: { value: 0.5, timestamp: 0 } });

        const active = row('clip.mp4');
        const queued = row('queued.mp4');
        expect(parseFloat(active.style.height)).toBeGreaterThan(parseFloat(queued.style.height));
        expect(offset(queued)).toBe(parseFloat(active.style.height));
    });

    it('resizes the rows when an upload stops being active', async () => {
        const store = await render([item('clip', 'active', { status: 'Uploading...' }), item('queued', 'queued')], { clip: { value: 0.5, timestamp: 0 } });
        const queuedHeight = parseFloat(row('queued.mp4').style.height);

        await act(async () => store.dispatch(switchUploadState({ key: 'clip', to: 'succeeded' })));

        expect(parseFloat(row('clip.mp4').style.height)).toBe(queuedHeight);
    });

    it('clamps the name so long names cannot overflow the row', async () => {
        await render([item('a'.repeat(200), 'active', { status: 'Uploading...' })]);

        const name = document.querySelector('.uploads .list-group-item .name');
        expect(name).not.toBeNull();
        expect(name.getAttribute('title')).toBe(`${'a'.repeat(200)}.mp4`);
    });
});
