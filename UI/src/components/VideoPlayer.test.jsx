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

import React, { act } from 'react';
import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { createRoot } from 'react-dom/client';
import { VideoPlayer } from './VideoPlayer';
import { standIn } from './videojs/lib/testing';

// what plays a playlist is the HLS engine of the player, which jsdom has no use for: a video
// element stands in for it, telling of the source it was given
vi.mock('@videojs/react/media/hlsjs-video', async () => {
    const { forwardRef, createElement } = await import('react');
    return {
        HlsJsVideo: forwardRef(({ source, mediaRef, children, ...props }, ref) => createElement('video', {
            ...props,
            ref: (element) => {
                if (typeof ref === 'function') ref(element);
                mediaRef?.(element ? { engine: {} } : null);
            },
            'data-playlist': source.src,
            'data-source': JSON.stringify(source),
        }, children)),
    };
});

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

// a player that has been through its first source, the way mounting leaves it, with a video
// element that has loaded nothing yet
function makeInstance(source, props = {}) {
    const instance = new VideoPlayer({ sources: [source], ...props });
    // every source loaded after the first, which the player starts with
    const loads = [];
    instance.setState = (update) => {
        const next = (typeof update === 'function') ? update(instance.state) : update;
        if ((next.load !== undefined) && (next.load !== instance.state.load)) loads.push(next.source);
        instance.state = { ...instance.state, ...next };
    };
    const seeks = [];
    const media = {
        readyState: 0,
        get currentTime() { return seeks[seeks.length - 1] ?? 0; },
        set currentTime(time) { seeks.push(time); },
    };
    instance.media = media;
    instance.componentDidMount();
    return { instance, loads, seeks, media, tracks: () => instance.state.subtitles };
}

function switchTo(instance, source) {
    const prevProps = instance.props;
    instance.props = { ...prevProps, sources: [source] };
    instance.componentDidUpdate(prevProps);
}

describe('VideoPlayer', () => {
    it('starts with the video as it is, or the playlist of one the browser plays only converted', () => {
        expect(makeInstance(video('a')).instance.state.source).toBe('/api/preview/video/a/a.mp4');
        expect(makeInstance(video('b', { name: 'b.mkv', extension: 'mkv' })).instance.state.source).toBe('/api/preview/video/b/master.m3u8');
        expect(['wmv', 'flv', 'mov', 'avi', 'asf', 'vob', 'mkv', 'mp4', 'webm', 'm4v'].map((extension) => VideoPlayer.isPlaylist(makeInstance(video('c', { name: `c.${extension}`, extension })).instance.state.source)))
            .toEqual([true, true, true, true, true, true, true, false, false, false]);
    });

    it('tells a playlist from a video by its source', () => {
        expect(VideoPlayer.isPlaylist('/api/preview/video/a/master.m3u8')).toBe(true);
        expect(VideoPlayer.isPlaylist('/api/preview/video/a/master.m3u8?start=12.5')).toBe(true);
        expect(VideoPlayer.isPlaylist('/api/preview/video/a/a.mp4')).toBe(false);
        expect(VideoPlayer.isPlaylist('/api/preview/video/a/master.m3u8.mp4')).toBe(false);
        expect(VideoPlayer.isPlaylist(null)).toBe(false);
    });

    it('loads every source it is switched to, however many came before', () => {
        const { instance, loads } = makeInstance(video('a'));
        ['b', 'c', 'd', 'e'].forEach(id => switchTo(instance, video(id)));
        expect(loads).toEqual([
            '/api/preview/video/b/b.mp4',
            '/api/preview/video/c/c.mp4',
            '/api/preview/video/d/d.mp4',
            '/api/preview/video/e/e.mp4',
        ]);
        // each in a video element of its own
        expect(instance.state.load).toBe(4);
    });

    it('does not reload when the source only changed in its details', () => {
        const { instance, loads } = makeInstance(video('a'));
        switchTo(instance, video('a', { flags: ['Favorite'] }));
        expect(loads).toEqual([]);
        expect(instance.state.load).toBe(0);
    });

    it('still gives up on a source that keeps failing to play', () => {
        const { instance, loads } = makeInstance(video('a'));
        instance.reload(true);
        expect(loads).toEqual(['/api/preview/video/a/master.m3u8']);
        instance.reload(true);
        expect(loads).toHaveLength(1);
        expect(instance.state.source).toBe('/api/preview/video/a/master.m3u8');
    });

    it('lets a new source be retried after the previous one was given up on', () => {
        const { instance, loads } = makeInstance(video('a'));
        instance.reload(true);
        instance.reload(true);
        switchTo(instance, video('b'));
        instance.reload(true);
        expect(loads).toEqual([
            '/api/preview/video/a/master.m3u8',
            '/api/preview/video/b/b.mp4',
            '/api/preview/video/b/master.m3u8',
        ]);
    });

    it('plays a video the browser cannot play as it is converted instead, and leaves any other error be', () => {
        const { instance, loads, media } = makeInstance(video('a'));
        media.error = { code: 2 };
        instance.onPlayerError();
        media.error = null;
        instance.onPlayerError();
        expect(loads).toEqual([]);
        media.error = { code: 4 };
        instance.onPlayerError();
        expect(loads).toEqual(['/api/preview/video/a/master.m3u8']);
        // and once only
        instance.onPlayerError();
        expect(loads).toHaveLength(1);
        instance.media = null;
        expect(() => instance.onPlayerError()).not.toThrow();
    });

    it('moves the thumbnails and the subtitles along with the source', async () => {
        const { instance, tracks } = makeInstance(video('a'));
        expect(instance.state.thumbnails).toBe(window.location.origin + '/api/thumbnails/a/sprite.vtt');
        expect(tracks().map(track => track.src)).toEqual([window.location.origin + '/api/preview/video/a/subtitles.vtt']);
        switchTo(instance, video('b', { subtitles: JSON.stringify([{ Index: 2, Language: 'en' }, { Index: 3, Language: 'sv' }]) }));
        expect(instance.state.thumbnails).toBe(window.location.origin + '/api/thumbnails/b/sprite.vtt');
        // the subtitles of the video before are gone at once, and its own come when they're known
        expect(tracks()).toEqual([]);
        await settle();
        expect(tracks().map(track => track.src)).toEqual([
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
        expect(tracks().length).toBe(40);
        expect(tracks().slice(0, 2).map(track => [track.src, track.srclang, track.label])).toEqual([
            [src('a', 2), 'eng', 'English'],
            [src('a', 3), 'eng', 'English [SDH]'],
        ]);
        expect(new Set(tracks().map(track => track.label)).size).toBe(40);
        // none is shown, nor loaded, until it's picked
        expect(tracks().every(track => track.default === false)).toBe(true);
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
        expect(tracks().map(track => [track.src, track.srclang, track.label])).toEqual([
            [src('a', 2), 'eng', 'English'],
            [src('a', 3), 'eng', 'English 2'],
        ]);
    });

    it('come before the ones beside it, which are told from them', async () => {
        embedded.a = film.slice(0, 2);
        external.a = [{ file: 'a.en.srt', language: 'en' }];
        const { tracks } = makeInstance(video('a', { subtitles: scanned }));
        await settle();
        expect(tracks().map(track => track.label)).toEqual(['English', 'English [SDH]', 'English 2']);
    });

    it('are not added to the video switched to while they were asked for', async () => {
        embedded.a = film;
        const { instance, tracks } = makeInstance(video('a', { subtitles: scanned }));
        switchTo(instance, video('b'));
        await settle();
        expect(tracks().map(track => track.src)).toEqual([window.location.origin + '/api/preview/video/b/subtitles.vtt']);
    });

    it('are added once when the video is attached again while they were asked for', async () => {
        embedded.a = film.slice(0, 2);
        external.a = [{ file: 'a.en.srt', language: 'en' }];
        const { instance, tracks } = makeInstance(video('a', { subtitles: scanned }));
        instance.attach();
        await settle();
        expect(tracks().map(track => track.label)).toEqual(['English', 'English [SDH]', 'English 2']);
    });

    it('are not added once the player is gone', async () => {
        embedded.a = film;
        const { instance, tracks } = makeInstance(video('a', { subtitles: scanned }));
        instance.componentWillUnmount();
        await settle();
        expect(tracks()).toEqual([]);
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
        expect(tracks().map(track => [track.src, track.srclang, track.label])).toEqual([
            [window.location.origin + '/api/preview/video/a/subtitles.vtt', 'en', 'Transcript'],
            [window.location.origin + '/api/preview/video/a/subtitles/external/a.en.srt', 'en', 'English'],
            [window.location.origin + '/api/preview/video/a/subtitles/external/a%20sv%20forced.srt', 'sv', 'Swedish (Forced)'],
            [window.location.origin + '/api/preview/video/a/subtitles/external/a.commentary.ass', 'und', 'commentary'],
            [window.location.origin + '/api/preview/video/a/subtitles/external/a.vtt', 'und', 'a.vtt'],
        ]);
    });

    it('take the language of the transcript when the video tells of one', () => {
        const { tracks } = makeInstance(video('a', { transcriptLanguage: 'sv' }));
        expect(tracks().map(track => [track.srclang, track.label])).toEqual([['sv', 'Transcript']]);
    });

    it('are not added to the video switched to while they were asked for', async () => {
        external.a = [{ file: 'a.en.srt', language: 'en' }];
        const { instance, tracks } = makeInstance(video('a'));
        switchTo(instance, video('b'));
        await settle();
        expect(tracks().map(track => track.src)).toEqual([window.location.origin + '/api/preview/video/b/subtitles.vtt']);
    });

    it('leave the others be when they cannot be asked for', async () => {
        globalThis.fetch = vi.fn(() => Promise.reject(new Error('offline')));
        const { tracks } = makeInstance(video('a'));
        await settle();
        expect(tracks()).toHaveLength(1);
    });
});

describe('the sound', () => {
    function makePlayer(sound, volume, muted) {
        const onSoundChange = vi.fn();
        const instance = new VideoPlayer({ sources: [video('a')], sound, onSoundChange });
        instance.media = { volume, muted };
        return { instance, onSoundChange };
    }

    it('has nothing to go by when none is remembered', () => {
        expect(makePlayer().instance.sound).toEqual({ volume: null, muted: null });
    });

    it('starts with the one remembered', () => {
        const { instance } = makePlayer({ volume: 0.35, muted: true });
        expect(instance.sound).toEqual({ volume: 0.35, muted: true });
        const media = { volume: 1, muted: false, loop: false };
        instance.setMedia(media);
        expect(media).toEqual({ volume: 0.35, muted: true, loop: false });
    });

    it('ignores what it cannot make sense of', () => {
        const { instance } = makePlayer({ volume: 7, muted: 'yes' });
        expect(instance.sound).toEqual({ volume: null, muted: null });
        const media = { volume: 1, muted: false, loop: false };
        instance.setMedia(media);
        expect(media).toEqual({ volume: 1, muted: false, loop: false });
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

    it('carries on without anyone to report to, or a video to tell of it', () => {
        const instance = new VideoPlayer({ sources: [video('a')] });
        instance.media = { volume: 0.5, muted: false };
        expect(() => instance.onPlayerVolumeChange()).not.toThrow();
        instance.media = null;
        expect(() => instance.onPlayerVolumeChange()).not.toThrow();
    });

    it('is that of the video before, and so is its repeating, in the video element of the next one', () => {
        const { instance } = makePlayer({ volume: 1, muted: false });
        const first = { volume: 1, muted: false, loop: false };
        instance.setMedia(first);
        // the sound is turned down and the video set to repeat, then another is loaded
        Object.assign(first, { volume: 0.2, muted: true, loop: true });
        instance.onPlayerVolumeChange();
        instance.setMedia(null);
        const second = { volume: 1, muted: false, loop: false };
        instance.setMedia(second);
        expect(second).toEqual({ volume: 0.2, muted: true, loop: true });
    });

    it('is given to a video element once, not again when it is handed the same one', () => {
        const { instance } = makePlayer({ volume: 0.5, muted: false });
        const media = { volume: 1, muted: false, loop: false };
        instance.setMedia(media);
        // changed since, and yet to be told of
        media.volume = 0.9;
        instance.setMedia(media);
        expect(media.volume).toBe(0.9);
    });
});

describe('starting at a time, such as of a chapter', () => {
    function start(instance, start) {
        const prevProps = instance.props;
        instance.props = { ...prevProps, start };
        instance.componentDidUpdate(prevProps);
    }

    // what plays a playlist: the HLS engine of the player, or the browser itself, as Safari does
    const engine = (instance, own = true) => { instance.adapter = { engine: own ? {} : null }; };

    it('seeks once the metadata of the video is loaded', () => {
        const { instance, seeks, media } = makeInstance(video('a'));
        start(instance, { id: 'a', time: 312.5 });
        expect(seeks).toEqual([]);
        media.readyState = 1;
        instance.onPlayerLoadedMetadata();
        expect(seeks).toEqual([312.5]);
        // and only once, not on every load of it after
        instance.onPlayerLoadedMetadata();
        expect(seeks).toEqual([312.5]);
    });

    it('seeks a video it is started with at a time', () => {
        const { instance, seeks, media } = makeInstance(video('a'), { start: { id: 'a', time: 42 } });
        expect(instance.state.source).toBe('/api/preview/video/a/a.mp4');
        media.readyState = 1;
        instance.onPlayerLoadedMetadata();
        expect(seeks).toEqual([42]);
    });

    it('seeks right away in a video playing already, and again to a time it has sought to before', () => {
        const { instance, seeks, media } = makeInstance(video('a'));
        media.readyState = 4;
        start(instance, { id: 'a', time: 60 });
        start(instance, { id: 'a', time: 60 });
        expect(seeks).toEqual([60, 60]);
    });

    it('seeks the video it is switched to, not the one playing before it', () => {
        const { instance, seeks, media } = makeInstance(video('a'));
        media.readyState = 4;
        const prevProps = instance.props;
        instance.props = { ...prevProps, sources: [video('b')], start: { id: 'b', time: 45 } };
        instance.componentDidUpdate(prevProps);
        expect(seeks).toEqual([]);
        instance.onPlayerLoadedMetadata();
        expect(seeks).toEqual([45]);
    });

    it('keeps the time through a reload of the video converted, in its playlist rather than by seeking', () => {
        const { instance, loads, seeks, media } = makeInstance(video('a'));
        start(instance, { id: 'a', time: 90 });
        instance.reload(true);
        engine(instance);
        expect(loads).toEqual(['/api/preview/video/a/master.m3u8?start=90']);
        media.readyState = 1;
        instance.onPlayerLoadedMetadata();
        expect(seeks).toEqual([]);
    });

    it('starts a video converted at the time in its playlist, rounded to the millisecond', () => {
        const { instance, loads, seeks, media } = makeInstance(video('a'));
        const prevProps = instance.props;
        instance.props = { ...prevProps, sources: [video('b', { name: 'b.mkv', extension: 'mkv' })], start: { id: 'b', time: 312.12345 } };
        instance.componentDidUpdate(prevProps);
        engine(instance);
        expect(loads).toEqual(['/api/preview/video/b/master.m3u8?start=312.123']);
        media.readyState = 1;
        instance.onPlayerLoadedMetadata();
        expect(seeks).toEqual([]);
    });

    it('starts a video converted it is started with at the time in its playlist', () => {
        const { instance, seeks, media } = makeInstance(video('b', { name: 'b.mkv', extension: 'mkv' }), { start: { id: 'b', time: 30 } });
        engine(instance);
        expect(instance.state.source).toBe('/api/preview/video/b/master.m3u8?start=30');
        media.readyState = 1;
        instance.onPlayerLoadedMetadata();
        expect(seeks).toEqual([]);
    });

    it('still seeks a video converted that the browser plays HLS of on its own, as Safari does', () => {
        const { instance, loads, seeks, media } = makeInstance(video('a'));
        const prevProps = instance.props;
        instance.props = { ...prevProps, sources: [video('b', { name: 'b.mkv', extension: 'mkv' })], start: { id: 'b', time: 312 } };
        instance.componentDidUpdate(prevProps);
        engine(instance, false);
        expect(loads).toEqual(['/api/preview/video/b/master.m3u8?start=312']);
        media.readyState = 1;
        instance.onPlayerLoadedMetadata();
        expect(seeks).toEqual([312]);
    });

    it('starts a video converted at its start without a time, or with another video\'s', () => {
        const { instance, loads } = makeInstance(video('a'));
        const prevProps = instance.props;
        instance.props = { ...prevProps, sources: [video('b', { name: 'b.mkv', extension: 'mkv' })], start: { id: 'c', time: 30 } };
        instance.componentDidUpdate(prevProps);
        switchTo(instance, video('d', { name: 'd.mkv', extension: 'mkv' }));
        expect(loads).toEqual([
            '/api/preview/video/b/master.m3u8',
            '/api/preview/video/d/master.m3u8',
        ]);
    });

    it('still seeks a video converted that is playing already to a time it is given', () => {
        const { instance, loads, seeks, media } = makeInstance(video('a', { name: 'a.mkv', extension: 'mkv' }));
        engine(instance);
        media.readyState = 4;
        start(instance, { id: 'a', time: 75 });
        expect(seeks).toEqual([75]);
        expect(loads).toEqual([]);
    });

    it('starts no other video at the time', () => {
        const { instance, seeks, media } = makeInstance(video('a'));
        start(instance, { id: 'b', time: 30 });
        const other = makeInstance(video('a'));
        start(other.instance, { id: 'a', time: 30 });
        switchTo(other.instance, video('c'));
        other.media.readyState = 1;
        other.instance.onPlayerLoadedMetadata();
        media.readyState = 1;
        instance.onPlayerLoadedMetadata();
        expect(seeks).toEqual([]);
        expect(other.seeks).toEqual([]);
    });

    it('seeks nothing without a video element', () => {
        const { instance } = makeInstance(video('a'));
        instance.media = null;
        expect(() => start(instance, { id: 'a', time: 30 })).not.toThrow();
    });
});

describe('the quality playing', () => {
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
});

describe('what the keys of the library ask of the player', () => {
    const playing = (media) => Object.assign(media, {
        paused: true,
        muted: false,
        volume: 0.5,
        play: vi.fn(() => { media.paused = false; return Promise.resolve(); }),
        pause: vi.fn(() => { media.paused = true; }),
    });

    it('seeks on and back, never to before the start', () => {
        const { instance, seeks } = makeInstance(video('a'));
        instance.seekBy(15);
        instance.seekBy(60);
        instance.seekBy(-30);
        instance.seekBy(-60);
        expect(seeks).toEqual([15, 75, 45, 0]);
    });

    it('plays a video paused and pauses one playing', () => {
        const { instance, media } = makeInstance(video('a'));
        playing(media);
        instance.togglePaused();
        expect(media.play).toHaveBeenCalledTimes(1);
        instance.togglePaused();
        expect(media.pause).toHaveBeenCalledTimes(1);
    });

    it('is not thrown by a video the browser refuses to play', async () => {
        const { instance, media } = makeInstance(video('a'));
        playing(media);
        media.play = vi.fn(() => Promise.reject(new Error('refused')));
        instance.togglePaused();
        await settle();
        expect(media.play).toHaveBeenCalledTimes(1);
    });

    it('mutes and unmutes, and turns the volume up and down within what it can be', () => {
        const { instance, media } = makeInstance(video('a'));
        playing(media);
        instance.toggleMuted();
        expect(media.muted).toBe(true);
        instance.toggleMuted();
        expect(media.muted).toBe(false);
        instance.volumeBy(0.1);
        expect(media.volume).toBeCloseTo(0.6);
        for (let i = 0; i < 6; i++) instance.volumeBy(0.1);
        expect(media.volume).toBe(1);
        for (let i = 0; i < 12; i++) instance.volumeBy(-0.1);
        expect(media.volume).toBe(0);
    });

    it('does nothing with no video element to ask it of', () => {
        const { instance } = makeInstance(video('a'));
        instance.media = null;
        expect(() => {
            instance.wake();
            instance.seekBy(15);
            instance.volumeBy(0.1);
            instance.toggleMuted();
            instance.togglePaused();
            instance.toggleFullscreen();
        }).not.toThrow();
    });
});

describe('the player on the page', () => {
    let container, root, ref;

    const element = () => container.querySelector('video');
    const tracks = () => [...container.querySelectorAll('track')].map((track) => [track.kind, track.label, track.getAttribute('srclang'), track.getAttribute('src'), track.default]);

    async function mount(props) {
        standIn();
        ref = React.createRef();
        container = document.createElement('div');
        document.body.appendChild(container);
        root = createRoot(container);
        await act(async () => { root.render(<VideoPlayer ref={ref} {...props} />); });
        await act(settle);
    }

    const rerender = async (props) => {
        await act(async () => { root.render(<VideoPlayer ref={ref} {...props} />); });
        await act(settle);
    };

    afterEach(async () => {
        await act(async () => root.unmount());
        vi.restoreAllMocks();
        document.body.innerHTML = '';
    });

    it('plays a video as it is in a video element of the skin, on its own', async () => {
        await mount({ sources: [video('a')] });
        expect(container.querySelector('.video-player > .media-skin.video-skin')).not.toBeNull();
        expect(element().getAttribute('src')).toBe('/api/preview/video/a/a.mp4');
        expect(element().hasAttribute('data-playlist')).toBe(false);
        expect(element().autoplay).toBe(true);
        expect(ref.current.media).toBe(element());
        expect(ref.current.adapter).toBeNull();
    });

    it('plays the playlist of a video converted with its HLS engine, in whichever quality the server keeps up with', async () => {
        await mount({ sources: [video('b', { name: 'b.mkv', extension: 'mkv' })] });
        expect(element().getAttribute('data-playlist')).toBe('/api/preview/video/b/master.m3u8');
        const source = JSON.parse(element().getAttribute('data-source'));
        expect(source).toMatchObject({ type: 'application/vnd.apple.mpegurl', capRenditionToPlayerSize: false });
        // no more than a minute is asked of the server ahead of the video
        expect(source.engine.hlsJs).toEqual({ maxBufferLength: 30, maxMaxBufferLength: 60 });
        expect(ref.current.adapter).toEqual({ engine: {} });
    });

    it('does not play on its own when told not to', async () => {
        await mount({ sources: [video('a')], autoplay: false });
        expect(element().autoplay).toBe(false);
    });

    it('has the thumbnails of the progress bar and the subtitles as tracks, none of which is shown until picked', async () => {
        external.a = [{ file: 'a.en.srt', language: 'en' }];
        await mount({ sources: [video('a')] });
        const origin = window.location.origin;
        expect(tracks()).toEqual([
            ['metadata', 'thumbnails', null, origin + '/api/thumbnails/a/sprite.vtt', true],
            ['subtitles', 'Transcript', 'en', origin + '/api/preview/video/a/subtitles.vtt', false],
            ['subtitles', 'English', 'en', origin + '/api/preview/video/a/subtitles/external/a.en.srt', false],
        ]);
    });

    it('starts with the sound remembered, and tells of a change of it', async () => {
        const onSoundChange = vi.fn();
        await mount({ sources: [video('a')], sound: { volume: 0.35, muted: true }, onSoundChange });
        expect([element().volume, element().muted]).toEqual([0.35, true]);
        await act(async () => { element().dispatchEvent(new Event('volumechange')); });
        expect(onSoundChange).not.toHaveBeenCalled();
        element().volume = 0.6;
        await act(async () => { element().dispatchEvent(new Event('volumechange')); });
        expect(onSoundChange).toHaveBeenCalledWith({ volume: 0.6, muted: true });
    });

    it('plays a video the browser cannot play as it is converted instead, with the sound and the repeating it had', async () => {
        await mount({ sources: [video('a')], sound: { volume: 0.35, muted: false } });
        const first = element();
        first.loop = true;
        Object.defineProperty(first, 'error', { value: { code: 4 } });
        await act(async () => { first.dispatchEvent(new Event('error')); });
        expect(element()).not.toBe(first);
        expect(element().getAttribute('data-playlist')).toBe('/api/preview/video/a/master.m3u8');
        expect([element().volume, element().muted, element().loop]).toEqual([0.35, false, true]);
        // its thumbnails and subtitles are those it had
        expect(tracks().map(([, label]) => label)).toEqual(['thumbnails', 'Transcript']);
    });

    it('plays the video it is switched to in a video element of its own, with its own tracks', async () => {
        await mount({ sources: [video('a')] });
        const first = element();
        await rerender({ sources: [video('b', { subtitles: JSON.stringify([{ Index: 2, Language: 'eng' }]) })] });
        expect(element()).not.toBe(first);
        expect(element().getAttribute('src')).toBe('/api/preview/video/b/b.mp4');
        const origin = window.location.origin;
        expect(tracks().map(([, label, , src]) => [label, src])).toEqual([
            ['thumbnails', origin + '/api/thumbnails/b/sprite.vtt'],
            ['English', origin + '/api/preview/video/b/subtitles/2.vtt'],
        ]);
    });

    it('keeps the video element of a video that only changed in its details', async () => {
        await mount({ sources: [video('a')] });
        const first = element();
        await rerender({ sources: [video('a', { flags: ['Favorite'] })] });
        expect(element()).toBe(first);
    });

    it('seeks to where it is to start at once the metadata of the video is loaded', async () => {
        await mount({ sources: [video('a')], start: { id: 'a', time: 42 } });
        const seeks = [];
        Object.defineProperty(element(), 'currentTime', { get: () => 0, set: (time) => { seeks.push(time); } });
        Object.defineProperty(element(), 'readyState', { get: () => 1 });
        await act(async () => { element().dispatchEvent(new Event('loadedmetadata')); });
        expect(seeks).toEqual([42]);
    });

    it('fills the viewer when it is expanded', async () => {
        await mount({ sources: [video('a')], className: 'mine' });
        expect(container.firstChild.className).toBe('mine video-player');
        await rerender({ sources: [video('a')], className: 'mine', expanded: true });
        expect(container.firstChild.className).toBe('mine video-player expanded');
    });

    it('goes full screen and back, and shows its controls, by the store of the player', async () => {
        await mount({ sources: [video('a')] });
        const store = ref.current.store;
        expect(typeof store.state.requestFullscreen).toBe('function');
        expect(typeof store.state.toggleControls).toBe('function');
        const asked = [];
        ref.current.store = {
            state: {
                isFullscreen: false,
                requestFullscreen: () => { asked.push('request'); return Promise.reject(new Error('refused')); },
                exitFullscreen: () => { asked.push('exit'); return Promise.resolve(); },
                toggleControls: (show) => { asked.push(['controls', show]); },
            },
        };
        ref.current.toggleFullscreen();
        ref.current.store.state.isFullscreen = true;
        ref.current.toggleFullscreen();
        ref.current.wake();
        await act(settle);
        expect(asked).toEqual(['request', 'exit', ['controls', true]]);
        ref.current.store = store;
        // the controls of the player itself are shown without a complaint
        expect(() => ref.current.wake()).not.toThrow();
    });

    it('has no store once it is closed', async () => {
        await mount({ sources: [video('a')] });
        const player = ref.current;
        await act(async () => root.render(null));
        expect(player.store).toBeNull();
        expect(() => { player.wake(); player.toggleFullscreen(); }).not.toThrow();
    });

    describe('a key pressed in it', () => {
        let heard;
        const hear = (event) => heard.push(event.key);
        const press = (target, key, init = {}) => act(async () => {
            target.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...init }));
        });

        beforeEach(() => {
            heard = [];
            document.addEventListener('keydown', hear);
        });

        afterEach(() => document.removeEventListener('keydown', hear));

        // a video with a length, as the progress bar of one with none takes no keys at all
        const loaded = async () => {
            Object.defineProperty(element(), 'duration', { get: () => 100, configurable: true });
            await act(async () => ['durationchange', 'loadedmetadata'].forEach((type) => element().dispatchEvent(new Event(type))));
            expect(container.querySelector('[role="slider"]').getAttribute('aria-disabled')).not.toBe('true');
        };

        it('is left to the library when the player does nothing by it', async () => {
            await mount({ sources: [video('a')] });
            const button = container.querySelector('button.media-mute-button');
            for (const key of ['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'x']) await press(button, key);
            await loaded();
            // space on the progress bar plays or pauses, which is the library's to do
            await press(container.querySelector('[role="slider"]'), ' ');
            expect(heard).toEqual(['ArrowLeft', 'ArrowRight', 'ArrowUp', 'ArrowDown', 'x', ' ']);
        });

        it('goes no further when it presses a button of the player', async () => {
            await mount({ sources: [video('a')] });
            const button = container.querySelector('button.media-mute-button');
            await press(button, ' ');
            await press(button, 'Enter');
            expect(heard).toEqual([]);
        });

        it('goes no further when the player acted on it', async () => {
            await mount({ sources: [video('a')] });
            const muted = vi.fn();
            Object.defineProperty(element(), 'muted', { get: () => false, set: muted, configurable: true });
            // a key the player has a shortcut for, pressed with the player in focus
            await press(container.querySelector('button.media-play-button'), 'm', { code: 'KeyM' });
            expect(muted).toHaveBeenCalledWith(true);
            // and one the progress bar is moved by
            await loaded();
            await press(container.querySelector('[role="slider"]'), 'ArrowRight');
            expect(heard).toEqual([]);
        });
    });
});
