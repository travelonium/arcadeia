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

// whether a name ends in an index like "photo (1).jpg", "video ( 2 ).mp4" or "file(3).png", the
// way a copy is named when a file of its name is there already
const hasIndex = (name) => /\s*\(\s*\d+\s*\)(\.\w+)?$/.test(name ?? '');

// how deep a file is in the folders
const depth = (item) => (item.path ?? '').split('/').filter(Boolean).length;

const added = (item) => (item.dateAdded ? new Date(item.dateAdded).getTime() : 0) || 0;

export const favorite = (item) => (item.flags ?? []).includes('Favorite');

/**
 * Compare two files of the same content by how well each makes the one to keep. The one before the
 * other is, in this order, the favorite, the one viewed more, the one whose name isn't that of a
 * copy, the one in fewer folders, the one added earlier, and then by the name, the path and the id,
 * so that it's the same one of a group that's picked every time.
 */
export function compareOriginals(a, b) {
    return (favorite(b) - favorite(a))
        || ((b.views ?? 0) - (a.views ?? 0))
        || (hasIndex(a.name) - hasIndex(b.name))
        || (depth(a) - depth(b))
        || (added(a) - added(b))
        || (a.name ?? '').localeCompare(b.name ?? '')
        || (a.fullPath ?? '').localeCompare(b.fullPath ?? '')
        || String(a.id ?? '').localeCompare(String(b.id ?? ''));
}

/**
 * Pick the file to keep among the files of the same content.
 * @param {(a, b) => number} compare What puts the one to keep before the others.
 */
export function pickOriginal(group, compare = compareOriginals) {
    return group.slice().sort(compare)[0];
}

/**
 * Find the files that have the content of another one and aren't the one of it to keep.
 * @param {Array} items The files, each with its checksum.
 * @param {(item) => string} key What the files of a group have in common, their checksum unless given.
 * @param {(a, b) => number} compare What puts the one to keep of a group before the others.
 * @returns {Set} The ids of all but the original of each group of files with the same checksum.
 */
export function findDuplicates(items, key = (item) => item.checksum, compare = compareOriginals) {
    const groups = new Map();
    (items ?? []).forEach((item) => {
        const value = key(item);
        if (!value) return;
        if (!groups.has(value)) groups.set(value, []);
        groups.get(value).push(item);
    });
    const duplicates = new Set();
    groups.forEach((group) => {
        if (group.length < 2) return;
        const original = pickOriginal(group, compare);
        group.forEach((item) => {
            if (item !== original) duplicates.add(item.id);
        });
    });
    return duplicates;
}

/**
 * Find the files that are to become a favorite for one that's being deleted. A group whose
 * favorites are all being deleted while some of its files stay would be left without one, so the
 * one of those staying that would be kept of them takes it over.
 * @param {Array} items The files, each with what tells its group and its flags.
 * @param {Set} deleting The ids of the files that are being deleted.
 * @param {(item) => string} key What the files of a group have in common, their checksum unless given.
 * @param {(a, b) => number} compare What puts the one to keep of a group before the others.
 * @returns {Array} The file to become a favorite and the ids of the favorites it's for, of each such group.
 */
export function findHeirs(items, deleting, key = (item) => item.checksum, compare = compareOriginals) {
    const groups = new Map();
    (items ?? []).forEach((item) => {
        const value = key(item);
        if (!value) return;
        if (!groups.has(value)) groups.set(value, []);
        groups.get(value).push(item);
    });
    const heirs = [];
    groups.forEach((group) => {
        const staying = group.filter((item) => !deleting.has(item.id));
        const favorites = group.filter((item) => deleting.has(item.id) && favorite(item));
        // nothing to take over, no one to take it over, or one of those staying is a favorite as it is
        if (!favorites.length || !staying.length || staying.some(favorite)) return;
        heirs.push({ heir: pickOriginal(staying, compare), favorites: favorites.map((item) => item.id) });
    });
    return heirs;
}
