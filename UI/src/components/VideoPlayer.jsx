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
import videojs from 'video.js';
import { isEqual } from 'lodash';
import { extract } from '../utils';
import "jb-videojs-hls-quality-selector";
import '../plugins/video.js/videojs-vtt-thumbnails';
import '../plugins/video.js/videojs-ab-loop';

export class VideoPlayer extends React.Component {

    constructor(props) {
        super(props);
        this.player = null;
        this.videoJsContainer = React.createRef();
    }

    componentDidMount() {
        this.attempt = 0;
        if (!this.player) {
            const sound = this.sound;
            const sources = this.sources(this.props.sources);
            // start muted when it was left so, or the sound would be heard until the player is ready
            const options = { ...this.props.options, sources, ...((sound.muted != null) && { muted: sound.muted }) };
            const videoElement = document.createElement('video-js');
            videoElement.classList.add('vjs-big-play-centered');
            if (this.videoJsContainer.current) {
                this.videoJsContainer.current.appendChild(videoElement);
                this.player = videojs(videoElement, options, this.onPlayerReady.bind(this));
                if (sound.volume != null) this.player.volume(sound.volume);
                // only once the remembered sound is in place, or the defaults of the player would replace it
                this.player.ready(() => this.player.on('volumechange', this.onPlayerVolumeChange.bind(this)));
                this.player.abLoop();
                this.player.on('loadstart', this.onPlayerLoadStart.bind(this));
                this.player.on('loadeddata', this.onPlayerLoadedData.bind(this));
                this.player.on('error', this.onPlayerError.bind(this));
                this.player.on('loadedmetadata', this.onPlayerLoadedMetadata.bind(this));
                if (this.props.sources.length === 1) {
                    this.player.hlsQualitySelector({
                        vjsIconClass: "vjs-icon-cog",
                        displayCurrentQuality: false,
                    });
                    // the plugin is in place once the player is ready, as it puts it then
                    this.player.ready(() => this.switchQualityAtOnce());
                    // the picture changes size as the quality playing does, and has none while loading
                    this.player.on(['resize', 'loadstart', 'loadedmetadata'], () => this.showQuality());
                    // the menu of the qualities is as tall as the player has room for
                    this.player.ready(() => this.measure());
                    this.player.on(['playerresize', 'fullscreenchange'], () => this.measure());
                }
                this.attach();
                this.start(this.props.start);
            }
        }
    }

    /**
     * Have a quality picked in the cog played at once, whether one by hand or the player's own pick
     * of them all. The selector only enables the quality picked and disables the others, which
     * leaves the player playing what it has buffered of the one before, as long as half a minute.
     */
    switchQualityAtOnce() {
        const selector = this.player?.hlsQualitySelector;
        if (typeof selector?.setQuality !== 'function' || selector.switchesAtOnce) return;
        const setQuality = selector.setQuality.bind(selector);
        selector.setQuality = (quality) => {
            setQuality(quality);
            this.playQualityAtOnce();
            this.showQuality();
        };
        selector.switchesAtOnce = true;
    }

    /**
     * Drop what's buffered and load the quality the player picks now, of those enabled, from where
     * it's playing. Its own fast quality change does so only for a quality whose playlist it has
     * yet to load: of one it has already, it switches to it after what's buffered, and leaves the
     * next change of quality, even one of the automatic choice, to drop what's buffered then.
     */
    playQualityAtOnce() {
        const player = this.player;
        const controller = player?.tech?.({ IWillNotUseThisInPlugins: true })?.vhs?.playlistController_;
        const loader = controller?.mainPlaylistLoader_;
        if ((typeof controller?.selectPlaylist !== 'function') || (typeof loader?.media !== 'function')) return;
        // the player's own change comes a tenth of a second after the selector enabled a quality,
        // to the last one it enabled. Asked for again, it's to the one the player picks, which is
        // the one it's playing by then, so it does nothing
        controller.fastQualityChange_?.();
        if ((typeof controller.switchMedia_ !== 'function') || (typeof controller.runFastQualitySwitch_ !== 'function')) return;
        const media = controller.selectPlaylist();
        if (!media) return;
        if (media === loader.media()) {
            // it's loading that quality already, so nothing is dropped unless another is on screen yet
            const size = media.attributes?.RESOLUTION;
            if (!size || ((size.width === player.videoWidth?.()) && (size.height === player.videoHeight?.()))) return;
        } else {
            controller.switchMedia_(media, 'fast-quality');
        }
        // a playlist it has is switched to by now, and one it hasn't once it's loaded
        if (loader.media() === media) controller.runFastQualitySwitch_();
        else controller.waitingForFastQualityPlaylistReceived_ = true;
    }

    /**
     * Tell the stylesheet how tall the player is, for the menu of the qualities to take the room
     * there is above the controls rather than the few rows video.js gives the menu of a player
     * that isn't wide, which left the automatic choice at its end out of sight.
     */
    measure() {
        const player = this.player;
        const height = player?.currentHeight?.();
        if (height > 0) player.el?.()?.style?.setProperty?.('--player-height', `${height}px`);
    }

    /**
     * What the quality playing is called beside the cog: the short side of the picture, as the
     * qualities are called in its menu, in parentheses after "Auto" when the player picked it on
     * its own, as in "Auto (1080p)".
     */
    static quality(automatic, width, height, auto = 'Auto') {
        const pixels = Math.min(width, height);
        if (!(pixels > 0)) return '';
        return automatic ? `${auto} (${pixels}p)` : `${pixels}p`;
    }

    /**
     * Show the quality playing beside the cog, which its menu doesn't tell of the automatic choice.
     * It's that of the picture on screen rather than the one the player is loading, which is up to
     * half a minute ahead of it, and nothing of a video that has no qualities to pick from.
     */
    showQuality() {
        const player = this.player;
        const button = player?.el?.()?.querySelector?.('.vjs-quality-selector > button');
        if (!button) return;
        let label = button.querySelector('.vjs-quality-playing');
        if (!label) {
            label = document.createElement('span');
            label.className = 'vjs-quality-playing';
            button.appendChild(label);
        }
        const levels = Array.from(player.qualityLevels?.() ?? []);
        // a quality picked by hand is the only one left enabled
        const automatic = (levels.length < 2) || (levels.filter(level => level.enabled).length !== 1);
        const text = levels.length ? VideoPlayer.quality(automatic, player.videoWidth(), player.videoHeight(), player.localize('Auto')) : '';
        if (label.textContent !== text) label.textContent = text;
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
        if (!pending || !this.player) return;
        if (pending.id !== this.props.sources[0]?.id) {
            this.pending = null;
            return;
        }
        // nothing can be sought before the metadata of the video is loaded
        if (this.player.readyState() < 1) return;
        this.pending = null;
        // the playlist of a video converted starts the player's own HLS engine there itself, and
        // seeking too would have the segment it starts at converted twice, but a browser playing
        // HLS of its own, as Safari does, is sought as any other
        if ((pending === this.started) && this.player.tech?.({ IWillNotUseThisInPlugins: true })?.vhs) return;
        this.player.currentTime(pending.time);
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
        if (typeof this.player.vttThumbnails?.src === 'function') {
            // the plugin has already been initialized for a previous source
            this.player.vttThumbnails.src(thumbnails);
        } else {
            this.player.vttThumbnails({
                src: thumbnails,
                showTimestamp: false,
            });
        }
        // unlike vttThumbnails/hlsQualitySelector, addRemoteTextTrack needs the tech to be attached,
        // which isn't guaranteed immediately after construction - called too early it silently
        // no-ops, so it must wait for the player to be ready.
        this.player.ready(() => {
            // the source may have changed again while waiting
            if (this.props.sources[0] !== source) return;
            // drop the subtitles of the previous source
            const tracks = this.player.remoteTextTracks();
            for (let index = (tracks?.length ?? 0) - 1; index >= 0; index--) {
                this.player.removeRemoteTextTrack(tracks[index]);
            }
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
            const current = () => this.player && !this.player.isDisposed?.() && (this.attaching === attaching) && (this.props.sources[0] === source);
            if (embedded.length > 0) {
                // the video has its own subtitle streams - use those instead of a
                // whisper transcript, one track per embedded stream.
                const indexed = embedded.map((subtitle) => ({ index: subtitle.Index, language: subtitle.Language }));
                this.attachEmbedded(source, indexed, current).then(() => this.attachExternal(source, current));
            } else {
                this.player.addRemoteTextTrack({
                    kind: "subtitles",
                    src: window.location.origin + "/api/preview/video/" + source.id + "/subtitles.vtt",
                    srclang: source.transcriptLanguage || "en",
                    label: "Transcript",
                    default: false,
                }, false);
                this.attachExternal(source, current);
            }
        });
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
     * A subtitle can't be given another name once it's added, so they're added when it's known.
     */
    attachEmbedded(source, indexed, current) {
        const add = (subtitles) => {
            if (!current()) return;
            const labels = VideoPlayer.subtitleLabels(subtitles, this.subtitleLabels());
            subtitles.forEach((subtitle, index) => {
                this.player.addRemoteTextTrack({
                    kind: "subtitles",
                    src: window.location.origin + "/api/preview/video/" + source.id + "/subtitles/" + subtitle.index + ".vtt",
                    srclang: subtitle.language || "und",
                    label: labels[index],
                    default: false,
                }, false);
            });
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
        const tracks = this.player?.remoteTextTracks?.();
        return Array.from({ length: tracks?.length ?? 0 }, (_, index) => tracks[index]?.label).filter(Boolean);
    }
    attachExternal(source, current = () => this.player && !this.player.isDisposed?.() && (this.props.sources[0] === source)) {
        return fetch("/api/preview/video/" + source.id + "/subtitles.json")
            .then((response) => response.ok ? response.json() : [])
            .then((subtitles) => {
                // the source may have changed, or the player gone, while they were asked for
                if (!current()) return;
                const beside = (Array.isArray(subtitles) ? subtitles : []).filter((subtitle) => subtitle?.file);
                const labels = VideoPlayer.subtitleLabels(beside, this.subtitleLabels());
                beside.forEach((subtitle, index) => {
                    this.player.addRemoteTextTrack({
                        kind: "subtitles",
                        src: window.location.origin + "/api/preview/video/" + source.id + "/subtitles/external/" + encodeURIComponent(subtitle.file),
                        srclang: subtitle.language || "und",
                        label: labels[index],
                        default: false,
                    }, false);
                });
            })
            .catch(() => {});
    }

    // destroy player on unmount
    componentWillUnmount() {
        if (this.player && !this.player.isDisposed()) {
            this.player.dispose();
            this.player = null;
        }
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
        const sound = { volume: this.player.volume(), muted: this.player.muted() };
        // the store hears of a change only, as dragging the volume reports the same one over and over
        if (isEqual(sound, this.reported ?? this.sound)) return;
        this.reported = sound;
        this.props.onSoundChange?.(sound);
    }

    onPlayerReady() { }

    onPlayerLoadStart() { }

    onPlayerLoadedData() { }

    onPlayerError() {
        let error = this.player.error();
        // check if the error code is 4 (MEDIA_ERR_SRC_NOT_SUPPORTED)
        if (error && error.code === MediaError.MEDIA_ERR_SRC_NOT_SUPPORTED) {
            this.player.error(null); // clear the error state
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

    reload(force = false) {
        let sources = this.sources(this.props.sources, force);
        this.player.autoplay(this.props.options.autoplay);
        if (sources) this.player.src(sources);
    }

    // wrap the player in a div with a `data-vjs-player` attribute so videojs won't create additional wrapper in the DOM
    // see https://github.com/videojs/video.js/pull/3856
    render() {
        return (
            <div ref={this.videoJsContainer} className={cx(this.props.className, "video-player")} data-vjs-player />
        )
    }
}
