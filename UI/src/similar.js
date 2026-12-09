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

// how alike two files have to look to be taken for the same one, as the number of bits their
// fingerprints may differ in, of the photos and of the videos. The normal one is that of the server,
// the strict one leaves out the copies that came out a little different and the loose one finds
// more of them at the price of taking more different files for the same one.
export const SENSITIVITIES = {
    strict: { label: "Strict", photos: 1, videos: 3 },
    normal: { label: "Normal", photos: 3, videos: 6 },
    loose: { label: "Loose", photos: 6, videos: 10 },
};

export const SENSITIVITY = "normal";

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

/**
 * Compare two files of the groups of those that look alike for listing them, group by group and
 * the largest of each group first, as that's most likely the one the others were made from.
 */
export function compareSimilar(a, b) {
    return (a.group ?? '').localeCompare(b.group ?? '')
        || (((b.width ?? 0) * (b.height ?? 0)) - ((a.width ?? 0) * (a.height ?? 0)))
        || ((b.size ?? 0) - (a.size ?? 0))
        || (a.name ?? '').localeCompare(b.name ?? '')
        || (a.fullPath ?? '').localeCompare(b.fullPath ?? '');
}

/**
 * Compare two photos or videos that look alike by how well each makes the one to keep. The one
 * before the other is the one of more pixels, then the larger file, as the others were most likely made from
 * it, and after that the one that would be kept of two files of the same content.
 */
export function compareKeepers(a, b) {
    return (((b.width ?? 0) * (b.height ?? 0)) - ((a.width ?? 0) * (a.height ?? 0)))
        || ((b.size ?? 0) - (a.size ?? 0))
        || compareOriginals(a, b);
}

/**
 * Find the photos and the videos that look like another one and aren't the one of them to keep.
 * @param {Array} items The files, each with the group it's in.
 * @returns {Set} The ids of all but the one to keep of each group.
 */
export function findSimilarCopies(items) {
    return findDuplicates(items, (item) => item.group, compareKeepers);
}
