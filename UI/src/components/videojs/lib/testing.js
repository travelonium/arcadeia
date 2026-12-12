import { vi } from 'vitest';

/**
 * Has jsdom stand in for a browser as far as the player goes, for the tests that render it: a
 * video that loads and plays nothing, has no tracks of sound or picture to pick from, which
 * jsdom knows as plain lists, and elements a pointer can be captured by. Undone by
 * vi.restoreAllMocks().
 */
export function standIn() {
    vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => {});
    vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => {});
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue();
    for (const tracks of ['audioTracks', 'videoTracks']) vi.spyOn(HTMLMediaElement.prototype, tracks, 'get').mockReturnValue(undefined);
    // jsdom has only a pointer it knows to be down captured, which the made up ones of the tests are not
    for (const method of ['setPointerCapture', 'releasePointerCapture', 'hasPointerCapture']) {
        if (method in Element.prototype) vi.spyOn(Element.prototype, method).mockReturnValue(false);
        else Element.prototype[method] = () => false;
    }
    // the player says of itself what it's yet to be given while it's put together
    const warn = console.warn;
    vi.spyOn(console, 'warn').mockImplementation((...args) => {
        if (!String(args[0]).startsWith('[vjs]')) warn(...args);
    });
}
