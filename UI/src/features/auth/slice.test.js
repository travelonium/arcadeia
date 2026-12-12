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
import reducer, { initialState, readStatus, signIn, setNickname, nameOf, selectIsAdmin, selectUser } from './slice';

const fulfilled = (thunk, payload) => ({ type: thunk.fulfilled.type, payload });

describe('who is signed in', () => {
    it('is not known until the server has been asked', () => {
        expect(reducer(undefined, { type: '@@init' })).toEqual(initialState);
        expect(initialState.ready).toBe(false);
    });

    it('is what the server tells', () => {
        const user = { id: '1', username: 'admin', role: 'Admin' };
        const state = reducer(initialState, fulfilled(readStatus, { enabled: true, setup: false, user }));
        expect(state).toEqual({ ready: true, enabled: true, setup: false, user });
    });

    it('is nobody when the first admin is yet to be created', () => {
        const state = reducer(initialState, fulfilled(readStatus, { enabled: true, setup: true, user: null }));
        expect(state.setup).toBe(true);
        expect(state.user).toBeNull();
    });

    it('is the one who has just signed in', () => {
        const user = { id: '2', username: 'bob', role: 'User' };
        const state = reducer({ ...initialState, ready: true, enabled: true }, fulfilled(signIn, { enabled: true, setup: false, user }));
        expect(state.user).toEqual(user);
    });

    it('is waited for again when the server could not be asked', () => {
        const state = reducer({ ...initialState, ready: true }, { type: readStatus.rejected.type });
        expect(state.ready).toBe(false);
    });
});

describe('what one may do', () => {
    const of = (auth) => ({ auth: { ...initialState, ready: true, ...auth } });

    it('is everything on a public instance, where there are no users', () => {
        expect(selectIsAdmin(of({ enabled: false }))).toBe(true);
        expect(selectUser(of({ enabled: false, user: { username: 'stale' } }))).toBeNull();
    });

    it('is everything for an admin and not for a user', () => {
        expect(selectIsAdmin(of({ enabled: true, user: { role: 'Admin' } }))).toBe(true);
        expect(selectIsAdmin(of({ enabled: true, user: { role: 'User' } }))).toBe(false);
        expect(selectIsAdmin(of({ enabled: true, user: null }))).toBe(false);
    });
});

describe('what a user is called', () => {
    it('is by their nickname when they have one, and by their username otherwise', () => {
        expect(nameOf({ username: 'bob', nickname: 'Bobby' })).toBe('Bobby');
        expect(nameOf({ username: 'bob', nickname: null })).toBe('bob');
        expect(nameOf({ username: 'bob', nickname: '' })).toBe('bob');
        expect(nameOf(null)).toBe('');
    });

    it('is what the server has of them once it is changed', () => {
        const before = { id: '2', username: 'bob', nickname: null, role: 'User' };
        const state = reducer({ ...initialState, ready: true, enabled: true, user: before }, fulfilled(setNickname, { ...before, nickname: 'Bobby' }));
        expect(nameOf(state.user)).toBe('Bobby');
    });
});
