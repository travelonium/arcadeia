// @vitest-environment jsdom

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

import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { VideoPlayer } from './VideoPlayer';

// the subtitles beside each video, of none unless a test says otherwise
let external = {};

// the subtitles in each video as it has them now, which can't be asked unless a test says otherwise
let embedded = {};

beforeEach(() => {
    external = {};
    embedded = {};
    globalThis.fetch = vi.fn((url) => {
        const inside = url.match(/video\/([^/]+)\/subtitles\/embedded\.json$/)?.[1];
        if (inside) {
            if (embedded[inside] instanceof Error) return Promise.reject(embedded[inside]);
            return Promise.resolve({ ok: inside in embedded, json: () => Promise.resolve(embedded[inside]) });
        }
        const id = url.match(/video\/([^/]+)\/subtitles\.json$/)?.[1];
        return Promise.resolve({ ok: true, json: () => Promise.resolve(external[id] ?? []) });
    });
});

// for the subtitles asked for to have come
const settle = () => new Promise((done) => setTimeout(done));

const video = (id, extra = {}) => ({ id, name: `${id}.mp4`, extension: 'mp4', fullPath: `/videos/${id}.mp4`, ...extra });

// a player that has been through its first source, the way mounting leaves it
function makeInstance(source) {
    const instance = new VideoPlayer({ sources: [source], options: { autoplay: true } });
    const tracks = [];
    const thumbnails = { src: vi.fn() };
    instance.player = {
        src: vi.fn(),
        autoplay: vi.fn(),
        ready: (callback) => callback(),
        vttThumbnails: thumbnails,
        remoteTextTracks: () => tracks,
        addRemoteTextTrack: vi.fn((track) => { tracks.push(track); return track; }),
        removeRemoteTextTrack: vi.fn((track) => tracks.splice(tracks.indexOf(track), 1)),
        readyState: vi.fn(() => 0),
        currentTime: vi.fn(),
    };
    instance.attempt = 0;
    instance.sources([source]);
    instance.attach();
    return { instance, tracks, thumbnails };
}

function switchTo(instance, source) {
    const prevProps = instance.props;
    instance.props = { ...prevProps, sources: [source] };
    instance.componentDidUpdate(prevProps);
}

describe('VideoPlayer', () => {
    it('loads every source it is switched to, however many came before', () => {
        const { instance } = makeInstance(video('a'));
        ['b', 'c', 'd', 'e'].forEach(id => switchTo(instance, video(id)));
        expect(instance.player.src.mock.calls.map(([sources]) => sources[0])).toEqual([
            '/api/preview/video/b/b.mp4',
            '/api/preview/video/c/c.mp4',
            '/api/preview/video/d/d.mp4',
            '/api/preview/video/e/e.mp4',
        ]);
    });

    it('does not reload when the source only changed in its details', () => {
        const { instance } = makeInstance(video('a'));
        switchTo(instance, video('a', { flags: ['Favorite'] }));
        expect(instance.player.src).not.toHaveBeenCalled();
    });

    it('still gives up on a source that keeps failing to play', () => {
        const { instance } = makeInstance(video('a'));
        instance.reload(true);
        expect(instance.player.src).toHaveBeenCalledTimes(1);
        expect(instance.player.src.mock.calls[0][0]).toEqual(['/api/preview/video/a/master.m3u8']);
        instance.reload(true);
        expect(instance.player.src).toHaveBeenCalledTimes(1);
    });

    it('lets a new source be retried after the previous one was given up on', () => {
        const { instance } = makeInstance(video('a'));
        instance.reload(true);
        instance.reload(true);
        switchTo(instance, video('b'));
        instance.reload(true);
        expect(instance.player.src.mock.calls.map(([sources]) => sources[0])).toEqual([
            '/api/preview/video/a/master.m3u8',
            '/api/preview/video/b/b.mp4',
            '/api/preview/video/b/master.m3u8',
        ]);
    });

    it('moves the thumbnails and the subtitles along with the source', async () => {
        const { instance, tracks, thumbnails } = makeInstance(video('a'));
        expect(tracks.map(track => track.src)).toEqual([window.location.origin + '/api/preview/video/a/subtitles.vtt']);
        switchTo(instance, video('b', { subtitles: JSON.stringify([{ Index: 2, Language: 'en' }, { Index: 3, Language: 'sv' }]) }));
        expect(thumbnails.src).toHaveBeenLastCalledWith(window.location.origin + '/api/thumbnails/b/sprite.vtt');
        // the subtitles of the video before are gone at once, and its own come when they're known
        expect(tracks).toEqual([]);
        await settle();
        expect(tracks.map(track => track.src)).toEqual([
            window.location.origin + '/api/preview/video/b/subtitles/2.vtt',
            window.location.origin + '/api/preview/video/b/subtitles/3.vtt',
        ]);
    });
});

// the subtitles of a film as ffprobe tells of them: forty of them, many of which share their
// language with another, and two of which share their title too
const film = [
    [2, 'eng', 'English'],
    [3, 'eng', 'English [SDH]'],
    [4, 'ara', 'العربية'],
    [5, 'por', 'Português'],
    [6, 'por', 'Português [SDH]'],
    [7, 'bul', 'Български'],
    [8, 'hrv', 'Hrvatski'],
    [9, 'ces', 'Čeština'],
    [10, 'dan', 'Dansk'],
    [11, 'nld', 'Nederlands'],
    [12, 'spa', 'español de España'],
    [13, 'fil', 'Filipino'],
    [14, 'fin', 'Suomi'],
    [15, 'fra', 'Français'],
    [16, 'fra', 'Français [SDH]'],
    [17, 'deu', 'Deutsch'],
    [18, 'deu', 'Deutsch [SDH]'],
    [19, 'ell', 'Ελληνικά'],
    [20, 'heb', 'עברית'],
    [21, 'hun', 'Magyar'],
    [22, 'ind', 'Indonesia'],
    [23, 'ita', 'Italiano'],
    [24, 'ita', 'Italiano [SDH]'],
    [25, 'jpn', '日本語'],
    [26, 'kor', '한국어'],
    [27, 'msa', 'Melayu'],
    [28, 'nob', 'Norsk bokmål'],
    [29, 'pol', 'Polski'],
    [30, 'por', 'Português'],
    [31, 'ron', 'Română'],
    [32, 'rus', 'Русский'],
    [33, 'zho', '简体中文'],
    [34, 'spa', 'Español'],
    [35, 'spa', 'Español [SDH]'],
    [36, 'swe', 'Svenska'],
    [37, 'tha', 'ไทย'],
    [38, 'zho', '繁體中文'],
    [39, 'tur', 'Türkçe'],
    [40, 'ukr', 'Українська'],
    [41, 'vie', 'Tiếng Việt'],
].map(([index, language, title]) => ({ index, language, title, codec: 'subrip', default: index === 2, forced: false }));

describe('the name of the language of a subtitle', () => {
    it('is the name of the code it is told by', () => {
        expect(['eng', 'en', 'por', 'nob', 'zho', 'fil'].map(VideoPlayer.language)).toEqual(['English', 'English', 'Portuguese', 'Norwegian Bokmål', 'Chinese', 'Filipino']);
    });

    it('is nothing when it tells of none', () => {
        expect([undefined, null, '', 'und', 'UND'].map(VideoPlayer.language)).toEqual([null, null, null, null, null]);
    });

    it('is the code when that has no name', () => {
        expect(['xx', 'not a language'].map(VideoPlayer.language)).toEqual(['XX', 'NOT A LANGUAGE']);
    });
});

describe('the names of the subtitles in the menu', () => {
    it('tell every one of those of a film from the others', () => {
        const labels = VideoPlayer.subtitleLabels(film);
        expect(new Set(labels).size).toBe(40);
        expect(labels.slice(0, 5)).toEqual(['English', 'English [SDH]', 'Arabic (العربية)', 'Portuguese (Português)', 'Portuguese (Português [SDH])']);
        // the same language and the same title as another
        expect(labels[film.findIndex(track => track.index === 30)]).toBe('Portuguese (Português) 2');
        // a title that only starts as its language does is still told the language of
        expect(labels[film.findIndex(track => track.index === 23)]).toBe('Italian (Italiano)');
        expect(labels[film.findIndex(track => track.index === 13)]).toBe('Filipino');
        expect(labels[film.findIndex(track => track.index === 33)]).toBe('Chinese (简体中文)');
        expect(labels[film.findIndex(track => track.index === 38)]).toBe('Chinese (繁體中文)');
    });

    it('are the language where there is no title, and the title where there is no language', () => {
        expect(VideoPlayer.subtitleLabels([{ language: 'eng' }, { title: ' Commentary ' }, { language: 'und', title: 'Signs' }, { language: 'swe', title: '' }]))
            .toEqual(['English', 'Commentary', 'Signs', 'Swedish']);
    });

    it('are numbered where two are the same', () => {
        expect(VideoPlayer.subtitleLabels([{ language: 'eng' }, { language: 'eng' }, { language: 'eng' }, {}, {}]))
            .toEqual(['English', 'English 2', 'English 3', 'Subtitles', 'Subtitles 2']);
    });

    it('are told from the ones there are already', () => {
        expect(VideoPlayer.subtitleLabels([{ language: 'en', file: 'a.en.srt' }, { file: 'a.vtt' }], ['English', 'English 2', 'Transcript']))
            .toEqual(['English 3', 'a.vtt']);
    });

    it('say which are forced, once', () => {
        expect(VideoPlayer.subtitleLabels([{ language: 'eng', forced: true }, { language: 'eng', title: 'English (Forced)', forced: true }, { language: 'eng', title: 'Signs', forced: true }]))
            .toEqual(['English (Forced)', 'English (Forced) 2', 'English (Signs) (Forced)']);
    });

    it('take a title with the marks of a pattern in it as it is', () => {
        expect(VideoPlayer.subtitleLabels([{ language: 'eng', title: 'English (CC) [.*]' }, { language: 'eng', title: '(.*)' }]))
            .toEqual(['English (CC) [.*]', 'English ((.*))']);
    });
});

describe('the subtitles in a video', () => {
    const scanned = JSON.stringify([{ Index: 2, Language: 'eng', Codec: 'subrip' }, { Index: 3, Language: 'eng', Codec: 'subrip' }]);
    const src = (id, index) => window.location.origin + '/api/preview/video/' + id + '/subtitles/' + index + '.vtt';

    it('are named by the titles the video has now', async () => {
        embedded.a = film;
        const { tracks } = makeInstance(video('a', { subtitles: scanned }));
        await settle();
        expect(globalThis.fetch).toHaveBeenCalledWith('/api/preview/video/a/subtitles/embedded.json');
        expect(tracks.length).toBe(40);
        expect(tracks.slice(0, 2).map(track => [track.src, track.srclang, track.label])).toEqual([
            [src('a', 2), 'eng', 'English'],
            [src('a', 3), 'eng', 'English [SDH]'],
        ]);
        expect(new Set(tracks.map(track => track.label)).size).toBe(40);
        expect(tracks.every(track => track.default === false)).toBe(true);
    });

    it.each([
        ['cannot be asked for', () => { embedded.a = new Error('offline'); }],
        ['are not told', () => {}],
        ['are told as none', () => { embedded.a = []; }],
        ['are told as something else', () => { embedded.a = { error: 'no' }; }],
    ])('are the ones it was scanned with when the ones it has now %s', async (_, arrange) => {
        arrange();
        const { tracks } = makeInstance(video('a', { subtitles: scanned }));
        await settle();
        expect(tracks.map(track => [track.src, track.srclang, track.label])).toEqual([
            [src('a', 2), 'eng', 'English'],
            [src('a', 3), 'eng', 'English 2'],
        ]);
    });

    it('come before the ones beside it, which are told from them', async () => {
        embedded.a = film.slice(0, 2);
        external.a = [{ file: 'a.en.srt', language: 'en' }];
        const { tracks } = makeInstance(video('a', { subtitles: scanned }));
        await settle();
        expect(tracks.map(track => track.label)).toEqual(['English', 'English [SDH]', 'English 2']);
    });

    it('are not added to the video switched to while they were asked for', async () => {
        embedded.a = film;
        const { instance, tracks } = makeInstance(video('a', { subtitles: scanned }));
        switchTo(instance, video('b'));
        await settle();
        expect(tracks.map(track => track.src)).toEqual([window.location.origin + '/api/preview/video/b/subtitles.vtt']);
    });

    it('are added once when the video is attached again while they were asked for', async () => {
        embedded.a = film.slice(0, 2);
        external.a = [{ file: 'a.en.srt', language: 'en' }];
        const { instance, tracks } = makeInstance(video('a', { subtitles: scanned }));
        instance.attach();
        await settle();
        expect(tracks.map(track => track.label)).toEqual(['English', 'English [SDH]', 'English 2']);
    });

    it('are not added once the player is gone', async () => {
        embedded.a = film;
        const { instance, tracks } = makeInstance(video('a', { subtitles: scanned }));
        instance.player = null;
        await settle();
        expect(tracks).toEqual([]);
    });
});

describe('the subtitles beside a video', () => {
    it('are added after the ones in it, of the names they are listed by', async () => {
        external.a = [
            { file: 'a.en.srt', language: 'en' },
            { file: 'a sv forced.srt', language: 'sv', forced: true },
            { file: 'a.commentary.ass', title: 'commentary' },
            { file: 'a.vtt' },
        ];
        const { tracks } = makeInstance(video('a'));
        await settle();
        expect(globalThis.fetch).toHaveBeenCalledWith('/api/preview/video/a/subtitles.json');
        expect(tracks.map(track => [track.src, track.srclang, track.label])).toEqual([
            [window.location.origin + '/api/preview/video/a/subtitles.vtt', 'en', 'Transcript'],
            [window.location.origin + '/api/preview/video/a/subtitles/external/a.en.srt', 'en', 'English'],
            [window.location.origin + '/api/preview/video/a/subtitles/external/a%20sv%20forced.srt', 'sv', 'Swedish (Forced)'],
            [window.location.origin + '/api/preview/video/a/subtitles/external/a.commentary.ass', 'und', 'commentary'],
            [window.location.origin + '/api/preview/video/a/subtitles/external/a.vtt', 'und', 'a.vtt'],
        ]);
    });

    it('are not added to the video switched to while they were asked for', async () => {
        external.a = [{ file: 'a.en.srt', language: 'en' }];
        const { instance, tracks } = makeInstance(video('a'));
        switchTo(instance, video('b'));
        await settle();
        expect(tracks.map(track => track.src)).toEqual([window.location.origin + '/api/preview/video/b/subtitles.vtt']);
    });

    it('leave the others be when they cannot be asked for', async () => {
        globalThis.fetch = vi.fn(() => Promise.reject(new Error('offline')));
        const { tracks } = makeInstance(video('a'));
        await settle();
        expect(tracks).toHaveLength(1);
    });
});

describe('the sound', () => {
    function makePlayer(sound, volume, muted) {
        const onSoundChange = vi.fn();
        const instance = new VideoPlayer({ sources: [video('a')], options: {}, sound, onSoundChange });
        instance.player = { volume: () => volume, muted: () => muted };
        return { instance, onSoundChange };
    }

    it('has nothing to go by when none is remembered', () => {
        expect(makePlayer().instance.sound).toEqual({ volume: null, muted: null });
    });

    it('starts with the one remembered', () => {
        expect(makePlayer({ volume: 0.35, muted: true }).instance.sound).toEqual({ volume: 0.35, muted: true });
    });

    it('ignores what it cannot make sense of', () => {
        expect(makePlayer({ volume: 7, muted: 'yes' }).instance.sound).toEqual({ volume: null, muted: null });
    });

    it('reports the volume and whether it is muted when they change', () => {
        const { instance, onSoundChange } = makePlayer({ volume: 1, muted: false }, 0.35, true);
        instance.onPlayerVolumeChange();
        expect(onSoundChange).toHaveBeenCalledWith({ volume: 0.35, muted: true });
    });

    it('reports nothing when they are as they were', () => {
        const { instance, onSoundChange } = makePlayer({ volume: 0.5, muted: false }, 0.5, false);
        instance.onPlayerVolumeChange();
        instance.onPlayerVolumeChange();
        expect(onSoundChange).not.toHaveBeenCalled();
    });

    it('carries on without anyone to report to', () => {
        const instance = new VideoPlayer({ sources: [video('a')], options: {} });
        instance.player = { volume: () => 0.5, muted: () => false };
        expect(() => instance.onPlayerVolumeChange()).not.toThrow();
    });

    describe('starting at a time, such as of a chapter', () => {
        function start(instance, start) {
            const prevProps = instance.props;
            instance.props = { ...prevProps, start };
            instance.componentDidUpdate(prevProps);
        }

        it('seeks once the metadata of the video is loaded', () => {
            const { instance } = makeInstance(video('a'));
            start(instance, { id: 'a', time: 312.5 });
            expect(instance.player.currentTime).not.toHaveBeenCalled();
            instance.player.readyState.mockReturnValue(1);
            instance.onPlayerLoadedMetadata();
            expect(instance.player.currentTime).toHaveBeenCalledWith(312.5);
            // and only once, not on every load of it after
            instance.onPlayerLoadedMetadata();
            expect(instance.player.currentTime).toHaveBeenCalledTimes(1);
        });

        it('seeks right away in a video playing already, and again to a time it has sought to before', () => {
            const { instance } = makeInstance(video('a'));
            instance.player.readyState.mockReturnValue(4);
            start(instance, { id: 'a', time: 60 });
            start(instance, { id: 'a', time: 60 });
            expect(instance.player.currentTime.mock.calls).toEqual([[60], [60]]);
        });

        it('seeks the video it is switched to, not the one playing before it', () => {
            const { instance } = makeInstance(video('a'));
            instance.player.readyState.mockReturnValue(4);
            const prevProps = instance.props;
            instance.props = { ...prevProps, sources: [video('b')], start: { id: 'b', time: 45 } };
            instance.componentDidUpdate(prevProps);
            expect(instance.player.currentTime).not.toHaveBeenCalled();
            instance.onPlayerLoadedMetadata();
            expect(instance.player.currentTime).toHaveBeenCalledWith(45);
        });

        it('keeps the time through a reload of the video converted, in its playlist rather than by seeking', () => {
            const { instance } = makeInstance(video('a'));
            instance.player.tech = vi.fn(() => ({ vhs: {} }));
            start(instance, { id: 'a', time: 90 });
            instance.reload(true);
            expect(instance.player.src.mock.calls[0][0]).toEqual(['/api/preview/video/a/master.m3u8?start=90']);
            instance.player.readyState.mockReturnValue(1);
            instance.onPlayerLoadedMetadata();
            expect(instance.player.currentTime).not.toHaveBeenCalled();
        });

        it('starts a video converted at the time in its playlist, rounded to the millisecond', () => {
            const { instance } = makeInstance(video('a'));
            const prevProps = instance.props;
            instance.player.tech = vi.fn(() => ({ vhs: {} }));
            instance.props = { ...prevProps, sources: [video('b', { name: 'b.mkv', extension: 'mkv' })], start: { id: 'b', time: 312.12345 } };
            instance.componentDidUpdate(prevProps);
            expect(instance.player.src.mock.calls[0][0]).toEqual(['/api/preview/video/b/master.m3u8?start=312.123']);
            instance.player.readyState.mockReturnValue(1);
            instance.onPlayerLoadedMetadata();
            expect(instance.player.currentTime).not.toHaveBeenCalled();
        });

        it('still seeks a video converted that the browser plays HLS of on its own, as Safari does', () => {
            const { instance } = makeInstance(video('a'));
            const prevProps = instance.props;
            instance.player.tech = vi.fn(() => ({}));
            instance.props = { ...prevProps, sources: [video('b', { name: 'b.mkv', extension: 'mkv' })], start: { id: 'b', time: 312 } };
            instance.componentDidUpdate(prevProps);
            expect(instance.player.src.mock.calls[0][0]).toEqual(['/api/preview/video/b/master.m3u8?start=312']);
            instance.player.readyState.mockReturnValue(1);
            instance.onPlayerLoadedMetadata();
            expect(instance.player.currentTime).toHaveBeenCalledWith(312);
        });

        it('starts a video converted at its start without a time, or with another video\'s', () => {
            const { instance } = makeInstance(video('a'));
            const prevProps = instance.props;
            instance.props = { ...prevProps, sources: [video('b', { name: 'b.mkv', extension: 'mkv' })], start: { id: 'c', time: 30 } };
            instance.componentDidUpdate(prevProps);
            switchTo(instance, video('d', { name: 'd.mkv', extension: 'mkv' }));
            expect(instance.player.src.mock.calls.map(([sources]) => sources[0])).toEqual([
                '/api/preview/video/b/master.m3u8',
                '/api/preview/video/d/master.m3u8',
            ]);
        });

        it('still seeks a video converted that is playing already to a time it is given', () => {
            const { instance } = makeInstance(video('a', { name: 'a.mkv', extension: 'mkv' }));
            instance.player.readyState.mockReturnValue(4);
            start(instance, { id: 'a', time: 75 });
            expect(instance.player.currentTime).toHaveBeenCalledWith(75);
            expect(instance.player.src).not.toHaveBeenCalled();
        });

        it('starts no other video at the time', () => {
            const { instance } = makeInstance(video('a'));
            start(instance, { id: 'b', time: 30 });
            const pending = makeInstance(video('a')).instance;
            start(pending, { id: 'a', time: 30 });
            switchTo(pending, video('c'));
            pending.player.readyState.mockReturnValue(1);
            pending.onPlayerLoadedMetadata();
            instance.player.readyState.mockReturnValue(1);
            instance.onPlayerLoadedMetadata();
            expect(instance.player.currentTime).not.toHaveBeenCalled();
            expect(pending.player.currentTime).not.toHaveBeenCalled();
        });
    });
});

describe('picking a quality in the cog', () => {
    const playlist = (width, height) => ({ attributes: { RESOLUTION: { width, height } } });

    // the HLS engine of the player: the playlist it's loading, the one it picks, and whether it
    // has the one it's switched to already or has yet to load it
    function makeSelector({ loading, picked, loaded = true, shown = [0, 0] } = {}) {
        const loader = { current: loading, media: vi.fn(() => loader.current) };
        const controller = {
            mainPlaylistLoader_: loader,
            selectPlaylist: vi.fn(() => picked),
            fastQualityChange_: vi.fn(),
            switchMedia_: vi.fn((media) => { if (loaded) loader.current = media; }),
            runFastQualitySwitch_: vi.fn(),
            waitingForFastQualityPlaylistReceived_: false,
        };
        const selector = { setQuality: vi.fn() };
        const instance = new VideoPlayer({ sources: [video('a')], options: {} });
        instance.player = {
            hlsQualitySelector: selector,
            tech: vi.fn(() => ({ vhs: { playlistController_: controller } })),
            videoWidth: () => shown[0],
            videoHeight: () => shown[1],
        };
        return { instance, selector, controller };
    }

    it('plays a quality the player has the playlist of at once, after the selector has enabled it', () => {
        const [low, high] = [playlist(1280, 720), playlist(1920, 1080)];
        const { instance, selector, controller } = makeSelector({ loading: high, picked: low });
        const setQuality = selector.setQuality;
        instance.switchQualityAtOnce();
        selector.setQuality(720);
        expect(setQuality).toHaveBeenCalledWith(720);
        expect(controller.switchMedia_).toHaveBeenCalledWith(low, 'fast-quality');
        expect(controller.runFastQualitySwitch_).toHaveBeenCalledTimes(1);
        expect(controller.waitingForFastQualityPlaylistReceived_).toBe(false);
        expect(setQuality.mock.invocationCallOrder[0]).toBeLessThan(controller.switchMedia_.mock.invocationCallOrder[0]);
        expect(controller.switchMedia_.mock.invocationCallOrder[0]).toBeLessThan(controller.runFastQualitySwitch_.mock.invocationCallOrder[0]);
    });

    it('plays a quality the player has yet to load the playlist of once it has loaded it', () => {
        const [low, high] = [playlist(1280, 720), playlist(3840, 2160)];
        const { instance, selector, controller } = makeSelector({ loading: low, picked: high, loaded: false });
        instance.switchQualityAtOnce();
        selector.setQuality(2160);
        expect(controller.switchMedia_).toHaveBeenCalledWith(high, 'fast-quality');
        expect(controller.runFastQualitySwitch_).not.toHaveBeenCalled();
        expect(controller.waitingForFastQualityPlaylistReceived_).toBe(true);
    });

    it('drops what is buffered of another quality when the one picked is being loaded already', () => {
        const high = playlist(1920, 1080);
        const { instance, selector, controller } = makeSelector({ loading: high, picked: high, shown: [1280, 720] });
        instance.switchQualityAtOnce();
        selector.setQuality(1080);
        expect(controller.switchMedia_).not.toHaveBeenCalled();
        expect(controller.runFastQualitySwitch_).toHaveBeenCalledTimes(1);
    });

    it('leaves the quality picked alone when it is the one on screen', () => {
        const high = playlist(1920, 1080);
        const { instance, selector, controller } = makeSelector({ loading: high, picked: high, shown: [1920, 1080] });
        instance.switchQualityAtOnce();
        selector.setQuality(1080);
        selector.setQuality('auto');
        expect(controller.switchMedia_).not.toHaveBeenCalled();
        expect(controller.runFastQualitySwitch_).not.toHaveBeenCalled();
        expect(controller.waitingForFastQualityPlaylistReceived_).toBe(false);
    });

    it("has the player's own late change be to the quality it picks, not the last one enabled", () => {
        const [low, high] = [playlist(1280, 720), playlist(1920, 1080)];
        const { instance, selector, controller } = makeSelector({ loading: low, picked: high });
        instance.switchQualityAtOnce();
        selector.setQuality('auto');
        expect(controller.fastQualityChange_).toHaveBeenCalledWith();
        expect(controller.runFastQualitySwitch_).toHaveBeenCalledTimes(1);
    });

    it('wraps the selector only once', () => {
        const [low, high] = [playlist(1280, 720), playlist(1920, 1080)];
        const { instance, selector, controller } = makeSelector({ loading: high, picked: low });
        instance.switchQualityAtOnce();
        instance.switchQualityAtOnce();
        selector.setQuality(720);
        expect(controller.runFastQualitySwitch_).toHaveBeenCalledTimes(1);
    });

    it('leaves a player without the selector or the HLS engine alone', () => {
        const instance = new VideoPlayer({ sources: [video('a')], options: {} });
        instance.player = {};
        expect(() => instance.switchQualityAtOnce()).not.toThrow();
        expect(() => instance.playQualityAtOnce()).not.toThrow();
        const { instance: other, selector } = makeSelector();
        other.player.tech = vi.fn(() => ({}));
        other.switchQualityAtOnce();
        expect(() => selector.setQuality(480)).not.toThrow();
    });

    it('leaves it to the player when its HLS engine is another than the one known', () => {
        const [low, high] = [playlist(1280, 720), playlist(1920, 1080)];
        const { instance, selector, controller } = makeSelector({ loading: high, picked: low });
        delete controller.runFastQualitySwitch_;
        instance.switchQualityAtOnce();
        expect(() => selector.setQuality(720)).not.toThrow();
        expect(controller.fastQualityChange_).toHaveBeenCalledTimes(1);
        expect(controller.switchMedia_).not.toHaveBeenCalled();
    });
});

describe('the quality playing', () => {
    const level = (width, height, enabled = true) => ({ width, height, enabled });

    afterEach(() => vi.unstubAllGlobals());

    function makePlayer(levels, size = [0, 0]) {
        const labels = [];
        const button = {
            querySelector: vi.fn(() => labels[0] ?? null),
            appendChild: vi.fn((label) => labels.push(label)),
        };
        const instance = new VideoPlayer({ sources: [video('a', { name: 'a.mkv', extension: 'mkv' })], options: {} });
        instance.player = {
            el: () => ({ querySelector: (selector) => (selector === '.vjs-quality-selector > button') ? button : null }),
            qualityLevels: () => Object.assign([...levels], { on: vi.fn() }),
            videoWidth: () => size[0],
            videoHeight: () => size[1],
            localize: (text) => text,
        };
        vi.stubGlobal('document', { createElement: () => ({ className: '', textContent: '' }) });
        return { instance, button, labels, levels, size };
    }

    it('is called by the short side of the picture, as the qualities of the menu are', () => {
        expect(VideoPlayer.quality(false, 1920, 1080)).toBe('1080p');
        expect(VideoPlayer.quality(false, 1920, 800)).toBe('800p');
        expect(VideoPlayer.quality(false, 1080, 1920)).toBe('1080p');
        expect(VideoPlayer.quality(true, 854, 480)).toBe('Auto (480p)');
        expect(VideoPlayer.quality(true, 3840, 2160, 'Automatisk')).toBe('Automatisk (2160p)');
    });

    it('is called nothing while there is no picture', () => {
        expect(VideoPlayer.quality(true, 0, 0)).toBe('');
        expect(VideoPlayer.quality(false, undefined, undefined)).toBe('');
    });

    it('is shown beside the cog as the one picked by the player', () => {
        const { instance, button, labels } = makePlayer([level(1280, 720), level(1920, 1080)], [1920, 1080]);
        instance.showQuality();
        expect(button.appendChild).toHaveBeenCalledTimes(1);
        expect(labels[0].className).toBe('vjs-quality-playing');
        expect(labels[0].textContent).toBe('Auto (1080p)');
    });

    it('is shown without "Auto" once it is picked by hand, which leaves it the only one enabled', () => {
        const { instance, labels } = makePlayer([level(1280, 720), level(1920, 1080, false)], [1280, 720]);
        instance.showQuality();
        expect(labels[0].textContent).toBe('720p');
    });

    it('is that of the picture on screen, not the one picked while the one before still plays', () => {
        const { instance, labels } = makePlayer([level(1280, 720, false), level(1920, 1080)], [1280, 720]);
        instance.showQuality();
        expect(labels[0].textContent).toBe('720p');
    });

    it('follows the picture as it changes, in the same label', () => {
        const { instance, button, labels, size } = makePlayer([level(854, 480), level(1280, 720)], [854, 480]);
        instance.showQuality();
        expect(labels[0].textContent).toBe('Auto (480p)');
        size[0] = 1280;
        size[1] = 720;
        instance.showQuality();
        expect(labels[0].textContent).toBe('Auto (720p)');
        expect(button.appendChild).toHaveBeenCalledTimes(1);
    });

    it('is the automatic one of a video of a single quality', () => {
        const { instance, labels } = makePlayer([level(1920, 1080)], [1920, 1080]);
        instance.showQuality();
        expect(labels[0].textContent).toBe('Auto (1080p)');
    });

    it('is not shown of a video that has no qualities to pick from, or none loaded yet', () => {
        const { instance, labels } = makePlayer([], [1920, 1080]);
        instance.showQuality();
        expect(labels[0].textContent).toBe('');
        const { instance: loading, labels: none } = makePlayer([level(1280, 720), level(1920, 1080)]);
        loading.showQuality();
        expect(none[0].textContent).toBe('');
    });

    it('is shown again once a quality is picked in the menu', () => {
        const { instance, labels, levels } = makePlayer([level(1280, 720), level(1920, 1080)], [1920, 1080]);
        const selector = { setQuality: vi.fn(() => { levels[0].enabled = false; }) };
        instance.player.hlsQualitySelector = selector;
        instance.player.tech = vi.fn(() => ({}));
        instance.switchQualityAtOnce();
        instance.showQuality();
        expect(labels[0].textContent).toBe('Auto (1080p)');
        selector.setQuality(1080);
        expect(labels[0].textContent).toBe('1080p');
    });

    it('leaves a player without the cog alone', () => {
        const instance = new VideoPlayer({ sources: [video('a')], options: {} });
        instance.player = { el: () => ({ querySelector: () => null }) };
        expect(() => instance.showQuality()).not.toThrow();
        instance.player = null;
        expect(() => instance.showQuality()).not.toThrow();
    });
});

describe('the room for the menu of the qualities', () => {
    function makePlayer(height) {
        const style = { setProperty: vi.fn() };
        const instance = new VideoPlayer({ sources: [video('a')], options: {} });
        instance.player = { currentHeight: () => height, el: () => ({ style }) };
        return { instance, style };
    }

    it('is told to the stylesheet as the height of the player', () => {
        const { instance, style } = makePlayer(432);
        instance.measure();
        expect(style.setProperty).toHaveBeenCalledWith('--player-height', '432px');
    });

    it('is left as it was while the player has no height', () => {
        const { instance, style } = makePlayer(0);
        instance.measure();
        expect(style.setProperty).not.toHaveBeenCalled();
    });

    it('leaves a player that is gone alone', () => {
        const instance = new VideoPlayer({ sources: [video('a')], options: {} });
        instance.player = null;
        expect(() => instance.measure()).not.toThrow();
        instance.player = {};
        expect(() => instance.measure()).not.toThrow();
    });
});
