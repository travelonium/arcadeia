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

import { act } from 'react';
import { Provider } from 'react-redux';
import { createRoot } from 'react-dom/client';
import { configureStore } from '@reduxjs/toolkit';
import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import Users from './Users';
import authReducer from '../../features/auth/slice';
import settingsReducer from '../../features/settings/slice';

globalThis.IS_REACT_ACT_ENVIRONMENT = true;

const bob = { id: 'b', username: 'bob', nickname: null, role: 'User', disabled: false, folders: ['/Network/A', '/Custom/X'], home: '/Homes/bob', default: false, available: true, self: false, picture: null };

let root;
let container;
let requests;

const answer = (body) => Promise.resolve(new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } }));

beforeEach(async () => {
    requests = [];
    vi.stubGlobal('fetch', vi.fn((url, options = {}) => {
        requests.push({ url, method: options.method ?? 'GET', body: options.body ? JSON.parse(options.body) : undefined });
        return answer(((options.method ?? 'GET') === 'GET') ? [bob] : bob);
    }));
    const store = configureStore({
        reducer: { settings: settingsReducer, auth: authReducer },
        preloadedState: {
            settings: {
                current: {
                    Mounts: [
                        // told from the folder of the user however it's written at its end
                        { Folder: '/Network/A/', Device: '//nas/a', Available: true },
                        { Folder: '/Network/B', Device: '//nas/b', Available: false },
                    ],
                },
            },
        },
    });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () => root.render(<Provider store={store}><Users /></Provider>));
    const edit = [...container.querySelectorAll('button')].find((button) => button.textContent === 'Edit');
    await act(async () => edit.click());
});

afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
});

// the dialog is shown apart from where the users are
const mount = (folder) => document.getElementById('user-mount-' + folder);
const folders = () => document.getElementById('user-folders');

describe('the folders of a user', () => {
    it('are ticked when they are those of the mounts, and typed otherwise', () => {
        expect(mount('/Network/A').checked).toBe(true);
        expect(mount('/Network/B').checked).toBe(false);
        expect(folders().value).toBe('/Custom/X');
        expect(document.body.textContent).toContain('unavailable');
    });

    it('are saved as those ticked along with those typed', async () => {
        await act(async () => mount('/Network/B').click());
        const save = [...document.querySelectorAll('button')].find((button) => button.textContent === 'Save');
        await act(async () => save.click());
        const saved = requests.find((request) => request.method === 'PATCH');
        expect(saved.url).toBe('/api/users/b');
        expect(saved.body.folders).toEqual(['/Network/A', '/Network/B', '/Custom/X']);
    });

    it('are no longer of a mount that is unticked', async () => {
        await act(async () => mount('/Network/A').click());
        const save = [...document.querySelectorAll('button')].find((button) => button.textContent === 'Save');
        await act(async () => save.click());
        expect(requests.find((request) => request.method === 'PATCH').body.folders).toEqual(['/Custom/X']);
    });
});
