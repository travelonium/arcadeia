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

import { describe, it, expect, vi, afterEach } from 'vitest';
import { checksum, findExisting } from './checksum';

function large() {
    const content = new Uint8Array(3 * 1024 * 1024 + 17);
    for (let i = 0; i < content.length; i++) content[i] = (i * 31 + 7) & 255;
    return content;
}

// the same content is tested to yield the same checksums on the server, in MediaFileChecksumTests.cs
describe('checksum', () => {
    it('agrees with the server on nothing', async () => {
        expect(await checksum(new Blob([]))).toBe('2d06800538d394c2');
    });

    it('agrees with the server on a text', async () => {
        expect(await checksum(new Blob(['Arcadeia checksum contract']))).toBe('0e92c6a29bda5f97');
    });

    it('agrees with the server on content read in more than one piece', async () => {
        const content = new Uint8Array(9 * 1024 * 1024 + 17);
        content.set(large());
        expect(await checksum(new Blob([large()]))).toBe('d60b25da5ed5af00');
        // the pieces a file is read in make no difference to its checksum
        const { xxhash3 } = await import('hash-wasm');
        expect(await checksum(new Blob([content]))).toBe(await xxhash3(content));
    });

    it('reports how far it is', async () => {
        const onProgress = vi.fn();
        await checksum(new Blob([new Uint8Array(9 * 1024 * 1024)]), onProgress);
        expect(onProgress.mock.calls.map(([progress]) => Math.round(progress * 100))).toEqual([44, 89, 100]);
    });
});

describe('findExisting', () => {
    afterEach(() => { vi.unstubAllGlobals(); });

    const file = new Blob(['Arcadeia checksum contract']);

    function mockSolr(docs, ok = true) {
        const fetch = vi.fn().mockResolvedValue({ ok, json: () => Promise.resolve({ response: { docs } }) });
        vi.stubGlobal('fetch', fetch);
        return fetch;
    }

    it('asks the index for the files of the same size that are not deleted', async () => {
        const fetch = mockSolr([]);
        await findExisting(file, '/solr/Library');
        const params = new URL(fetch.mock.calls[0][0], 'http://localhost').searchParams;
        expect(params.getAll('fq')).toEqual([`size:${file.size}`, 'checksum:[* TO *]', '-flags:Deleted']);
    });

    it('does not read the file when none has its size', async () => {
        mockSolr([]);
        const slice = vi.spyOn(file, 'slice');
        expect(await findExisting(file, '/solr/Library')).toBeNull();
        expect(slice).not.toHaveBeenCalled();
        slice.mockRestore();
    });

    it('finds the file with the same content among those of the same size', async () => {
        mockSolr([
            { name: 'other.jpg', path: '/a/', fullPath: '/a/other.jpg', checksum: 'ffffffffffffffff' },
            { name: 'same.jpg', path: '/b/', fullPath: '/b/same.jpg', checksum: '0e92c6a29bda5f97' },
        ]);
        expect(await findExisting(file, '/solr/Library')).toEqual({ name: 'same.jpg', path: '/b/', fullPath: '/b/same.jpg' });
    });

    it('finds none when the files of the same size have another content', async () => {
        mockSolr([{ name: 'other.jpg', path: '/a/', fullPath: '/a/other.jpg', checksum: 'ffffffffffffffff' }]);
        expect(await findExisting(file, '/solr/Library')).toBeNull();
    });

    it('has nothing to look up without an index or for an empty file', async () => {
        const fetch = mockSolr([]);
        expect(await findExisting(file, undefined)).toBeNull();
        expect(await findExisting(new Blob([]), '/solr/Library')).toBeNull();
        expect(fetch).not.toHaveBeenCalled();
    });

    it('fails when the index does', async () => {
        mockSolr([], false);
        await expect(findExisting(file, '/solr/Library')).rejects.toThrow();
    });
});
