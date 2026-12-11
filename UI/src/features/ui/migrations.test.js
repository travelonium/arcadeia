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
import { tolerances } from '../../similar';
import { migrateUploadSettings, migrateSimilarSensitivity } from './migrations';

const stored = (uploads) => ({ ui: { theme: 'dark', uploads: { items: [], simultaneous: 2, paused: false, ...uploads } } });

describe('migrateUploadSettings', () => {
    it('reuploads what was not to be skipped', () => {
        const uploads = migrateUploadSettings(stored({ skipExisting: false, reupload: false })).ui.uploads;
        expect(uploads.reupload).toBe(true);
        expect(uploads.skipExisting).toBeUndefined();
    });

    it('leaves out what was to be skipped, whatever the reupload it replaces said', () => {
        expect(migrateUploadSettings(stored({ skipExisting: true, reupload: false })).ui.uploads.reupload).toBe(false);
        expect(migrateUploadSettings(stored({ skipExisting: true, reupload: true })).ui.uploads.reupload).toBe(false);
    });

    it('leaves out what is in the library already when nothing was set', () => {
        expect(migrateUploadSettings(stored({})).ui.uploads.reupload).toBe(false);
    });

    it('turns overwriting into its conflict and the rest into renaming', () => {
        const conflict = (overwrite, duplicate) => migrateUploadSettings(stored({ overwrite, duplicate })).ui.uploads.conflict;
        expect(conflict(true, false)).toBe('overwrite');
        expect(conflict(false, true)).toBe('rename');
        expect(conflict(false, false)).toBe('rename');
        expect(conflict(true, true)).toBe('rename');
        expect(conflict(undefined, undefined)).toBe('rename');
    });

    it('drops the settings it replaces and keeps the rest', () => {
        const state = migrateUploadSettings(stored({ skipExisting: true, overwrite: false, duplicate: true }));
        expect(Object.keys(state.ui.uploads).sort()).toEqual(['conflict', 'items', 'paused', 'reupload', 'simultaneous']);
        expect(state.ui.theme).toBe('dark');
    });

    it('leaves a state without uploads as it is', () => {
        const state = { ui: { theme: 'light' } };
        expect(migrateUploadSettings(state)).toBe(state);
        expect(migrateUploadSettings(undefined)).toBeUndefined();
    });
});

describe('migrateSimilarSensitivity', () => {
    const level = (similar) => migrateSimilarSensitivity({ ui: { theme: 'dark', similar } }).ui.similar.sensitivity;

    it('turns the three sensitivities there were into the levels of the same tolerances', () => {
        expect(level({ sensitivity: 'strict' })).toBe(2);
        expect(level({ sensitivity: 'normal' })).toBe(4);
        expect(level({ sensitivity: 'loose' })).toBe(7);
        expect(tolerances(2)).toEqual({ photos: 1, videos: 3 });
        expect(tolerances(4)).toEqual({ photos: 3, videos: 6 });
        expect(tolerances(7)).toEqual({ photos: 6, videos: 10 });
    });

    it('takes the default level for anything else and when nothing was set', () => {
        expect(level({ sensitivity: 'looser' })).toBe(4);
        expect(level({})).toBe(4);
        expect(level(undefined)).toBe(4);
    });

    it('leaves a level as it is', () => {
        expect(level({ sensitivity: 6 })).toBe(6);
    });

    it('keeps the rest of the state', () => {
        expect(migrateSimilarSensitivity({ ui: { theme: 'dark', similar: { sensitivity: 'loose' } } }).ui.theme).toBe('dark');
        expect(migrateSimilarSensitivity(undefined)).toBeUndefined();
    });
});
