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
import { toast } from 'react-toastify';
import { describe, it, expect, afterEach, vi } from 'vitest';
import LibraryToolbar from './LibraryToolbar';
import uiReducer from '../../features/ui/slice';
import searchReducer from '../../features/search/slice';
import settingsReducer from '../../features/settings/slice';

vi.mock('react-toastify', () => ({
    toast: { info: vi.fn(), success: vi.fn(), error: vi.fn(), dismiss: vi.fn() },
}));

globalThis.IS_REACT_ACT_ENVIRONMENT = true;

let store;
let root;
let container;

function render(search = '?similar=true', { path = '/photos/', readOnly = false } = {}) {
    store = configureStore({
        reducer: { ui: uiReducer, search: searchReducer, settings: settingsReducer },
        preloadedState: { settings: { current: { Security: { Library: { ReadOnly: readOnly } } } } },
    });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => root.render(
        <Provider store={store}>
            <MemoryRouter initialEntries={[path + search]}>
                <LibraryToolbar library={{ current: null }} />
            </MemoryRouter>
        </Provider>
    ));
}

afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
    vi.clearAllMocks();
});

const toggle = () => container.querySelector('#dropdown-sensitivity');
const range = () => container.querySelector('[aria-label="Sensitivity"]');

// the menu is placed against its button a moment after it's opened
const open = () => act(async () => toggle().click());

// move the slider the way the browser tells of it, which is with an input event at every level it's
// moved over and with a change event once it's let go of
function drag(element, value, release = true) {
    act(() => {
        const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set;
        setter.call(element, value);
        element.dispatchEvent(new Event('input', { bubbles: true }));
        if (release) element.dispatchEvent(new Event('change', { bubbles: true }));
    });
}

describe('the sensitivity of the files that look alike', () => {
    it('is only there while those files are listed', () => {
        render('');
        expect(toggle()).toBeNull();
        act(() => root.unmount());
        container.remove();
        render('?duplicates=true');
        expect(toggle()).toBeNull();
        act(() => root.unmount());
        container.remove();
        render('?similar=true');
        expect(toggle().textContent).toBe('Level 4');
    });

    it('is a slider of all the levels, at the one that is set', async () => {
        render();
        await open();
        expect(range().type).toBe('range');
        expect([range().min, range().max, range().step, range().value]).toEqual(['1', '8', '1', '4']);
        expect(container.querySelector('.sensitivity-menu .level').textContent).toBe('4 of 8');
    });

    it('shows the level the slider is moved over and sets the one it is let go of at', async () => {
        render();
        await open();
        drag(range(), '6', false);
        expect(toggle().textContent).toBe('Level 6');
        expect(container.querySelector('.sensitivity-menu .level').textContent).toBe('6 of 8');
        expect(store.getState().ui.similar.sensitivity).toBe(4);
        drag(range(), '7');
        expect(toggle().textContent).toBe('Level 7');
        expect(store.getState().ui.similar.sensitivity).toBe(7);
    });

    it('stays open while the slider is moved', async () => {
        render();
        await open();
        drag(range(), '2');
        expect(container.querySelector('.sensitivity-menu .dropdown-menu').classList.contains('show')).toBe(true);
    });
});

describe('the scanning of the folder being shown', () => {
    const scanner = () => container.querySelector('#dropdown-scanner');
    const items = () => [...container.querySelectorAll('.scanner-menu .dropdown-item')];
    const pick = (label) => act(async () => items().find((item) => item.textContent === label).click());

    function again(...parameters) {
        act(() => root.unmount());
        container.remove();
        render(...parameters);
    }

    it('offers to scan and to update a folder', async () => {
        render('');
        await act(async () => scanner().click());
        expect(container.querySelector('.scanner-menu .dropdown-header').textContent).toBe('This Folder');
        expect(items().map((item) => item.textContent)).toEqual(['Scan', 'Update']);
    });

    it('is of a folder alone, of a library that can be changed', () => {
        render('', { path: '/photos/Albums/' });
        expect(scanner()).not.toBeNull();
        // the files that look alike are still those of the folder
        again('?similar=true');
        expect(scanner()).not.toBeNull();
        // all of the library is scanned from the settings
        again('', { path: '/' });
        expect(scanner()).toBeNull();
        // what a search finds is of no folder
        again('?query=harbour');
        expect(scanner()).toBeNull();
        again('', { readOnly: true });
        expect(scanner()).toBeNull();
    });

    it('queues a scan of the folder, whatever its name has in it', async () => {
        const fetch = vi.fn(async () => ({ ok: true, json: async () => ({}) }));
        vi.stubGlobal('fetch', fetch);
        render('', { path: '/photos/Albums%202024%20%5Braw%5D/' });
        await act(async () => scanner().click());
        await pick('Scan');
        expect(fetch).toHaveBeenCalledTimes(1);
        const [url, options] = fetch.mock.calls[0];
        expect(url).toBe('/api/settings/scanner/scan?path=' + encodeURIComponent('/photos/Albums 2024 [raw]/'));
        expect(options.method).toBe('POST');
        expect(toast.info).toHaveBeenCalledWith('Scan of "Albums 2024 [raw]" queued.');
    });

    it('asks for a folder by its name as it is, whichever characters are escaped in its address', async () => {
        const fetch = vi.fn(async () => ({ ok: true, json: async () => ({}) }));
        vi.stubGlobal('fetch', fetch);
        const folder = '/photos/Trip #2 & more? 50% + a=b;c,d@e:f/';
        // as the library links to it, with each of its names escaped
        render('', { path: folder.split('/').map(encodeURIComponent).join('/') });
        await act(async () => scanner().click());
        await pick('Scan');
        expect(fetch.mock.calls[0][0]).toBe('/api/settings/scanner/scan?path=' + encodeURIComponent(folder));
        expect(new URL(fetch.mock.calls[0][0], 'http://localhost').searchParams.get('path')).toBe(folder);
        expect(toast.info).toHaveBeenCalledWith('Scan of "Trip #2 & more? 50% + a=b;c,d@e:f" queued.');
    });

    it('queues an update of the folder', async () => {
        const fetch = vi.fn(async () => ({ ok: true, json: async () => ({}) }));
        vi.stubGlobal('fetch', fetch);
        render('', { path: '/photos/Albums/' });
        await act(async () => scanner().click());
        await pick('Update');
        expect(fetch.mock.calls[0][0]).toBe('/api/settings/scanner/update?path=' + encodeURIComponent('/photos/Albums/'));
        expect(toast.info).toHaveBeenCalledWith('Update of "Albums" queued.');
    });

    it('tells why a folder was not queued', async () => {
        vi.stubGlobal('fetch', vi.fn(async () => ({ ok: false, statusText: 'Bad Request', json: async () => ({ message: "The folder isn't there or isn't in one of the folders that are scanned." }) })));
        render('', { path: '/photos/Gone/' });
        await act(async () => scanner().click());
        await pick('Scan');
        expect(toast.error).toHaveBeenCalledWith("The folder isn't there or isn't in one of the folders that are scanned.");
        expect(toast.info).not.toHaveBeenCalled();
    });
});
