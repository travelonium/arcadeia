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

import { describe, it, expect, vi, beforeEach } from 'vitest';
import { VideoPlayer } from './VideoPlayer';

// the subtitles beside each video, of none unless a test says otherwise
let external = {};

beforeEach(() => {
    external = {};
    globalThis.fetch = vi.fn((url) => {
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

    it('moves the thumbnails and the subtitles along with the source', () => {
        const { instance, tracks, thumbnails } = makeInstance(video('a'));
        expect(tracks.map(track => track.src)).toEqual([window.location.origin + '/api/preview/video/a/subtitles.vtt']);
        switchTo(instance, video('b', { subtitles: JSON.stringify([{ Index: 2, Language: 'en' }, { Index: 3, Language: 'sv' }]) }));
        expect(thumbnails.src).toHaveBeenLastCalledWith(window.location.origin + '/api/thumbnails/b/sprite.vtt');
        expect(tracks.map(track => track.src)).toEqual([
            window.location.origin + '/api/preview/video/b/subtitles/2.vtt',
            window.location.origin + '/api/preview/video/b/subtitles/3.vtt',
        ]);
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
            [window.location.origin + '/api/preview/video/a/subtitles/external/a.en.srt', 'en', 'EN'],
            [window.location.origin + '/api/preview/video/a/subtitles/external/a%20sv%20forced.srt', 'sv', 'SV (Forced)'],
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

describe('picking a quality by hand', () => {
    function makeSelector() {
        const fastQualityChange_ = vi.fn();
        const selector = { setQuality: vi.fn() };
        const instance = new VideoPlayer({ sources: [video('a')], options: {} });
        instance.player = {
            hlsQualitySelector: selector,
            tech: vi.fn(() => ({ vhs: { playlistController_: { fastQualityChange_ } } })),
        };
        return { instance, selector, fastQualityChange_ };
    }

    it('plays the quality picked at once, after the selector has enabled it', () => {
        const { instance, selector, fastQualityChange_ } = makeSelector();
        const setQuality = selector.setQuality;
        instance.switchQualityAtOnce();
        selector.setQuality(720);
        expect(setQuality).toHaveBeenCalledWith(720);
        expect(fastQualityChange_).toHaveBeenCalledTimes(1);
        expect(setQuality.mock.invocationCallOrder[0]).toBeLessThan(fastQualityChange_.mock.invocationCallOrder[0]);
    });

    it('wraps the selector only once', () => {
        const { instance, selector, fastQualityChange_ } = makeSelector();
        instance.switchQualityAtOnce();
        instance.switchQualityAtOnce();
        selector.setQuality('auto');
        expect(fastQualityChange_).toHaveBeenCalledTimes(1);
    });

    it('leaves a player without the selector or the HLS engine alone', () => {
        const instance = new VideoPlayer({ sources: [video('a')], options: {} });
        instance.player = {};
        expect(() => instance.switchQualityAtOnce()).not.toThrow();
        const { instance: other, selector } = makeSelector();
        other.player.tech = vi.fn(() => ({}));
        other.switchQualityAtOnce();
        expect(() => selector.setQuality(480)).not.toThrow();
    });
});
