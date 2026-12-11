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

import React from 'react';
import cx from 'classnames';
import { isEqual } from 'lodash';
import { VideoPlayer as Player, Video, usePlayer } from '@videojs/react/video';
import { HlsJsVideo } from '@videojs/react/media/hlsjs-video';
import { VideoSkin } from './videojs/video/skin';
import { quality } from './videojs/quality/quality';
import { extract } from '../utils';

// what the video is of once it failed to load, as MediaError.MEDIA_ERR_SRC_NOT_SUPPORTED
const MEDIA_ERR_SRC_NOT_SUPPORTED = 4;

// what a playlist is told to the player as, for it not to go by the name of its file
const PLAYLIST = 'application/vnd.apple.mpegurl';

// what a press of space or enter on is the pressing of it itself, rather than a key for the video
const PRESSED = 'button, a[href], [role="button"], [role^="menuitem"]';

/**
 * Tells of the store of the player it's inside, which is what's asked for the player to go
 * full screen or to show its controls.
 */
function Store({ onStore }) {
    const store = usePlayer();
    React.useEffect(() => {
        onStore(store);
        return () => onStore(null);
    }, [store, onStore]);
    return null;
}

export class VideoPlayer extends React.Component {

    static defaultProps = {
        autoplay: true,
    };

    constructor(props) {
        super(props);
        // the video element, and what plays a playlist in it, which a video played as it is has none of
        this.media = null;
        this.adapter = null;
        this.store = null;
        // the subtitles of the source, as they're added
        this.tracks = [];
        this.attempt = 0;
        const sources = this.sources(props.sources);
        this.state = {
            source: sources?.[0] ?? null,
            // counts the loads, each of which is played by a video element of its own
            load: 0,
            thumbnails: null,
            subtitles: [],
        };
        this.setMedia = this.setMedia.bind(this);
        this.setAdapter = this.setAdapter.bind(this);
        this.setStore = this.setStore.bind(this);
        this.onKeyDown = this.onKeyDown.bind(this);
        this.onPlayerError = this.onPlayerError.bind(this);
        this.onPlayerVolumeChange = this.onPlayerVolumeChange.bind(this);
        this.onPlayerLoadedMetadata = this.onPlayerLoadedMetadata.bind(this);
    }

    componentDidMount() {
        this.mounted = true;
        this.attach();
        this.start(this.props.start);
    }

    componentWillUnmount() {
        this.mounted = false;
    }

    /**
     * Whether a source is the playlist of a video converted rather than the video itself.
     */
    static isPlaylist(source) {
        return /\/master\.m3u8(\?.*)?$/.test(source ?? '');
    }

    /**
     * What the quality playing is called beside the cog: the short side of the picture, as the
     * qualities are called in its menu, in parentheses after "Auto" when the player picked it on
     * its own, as in "Auto (1080p)".
     */
    static quality(automatic, width, height, auto = 'Auto') {
        return quality(automatic, width, height, auto);
    }

    /**
     * Take the video element of the source loaded, which is another with every load, and give
     * it the sound and the repeating of the one before it: the remembered sound at first.
     */
    setMedia(media) {
        if (media && (media !== this.heard)) {
            // once, as an element may be given again that has been given a sound of its own since
            this.heard = media;
            const { volume, muted } = this.reported ?? this.sound;
            if (volume != null) media.volume = volume;
            if (muted != null) media.muted = muted;
            if (this.looping != null) media.loop = this.looping;
        } else if (!media && this.media) {
            this.looping = this.media.loop;
        }
        this.media = media;
    }

    setAdapter(adapter) {
        this.adapter = adapter;
    }

    /**
     * Seek to where the video is to start at, such as a chapter of it, once it's known how long it
     * is, which is right away when it's playing already. It's kept until then, even through a
     * reload of the video converted, and dropped once another video is played.
     */
    start(start, now = true) {
        if (!start || (start.id !== this.props.sources[0]?.id)) return;
        this.pending = start;
        if (now) this.seek();
    }

    seek() {
        const pending = this.pending;
        if (!pending || !this.media) return;
        if (pending.id !== this.props.sources[0]?.id) {
            this.pending = null;
            return;
        }
        // nothing can be sought before the metadata of the video is loaded
        if (this.media.readyState < 1) return;
        this.pending = null;
        // the playlist of a video converted starts the player's own HLS engine there itself, and
        // seeking too would have the segment it starts at converted twice, but a browser playing
        // HLS of its own, as Safari does, is sought as any other
        if ((pending === this.started) && this.adapter?.engine) return;
        this.media.currentTime = pending.time;
    }

    onPlayerLoadedMetadata() {
        this.seek();
    }

    /**
     * Point what accompanies the video, i.e. the thumbnails of the progress bar and the subtitles, at
     * the current source. Called again when the source changes so they don't stay those of the previous one.
     */
    attach() {
        if (this.props.sources.length !== 1) return;
        const source = this.props.sources[0];
        const thumbnails = window.location.origin + "/api/thumbnails/" + source.id + "/sprite.vtt";
        // drop the subtitles of the previous source
        this.tracks = [];
        let embedded = [];
        try {
            embedded = source.subtitles ? JSON.parse(source.subtitles) : [];
        } catch {
            embedded = [];
        }
        if (!Array.isArray(embedded)) embedded = [];
        // what's asked for below is of this attaching alone: a later one drops what this
        // one added and adds its own, so that no subtitle is ever there twice
        const attaching = this.attaching = (this.attaching ?? 0) + 1;
        const current = () => (this.mounted !== false) && (this.attaching === attaching) && (this.props.sources[0] === source);
        if (embedded.length > 0) {
            // the video has its own subtitle streams - use those instead of a
            // whisper transcript, one track per embedded stream.
            const indexed = embedded.map((subtitle) => ({ index: subtitle.Index, language: subtitle.Language }));
            this.setState({ thumbnails, subtitles: [] });
            this.attachEmbedded(source, indexed, current).then(() => this.attachExternal(source, current));
        } else {
            this.addSubtitles([{
                src: window.location.origin + "/api/preview/video/" + source.id + "/subtitles.vtt",
                srclang: source.transcriptLanguage || "en",
                label: "Transcript",
            }], { thumbnails });
            this.attachExternal(source, current);
        }
    }

    /**
     * Add subtitles to those of the source, none of which is shown until it's picked, which is
     * when it's loaded: a video may have dozens, each of which the server reads the whole video
     * for and the browser stops to take in.
     */
    addSubtitles(subtitles, state = {}) {
        this.tracks = [...this.tracks, ...subtitles.map((subtitle) => ({ kind: "subtitles", ...subtitle, default: false }))];
        this.setState({ ...state, subtitles: this.tracks });
    }

    /**
     * The name of a language of the code a subtitle tells it by, such as eng, the code itself
     * when it has no name, or nothing when it tells of none.
     */
    static language(code) {
        // und is what a stream of no language is given
        if (!code || (code.toLowerCase() === 'und')) return null;
        try {
            const name = new Intl.DisplayNames(['en'], { type: 'language' }).of(code);
            return (name && (name.toLowerCase() !== code.toLowerCase())) ? name : code.toUpperCase();
        } catch {
            return code.toUpperCase();
        }
    }
    /**
     * The names the subtitles are listed by in the menu, each of its own: the language, with the
     * title the video gives it when that tells more, such as English [SDH] or Portuguese
     * (Português), and a number where two would still be the same.
     */
    static subtitleLabels(subtitles, taken = []) {
        const used = new Set(taken);
        return subtitles.map((subtitle) => {
            const language = VideoPlayer.language(subtitle.language);
            const title = (typeof subtitle.title === 'string') ? subtitle.title.trim() : '';
            let label = language ?? subtitle.file ?? 'Subtitles';
            if (title) {
                // a title that names the language already says all the language would: English
                // [SDH] does, and Italiano, which only starts as Italian does, doesn't
                const named = language && new RegExp(`(^|[^\\p{L}])${language.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}($|[^\\p{L}])`, 'iu').test(title);
                label = (!language || named) ? title : `${language} (${title})`;
            }
            if (subtitle.forced && !/forced/i.test(label)) label = `${label} (Forced)`;
            let unique = label;
            for (let number = 2; used.has(unique); number++) unique = `${label} ${number}`;
            used.add(unique);
            return unique;
        });
    }
    /**
     * Adds the subtitles in the video, as the video has them now when that can be asked, for the
     * titles that tell two of a language apart, and as it had them when it was scanned otherwise.
     */
    attachEmbedded(source, indexed, current) {
        const add = (subtitles) => {
            if (!current()) return;
            const labels = VideoPlayer.subtitleLabels(subtitles, this.subtitleLabels());
            this.addSubtitles(subtitles.map((subtitle, index) => ({
                src: window.location.origin + "/api/preview/video/" + source.id + "/subtitles/" + subtitle.index + ".vtt",
                srclang: subtitle.language || "und",
                label: labels[index],
            })));
        };
        return fetch("/api/preview/video/" + source.id + "/subtitles/embedded.json")
            .then((response) => response.ok ? response.json() : null)
            .then((subtitles) => (Array.isArray(subtitles) ? subtitles.filter((subtitle) => Number.isInteger(subtitle?.index)) : []), () => [])
            .then((subtitles) => add((subtitles.length > 0) ? subtitles : indexed));
    }
    /**
     * The names of the subtitles the player has now.
     */
    subtitleLabels() {
        return this.tracks.map((track) => track.label).filter(Boolean);
    }
    attachExternal(source, current = () => (this.mounted !== false) && (this.props.sources[0] === source)) {
        return fetch("/api/preview/video/" + source.id + "/subtitles.json")
            .then((response) => response.ok ? response.json() : [])
            .then((subtitles) => {
                // the source may have changed, or the player gone, while they were asked for
                if (!current()) return;
                const beside = (Array.isArray(subtitles) ? subtitles : []).filter((subtitle) => subtitle?.file);
                if (beside.length === 0) return;
                const labels = VideoPlayer.subtitleLabels(beside, this.subtitleLabels());
                this.addSubtitles(beside.map((subtitle, index) => ({
                    src: window.location.origin + "/api/preview/video/" + source.id + "/subtitles/external/" + encodeURIComponent(subtitle.file),
                    srclang: subtitle.language || "und",
                    label: labels[index],
                })));
            })
            .catch(() => {});
    }

    componentDidUpdate(prevProps) {
        let reloaded = false;
        if (!isEqual(this.props.sources, prevProps.sources)) {
            // a reload becomes necessary only when the fullPath of one or more sources have changed
            let reload = prevProps.sources.reduce((previousValue, currentValue, currentIndex) => {
                if (currentIndex >= this.props.sources.length) return true;
                return (previousValue | (extract(null, currentValue, "fullPath") !== extract(null, this.props.sources, currentIndex, "fullPath")))
            }, false)
            if (reload) {
                // the attempts count the retries of a source that fails to play, a new one starts over
                this.attempt = 0;
                this.reload();
                this.attach();
                reloaded = true;
            }
        }
        // a video just loaded is sought once its metadata is, not the one playing before it
        if (this.props.start !== prevProps.start) this.start(this.props.start, !reloaded);
    }

    /**
     * The volume and whether the sound was muted when a player was last used, if any.
     */
    get sound() {
        const { volume, muted } = this.props.sound ?? {};
        return {
            volume: (Number.isFinite(volume) && (volume >= 0) && (volume <= 1)) ? volume : null,
            muted: (typeof muted === 'boolean') ? muted : null,
        };
    }

    onPlayerVolumeChange() {
        if (!this.media) return;
        const sound = { volume: this.media.volume, muted: this.media.muted };
        // the store hears of a change only, as dragging the volume reports the same one over and over
        if (isEqual(sound, this.reported ?? this.sound)) return;
        this.reported = sound;
        this.props.onSoundChange?.(sound);
    }

    setStore(store) {
        this.store = store;
    }

    /**
     * Shows the controls as a move of the mouse over the player does, for what a key did to the
     * video to be seen.
     */
    wake() {
        this.store?.state.toggleControls?.(true);
    }

    toggleFullscreen() {
        const state = this.store?.state;
        if (!state?.requestFullscreen) return;
        // a browser that refuses says so in the promise, which there's nothing to do about
        Promise.resolve(state.isFullscreen ? state.exitFullscreen() : state.requestFullscreen()).catch(() => {});
    }

    toggleMuted() {
        if (this.media) this.media.muted = !this.media.muted;
    }

    togglePaused() {
        if (!this.media) return;
        if (this.media.paused) {
            Promise.resolve(this.media.play()).catch(() => {});
        } else {
            this.media.pause();
        }
    }

    /**
     * Moves the video as many seconds on, or back when there are fewer than none.
     */
    seekBy(seconds) {
        if (this.media) this.media.currentTime = Math.max(0, this.media.currentTime + seconds);
    }

    /**
     * Turns the volume up by as much, or down when it's less than nothing.
     */
    volumeBy(step) {
        if (this.media) this.media.volume = Math.min(Math.max(this.media.volume + step, 0), 1);
    }

    /**
     * A key the player acted on itself goes no further, as whatever listens for keys beyond it,
     * the library for one, would act on it again: seek twice, or pause what a press of space on
     * the play button has just played.
     */
    onKeyDown(event) {
        const pressed = ((event.key === ' ') || (event.key === 'Enter')) && event.target.matches?.(PRESSED);
        if (event.nativeEvent.defaultPrevented || pressed) event.stopPropagation();
    }

    /**
     * A video the browser can't play as it is, is played converted instead. Any other error, and
     * one of a video converted already, is left for the player to tell of.
     */
    onPlayerError() {
        const error = this.media?.error;
        if (error && (error.code === MEDIA_ERR_SRC_NOT_SUPPORTED)) {
            this.reload(true); // try to reload the player forcing format conversion
        }
    }

    sources(items, force = false) {
        this.attempt++;
        // a maximum of two attempts are enough to give up
        if (this.attempt > 2) return null;
        return items.map((item) => {
            if (force) return this.playlist(item);
            switch (item.extension) {
                case "wmv":
                case "flv":
                case "mov":
                case "avi":
                case "asf":
                case "vob":
                case "mkv":
                    return this.playlist(item);
                default:
                    return "/api/preview/video/" + item.id + "/" + item.name;
            }
        });
    }

    /**
     * The master playlist of a video converted, telling where it's to start at if not at its start,
     * so the player loads the segments from there rather than the first one only to seek away from
     * it, which would be converted for nothing.
     */
    playlist(item) {
        const start = this.props.start;
        const time = (start?.id === item.id) ? Number(start.time) : 0;
        const query = (Number.isFinite(time) && (time > 0)) ? "?start=" + Math.round(time * 1000) / 1000 : "";
        if (query) this.started = start;
        return "/api/preview/video/" + item.id + "/master.m3u8" + query;
    }

    /**
     * Load the sources anew, converted when forced to, unless they've been given up on.
     */
    reload(force = false) {
        const sources = this.sources(this.props.sources, force);
        if (sources) this.setState((state) => ({ source: sources[0] ?? null, load: state.load + 1 }));
    }

    /**
     * What plays the source: the player's HLS engine a playlist, where the browser plays none of
     * its own, and the browser itself anything else.
     */
    video() {
        const { source, load, thumbnails, subtitles } = this.state;
        if (!source) return null;
        const props = {
            ref: this.setMedia,
            autoPlay: !!this.props.autoplay,
            playsInline: true,
            onVolumeChange: this.onPlayerVolumeChange,
            onLoadedMetadata: this.onPlayerLoadedMetadata,
        };
        const tracks = [
            // the thumbnails of the progress bar
            thumbnails ? <track key={thumbnails} kind="metadata" label="thumbnails" src={thumbnails} default /> : null,
            ...subtitles.map((subtitle) => <track key={subtitle.src} kind={subtitle.kind} src={subtitle.src} srcLang={subtitle.srclang} label={subtitle.label} />),
        ];
        if (!VideoPlayer.isPlaylist(source)) return <Video key={load} {...props} src={source} onError={this.onPlayerError}>{tracks}</Video>;
        // the same one for as long as the playlist is, or it would be loaded again
        if (this.playing?.src !== source) {
            this.playing = {
                src: source,
                type: PLAYLIST,
                // pick the quality the server keeps up with, which is the copy of a video when
                // it can be copied, rather than one no larger than the player
                capRenditionToPlayerSize: false,
                // have no more than the next minute asked of the server, which converts every
                // segment as it's asked for, rather than as much as ten of them ahead
                engine: { hlsJs: { maxBufferLength: 30, maxMaxBufferLength: 60 } },
            };
        }
        return <HlsJsVideo key={load} {...props} mediaRef={this.setAdapter} source={this.playing}>{tracks}</HlsJsVideo>;
    }

    render() {
        return (
            <div className={cx(this.props.className, "video-player", { expanded: this.props.expanded })} onKeyDown={this.onKeyDown}>
                <Player>
                    <Store onStore={this.setStore} />
                    <VideoSkin>
                        {this.video()}
                    </VideoSkin>
                </Player>
            </div>
        )
    }
}
