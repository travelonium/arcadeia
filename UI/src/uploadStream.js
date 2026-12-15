// HTTP chunks need not end at a line or even at a UTF-8 character boundary.
export async function* readUploadLines(body) {
    if (!body) throw new Error('The server returned no upload response.');
    const reader = body.getReader();
    const decoder = new TextDecoder('utf-8');
    let pending = '';
    try {
        while (true) {
            const { done, value } = await reader.read();
            pending += done ? decoder.decode() : decoder.decode(value, { stream: true });
            let end;
            while ((end = pending.indexOf('\n')) !== -1) {
                yield pending.slice(0, end).replace(/\r$/, '');
                pending = pending.slice(end + 1);
            }
            if (pending.length > 1024 * 1024) throw new Error('Upload progress line is too large.');
            if (done) {
                if (pending) yield pending;
                return;
            }
        }
    } finally {
        try { await reader.cancel?.(); } catch { /* the connection may already be gone */ }
        reader.releaseLock?.();
    }
}

export async function readDirectoryEntries(reader, visit) {
    while (true) {
        const entries = await new Promise((resolve, reject) => reader.readEntries(resolve, reject));
        if (!entries.length) return;
        visit(entries);
    }
}
