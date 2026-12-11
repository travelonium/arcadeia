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
import { describe, it, expect, beforeEach, afterEach } from 'vitest';
import Interface from './Interface';
import uiReducer from '../../features/ui/slice';
import settingsReducer from '../../features/settings/slice';

globalThis.IS_REACT_ACT_ENVIRONMENT = true;

let store;
let root;
let container;

beforeEach(() => {
    // a read-only instance, which doesn't lock the settings kept in the browser
    store = configureStore({
        reducer: { ui: uiReducer, settings: settingsReducer },
        preloadedState: { settings: { current: { Security: { Settings: { ReadOnly: true } } } } },
    });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => root.render(<Provider store={store}><Interface /></Provider>));
});

afterEach(() => {
    act(() => root.unmount());
    container.remove();
});

const control = (label) => container.querySelector(`[aria-label="${label}"]`);
const radio = (id) => container.querySelector(`#${id}`);

function select(element, value) {
    act(() => {
        const setter = Object.getOwnPropertyDescriptor(window.HTMLSelectElement.prototype, 'value').set;
        setter.call(element, value);
        element.dispatchEvent(new Event('change', { bubbles: true }));
    });
}

function type(element, value) {
    act(() => {
        const setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set;
        setter.call(element, value);
        element.dispatchEvent(new Event('input', { bubbles: true }));
    });
}

describe('Interface', () => {
    it('shows the settings as they are', () => {
        expect(control('Conflict').value).toBe('rename');
        expect(control('Default View').value).toBe('card');
        expect(control('Map').value).toBe('google');
        expect(control('Simultaneous Uploads').value).toBe('4');
        expect(radio('interface-reupload-off').checked).toBe(true);
    });

    it('is not locked on a read-only instance', () => {
        expect(container.querySelectorAll('input:disabled, select:disabled')).toHaveLength(0);
        expect(container.textContent).not.toContain('read-only');
    });

    it('changes the upload settings', () => {
        select(control('Conflict'), 'overwrite');
        expect(store.getState().ui.uploads.conflict).toBe('overwrite');
        act(() => radio('interface-reupload-on').click());
        expect(store.getState().ui.uploads.reupload).toBe(true);
        type(control('Simultaneous Uploads'), '8');
        expect(store.getState().ui.uploads.simultaneous).toBe(8);
    });

    it('keeps a number out of its range from being saved', () => {
        type(control('Simultaneous Uploads'), '0');
        expect(store.getState().ui.uploads.simultaneous).toBe(4);
        type(control('Search History'), '-1');
        expect(store.getState().ui.history.items).toBe(100);
    });

    it('changes the map the locations are opened on', () => {
        expect([...control('Map').options].map((option) => option.textContent)).toEqual(['Google Maps', 'Apple Maps', 'Bing Maps', 'OpenStreetMap']);
        expect(container.querySelector('.map').textContent).toContain('Default: Google Maps.');
        select(control('Map'), 'apple');
        expect(store.getState().ui.map).toBe('apple');
        expect(control('Map').value).toBe('apple');
    });

    it('changes the default view, the similarity and the theme', () => {
        select(control('Default View'), 'thumbnail');
        expect(store.getState().ui.view.default).toBe('thumbnail');
        expect(control('Similarity').value).toBe('4');
        type(control('Similarity'), '7');
        expect(store.getState().ui.similar.sensitivity).toBe(7);
        expect(container.querySelector('.similar .badge').textContent).toBe('7');
        act(() => radio('interface-theme-dark').click());
        expect(store.getState().ui.theme).toBe('dark');
    });
});
