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
import { describe, it, expect, vi, afterEach } from 'vitest';
import { createRoot } from 'react-dom/client';
import { Button } from './Button';
import { Flag } from './Flag';

let root;
let container;

async function render(element) {
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () => root.render(element));
    return container.querySelector('button');
}

// the pointer comes over the button and stays for as long as a tooltip takes to be shown
async function hover(button) {
    await act(async () => {
        button.dispatchEvent(new MouseEvent('mouseover', { bubbles: true }));
        await new Promise(resolve => setTimeout(resolve, 50));
    });
}

function tooltips() {
    return [...document.querySelectorAll('.tooltip')].map(element => element.textContent);
}

afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.restoreAllMocks();
});

describe.each([
    ['Button', (props) => <Button name="scan" icon="bi-binoculars" {...props} />],
    ['Flag', (props) => <Flag name="favorite" button value={false} {...props} />],
])('%s', (_, element) => {
    it('shows its tooltip while the pointer is over it', async () => {
        const button = await render(element({ tooltip: 'What It Does' }));
        expect(tooltips()).toEqual([]);
        await hover(button);
        expect(tooltips()).toEqual(['What It Does']);
    });

    // an empty fragment in place of the tooltip was no more than nothing shown until React 19,
    // which has a fragment referred to and so took down the page as the pointer came over the button
    it('shows nothing and stays as it is without a tooltip', async () => {
        const error = vi.spyOn(console, 'error').mockImplementation(() => {});
        const button = await render(element({}));
        await hover(button);
        expect(tooltips()).toEqual([]);
        expect(container.querySelector('button')).toBe(button);
        expect(error).not.toHaveBeenCalled();
    });
});
