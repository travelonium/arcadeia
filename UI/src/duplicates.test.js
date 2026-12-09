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
import { findHeirs, pickOriginal, findDuplicates } from './duplicates';

const file = (id, extra = {}) => ({ id, name: `${id}.jpg`, path: '/photos/', fullPath: `/photos/${id}.jpg`, checksum: 'aa', dateAdded: '2024-01-01T00:00:00Z', views: 0, flags: [], ...extra });

const original = (...group) => pickOriginal(group).id;

describe('pickOriginal', () => {
    it('keeps the favorite before anything else', () => {
        expect(original(file('a', { views: 9 }), file('b', { name: 'b (1).jpg', flags: ['Favorite'] }))).toBe('b');
    });

    it('keeps the one viewed more', () => {
        expect(original(file('a', { views: 1 }), file('b', { views: 5, name: 'b (2).jpg' }))).toBe('b');
    });

    it('keeps the one whose name is not that of a copy', () => {
        expect(original(file('a', { name: 'photo (1).jpg' }), file('b', { name: 'photo.jpg', path: '/photos/deep/down/' }))).toBe('b');
        expect(original(file('a', { name: 'photo( 12 ).jpg' }), file('b', { name: 'photo.jpg' }))).toBe('b');
    });

    it('does not take a year or the like in a name for the index of a copy', () => {
        expect(original(file('a', { name: 'Trip (2019) final.jpg', dateAdded: '2025-01-01T00:00:00Z' }), file('b', { name: 'b.jpg' }))).toBe('b');
        expect(original(file('a', { name: 'Trip (2019) final.jpg' }), file('b', { name: 'b.jpg', dateAdded: '2025-01-01T00:00:00Z' }))).toBe('a');
    });

    it('keeps the one in fewer folders', () => {
        expect(original(file('a', { path: '/photos/backup/old/' }), file('b', { path: '/photos/' }))).toBe('b');
    });

    it('keeps the one added earlier', () => {
        expect(original(file('a', { dateAdded: '2024-06-01T00:00:00Z' }), file('b', { dateAdded: '2023-06-01T00:00:00Z' }))).toBe('b');
    });

    it('keeps the same one whatever the order when nothing else tells them apart', () => {
        const a = file('a', { name: 'same.jpg', fullPath: '/x/same.jpg', path: '/x/' });
        const b = file('b', { name: 'same.jpg', fullPath: '/y/same.jpg', path: '/y/' });
        const c = file('c', { name: 'same.jpg', fullPath: '/y/same.jpg', path: '/y/' });
        expect(original(a, b, c)).toBe('a');
        expect(original(c, b, a)).toBe('a');
        expect(original(c, b)).toBe('b');
        expect(original(b, c)).toBe('b');
    });

    it('copes with files that lack what it goes by', () => {
        expect(original({ id: 'a', checksum: 'aa' }, { id: 'b', checksum: 'aa' })).toBe('a');
    });
});

describe('findDuplicates', () => {
    it('finds all but the original of each group of files with the same content', () => {
        const items = [
            file('a'), file('b', { views: 3 }), file('c'),
            file('d', { checksum: 'bb' }), file('e', { checksum: 'bb', name: 'e (1).jpg' }),
            file('f', { checksum: 'cc' }),
        ];
        expect([...findDuplicates(items)].sort()).toEqual(['a', 'c', 'e']);
    });

    it('always leaves one of a group, even of three that are told apart by nothing', () => {
        const items = ['a', 'b', 'c'].map(id => file(id, { name: 'same.jpg', fullPath: '/photos/same.jpg' }));
        expect([...findDuplicates(items)].sort()).toEqual(['b', 'c']);
    });

    it('finds none among the files without a checksum or with one of their own', () => {
        expect(findDuplicates([file('a', { checksum: null }), file('b', { checksum: null }), file('c', { checksum: 'cc' })]).size).toBe(0);
        expect(findDuplicates(null).size).toBe(0);
    });
});

describe('findHeirs', () => {
    const file = (id, checksum, extra = {}) => ({ id, checksum, name: `${id}.jpg`, fullPath: `/photos/${id}.jpg`, ...extra });
    const star = { flags: ['Favorite'] };
    const heirs = (items, ...deleting) => findHeirs(items, new Set(deleting)).map(({ heir, favorites }) => [heir.id, favorites]);

    it('has the one that stays take over the favorite that is deleted', () => {
        expect(heirs([file('a', 'x', star), file('b', 'x')], 'a')).toEqual([['b', ['a']]]);
    });

    it('needs no one when a favorite of the group stays', () => {
        expect(heirs([file('a', 'x', star), file('b', 'x', star), file('c', 'x')], 'a')).toEqual([]);
    });

    it('needs no one when no favorite is deleted', () => {
        expect(heirs([file('a', 'x', star), file('b', 'x')], 'b')).toEqual([]);
        expect(heirs([file('a', 'x'), file('b', 'x')], 'a')).toEqual([]);
    });

    it('has no one when the whole group is deleted', () => {
        expect(heirs([file('a', 'x', star), file('b', 'x')], 'a', 'b')).toEqual([]);
    });

    it('picks the one that would be kept of those staying, once for all the favorites deleted', () => {
        const items = [file('a', 'x', star), file('b', 'x', star), file('c', 'x', { views: 1 }), file('d', 'x', { views: 9 })];
        expect(heirs(items, 'a', 'b')).toEqual([['d', ['a', 'b']]]);
    });

    it('goes group by group and leaves the files of no group alone', () => {
        const items = [file('a', 'x', star), file('b', 'x'), file('c', 'y', star), file('d', 'y'), file('e', undefined, star), file('f', 'z', star)];
        expect(heirs(items, 'a', 'c', 'e', 'f')).toEqual([['b', ['a']], ['d', ['c']]]);
    });

    it('goes by what is given to tell the groups and the one to keep by', () => {
        const items = [{ id: 'small', group: 'g', width: 10, height: 10, ...star }, { id: 'mid', group: 'g', width: 20, height: 20 }, { id: 'large', group: 'g', width: 30, height: 30 }];
        const pixels = (a, b) => (b.width * b.height) - (a.width * a.height);
        expect(findHeirs(items, new Set(['small']), (item) => item.group, (group) => pickOriginal(group, pixels))[0].heir.id).toBe('large');
    });
});
