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
import { MemoryRouter } from 'react-router';
import { createRoot } from 'react-dom/client';
import { configureStore } from '@reduxjs/toolkit';
import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest';
import Settings from './Settings';
import uiReducer from '../features/ui/slice';
import authReducer from '../features/auth/slice';
import settingsReducer from '../features/settings/slice';

globalThis.IS_REACT_ACT_ENVIRONMENT = true;

let root;
let container;

beforeEach(() => {
    // whatever is asked of the server is answered with nothing
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(new Response('{}', { status: 200, headers: { 'Content-Type': 'application/json' } }))));
    vi.stubGlobal('EventSource', class { close() {} });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
});

afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
});

async function render(auth, path = '/settings') {
    const store = configureStore({
        reducer: { ui: uiReducer, settings: settingsReducer, auth: authReducer },
        preloadedState: { auth: { ready: true, setup: false, ...auth } },
    });
    await act(async () => root.render(<Provider store={store}><MemoryRouter initialEntries={[path]}><Settings /></MemoryRouter></Provider>));
}

const tabs = () => [...container.querySelectorAll('.sidebar .nav-link')].map((link) => link.textContent);
const active = () => container.querySelector('.sidebar .nav-link.active')?.textContent;

describe('the tabs of the settings', () => {
    it('are all there for an admin, along with the users and their account', async () => {
        await render({ enabled: true, user: { id: '1', username: 'admin', role: 'Admin' } });
        expect(tabs()).toEqual(['Media Scanner', 'Network Mounts', 'Transcoding', 'Transcription', 'Interface', 'Logging', 'Users', 'Permissions', 'Account', 'About']);
        expect(active()).toBe('Media Scanner');
    });

    it('are those of the browser, the account and the instance for a user', async () => {
        await render({ enabled: true, user: { id: '2', username: 'bob', role: 'User' } });
        expect(tabs()).toEqual(['Interface', 'Account', 'About']);
        expect(active()).toBe('Interface');
    });

    it('take a user who asks for one that is not theirs to the first of their own', async () => {
        await render({ enabled: true, user: { id: '2', username: 'bob', role: 'User' } }, '/settings/mounts');
        expect(active()).toBe('Interface');
        expect(container.querySelector('.mounts')).toBeNull();
    });

    it('are as they ever were on a public instance, which has no users', async () => {
        await render({ enabled: false, user: null });
        expect(tabs()).toEqual(['Media Scanner', 'Network Mounts', 'Transcoding', 'Transcription', 'Interface', 'Logging', 'About']);
    });
});
