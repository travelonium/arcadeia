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

import { describe, it, expect } from 'vitest';
import { uiSlice, setSimilarSensitivity, setMap, setPlayerSound, setReupload, setConflict, queueUpload, pauseUploads, removeUploads, updateUpload, clearUploadProgress, switchUploadState } from './slice';

const reducer = uiSlice.reducer;

function makeState(items = [], reupload = false) {
    return {
        uploads: {
            items,
            progress: {},
            simultaneous: 4,
            conflict: 'rename',
            reupload,
        },
    };
}

function makeItem(url, path, state) {
    return { key: path + url, url, path, state, timestamp: Date.now() - 1000 };
}

const URL = 'https://example.com/video.mp4';
const PATH_A = '/photos/';
const PATH_B = '/videos/';

describe('queueUpload – URL deduplication', () => {

    it('queues a new URL with no prior history', () => {
        const state = makeState();
        const next = reducer(state, queueUpload({ key: PATH_A + URL, value: { url: URL, path: PATH_A } }));
        expect(next.uploads.items).toHaveLength(1);
        expect(next.uploads.items[0].state).toBe('queued');
    });

    describe('same URL, same path (same key)', () => {
        it('skips when already active', () => {
            const state = makeState([makeItem(URL, PATH_A, 'active')]);
            const next = reducer(state, queueUpload({ key: PATH_A + URL, value: { url: URL, path: PATH_A } }));
            expect(next.uploads.items).toHaveLength(1);
            expect(next.uploads.items[0].state).toBe('active');
        });

        it('skips when already queued', () => {
            const state = makeState([makeItem(URL, PATH_A, 'queued')]);
            const next = reducer(state, queueUpload({ key: PATH_A + URL, value: { url: URL, path: PATH_A } }));
            expect(next.uploads.items).toHaveLength(1);
            expect(next.uploads.items[0].state).toBe('queued');
        });

        it('re-queues when succeeded and reupload is off, as the server tells whether it is in the library', () => {
            const state = makeState([makeItem(URL, PATH_A, 'succeeded')], false);
            const next = reducer(state, queueUpload({ key: PATH_A + URL, value: { url: URL, path: PATH_A } }));
            expect(next.uploads.items).toHaveLength(1);
            expect(next.uploads.items[0].state).toBe('queued');
        });

        it('re-queues when succeeded and reupload is on', () => {
            const state = makeState([makeItem(URL, PATH_A, 'succeeded')], true);
            const next = reducer(state, queueUpload({ key: PATH_A + URL, value: { url: URL, path: PATH_A } }));
            expect(next.uploads.items).toHaveLength(1);
            expect(next.uploads.items[0].state).toBe('queued');
        });
    });

    describe('same URL, different path (different key)', () => {
        it('skips when the same URL is already active at another path', () => {
            const state = makeState([makeItem(URL, PATH_A, 'active')]);
            const next = reducer(state, queueUpload({ key: PATH_B + URL, value: { url: URL, path: PATH_B } }));
            expect(next.uploads.items).toHaveLength(1);
            expect(next.uploads.items[0].state).toBe('active');
            expect(next.uploads.items[0].path).toBe(PATH_A);
        });

        it('skips when the same URL is already queued at another path', () => {
            const state = makeState([makeItem(URL, PATH_A, 'queued')]);
            const next = reducer(state, queueUpload({ key: PATH_B + URL, value: { url: URL, path: PATH_B } }));
            expect(next.uploads.items).toHaveLength(1);
            expect(next.uploads.items[0].state).toBe('queued');
            expect(next.uploads.items[0].path).toBe(PATH_A);
        });

        it('allows re-upload when the same URL succeeded at another path and reupload is off, as the server tells whether it is in the library', () => {
            const state = makeState([makeItem(URL, PATH_A, 'succeeded')], false);
            const next = reducer(state, queueUpload({ key: PATH_B + URL, value: { url: URL, path: PATH_B } }));
            expect(next.uploads.items).toHaveLength(2);
            const newItem = next.uploads.items.find(i => i.path === PATH_B);
            expect(newItem.state).toBe('queued');
        });

        it('allows re-upload when the same URL succeeded at another path and reupload is on', () => {
            const state = makeState([makeItem(URL, PATH_A, 'succeeded')], true);
            const next = reducer(state, queueUpload({ key: PATH_B + URL, value: { url: URL, path: PATH_B } }));
            expect(next.uploads.items).toHaveLength(2);
            const newItem = next.uploads.items.find(i => i.path === PATH_B);
            expect(newItem.state).toBe('queued');
        });

        it('allows re-upload when the same URL failed at another path', () => {
            const state = makeState([makeItem(URL, PATH_A, 'failed')]);
            const next = reducer(state, queueUpload({ key: PATH_B + URL, value: { url: URL, path: PATH_B } }));
            expect(next.uploads.items).toHaveLength(2);
            const newItem = next.uploads.items.find(i => i.path === PATH_B);
            expect(newItem.state).toBe('queued');
        });
    });

    it('does not apply URL deduplication to file uploads', () => {
        const existing = { key: '/photos/video.mp4', name: 'video.mp4', path: PATH_A, state: 'succeeded', timestamp: Date.now() - 1000 };
        const state = makeState([existing]);
        const file = { name: 'video.mp4' };
        const next = reducer(state, queueUpload({ key: PATH_B + 'video.mp4', value: { name: 'video.mp4', file, path: PATH_B } }));
        expect(next.uploads.items).toHaveLength(2);
    });

});

describe('pauseUploads', () => {
    it('pauses and resumes without touching the queue', () => {
        const items = [makeItem(URL, PATH_A, 'queued'), makeItem(URL, PATH_B, 'active')];
        const paused = reducer(makeState(items), pauseUploads(true));
        expect(paused.uploads.paused).toBe(true);
        expect(paused.uploads.items).toEqual(items);
        const resumed = reducer(paused, pauseUploads(false));
        expect(resumed.uploads.paused).toBe(false);
        expect(resumed.uploads.items).toEqual(items);
    });
});

describe('removeUploads – pause', () => {
    it('resumes once the last queued upload is removed', () => {
        const queued = makeItem(URL, PATH_A, 'queued');
        const state = { ...makeState([queued, makeItem(URL, PATH_B, 'queued')]), };
        state.uploads.paused = true;
        const one = reducer(state, removeUploads({ key: queued.key }));
        expect(one.uploads.paused).toBe(true);
        const none = reducer(one, removeUploads({ state: 'queued' }));
        expect(none.uploads.paused).toBe(false);
    });
});

describe('updateUpload – progress', () => {
    it('stores a zero progress so processing restarts the bar after uploading', () => {
        const item = makeItem(URL, PATH_A, 'active');
        const state = makeState([item]);
        state.uploads.progress[item.key] = { value: 0.99, timestamp: 0 };
        const next = reducer(state, updateUpload({ key: item.key, progress: 0, value: { status: 'Processing...' } }));
        expect(next.uploads.progress[item.key].value).toBe(0);
        expect(next.uploads.items[0].status).toBe('Processing...');
    });

    it('accepts a zero progress on its own', () => {
        const item = makeItem(URL, PATH_A, 'active');
        const next = reducer(makeState([item]), updateUpload({ key: item.key, progress: 0 }));
        expect(next.uploads.progress[item.key].value).toBe(0);
    });

    it('is cleared when it is no longer known, leaving the upload as it is', () => {
        const item = makeItem(URL, PATH_A, 'active');
        const state = makeState([item]);
        state.uploads.progress[item.key] = { value: 0.18, timestamp: 0 };
        const next = reducer(state, clearUploadProgress({ key: item.key }));
        expect(next.uploads.progress[item.key]).toBeUndefined();
        expect(next.uploads.items[0].state).toBe('active');
    });

    it('rejects an update with neither a value nor a progress', () => {
        const item = makeItem(URL, PATH_A, 'active');
        expect(() => reducer(makeState([item]), updateUpload({ key: item.key }))).toThrow();
    });
});

describe('switchUploadState – status', () => {
    it('clears the status of the previous attempt when retried', () => {
        const item = { ...makeItem(URL, PATH_A, 'failed'), status: 'Upload Failed', error: 'boom' };
        const next = reducer(makeState([item]), switchUploadState({ key: item.key, to: 'queued' }));
        expect(next.uploads.items[0].status).toBeUndefined();
        expect(next.uploads.items[0].error).toBeUndefined();
    });

    it('keeps the last status when an upload finishes', () => {
        const item = { ...makeItem(URL, PATH_A, 'active'), status: 'Upload Complete' };
        const next = reducer(makeState([item]), switchUploadState({ key: item.key, to: 'succeeded' }));
        expect(next.uploads.items[0].status).toBe('Upload Complete');
    });
});

describe('setPlayerSound', () => {
    it('remembers the volume and whether the sound is muted', () => {
        const state = reducer({ player: { volume: 1, muted: false } }, setPlayerSound({ volume: 0.35, muted: true }));
        expect(state.player).toEqual({ volume: 0.35, muted: true });
    });

    it('keeps what was remembered of what makes no sense', () => {
        const state = reducer({ player: { volume: 0.5, muted: true } }, setPlayerSound({ volume: 7, muted: 'yes' }));
        expect(state.player).toEqual({ volume: 0.5, muted: true });
    });

    it('starts from the defaults for a state saved before there was any', () => {
        const state = reducer({}, setPlayerSound({ muted: true }));
        expect(state.player).toEqual({ volume: 1, muted: true });
    });
});

describe('the uploads left out for being in the library already', () => {
    const existing = { name: 'old.jpg', path: '/elsewhere/', fullPath: '/elsewhere/old.jpg' };

    it('keep the file they were left out for only while they are', () => {
        let state = makeState([{ key: 'a', name: 'a.jpg', state: 'active', timestamp: 1 }]);
        state = reducer(state, switchUploadState({ key: 'a', to: 'skipped' }));
        state = reducer(state, updateUpload({ key: 'a', value: { existing } }));
        expect(state.uploads.items[0]).toMatchObject({ state: 'skipped', existing });
        state = reducer(state, switchUploadState({ key: 'a', to: 'queued' }));
        expect(state.uploads.items[0].existing).toBeUndefined();
    });

    it('are cleared by their state like the others', () => {
        let state = makeState([{ key: 'a', state: 'skipped', timestamp: 2 }, { key: 'b', state: 'succeeded', timestamp: 1 }]);
        state = reducer(state, removeUploads({ state: 'skipped' }));
        expect(state.uploads.items.map(item => item.key)).toEqual(['b']);
    });

    it('can be uploaded again and back to being left out', () => {
        let state = reducer(makeState(), setReupload(true));
        expect(state.uploads.reupload).toBe(true);
        state = reducer(state, setReupload());
        expect(state.uploads.reupload).toBe(false);
    });
});

describe('setConflict', () => {
    it('takes renaming and overwriting', () => {
        let state = reducer(makeState(), setConflict('overwrite'));
        expect(state.uploads.conflict).toBe('overwrite');
        state = reducer(state, setConflict('rename'));
        expect(state.uploads.conflict).toBe('rename');
    });

    it('renames for anything else', () => {
        const state = reducer(makeState(), setConflict('reject'));
        expect(state.uploads.conflict).toBe('rename');
    });
});

describe('setMap', () => {
    it('sets the map the locations are opened on', () => {
        expect(reducer({ ...makeState(), map: 'google' }, setMap('apple')).map).toBe('apple');
    });

    it('goes back to Google Maps when given none or what is not a map', () => {
        expect(reducer({ ...makeState(), map: 'apple' }, setMap()).map).toBe('google');
        expect(reducer({ ...makeState(), map: 'apple' }, setMap('atlas')).map).toBe('google');
    });

    it('copes with a state saved before there was one', () => {
        expect(reducer(makeState(), setMap('bing')).map).toBe('bing');
    });
});

describe('setSimilarSensitivity', () => {
    it('sets how alike the files listed as similar have to look', () => {
        expect(reducer({ ...makeState(), similar: { sensitivity: 4 } }, setSimilarSensitivity(7)).similar.sensitivity).toBe(7);
    });

    it('goes back to the default one when given none or what is not a level', () => {
        expect(reducer({ ...makeState(), similar: { sensitivity: 2 } }, setSimilarSensitivity()).similar.sensitivity).toBe(4);
        expect(reducer({ ...makeState(), similar: { sensitivity: 2 } }, setSimilarSensitivity('loose')).similar.sensitivity).toBe(4);
    });

    it('keeps to the levels there are', () => {
        expect(reducer(makeState(), setSimilarSensitivity(0)).similar.sensitivity).toBe(1);
        expect(reducer(makeState(), setSimilarSensitivity(99)).similar.sensitivity).toBe(8);
    });

    it('copes with a state saved before there was one', () => {
        expect(reducer(makeState(), setSimilarSensitivity(2)).similar.sensitivity).toBe(2);
    });
});
