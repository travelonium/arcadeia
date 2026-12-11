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

/**
 * A time as it's told in the status of the loop, such as 1:05 or 1:02:03.
 */
export function formatTime(seconds) {
    if (!Number.isFinite(seconds)) return '0:00';
    const total = Math.floor(Math.abs(seconds));
    const hours = Math.floor(total / 3600);
    const minutes = Math.floor(total / 60) % 60;
    const rest = String(total % 60).padStart(2, '0');
    return (hours > 0) ? `${hours}:${String(minutes).padStart(2, '0')}:${rest}` : `${minutes}:${rest}`;
}

// what the media tells of that the loop goes by
const EVENTS = ['loadstart', 'emptied', 'durationchange', 'loadedmetadata', 'timeupdate', 'seeked', 'play', 'pause', 'ended'];

/**
 * The repeating of a part of a video, from a point A to a point B picked on its progress bar.
 * It's off until it's toggled, then takes the point it starts at and the one it ends at, and
 * is active from there on, when the video is kept between the two until it's cleared.
 *
 * It goes by the media of the player alone, an HTMLMediaElement or what stands in for one, so
 * it knows nothing of the player around it or of how it's shown.
 */
export class ABLoop {

    /**
     * @param {object} [options]
     * @param {(loop: boolean) => void} [options.setLoop] Turns the repeating of the whole video on or off, which the player does itself when it's given no way to.
     */
    constructor({ setLoop } = {}) {
        this.phase = 'off';
        this.start = null;
        this.end = null;
        this.note = '';
        this.media = null;
        this.scrubbing = false;
        this.setLoop = setLoop;
        this.listeners = new Set();
        this.snapshot = this.read();
        this.handle = this.handle.bind(this);
    }

    /**
     * Go by a media, or by none once it's gone.
     */
    attach(media) {
        if (media === this.media) return;
        this.detach();
        this.media = media ?? null;
        if (!this.media) return;
        EVENTS.forEach(type => this.media.addEventListener(type, this.handle));
        this.watch();
        this.update();
    }

    detach() {
        if (this.media) EVENTS.forEach(type => this.media.removeEventListener(type, this.handle));
        clearInterval(this.timer);
        this.timer = null;
        this.media = null;
        this.scrubbing = false;
        this.phase = 'off';
        this.start = this.end = null;
        this.note = '';
        this.update();
    }

    handle(event) {
        switch (event.type) {
            case 'loadstart':
            case 'emptied':
                this.clear();
                break;
            case 'durationchange':
            case 'loadedmetadata':
                if (!this.available() || ((this.start !== null) && (this.start >= this.media.duration)) || (this.end > this.media.duration)) this.clear();
                else this.update();
                break;
            case 'ended':
                if (this.phase !== 'active') break;
                this.media.currentTime = this.start;
                this.media.play()?.catch?.(() => {});
                break;
            case 'pause':
                this.watch();
                break;
            case 'play':
                this.watch();
                this.enforce();
                break;
            default:
                this.enforce();
        }
    }

    /**
     * Check a video playing every few milliseconds, as it tells of its time itself only a few
     * times a second, which would have it play well past the end of the loop.
     */
    watch() {
        const playing = (this.phase === 'active') && this.media && !this.media.paused;
        if (playing && !this.timer) {
            this.timer = setInterval(() => this.enforce(), 30);
        } else if (!playing && this.timer) {
            clearInterval(this.timer);
            this.timer = null;
        }
    }

    /**
     * Whether there's anything to loop: a video of a known length, which one live isn't.
     */
    available() {
        const duration = this.media?.duration;
        return Number.isFinite(duration) && (duration > 0);
    }

    isSelecting() {
        return (this.phase === 'start') || (this.phase === 'end');
    }

    /**
     * Start picking the points of the loop, or clear the ones picked.
     */
    toggle() {
        if (!this.available()) return;
        if (this.phase !== 'off') return this.clear();
        // the whole video and a part of it aren't repeated at once
        this.loop(false);
        this.phase = 'start';
        this.note = '';
        this.update();
    }

    loop(value) {
        if (!this.media) return;
        if (this.setLoop) this.setLoop(value);
        else this.media.loop = value;
    }

    /**
     * Hear that the whole video is repeated, or no longer is, wherever in the player that was
     * asked for: repeating it clears a loop of a part of it.
     */
    looping(value) {
        if (value && (this.phase !== 'off')) this.clear();
    }

    /**
     * Take a time as the next point of the loop: A, then B, whichever comes first in the video.
     */
    select(time) {
        if (!this.isSelecting() || !this.available() || !Number.isFinite(time)) return;
        time = Math.max(0, Math.min(time, this.media.duration));
        this.note = '';
        if (this.phase === 'start') {
            this.start = time;
            this.phase = 'end';
        } else {
            if (Math.abs(time - this.start) < 0.1) {
                this.note = 'Choose a second point at least 0.1 seconds away.';
                this.update();
                return;
            }
            this.end = Math.max(this.start, time);
            this.start = Math.min(this.start, time);
            this.phase = 'active';
            this.media.currentTime = this.start;
        }
        this.watch();
        this.update();
    }

    /**
     * Take the video back to A once it's at B or anywhere else outside the loop.
     */
    enforce() {
        if ((this.phase !== 'active') || !this.media || this.media.seeking || this.scrubbing) return;
        const time = this.media.currentTime;
        if ((time < this.start) || (time >= this.end)) this.media.currentTime = this.start;
    }

    clear() {
        this.phase = 'off';
        this.start = this.end = null;
        this.note = '';
        this.watch();
        this.update();
    }

    /**
     * What's said of the loop over the player while it's picked or playing.
     */
    get status() {
        if (this.note) return this.note;
        switch (this.phase) {
            case 'start': return 'Select A on the progress bar. Keyboard: seek with arrows, then Enter. Esc cancels.';
            case 'end': return 'Select B on the progress bar. Press A–B to cancel.';
            case 'active': return `Looping ${formatTime(this.start)} – ${formatTime(this.end)}. Press A–B to clear.`;
            default: return '';
        }
    }

    read() {
        const duration = this.media?.duration;
        const percentage = (time) => ((time === null) || !(duration > 0)) ? null : (time / duration * 100);
        return {
            phase: this.phase,
            start: this.start,
            end: this.end,
            available: this.available(),
            selecting: this.isSelecting(),
            active: this.phase === 'active',
            status: this.status,
            // where the points are along the progress bar, in percent of it
            from: percentage(this.start),
            to: percentage(this.end),
        };
    }

    /**
     * Tell those showing the loop of what it is now, when that's something else than it was.
     */
    update() {
        const next = this.read();
        const previous = this.snapshot;
        if (Object.keys(next).every(key => next[key] === previous[key])) return;
        this.snapshot = next;
        this.listeners.forEach(listener => listener());
    }

    subscribe = (listener) => {
        this.listeners.add(listener);
        return () => this.listeners.delete(listener);
    };

    getSnapshot = () => this.snapshot;
}
