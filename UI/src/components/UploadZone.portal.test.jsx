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
import { createPortal } from 'react-dom';
import { createRoot } from 'react-dom/client';
import { Provider } from 'react-redux';
import { MemoryRouter } from 'react-router';
import { configureStore } from '@reduxjs/toolkit';
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import uiReducer from '../features/ui/slice';
import UploadZone from './UploadZone';

globalThis.IS_REACT_ACT_ENVIRONMENT = true;

vi.mock('react-toastify', () => ({
    toast: { info: vi.fn(() => 'toast-id'), update: vi.fn(), isActive: vi.fn(() => false), dismiss: vi.fn() },
}));

let root;
let container;

async function mount(children) {
    const store = configureStore({
        reducer: { ui: uiReducer, settings: () => ({ current: {} }) },
        middleware: (getDefaultMiddleware) => getDefaultMiddleware({ serializableCheck: false }),
    });
    await act(async () => {
        root.render(
            <Provider store={store}>
                <MemoryRouter initialEntries={['/photos/']}>
                    <UploadZone>{children}</UploadZone>
                </MemoryRouter>
            </Provider>
        );
    });
}

beforeEach(() => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve({ ok: false })));
    document.cookie = `SessionStarted=${encodeURIComponent(new Date().toISOString())}`;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
});

afterEach(() => {
    act(() => root.unmount());
    container.remove();
    document.body.innerHTML = '';
    vi.unstubAllGlobals();
});

describe('a click in the upload zone', () => {
    it('opens no file picker for what is in the zone', async () => {
        await mount(<span id="inside">a card</span>);
        const click = new MouseEvent('click', { bubbles: true, cancelable: true });
        document.getElementById('inside').dispatchEvent(click);
        expect(click.defaultPrevented).toBe(true);
    });

    it('leaves a checkbox be in a dialog rendered elsewhere, out of the zone', async () => {
        // as a modal is: in the zone to React, out of it in the document
        function Dialog() {
            return createPortal(<input type="checkbox" id="elsewhere" onChange={() => {}} />, document.body);
        }
        await mount(<Dialog />);
        const box = document.getElementById('elsewhere');
        await act(async () => box.click());
        expect(box.checked).toBe(true);
    });
});
