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

import React, { act } from 'react';
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { createRoot } from 'react-dom/client';
import { Provider } from 'react-redux';
import { toast } from 'react-toastify';
import { configureStore } from '@reduxjs/toolkit';
import uiReducer, { queueUpload, switchUploadState, updateUpload, removeUploads } from '../../features/ui/slice';
import activityReducer, { reportJob } from '../../features/activity/slice';
import Activity from './Activity';

vi.mock('react-toastify', () => ({
    toast: { info: vi.fn(), success: vi.fn(), error: vi.fn(), dismiss: vi.fn() },
}));

let root;
let container;
let store;
let library;

async function render({ uploads = [], available = true } = {}) {
    const ui = uiReducer(undefined, { type: '@@init' });
    store = configureStore({
        reducer: { ui: uiReducer, activity: activityReducer },
        preloadedState: { ui: { ...ui, uploads: { ...ui.uploads, items: uploads } } },
    });
    library = { current: { showUploads: vi.fn(), onUploadClick: vi.fn() } };
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () => {
        root.render(<Provider store={store}><Activity library={library} available={available} /></Provider>);
    });
}

const dispatch = (...actions) => act(async () => actions.forEach(action => store.dispatch(action)));

const toggle = () => act(async () => document.querySelector('#activity-toggle').click());

const rows = () => [...document.querySelectorAll('.activity-row')].map(row => row.textContent);

const badge = (title) => document.querySelector(`#activity-toggle .badge[title="${title}"]`)?.textContent ?? null;

const upload = (key, extra = {}) => queueUpload({ key, value: { name: `${key}.mp4`, path: '/photos/', ...extra } });

beforeEach(() => {
    vi.useFakeTimers();
    vi.clearAllMocks();
});

afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.useRealTimers();
});

describe('the button', () => {
    it('counts the running jobs and the pending uploads', async () => {
        await render();
        expect(badge('Running')).toBeNull();
        await dispatch(reportJob({ id: 'scan', kind: 'scan', title: 'Scanning' }), upload('a'), upload('b'));
        expect(badge('Running')).toBe('3');
        await dispatch(reportJob({ id: 'scan', state: 'succeeded' }));
        expect(badge('Running')).toBe('2');
    });

    it('shows the failed uploads once nothing is running', async () => {
        await render();
        await dispatch(upload('a'), upload('b'));
        await dispatch(switchUploadState({ key: 'a', to: 'failed' }));
        expect(badge('Failed Uploads')).toBeNull();
        await dispatch(switchUploadState({ key: 'b', to: 'succeeded' }));
        expect(badge('Failed Uploads')).toBe('1');
    });
});

describe('the panel', () => {
    it('says so when nothing is running', async () => {
        await render();
        await toggle();
        expect(document.querySelector('.activity-empty')).not.toBeNull();
        expect(rows()).toEqual([]);
    });

    it('lists the running jobs with their progress and the name of the item they are at', async () => {
        await render();
        await dispatch(reportJob({ id: 'scan', kind: 'scan', title: 'Periodic Scanning', detail: '/photos/2024/clip.mp4', progress: 0.42 }));
        await toggle();
        const row = document.querySelector('.activity-row.active');
        expect(row.querySelector('.title').textContent).toBe('Periodic Scanning');
        expect(row.querySelector('.detail').textContent).toBe('clip.mp4');
        expect(row.querySelector('.detail').title).toBe('/photos/2024/clip.mp4');
        expect(row.querySelector('.percentage').textContent).toBe('42%');
    });

    it('tells how fast a running job goes and how long it has left once that is known', async () => {
        await render();
        await dispatch(reportJob({ id: 'scan', kind: 'scan', title: 'Scanning', progress: 0.1 }));
        await toggle();
        expect(document.querySelector('.activity-row.active .estimate')).toBeNull();
        await dispatch(reportJob({ id: 'scan', progress: 0.2, rate: 42, eta: 180 }));
        expect(document.querySelector('.activity-row.active .estimate').textContent).toBe('42 items/s · about 3 min left');
        await dispatch(reportJob({ id: 'scan', state: 'succeeded', rate: null, eta: null }));
        expect(document.querySelector('.estimate')).toBeNull();
    });

    it('lists the active uploads and sums up the rest', async () => {
        await render();
        await dispatch(upload('a'), upload('b'), upload('c'));
        await dispatch(switchUploadState({ key: 'a', to: 'active' }), updateUpload({ key: 'a', progress: 0.5, value: { status: 'Uploading...' } }));
        await dispatch(switchUploadState({ key: 'b', to: 'failed' }));
        await toggle();
        const row = document.querySelector('.activity-row.active');
        expect(row.querySelector('.title').textContent).toBe('a.mp4');
        expect(row.querySelector('.label').textContent).toBe('Uploading');
        expect(row.querySelector('.percentage').textContent).toBe('50%');
        expect(document.querySelector('.uploads-summary .detail').textContent).toBe('1 queued · 1 failed');
    });

    it('opens the Uploads dialog of the library and closes itself', async () => {
        await render();
        await dispatch(upload('a'));
        await toggle();
        await act(async () => document.querySelector('.show-uploads').click());
        expect(library.current.showUploads).toHaveBeenCalledTimes(1);
        expect(document.querySelector('.activity-row')).toBeNull();
    });

    it('has no way to the Uploads dialog when the library is not displayed', async () => {
        await render({ available: false });
        await dispatch(upload('a'));
        await toggle();
        expect(document.querySelector('.uploads-summary')).not.toBeNull();
        expect(document.querySelector('.show-uploads')).toBeNull();
    });

    it('dismisses a job and clears the finished ones', async () => {
        await render();
        await dispatch(
            reportJob({ id: 'scan', kind: 'scan', title: 'Scanning' }),
            reportJob({ id: 'update', kind: 'update', title: 'Updated', state: 'succeeded' }),
            reportJob({ id: 'delete', kind: 'delete', title: 'Deleted', state: 'failed' }),
        );
        await toggle();
        expect(rows()).toHaveLength(3);
        await act(async () => document.querySelector('.activity-row.active .dismiss').click());
        expect(store.getState().activity.jobs.map(job => job.id)).toEqual(['delete', 'update']);
        await act(async () => document.querySelector('.activity-header .clear').click());
        expect(store.getState().activity.jobs).toEqual([]);
        expect(document.querySelector('.activity-empty')).not.toBeNull();
    });
});

describe('the upload toasts', () => {
    it('announces a batch once, after the rest of it had the time to be queued', async () => {
        await render();
        await dispatch(upload('a'));
        await dispatch(upload('b'), upload('c'));
        expect(toast.info).not.toHaveBeenCalled();
        await act(async () => vi.advanceTimersByTime(500));
        expect(toast.info).toHaveBeenCalledTimes(1);
        expect(toast.info.mock.calls[0][0]).toBe('Uploading 3 items…');
    });

    it('sums up the outcome when the last upload is through', async () => {
        await render();
        await dispatch(upload('a'), upload('b'), upload('c'));
        await act(async () => vi.advanceTimersByTime(500));
        await dispatch(switchUploadState({ key: 'a', to: 'succeeded' }));
        await dispatch(switchUploadState({ key: 'b', to: 'succeeded' }));
        expect(toast.success).not.toHaveBeenCalled();
        await dispatch(updateUpload({ key: 'c', value: { error: 'Too large' } }));
        await dispatch(switchUploadState({ key: 'c', to: 'failed' }));
        expect(toast.success).toHaveBeenCalledTimes(1);
        expect(toast.success.mock.calls[0][0]).toBe('Uploaded 2 items.');
        expect(toast.error).toHaveBeenCalledTimes(1);
        expect(toast.error.mock.calls[0][0]).toBe('Failed to upload “c.mp4”: Too large');
    });

    it('takes to the item when the toast of a single upload is clicked', async () => {
        await render();
        await dispatch(upload('a'));
        await dispatch(switchUploadState({ key: 'a', to: 'succeeded' }));
        expect(toast.success.mock.calls[0][0]).toBe('Uploaded “a.mp4”.');
        toast.success.mock.calls[0][1].onClick();
        expect(library.current.onUploadClick).toHaveBeenCalledWith('a.mp4');
    });

    it('leaves the earlier uploads out of the outcome', async () => {
        await render({ uploads: [{ key: 'old', name: 'old.mp4', path: '/photos/', state: 'succeeded', timestamp: 1 }] });
        await dispatch(upload('a'));
        await dispatch(switchUploadState({ key: 'a', to: 'succeeded' }));
        expect(toast.success.mock.calls[0][0]).toBe('Uploaded “a.mp4”.');
    });

    it('says nothing when the queue is emptied by hand', async () => {
        await render();
        await dispatch(upload('a'), upload('b'));
        await dispatch(removeUploads({ state: 'queued' }));
        await act(async () => vi.advanceTimersByTime(500));
        expect(toast.info).not.toHaveBeenCalled();
        expect(toast.success).not.toHaveBeenCalled();
        expect(toast.error).not.toHaveBeenCalled();
    });

    it('does not announce the uploads left from the previous session', async () => {
        await render({ uploads: [{ key: 'left', name: 'left.mp4', path: '/photos/', state: 'queued', timestamp: 1 }] });
        await act(async () => vi.advanceTimersByTime(500));
        expect(toast.info).not.toHaveBeenCalled();
    });
});
