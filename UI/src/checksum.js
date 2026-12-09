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

import { querify } from './utils';

// how much of a file is read and hashed at a time, so that one of any size takes the same memory
const CHUNK_SIZE = 4 * 1024 * 1024;

/**
 * Calculate the checksum of a file the way the server does, which is the 64-bit XXH3 hash of its
 * content with no seed as 16 lowercase hexadecimal digits. The two are tested to agree on the same
 * content here and in MediaFileChecksumTests.cs.
 * @param {Blob} blob The file or any other content.
 * @param {(progress: number) => void} onProgress Called with how far it is, between 0 and 1.
 */
export async function checksum(blob, onProgress = undefined) {
    // only loaded once there's a file to look up
    const { createXXHash3 } = await import('hash-wasm');
    const hasher = await createXXHash3();
    hasher.init();
    for (let offset = 0; offset < blob.size; offset += CHUNK_SIZE) {
        const chunk = await blob.slice(offset, offset + CHUNK_SIZE).arrayBuffer();
        hasher.update(new Uint8Array(chunk));
        onProgress?.(Math.min((offset + CHUNK_SIZE) / blob.size, 1));
    }
    return hasher.digest('hex');
}

/**
 * Find a file of the library with the very content of one about to be uploaded, if there's any. The
 * content is only read when the library has a file of the same size, which it rarely does.
 * @param {File} file The file about to be uploaded.
 * @param {string} solrUrl The address of the index.
 * @param {(progress: number) => void} onProgress Called with how far the reading of the file is.
 * @returns The name, the path and the fullPath of the file found, or null.
 */
export async function findExisting(file, solrUrl, onProgress = undefined) {
    if (!solrUrl || !file?.size) return null;
    const input = {
        q: "*:*",
        fq: [`size:${file.size}`, "checksum:[* TO *]", "-flags:Deleted"],
        fl: "id,name,path,fullPath,checksum",
        rows: 1000,
        wt: "json",
    };
    const response = await fetch(`${solrUrl}/select?` + querify(input).toString(), {
        credentials: 'include',
        headers: {
            'Accept': 'application/json',
        },
    });
    if (!response.ok) throw new Error("Error querying the Solr index!");
    const candidates = (await response.json())?.response?.docs ?? [];
    if (!candidates.length) return null;
    const value = await checksum(file, onProgress);
    const { name, path, fullPath } = candidates.find(candidate => candidate.checksum === value) ?? {};
    return fullPath ? { name, path, fullPath } : null;
}
