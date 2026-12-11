// @vitest-environment jsdom
import { act } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { createRoot } from 'react-dom/client';
import { VideoPlayer as Player, Video } from '@videojs/react/video';
import { VideoSkin } from '../video/skin';
import { standIn } from '../lib/testing';

describe('A–B loop in the player', () => {
    let container, root, video, time, duration, paused;

    const button = () => container.querySelector('.media-ab-loop-button');
    const loopButton = () => container.querySelector('.media-video-loop-button');
    const bar = () => container.querySelector('.media-time-slider');
    const thumb = () => container.querySelector('.media-ab-loop-slider [role="slider"]');
    const status = () => container.querySelector('.media-ab-loop-status').textContent;
    const marks = () => [...container.querySelectorAll('.media-ab-loop-marker')].map(marker => [marker.textContent, marker.style.left]);
    const trigger = (type) => act(async () => { video.dispatchEvent(new Event(type)); });
    const click = (element) => act(async () => { element.click(); });

    beforeEach(async () => {
        standIn();
        time = 0;
        duration = 100;
        paused = true;
        container = document.createElement('div');
        document.body.appendChild(container);
        root = createRoot(container);
        await act(async () => {
            root.render(
                <Player>
                    <VideoSkin>
                        <Video ref={(element) => {
                            if (!element || (element === video)) return;
                            video = element;
                            // a video of a hundred seconds, at the time it's set to
                            Object.defineProperty(element, 'duration', { get: () => duration });
                            Object.defineProperty(element, 'currentTime', { get: () => time, set: (value) => { time = value; } });
                            Object.defineProperty(element, 'paused', { get: () => paused });
                            Object.defineProperty(element, 'seeking', { get: () => false });
                        }} src="/video.mp4" />
                    </VideoSkin>
                </Player>
            );
        });
        await trigger('durationchange');
        // the progress bar is 200 wide, from 10 on
        vi.spyOn(container.querySelector('.media-ab-loop-marks'), 'getBoundingClientRect').mockReturnValue({ left: 10, width: 200 });
    });

    afterEach(async () => {
        await act(async () => root.unmount());
        vi.restoreAllMocks();
        document.body.innerHTML = '';
        video = null;
    });

    // a press on the progress bar and its letting go, as a mouse or a finger makes them
    async function pressAt(x) {
        const events = [];
        for (const type of ['pointerdown', 'pointerup', 'click']) {
            const event = new MouseEvent(type, { clientX: x, bubbles: true, cancelable: true, button: 0 });
            events.push(event);
            await act(async () => { bar().dispatchEvent(event); });
        }
        return events;
    }

    it('has its buttons in the controls and its marks in the progress bar', () => {
        expect(button()).not.toBeNull();
        expect(loopButton()).not.toBeNull();
        expect(bar().querySelector('.media-ab-loop-marks')).not.toBeNull();
        expect(button().getAttribute('aria-pressed')).toBe('false');
        expect(button().getAttribute('aria-label')).toBe('Select A–B loop on progress bar');
        expect(status()).toBe('');
    });

    it('selects on the existing bar without invoking its normal scrub handler', async () => {
        const scrub = vi.fn();
        bar().addEventListener('pointerdown', scrub);
        await click(button());
        expect(button().getAttribute('aria-pressed')).toBe('true');
        expect(button().getAttribute('aria-label')).toBe('Clear A–B loop');
        expect(container.querySelector('.media-ab-loop-slider').hasAttribute('data-selecting')).toBe(true);
        const [down] = await pressAt(50);
        expect(down.defaultPrevented).toBe(true);
        expect(status()).toBe('Select B on the progress bar. Press A–B to cancel.');
        expect(marks()).toEqual([['A', '20%']]);
        await pressAt(130);
        expect(time).toBe(20);
        expect(scrub).not.toHaveBeenCalled();
        expect(marks()).toEqual([['A', '20%'], ['B', '60%']]);
        expect(container.querySelector('.media-ab-loop-range').style.width).toBe('40%');
        expect(status()).toBe('Looping 0:20 – 1:00. Press A–B to clear.');
        expect(paused).toBe(true);
        // and seeks as ever once the loop is cleared
        await click(button());
        expect(marks()).toEqual([]);
        await pressAt(80);
        expect(scrub).toHaveBeenCalledOnce();
    });

    it('loops at B and after out-of-range seeks, but allows seeks inside the loop', async () => {
        await click(button());
        await pressAt(50);
        await pressAt(130);
        time = 60; await trigger('timeupdate'); expect(time).toBe(20);
        time = 10; await trigger('seeked'); expect(time).toBe(20);
        time = 40; await trigger('seeked'); expect(time).toBe(40);
        await trigger('ended'); expect(time).toBe(20);
        expect(HTMLMediaElement.prototype.play).toHaveBeenCalled();
    });

    it('supports keyboard marking and cancellation', async () => {
        await click(button());
        // the progress bar is where the points are picked with the keyboard
        expect(document.activeElement).toBe(thumb());
        const key = (name) => act(async () => { thumb().dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true, cancelable: true })); });
        time = 20;
        await key('Enter');
        time = 60;
        await key(' ');
        expect(status()).toBe('Looping 0:20 – 1:00. Press A–B to clear.');
        await key('Escape');
        expect(status()).toBe('');
        expect(button().getAttribute('aria-pressed')).toBe('false');
    });

    it('resets for new sources and disables unavailable or live durations', async () => {
        await click(button());
        await pressAt(50);
        await pressAt(130);
        await trigger('loadstart');
        expect(marks()).toEqual([]);
        expect(status()).toBe('');
        duration = Infinity;
        await trigger('durationchange');
        expect(button().getAttribute('aria-disabled')).toBe('true');
        await click(button());
        expect(button().getAttribute('aria-pressed')).toBe('false');
        expect(status()).toBe('');
    });

    it('toggles native full-video repeat from its control bar button', async () => {
        await click(loopButton());
        expect(video.loop).toBe(true);
        expect(loopButton().hasAttribute('data-loop')).toBe(true);
        await click(loopButton());
        expect(video.loop).toBe(false);
        expect(loopButton().hasAttribute('data-loop')).toBe(false);
    });

    it('keeps full-video repeat and A–B looping mutually exclusive', async () => {
        await click(button());
        await pressAt(50);
        await pressAt(130);
        await click(loopButton());
        expect(marks()).toEqual([]);
        expect(status()).toBe('');
        expect(video.loop).toBe(true);
        await click(button());
        expect(video.loop).toBe(false);
        expect(status()).toBe('Select A on the progress bar. Keyboard: seek with arrows, then Enter. Esc cancels.');
        await click(loopButton());
        expect(status()).toBe('');
        await trigger('loadstart');
        expect(video.loop).toBe(true);
    });

    it('removes its controls and lets go of the video when the player is gone', async () => {
        const remove = vi.spyOn(video, 'removeEventListener');
        await click(button());
        await act(async () => root.unmount());
        expect(container.querySelector('.media-ab-loop-button')).toBeNull();
        expect(container.querySelector('.media-ab-loop-marks')).toBeNull();
        expect(remove.mock.calls.map(([type]) => type)).toEqual(expect.arrayContaining(['timeupdate', 'seeked', 'ended', 'loadstart']));
        root = createRoot(container);
    });
});
