import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ABLoop, formatTime } from './ab-loop';

// what stands in for the video: it tells of what it's asked, and of the events it's made to
class Media extends EventTarget {
    currentTime = 0;
    duration = 100;
    paused = true;
    seeking = false;
    loop = false;
    play = vi.fn(() => Promise.resolve());
    trigger(type) {
        this.dispatchEvent(new Event(type));
    }
}

describe('A–B loop', () => {
    let media, loop;
    beforeEach(() => {
        media = new Media();
        loop = new ABLoop();
        loop.attach(media);
    });
    afterEach(() => {
        loop.detach();
        vi.useRealTimers();
    });

    it('takes A, then B, and goes back to A without playing a video that is paused', () => {
        loop.toggle();
        expect(loop.phase).toBe('start');
        loop.select(20);
        expect(loop.phase).toBe('end');
        loop.select(60);
        expect([loop.phase, loop.start, loop.end, media.currentTime]).toEqual(['active', 20, 60, 20]);
        expect(media.play).not.toHaveBeenCalled();
        expect(loop.getSnapshot()).toMatchObject({ active: true, selecting: false, from: 20, to: 60 });
    });

    it('orders reverse selections and rejects a zero-length range', () => {
        loop.toggle();
        loop.select(60);
        loop.select(60);
        expect(loop.phase).toBe('end');
        expect(loop.status).toBe('Choose a second point at least 0.1 seconds away.');
        loop.select(20);
        expect([loop.start, loop.end]).toEqual([20, 60]);
    });

    it('keeps the points within the video', () => {
        loop.toggle();
        loop.select(-5);
        loop.select(250);
        expect([loop.start, loop.end]).toEqual([0, 100]);
    });

    it('takes no point while none is being picked', () => {
        loop.select(20);
        expect(loop.phase).toBe('off');
        loop.toggle(); loop.select(20); loop.select(60);
        loop.select(80);
        expect([loop.start, loop.end]).toEqual([20, 60]);
    });

    it('checks playing video between timeupdate events', async () => {
        loop.toggle(); loop.select(20); loop.select(60);
        media.paused = false;
        media.trigger('play');
        media.currentTime = 61;
        await new Promise(resolve => setTimeout(resolve, 65));
        expect(media.currentTime).toBe(20);
    });

    it('checks a video only while it plays a loop', () => {
        vi.useFakeTimers();
        loop.toggle(); loop.select(20); loop.select(60);
        expect(vi.getTimerCount()).toBe(0);
        media.paused = false;
        media.trigger('play');
        expect(vi.getTimerCount()).toBe(1);
        media.paused = true;
        media.trigger('pause');
        expect(vi.getTimerCount()).toBe(0);
        media.paused = false;
        media.trigger('play');
        loop.clear();
        expect(vi.getTimerCount()).toBe(0);
    });

    it('loops at B and after out-of-range seeks, but allows seeks inside the loop', () => {
        loop.toggle(); loop.select(20); loop.select(60);
        media.currentTime = 60; media.trigger('timeupdate'); expect(media.currentTime).toBe(20);
        media.currentTime = 10; media.trigger('seeked'); expect(media.currentTime).toBe(20);
        media.currentTime = 40; media.trigger('seeked'); expect(media.currentTime).toBe(40);
        media.trigger('ended'); expect(media.currentTime).toBe(20);
        expect(media.play).toHaveBeenCalledOnce();
    });

    it('leaves the video where it is dragged to until the progress bar is let go, or it has sought there', () => {
        loop.toggle(); loop.select(20); loop.select(60);
        loop.scrubbing = true;
        media.currentTime = 80; media.trigger('timeupdate'); expect(media.currentTime).toBe(80);
        loop.scrubbing = false;
        media.seeking = true;
        media.trigger('timeupdate'); expect(media.currentTime).toBe(80);
        media.seeking = false;
        media.trigger('seeked'); expect(media.currentTime).toBe(20);
    });

    it('resets for new sources and disables unavailable or live durations', () => {
        loop.toggle(); loop.select(20); loop.select(60);
        media.trigger('loadstart');
        expect(loop.phase).toBe('off');
        expect(loop.getSnapshot()).toMatchObject({ active: false, from: null, to: null, status: '' });
        media.duration = Infinity; media.trigger('durationchange'); loop.toggle();
        expect(loop.phase).toBe('off');
        expect(loop.getSnapshot().available).toBe(false);
        media.duration = NaN; media.trigger('durationchange'); loop.toggle();
        expect(loop.phase).toBe('off');
    });

    it('is cleared by a video that turns out shorter than its points', () => {
        loop.toggle(); loop.select(20); loop.select(60);
        media.duration = 50; media.trigger('durationchange');
        expect(loop.phase).toBe('off');
    });

    it('keeps full-video repeat and A–B looping mutually exclusive', () => {
        loop.toggle(); loop.select(20); loop.select(60);
        // the whole video is set to repeat, wherever in the player that's asked for
        media.loop = true;
        loop.looping(true);
        expect(loop.phase).toBe('off');
        expect(media.loop).toBe(true);
        loop.toggle();
        expect(media.loop).toBe(false);
        expect(loop.phase).toBe('start');
        media.loop = true;
        loop.looping(true);
        expect(loop.phase).toBe('off');
        // and stays so through the loading of another video
        media.trigger('loadstart');
        expect(media.loop).toBe(true);
    });

    it('turns off the repeating of the whole video through the player when it is given a way to', () => {
        const setLoop = vi.fn();
        const other = new ABLoop({ setLoop });
        other.attach(media);
        media.loop = true;
        other.toggle();
        expect(setLoop).toHaveBeenCalledWith(false);
        expect(media.loop).toBe(true);
        other.detach();
    });

    it('tells those showing it of what it is, when that changes', () => {
        const listener = vi.fn();
        const unsubscribe = loop.subscribe(listener);
        loop.toggle();
        expect(listener).toHaveBeenCalledTimes(1);
        expect(loop.getSnapshot().status).toBe('Select A on the progress bar. Keyboard: seek with arrows, then Enter. Esc cancels.');
        media.trigger('timeupdate');
        expect(listener).toHaveBeenCalledTimes(1);
        loop.select(20);
        expect(loop.getSnapshot().status).toBe('Select B on the progress bar. Press A–B to cancel.');
        loop.select(60);
        expect(loop.getSnapshot().status).toBe('Looping 0:20 – 1:00. Press A–B to clear.');
        expect(listener).toHaveBeenCalledTimes(3);
        unsubscribe();
        loop.clear();
        expect(listener).toHaveBeenCalledTimes(3);
    });

    it('lets go of its media and its timer when it is detached, and starts over with another', () => {
        vi.useFakeTimers();
        loop.toggle(); loop.select(20); loop.select(60);
        media.paused = false;
        media.trigger('play');
        loop.detach();
        expect(vi.getTimerCount()).toBe(0);
        expect(loop.phase).toBe('off');
        media.currentTime = 90; media.trigger('timeupdate');
        expect(media.currentTime).toBe(90);
        const other = new Media();
        loop.attach(other);
        loop.toggle();
        expect(loop.phase).toBe('start');
    });

    it('tells a time as minutes and seconds, and hours when there are any', () => {
        expect([0, 65, 3723, NaN].map(formatTime)).toEqual(['0:00', '1:05', '1:02:03', '0:00']);
    });
});
