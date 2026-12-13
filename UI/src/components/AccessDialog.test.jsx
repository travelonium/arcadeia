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
import AccessDialog from './AccessDialog';
import authReducer from '../features/auth/slice';
import restrictionsReducer, { hiding } from '../features/restrictions/slice';

globalThis.IS_REACT_ACT_ENVIRONMENT = true;

const users = [
    { id: 'r', username: 'root', nickname: null, role: 'Admin', picture: null },
    { id: 'a', username: 'alice', nickname: 'Al', role: 'User', picture: null },
    { id: 'b', username: 'bob', nickname: null, role: 'User', picture: null },
];

let root;
let container;
let requests;
let rule;

const answer = (body) => Promise.resolve(new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } }));

async function open(item = { id: '1', name: 'Private', fullPath: '/Media/Private/' }) {
    const store = configureStore({ reducer: { auth: authReducer, restrictions: restrictionsReducer } });
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
    await act(async () => root.render(<Provider store={store}><AccessDialog item={item} show={true} onHide={() => {}} /></Provider>));
}

const box = (id) => document.getElementById(id);

beforeEach(() => {
    requests = [];
    rule = { path: '/Media/Private', users: [], roles: [], inherited: [] };
    vi.stubGlobal('fetch', vi.fn((url, options = {}) => {
        const method = options.method ?? 'GET';
        const body = options.body ? JSON.parse(options.body) : undefined;
        requests.push({ url, method, body });
        if (url === '/api/users') return answer(users);
        if (url === '/api/restrictions') return answer([]);
        return answer((method === 'PUT') ? { ...rule, ...body } : rule);
    }));
});

afterEach(() => {
    act(() => root.unmount());
    container.remove();
    vi.unstubAllGlobals();
});

describe('the dialog a file or a folder is hidden in', () => {
    it('offers all the users and each of them, and none of the admins', async () => {
        await open();
        expect(requests.map((request) => request.url)).toContain('/api/restrictions/item?path=' + encodeURIComponent('/Media/Private'));
        expect(box('access-everyone').checked).toBe(false);
        expect(box('access-user-a')).not.toBeNull();
        expect(box('access-user-b')).not.toBeNull();
        expect(box('access-user-r')).toBeNull();
    });

    it('hides it from those ticked', async () => {
        await open();
        await act(async () => box('access-user-b').click());
        await act(async () => document.querySelector('.access-dialog button[type="submit"]').click());
        const put = requests.find((request) => request.method === 'PUT');
        expect(put.url).toBe('/api/restrictions/item?path=' + encodeURIComponent('/Media/Private'));
        expect(put.body).toEqual({ users: ['b'], roles: [] });
        // and what's hidden is read anew for the library to show
        expect(requests.some((request) => request.url === '/api/restrictions')).toBe(true);
    });

    it('hides it from the role, which is all of them, in place of each', async () => {
        rule.users = ['a'];
        await open();
        expect(box('access-user-a').checked).toBe(true);
        await act(async () => box('access-everyone').click());
        expect(box('access-user-b').checked).toBe(true);
        expect(box('access-user-b').disabled).toBe(true);
        await act(async () => document.querySelector('.access-dialog button[type="submit"]').click());
        expect(requests.find((request) => request.method === 'PUT').body).toEqual({ users: [], roles: ['User'] });
    });

    it('shows whom a folder above hides it from, which is not changed here', async () => {
        rule.inherited = [{ path: '/Media', users: ['a'], roles: [] }];
        await open();
        expect(box('access-user-a').checked).toBe(true);
        expect(box('access-user-a').disabled).toBe(true);
        expect(box('access-user-b').disabled).toBe(false);
        await act(async () => document.querySelector('.access-dialog button[type="submit"]').click());
        expect(requests.find((request) => request.method === 'PUT').body).toEqual({ users: [], roles: [] });
    });
});

describe('what hides a path', () => {
    const list = [{ path: '/Media/Private', users: ['a'], roles: [] }];

    it('is what is set on it or on a folder it is in, however it is written at its end', () => {
        expect(hiding(list, '/Media/Private/')).toHaveLength(1);
        expect(hiding(list, '/Media/Private/Deep/clip.mp4')).toHaveLength(1);
    });

    it('is nothing for what is beside it or above it', () => {
        expect(hiding(list, '/Media/Private2/clip.mp4')).toHaveLength(0);
        expect(hiding(list, '/Media/')).toHaveLength(0);
        expect(hiding([], '/Media/Private')).toHaveLength(0);
    });
});
