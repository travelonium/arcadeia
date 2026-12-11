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

import { compareOriginals, findDuplicates } from './duplicates';

// how much less sharp than the sharpest one of its group a photo may be and still be as good a one
// to keep, as up to an eighth of the sharpness of a photo comes and goes with how it's compressed,
// while a photo blurred by as little as half a pixel has lost a third of it, see MediaSharpness.cs
export const MARGIN = 0.15;

// the number of bits two fingerprints may differ in and still be taken for the same photo, which
// is the tolerance of the server, see MediaFingerprint.cs
export const TOLERANCE = 3;

// the number of bits set in a 32-bit number
function bits(value) {
    value = value - ((value >>> 1) & 0x55555555);
    value = (value & 0x33333333) + ((value >>> 2) & 0x33333333);
    return (((value + (value >>> 4)) & 0x0f0f0f0f) * 0x01010101) >>> 24;
}

const valid = (fingerprint) => (typeof fingerprint === 'string') && /^[0-9a-f]{16}$/.test(fingerprint);

/**
 * The number of bits two fingerprints differ in, or null when either isn't one.
 */
export function distance(left, right) {
    if (!valid(left) || !valid(right)) return null;
    return bits((parseInt(left.slice(0, 8), 16) ^ parseInt(right.slice(0, 8), 16)) >>> 0)
         + bits((parseInt(left.slice(8), 16) ^ parseInt(right.slice(8), 16)) >>> 0);
}

// how alike two files have to look to be taken for the same one, level by level from the strictest
// to the loosest, as the number of bits their fingerprints may differ in, of the photos and of the
// videos. A stricter level leaves out the copies that came out a little different and a looser one
// finds more of them at the price of taking more different files for the same one. The photos take
// a bit more with each level, up to the 7 bits beyond which all of them would have to be compared
// with each other, see groupSimilar, and the videos about one and a half.
export const SENSITIVITIES = [
    { photos: 0, videos: 1 },
    { photos: 1, videos: 3 },
    { photos: 2, videos: 4 },
    { photos: 3, videos: 6 },
    { photos: 4, videos: 7 },
    { photos: 5, videos: 9 },
    { photos: 6, videos: 10 },
    { photos: 7, videos: 12 },
];

// the level files are grouped at unless another one is set, which is the one of the tolerances of
// the server, counted from 1 as the levels are
export const SENSITIVITY = 4;

/**
 * The level that's meant by a value, which is the default one for anything that isn't a number and
 * the nearest one there is for a number that isn't one of them.
 */
export function sensitivityLevel(value) {
    if ((typeof value !== 'number') || !Number.isFinite(value)) return SENSITIVITY;
    return Math.min(Math.max(Math.round(value), 1), SENSITIVITIES.length);
}

/**
 * The number of bits the fingerprints of two photos and of two videos may differ in at a level.
 */
export const tolerances = (level) => SENSITIVITIES[sensitivityLevel(level) - 1];

// the number of bits the fingerprints of two videos may differ in, which is more than of the photos
// as the frames of a copy aren't taken at exactly the same moments, see MediaFingerprint.cs
export const VIDEO_TOLERANCE = 6;

/**
 * How far apart the lengths of two videos may be, in seconds, for one to be a copy of the other,
 * which is a second or a hundredth of the shorter one, as a copy may be cut at another frame.
 */
export const durationMargin = (duration) => Math.max(1, duration / 100);

const isVideo = (item) => (item.type === 'Video') || (item.duration > 0);

/**
 * Group the photos and the videos that look alike by their fingerprints. A photo is only compared
 * with the photos and a video with the videos of about its length.
 *
 * Two fingerprints within the tolerance of the photos have at least one of their four quarters in
 * common, as that few bits can't change all four, so only the photos sharing a quarter are
 * compared. It's one of their eight bytes for a tolerance of up to 7 bits, which more photos have
 * in common, and all of the photos are compared beyond that. The videos are put in the order of their lengths instead, and each is compared with
 * the ones that are no more than the margin longer.
 *
 * A file is in the group of any file it looks like, which may put two in a group that are each
 * like a third one more than like each other.
 * @param {Array} items The files, each with its id, its fingerprint, and its type and duration.
 * @returns {Map} The group and the size of it by the id of every file that's in one of two or more.
 */
export function groupSimilar(items, tolerance = TOLERANCE, videoTolerance = VIDEO_TOLERANCE) {
    const files = (items ?? []).filter(item => valid(item.fingerprint));
    const high = new Uint32Array(files.length);
    const low = new Uint32Array(files.length);
    const parent = new Uint32Array(files.length);
    const buckets = new Map();
    const videos = [];
    // the parts of a fingerprint of which one is left as it is by as many bits as the tolerance
    const bands = (tolerance <= 3) ? 4 : ((tolerance <= 7) ? 8 : 1);
    const width = 16 / bands;
    files.forEach((file, index) => {
        high[index] = parseInt(file.fingerprint.slice(0, 8), 16);
        low[index] = parseInt(file.fingerprint.slice(8), 16);
        parent[index] = index;
        if (isVideo(file)) {
            videos.push(index);
            return;
        }
        for (let band = 0; band < bands; band++) {
            const key = (bands > 1) ? (band + file.fingerprint.slice(band * width, (band + 1) * width)) : "";
            if (!buckets.has(key)) buckets.set(key, []);
            buckets.get(key).push(index);
        }
    });
    const find = (index) => {
        while (parent[index] !== index) {
            parent[index] = parent[parent[index]];
            index = parent[index];
        }
        return index;
    };
    const join = (a, b, within) => {
        if (bits((high[a] ^ high[b]) >>> 0) + bits((low[a] ^ low[b]) >>> 0) > within) return;
        const rootA = find(a), rootB = find(b);
        if (rootA !== rootB) parent[rootB] = rootA;
    };
    buckets.forEach((bucket) => {
        for (let i = 0; i < bucket.length; i++) {
            for (let j = i + 1; j < bucket.length; j++) join(bucket[i], bucket[j], tolerance);
        }
    });
    const duration = (index) => files[index].duration ?? 0;
    videos.sort((a, b) => duration(a) - duration(b));
    for (let i = 0; i < videos.length; i++) {
        const limit = duration(videos[i]) + durationMargin(duration(videos[i]));
        for (let j = i + 1; (j < videos.length) && (duration(videos[j]) <= limit); j++) join(videos[i], videos[j], videoTolerance);
    }
    // each group goes by the smallest of its fingerprints, so it's the same however the files
    // come, and by another name for the videos as a photo may have the fingerprint of a video
    const groups = new Map();
    files.forEach((file, index) => {
        const root = find(index);
        const key = (isVideo(file) ? 'v' : '') + file.fingerprint;
        const group = groups.get(root) ?? { key, size: 0 };
        if (key < group.key) group.key = key;
        group.size++;
        groups.set(root, group);
    });
    const result = new Map();
    files.forEach((file, index) => {
        const group = groups.get(find(index));
        if (group.size > 1) result.set(file.id, { group: group.key, size: group.size });
    });
    return result;
}

const pixels = (item) => (item.width ?? 0) * (item.height ?? 0);

// how sharp a photo is, or nothing when it hasn't been measured or there's none to be had of it
const sharpness = (item) => (item.sharpness > 0) ? item.sharpness : null;

/**
 * Compare two files of the groups of those that look alike for listing them, group by group and
 * the largest of each group first, as that's most likely the one the others were made from, and
 * the sharper one first of those of the same pixels.
 */
export function compareSimilar(a, b) {
    return (a.group ?? '').localeCompare(b.group ?? '')
        || (pixels(b) - pixels(a))
        || ((sharpness(b) ?? 0) - (sharpness(a) ?? 0))
        || ((b.size ?? 0) - (a.size ?? 0))
        || (a.name ?? '').localeCompare(b.name ?? '')
        || (a.fullPath ?? '').localeCompare(b.fullPath ?? '');
}

/**
 * Compare two photos or videos that look alike and are as sharp as each other by how well each
 * makes the one to keep. The one before the other is the one of more pixels, then the larger file,
 * as the others were most likely made from it, and after that the one that would be kept of two
 * files of the same content.
 */
export function compareKeepers(a, b) {
    return (pixels(b) - pixels(a))
        || ((b.size ?? 0) - (a.size ?? 0))
        || compareOriginals(a, b);
}

// the files of a group that have the most pixels and, of those, the ones that are about as sharp
// as the sharpest and the ones that are clearly less so. None is taken for less sharp unless the
// sharpness of all of them is known, which it isn't of the videos nor of the photos indexed
// before it was measured.
function contenders(group) {
    const most = Math.max(...group.map(pixels));
    const largest = group.filter(item => pixels(item) === most);
    if (!largest.every(item => sharpness(item) !== null)) return { sharp: largest, blurred: [] };
    const least = Math.max(...largest.map(sharpness)) * (1 - MARGIN);
    return { sharp: largest.filter(item => sharpness(item) >= least), blurred: largest.filter(item => sharpness(item) < least) };
}

/**
 * Pick the file to keep among the photos or the videos that look alike. It's one of those of the
 * most pixels, of which the ones clearly less sharp than the sharpest are left out, so a blurred
 * shot isn't kept over a crisp one of the same picture, and then the one that compareKeepers puts
 * first. It's picked of the group as a whole as "about as sharp" doesn't put the files in an order.
 */
export function pickKeeper(group) {
    return contenders(group).sharp.slice().sort(compareKeepers)[0];
}

function groupsOf(items) {
    const groups = new Map();
    (items ?? []).forEach((item) => {
        if (!item.group) return;
        if (!groups.has(item.group)) groups.set(item.group, []);
        groups.get(item.group).push(item);
    });
    return groups;
}

/**
 * Put the files that look alike in the order they're listed in, group by group with the one to
 * keep of each group first and the others as compareSimilar has them.
 */
export function sortSimilar(items) {
    const sorted = (items ?? []).slice().sort(compareSimilar);
    const keepers = new Set([...groupsOf(sorted).values()].map(pickKeeper));
    const first = (item) => keepers.has(item) ? 0 : 1;
    return sorted.sort((a, b) => (a.group ?? '').localeCompare(b.group ?? '') || (first(a) - first(b)));
}

/**
 * Find the photos that are clearly less sharp than another one of the same pixels that looks like
 * them, which are the ones that aren't kept for it.
 * @returns {Set} The ids of those photos.
 */
export function findBlurred(items) {
    const blurred = new Set();
    groupsOf(items).forEach((group) => contenders(group).blurred.forEach(item => blurred.add(item.id)));
    return blurred;
}

/**
 * Find the photos and the videos that look like another one and aren't the one of them to keep.
 * @param {Array} items The files, each with the group it's in.
 * @returns {Set} The ids of all but the one to keep of each group.
 */
export function findSimilarCopies(items) {
    return findDuplicates(items, (item) => item.group, pickKeeper);
}
