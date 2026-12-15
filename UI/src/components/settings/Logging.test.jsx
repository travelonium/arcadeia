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
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { createRoot } from 'react-dom/client';
import { Provider } from 'react-redux';
import { configureStore } from '@reduxjs/toolkit';
import Logging from './Logging';

vi.mock('./SettingsHelp', () => ({ default: () => null }));

let root;
let container;
let source;
// jsdom has no layout, so the list is given the height of its lines and a view of a few of them
let height;
// the height of the lines that are there but have yet to be scrolled to
let pending = 0;
const VIEW = 100;
const LINE = 20;

function list() {
    return container.querySelector('.recent-logs .card-body');
}

async function log(count = 1) {
    await act(async () => {
        for (let index = 0; index < count; index++) source.onmessage({ data: `[12:00:00] Arcadeia [Information] line` });
    });
}

beforeEach(async () => {
    vi.spyOn(console, 'debug').mockImplementation(() => {});
    vi.stubGlobal('EventSource', class {
        constructor() { source = this; }
        close() {}
    });
    const store = configureStore({ reducer: { settings: () => ({ current: { Logging: { LogLevel: {} } } }) } });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () => root.render(<Provider store={store}><Logging /></Provider>));
    height = () => list().querySelectorAll('.list-group-item').length * LINE;
    Object.defineProperty(list(), 'scrollHeight', { configurable: true, get: () => height() + pending });
    Object.defineProperty(list(), 'clientHeight', { configurable: true, get: () => VIEW });
});

afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
});

describe('the recent logs', () => {
    it('are followed to the end as they come', async () => {
        await log(10);

        expect(list().scrollTop).toBe(200);
    });

    it('are still followed when more have come by the time the list tells it was scrolled', async () => {
        await log(10);
        // the list tells of the scroll to the end once more lines are there already, which have yet
        // to be scrolled to: it's not at the end any more by then, though it wasn't scrolled away
        pending = 10 * LINE;
        await act(async () => list().dispatchEvent(new Event('scroll', { bubbles: true })));
        pending = 0;

        await log(10);

        expect(list().scrollTop).toBe(400);
    });

    it('are left where they were scrolled up to, until scrolled back to the end', async () => {
        await log(10);
        await act(async () => {
            list().scrollTop = 40;
            list().dispatchEvent(new Event('scroll', { bubbles: true }));
        });

        await log(10);
        expect(list().scrollTop).toBe(40);

        await act(async () => {
            list().scrollTop = 300;
            list().dispatchEvent(new Event('scroll', { bubbles: true }));
        });
        await log(1);

        expect(list().scrollTop).toBe(420);
    });
});
