import { describe, it, expect, vi } from 'vitest';
import { readUploadLines, readDirectoryEntries } from './uploadStream';

const collect = async (chunks) => {
    const reader = {
        read: async () => chunks.length ? { value: chunks.shift(), done: false } : { done: true },
        cancel: vi.fn(), releaseLock: vi.fn(),
    };
    const lines = [];
    for await (const line of readUploadLines({ getReader: () => reader })) lines.push(line);
    expect(reader.releaseLock).toHaveBeenCalledOnce();
    return lines;
};

describe('upload response framing', () => {
    it('preserves JSON and UTF-8 at every possible chunk boundary', async () => {
        const lines = ['Name: café 🎥.mp4', 'Result: {"name":"café 🎥.mp4"}'];
        const bytes = new TextEncoder().encode(lines.join('\n') + '\n');
        for (let split = 1; split < bytes.length; split++) {
            expect(await collect([bytes.slice(0, split), bytes.slice(split)])).toEqual(lines);
        }
    });

    it('reads a final line without a newline', async () => {
        expect(await collect([new TextEncoder().encode('Failed: disk full')])).toEqual(['Failed: disk full']);
    });
});

describe('folder enumeration', () => {
    it('continues past the first batch and stops at the empty batch', async () => {
        const batches = [[1, 2], [3], []];
        const reader = { readEntries: vi.fn(resolve => resolve(batches.shift())) };
        const found = [];
        await readDirectoryEntries(reader, entries => found.push(...entries));
        expect(found).toEqual([1, 2, 3]);
        expect(reader.readEntries).toHaveBeenCalledTimes(3);
    });

    it('propagates an enumeration failure', async () => {
        await expect(readDirectoryEntries({ readEntries: (_, reject) => reject(new Error('denied')) }, vi.fn()))
            .rejects.toThrow('denied');
    });
});
