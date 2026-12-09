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

import { describe, it, expect, vi } from 'vitest';
import { VideoPlayer } from './VideoPlayer';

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
        expect(instance.player.src.mock.calls[0][0]).toEqual(['/api/preview/video/a/original.m3u8']);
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
            '/api/preview/video/a/original.m3u8',
            '/api/preview/video/b/b.mp4',
            '/api/preview/video/b/original.m3u8',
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
});
