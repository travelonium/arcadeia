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
import { describe, it, expect, afterEach } from 'vitest';
import LibraryToolbar from './LibraryToolbar';
import uiReducer from '../../features/ui/slice';
import searchReducer from '../../features/search/slice';

globalThis.IS_REACT_ACT_ENVIRONMENT = true;

let store;
let root;
let container;

function render(search = '?similar=true') {
    store = configureStore({ reducer: { ui: uiReducer, search: searchReducer } });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    act(() => root.render(
        <Provider store={store}>
            <MemoryRouter initialEntries={['/photos/' + search]}>
                <LibraryToolbar library={{ current: null }} />
            </MemoryRouter>
        </Provider>
    ));
}

afterEach(() => {
    act(() => root.unmount());
    container.remove();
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
