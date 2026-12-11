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
import { distance, groupSimilar, compareSimilar, compareKeepers, sortSimilar, pickKeeper, findBlurred, findSimilarCopies, durationMargin, MARGIN, TOLERANCE, VIDEO_TOLERANCE, SENSITIVITIES, SENSITIVITY, sensitivityLevel, tolerances } from './similar';

const photo = (id, fingerprint, extra = {}) => ({ id, fingerprint, name: `${id}.jpg`, ...extra });

// a fingerprint with the given bits of another one flipped, counted from the last
function flip(fingerprint, ...positions) {
    let value = BigInt('0x' + fingerprint);
    positions.forEach(position => { value ^= 1n << BigInt(position); });
    return value.toString(16).padStart(16, '0');
}

const A = 'ef7f1f43c1f1f0f0';
const B = '800080808dccc8e0';

describe('distance', () => {
    it('counts the bits that differ, as the server does', () => {
        expect(distance(A, A)).toBe(0);
        expect(distance(A, 'ef7f1f43c1f1f0f1')).toBe(1);
        expect(distance('0000000000000000', 'ffffffffffffffff')).toBe(64);
        expect(distance(A, flip(A, 0, 31, 32, 63))).toBe(4);
    });

    it('is null of what is no fingerprint', () => {
        expect(distance(null, A)).toBeNull();
        expect(distance('none', A)).toBeNull();
        expect(distance('ef7f', A)).toBeNull();
    });
});

describe('groupSimilar', () => {
    const groups = (items) => Object.fromEntries(groupSimilar(items));

    it('groups the photos whose fingerprints are within the tolerance', () => {
        const result = groups([photo('a', A), photo('b', flip(A, 3)), photo('c', flip(A, 3, 40, 62)), photo('d', B)]);
        expect(Object.keys(result).sort()).toEqual(['a', 'b', 'c']);
        expect(new Set(Object.values(result).map(entry => entry.group)).size).toBe(1);
        expect(result.a.size).toBe(3);
    });

    it('leaves out the photos that look like no other', () => {
        expect(groups([photo('a', A), photo('b', B)])).toEqual({});
        expect(groups([photo('a', A), photo('b', flip(A, 1, 20, 40, 60))])).toEqual({});
    });

    it('groups the photos of the very same fingerprint', () => {
        expect(groups([photo('a', A), photo('b', A)])).toEqual({ a: { group: A, size: 2 }, b: { group: A, size: 2 } });
    });

    it('finds the ones within the tolerance wherever the bits differ', () => {
        // every way of flipping as many bits as the tolerance leaves a quarter untouched
        for (let first = 0; first < 64; first += 7) {
            for (let second = first + 1; second < 64; second += 11) {
                for (let third = second + 1; third < 64; third += 13) {
                    expect(groupSimilar([photo('a', A), photo('b', flip(A, first, second, third))]).size).toBe(2);
                }
            }
        }
        expect(TOLERANCE).toBe(3);
    });

    it('puts a photo in the group of any it looks like', () => {
        const middle = flip(A, 0, 1, 2);
        const far = flip(middle, 30, 31, 33);
        expect(distance(A, far)).toBe(6);
        expect(groups([photo('a', A), photo('b', middle), photo('c', far)]).c.size).toBe(3);
    });

    it('names a group the same however its photos come', () => {
        const items = [photo('a', A), photo('b', flip(A, 3)), photo('c', flip(A, 63))];
        expect(groups(items).a.group).toBe(groups(items.slice().reverse()).a.group);
    });

    it('ignores the files without a fingerprint to go by', () => {
        expect(groups([photo('a', null), photo('b', 'none'), photo('c', undefined), photo('d', 'none')])).toEqual({});
        expect(groups(null)).toEqual({});
    });

    it('copes with many photos sharing a quarter', () => {
        const items = Array.from({ length: 3000 }, (_, index) => photo(String(index), '0000' + (index * 2654435761 % 4294967296).toString(16).padStart(8, '0') + 'ffff'));
        const started = Date.now();
        groupSimilar(items);
        expect(Date.now() - started).toBeLessThan(2000);
    });
});

describe('groupSimilar of videos', () => {
    const groups = (items) => Object.fromEntries(groupSimilar(items));
    const video = (id, fingerprint, duration) => ({ id, fingerprint, type: 'Video', duration });

    it('groups the videos of about the same length within the tolerance of the videos', () => {
        const result = groups([video('a', A, 600), video('b', flip(A, 0, 10, 20, 30, 40, 50), 600.4), video('c', flip(A, 1, 11, 21, 31, 41, 51, 61), 600), video('d', B, 600)]);
        expect(Object.keys(result).sort()).toEqual(['a', 'b']);
        expect(result.a.size).toBe(2);
        expect(VIDEO_TOLERANCE).toBe(6);
    });

    it('finds them wherever the bits differ, as no quarter has to be the same', () => {
        expect(Object.keys(groups([video('a', A, 60), video('b', flip(A, 3, 12, 21, 35, 44, 58), 60)])).sort()).toEqual(['a', 'b']);
    });

    it('never takes videos of different lengths for the same one', () => {
        expect(groups([video('a', A, 600), video('b', A, 607)])).toEqual({});
        expect(groups([video('a', A, 30), video('b', A, 31.5)])).toEqual({});
    });

    it('allows a hundredth of the length of the long ones', () => {
        expect(Object.keys(groups([video('a', A, 7200), video('b', A, 7250)])).sort()).toEqual(['a', 'b']);
        expect(groups([video('a', A, 7200), video('b', A, 7300)])).toEqual({});
        expect(durationMargin(30)).toBe(1);
        expect(durationMargin(7200)).toBe(72);
    });

    it('never takes a photo for a video, even of the same fingerprint', () => {
        expect(groups([photo('a', A), video('b', A, 60)])).toEqual({});
    });

    it('keeps the photos and the videos of the same fingerprint in groups of their own', () => {
        const result = groups([photo('a', A), photo('b', A), video('c', A, 60), video('d', A, 60)]);
        expect(result.a.group).toBe(result.b.group);
        expect(result.c.group).toBe(result.d.group);
        expect(result.a.group).not.toBe(result.c.group);
        expect(result.a.size).toBe(2);
        expect(result.c.size).toBe(2);
    });

    it('holds the photos to their own tolerance', () => {
        expect(groups([photo('a', A), photo('b', flip(A, 0, 20, 40, 60))])).toEqual({});
    });

    it('copes with many videos of the same length', () => {
        const videos = Array.from({ length: 2000 }, (_, index) => video(`v${index}`, index.toString(16).padStart(4, '0').repeat(4), 60));
        expect(groupSimilar([...videos, video('x', videos[7].fingerprint, 60)]).get('x').size).toBeGreaterThan(1);
    });
});

describe('the sensitivities', () => {
    const groups = (items, level) => Object.fromEntries(groupSimilar(items, tolerances(level).photos, tolerances(level).videos));
    const video = (id, fingerprint) => ({ id, fingerprint, type: 'Video', duration: 60 });
    // the levels that took the place of the strict, the normal and the loose one there were
    const STRICT = 2, NORMAL = 4, LOOSE = 7;

    it('has the tolerances of the server as the default one', () => {
        expect(SENSITIVITY).toBe(NORMAL);
        expect(tolerances(SENSITIVITY)).toEqual({ photos: TOLERANCE, videos: VIDEO_TOLERANCE });
    });

    it('keeps the tolerances of the three there were', () => {
        expect(tolerances(STRICT)).toEqual({ photos: 1, videos: 3 });
        expect(tolerances(LOOSE)).toEqual({ photos: 6, videos: 10 });
    });

    it('takes more with every level, of the photos and of the videos', () => {
        SENSITIVITIES.slice(1).forEach((level, index) => {
            expect(level.photos).toBeGreaterThan(SENSITIVITIES[index].photos);
            expect(level.videos).toBeGreaterThan(SENSITIVITIES[index].videos);
        });
    });

    it('goes from the same fingerprint to no more bits than a byte is left as it is by', () => {
        expect(SENSITIVITIES[0].photos).toBe(0);
        expect(SENSITIVITIES[SENSITIVITIES.length - 1].photos).toBe(7);
    });

    it('takes the nearest level for a number and the default one for anything else', () => {
        expect(sensitivityLevel(1)).toBe(1);
        expect(sensitivityLevel(SENSITIVITIES.length)).toBe(SENSITIVITIES.length);
        expect(sensitivityLevel(0)).toBe(1);
        expect(sensitivityLevel(99)).toBe(SENSITIVITIES.length);
        expect(sensitivityLevel(2.6)).toBe(3);
        [undefined, null, 'loose', '3', NaN, Infinity].forEach(value => expect(sensitivityLevel(value)).toBe(SENSITIVITY));
        expect(tolerances('strict')).toBe(tolerances(SENSITIVITY));
    });

    it('takes fewer files for the same one when stricter and more when looser', () => {
        const photos = [photo('a', A), photo('b', flip(A, 5)), photo('c', flip(A, 0, 20, 40)), photo('d', flip(A, 1, 11, 21, 31, 41, 51))];
        expect(Object.keys(groups(photos, 1))).toEqual([]);
        expect(Object.keys(groups(photos, STRICT)).sort()).toEqual(['a', 'b']);
        expect(Object.keys(groups(photos, NORMAL - 1)).sort()).toEqual(['a', 'b']);
        expect(Object.keys(groups(photos, NORMAL)).sort()).toEqual(['a', 'b', 'c']);
        expect(Object.keys(groups(photos, LOOSE - 1)).sort()).toEqual(['a', 'b', 'c']);
        expect(Object.keys(groups(photos, LOOSE)).sort()).toEqual(['a', 'b', 'c', 'd']);
    });

    it('does the same of the videos', () => {
        const videos = [video('a', A), video('b', flip(A, 0, 20, 40)), video('c', flip(A, 1, 11, 21, 31, 41, 51)), video('d', flip(A, 2, 8, 14, 22, 28, 34, 42, 48, 54, 62))];
        expect(Object.keys(groups(videos, 1))).toEqual([]);
        expect(Object.keys(groups(videos, STRICT)).sort()).toEqual(['a', 'b']);
        expect(Object.keys(groups(videos, NORMAL)).sort()).toEqual(['a', 'b', 'c']);
        expect(Object.keys(groups(videos, LOOSE - 1)).sort()).toEqual(['a', 'b', 'c']);
        expect(Object.keys(groups(videos, LOOSE)).sort()).toEqual(['a', 'b', 'c', 'd']);
    });

    it('finds the photos within the loosest tolerance wherever the bits differ', () => {
        const loosest = SENSITIVITIES.length;
        // one bit in each of seven of the eight bytes
        for (let shift = 0; shift < 8; shift++) {
            const positions = [0, 1, 2, 3, 4, 5, 6].map(index => ((index + shift) % 8) * 8 + index);
            expect(Object.keys(groups([photo('a', A), photo('b', flip(A, ...positions))], loosest)).sort()).toEqual(['a', 'b']);
        }
        expect(Object.keys(groups([photo('a', A), photo('b', flip(A, 0, 9, 18, 27, 36, 45, 54, 63))], loosest))).toEqual([]);
    });

    it('finds the photos within a tolerance of six bits wherever the bits differ', () => {
        // one bit in each of six of the eight bytes, and in each of the four quarters
        for (let shift = 0; shift < 8; shift++) {
            const positions = [0, 1, 2, 3, 4, 5].map(index => ((index + shift) % 8) * 8 + index);
            expect(groupSimilar([photo('a', A), photo('b', flip(A, ...positions))], 6).size).toBe(2);
        }
        expect(groupSimilar([photo('a', A), photo('b', flip(A, 0, 9, 18, 27, 36, 45, 54))], 6).size).toBe(0);
    });

    it('compares all of the photos beyond the tolerance a byte is left as it is by', () => {
        expect(groupSimilar([photo('a', A), photo('b', flip(A, 0, 8, 16, 24, 32, 40, 48, 56))], 8).size).toBe(2);
    });
});

describe('compareSimilar', () => {
    it('lists the photos group by group, the largest of each first', () => {
        const items = [
            { id: 'small', group: 'aa', width: 200, height: 150, name: 'small.jpg' },
            { id: 'other', group: 'bb', width: 4000, height: 3000, name: 'other.jpg' },
            { id: 'large', group: 'aa', width: 1600, height: 1200, name: 'large.jpg' },
        ];
        expect(items.sort(compareSimilar).map(item => item.id)).toEqual(['large', 'small', 'other']);
    });
});

describe('findSimilarCopies', () => {
    const item = (id, extra = {}) => ({ id, name: `${id}.jpg`, path: '/photos/', fullPath: `/photos/${id}.jpg`, group: 'aa', width: 800, height: 600, size: 1000, flags: [], views: 0, ...extra });
    const copies = (...items) => [...findSimilarCopies(items)].sort();

    it('keeps the one of more pixels, even over a favorite', () => {
        expect(copies(item('small', { flags: ['Favorite'], views: 9 }), item('large', { width: 1600, height: 1200 }))).toEqual(['small']);
    });

    it('keeps the larger file of those of the same pixels', () => {
        expect(copies(item('compressed', { size: 500 }), item('fine', { size: 4000 }))).toEqual(['compressed']);
    });

    it('goes by what is kept of the duplicates after that', () => {
        expect(copies(item('a'), item('b', { flags: ['Favorite'] }))).toEqual(['a']);
        expect(copies(item('a', { name: 'a (1).jpg' }), item('b'))).toEqual(['a']);
    });

    it('keeps one of each group and none of the photos that are in no group', () => {
        const items = [
            item('a'), item('b', { width: 4000, height: 3000 }), item('c'),
            item('d', { group: 'bb' }), item('e', { group: 'bb', size: 9000 }),
            item('f', { group: undefined }),
        ];
        expect(copies(...items)).toEqual(['a', 'c', 'd']);
    });

    it('lists the one to keep first', () => {
        const items = [item('small'), item('large', { width: 1600, height: 1200 }), item('middle', { size: 2000 })];
        expect(items.slice().sort(compareKeepers).map(entry => entry.id)).toEqual(['large', 'middle', 'small']);
        expect(items.slice().sort(compareSimilar)[0].id).toBe('large');
    });
});

describe('the sharpness of the photos that look alike', () => {
    const item = (id, extra = {}) => ({ id, name: `${id}.jpg`, path: '/photos/', fullPath: `/photos/${id}.jpg`, group: 'aa', width: 800, height: 600, size: 1000, flags: [], views: 0, ...extra });
    const copies = (...items) => [...findSimilarCopies(items)].sort();
    const blurred = (...items) => [...findBlurred(items)].sort();

    it('keeps the sharper one of those of the same pixels, even when it is the smaller file', () => {
        expect(copies(item('blurred', { sharpness: 60, size: 4000 }), item('crisp', { sharpness: 100 }))).toEqual(['blurred']);
        expect(copies(item('crisp', { sharpness: 100 }), item('blurred', { sharpness: 60, flags: ['Favorite'] }))).toEqual(['blurred']);
    });

    it('keeps the larger file of those that are about as sharp', () => {
        const least = 100 * (1 - MARGIN);
        expect(copies(item('fine', { sharpness: least, size: 4000 }), item('compressed', { sharpness: 100 }))).toEqual(['compressed']);
        expect(copies(item('fine', { sharpness: least - 1, size: 4000 }), item('compressed', { sharpness: 100 }))).toEqual(['fine']);
    });

    it('keeps the one of more pixels however sharp the smaller ones are', () => {
        expect(copies(item('small', { sharpness: 500 }), item('large', { width: 1600, height: 1200, sharpness: 50 }))).toEqual(['small']);
    });

    it('leaves it out when it is not known of one of those of the most pixels', () => {
        expect(copies(item('unmeasured', { size: 4000 }), item('crisp', { sharpness: 100 }), item('blurred', { sharpness: 60 }))).toEqual(['blurred', 'crisp']);
        expect(copies(item('none', { sharpness: 0, size: 4000 }), item('crisp', { sharpness: 100 }))).toEqual(['crisp']);
        // but not when it's only one of fewer pixels that hasn't got it
        expect(copies(item('small', { width: 80, height: 60 }), item('blurred', { sharpness: 60, size: 4000 }), item('crisp', { sharpness: 100 }))).toEqual(['blurred', 'small']);
    });

    it('goes by the sharpest of the group and not by the files one against the other', () => {
        // each is within the margin of the next one but only the first two are of the sharpest
        const items = [item('a', { sharpness: 100 }), item('b', { sharpness: 90, size: 2000 }), item('c', { sharpness: 80, size: 3000 }), item('d', { sharpness: 70, size: 4000 })];
        expect(pickKeeper(items).id).toBe('b');
        expect(pickKeeper(items.slice().reverse()).id).toBe('b');
        expect(blurred(...items)).toEqual(['c', 'd']);
    });

    it('tells the less sharp ones of those of the most pixels, group by group', () => {
        const items = [
            item('crisp', { sharpness: 100 }), item('soft', { sharpness: 95 }), item('blurred', { sharpness: 60 }),
            item('small', { width: 80, height: 60, sharpness: 5 }),
            item('other', { group: 'bb', sharpness: 20 }), item('another', { group: 'bb', sharpness: 21 }),
            item('alone', { group: undefined, sharpness: 1 }),
        ];
        expect(blurred(...items)).toEqual(['blurred']);
        expect(blurred(item('a', { sharpness: 100 }), item('b'))).toEqual([]);
        expect(findBlurred(null).size).toBe(0);
    });

    it('lists the one to keep first and the sharper one before the others after it', () => {
        const items = [
            item('blurred', { sharpness: 60, size: 9000 }), item('crisp', { sharpness: 100 }), item('fine', { sharpness: 95, size: 4000 }),
            item('small', { width: 80, height: 60 }),
            item('other', { group: 'bb' }), item('kept', { group: 'bb', size: 5000 }),
        ];
        expect(sortSimilar(items).map(entry => entry.id)).toEqual(['fine', 'crisp', 'blurred', 'small', 'kept', 'other']);
        expect(sortSimilar(items)[0]).toBe(pickKeeper(items.filter(entry => entry.group === 'aa')));
        expect(sortSimilar(null)).toEqual([]);
    });
});
