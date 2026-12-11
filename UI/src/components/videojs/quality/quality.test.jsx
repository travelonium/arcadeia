// @vitest-environment jsdom
import { act } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { createRoot } from 'react-dom/client';
import { VideoPlayer as Player, Video } from '@videojs/react/video';
import { VideoSkin } from '../video/skin';
import { standIn } from '../lib/testing';
import { picked, playAtOnce, playing, quality } from './quality';
import { formatRendition } from './index';

const rendition = (id, width, height, selected = false) => ({ id: String(id), width, height, selected, active: false });

// the qualities of a video as its media tells of them: the one picked, if any, and the one on screen
class Renditions extends EventTarget {
    constructor(items) {
        super();
        this.items = items;
        items.forEach((item, index) => { this[index] = item; });
    }
    [Symbol.iterator]() {
        return this.items.values();
    }
    get length() {
        return this.items.length;
    }
    get selectedIndex() {
        return this.items.findIndex((item) => item.selected);
    }
    set selectedIndex(index) {
        this.items.forEach((item, other) => { item.selected = other === index; });
        this.dispatchEvent(new Event('change'));
    }
    show(index) {
        this.items.forEach((item, other) => { item.active = other === index; });
        this.dispatchEvent(new Event('activechange'));
    }
}

describe('what a quality is called', () => {
    it('is the short side of the picture, as the qualities of the menu are', () => {
        expect(quality(false, 1920, 1080)).toBe('1080p');
        expect(quality(false, 1920, 800)).toBe('800p');
        expect(quality(false, 1080, 1920)).toBe('1080p');
        expect(quality(true, 854, 480)).toBe('Auto (480p)');
        expect(quality(true, 3840, 2160, 'Automatisk')).toBe('Automatisk (2160p)');
        expect(formatRendition(rendition(1, 1920, 800))).toBe('800p');
    });

    it('is nothing while there is no picture', () => {
        expect(quality(true, 0, 0)).toBe('');
        expect(quality(false, undefined, undefined)).toBe('');
    });

    it('is what it is told by when its picture has no size', () => {
        expect(formatRendition({ id: '3' })).toBe('3');
    });
});

describe('the quality playing', () => {
    it('is the one picked by the player unless one was picked by hand', () => {
        const [low, high] = [rendition(0, 1280, 720), rendition(1, 1920, 1080)];
        expect(playing([low, high], high)).toBe('Auto (1080p)');
        expect(playing([{ ...low, selected: true }, high], low)).toBe('720p');
    });

    it('is that of the picture on screen, not the one picked while the one before still plays', () => {
        const [low, high] = [rendition(0, 1280, 720), rendition(1, 1920, 1080, true)];
        expect(playing([low, high], low)).toBe('720p');
    });

    it('is the automatic one of a video of a single quality', () => {
        const only = rendition(0, 1920, 1080);
        expect(playing([only], only)).toBe('Auto (1080p)');
    });

    it('is nothing of a video that has no qualities to pick from, or none on screen yet', () => {
        expect(playing([], rendition(0, 1920, 1080))).toBe('');
        expect(playing(undefined, null)).toBe('');
        expect(playing([rendition(0, 1280, 720), rendition(1, 1920, 1080)], null)).toBe('');
    });
});

describe('picking a quality in the cog', () => {
    // the HLS engine of the player: the quality on screen and the one it would pick itself
    const makeEngine = (current, auto) => {
        const engine = { nextAutoLevel: auto, switched: [] };
        Object.defineProperty(engine, 'currentLevel', { get: () => current, set: (level) => { engine.switched.push(level); } });
        return engine;
    };

    it('plays a quality picked by hand at once', () => {
        const engine = makeEngine(2, 2);
        playAtOnce(engine, 0);
        expect(engine.switched).toEqual([0]);
    });

    it("plays the player's own pick at once when it is left to the player again", () => {
        const engine = makeEngine(0, 2);
        playAtOnce(engine, -1);
        expect(engine.switched).toEqual([-1]);
    });

    it('leaves the quality picked alone when it is the one on screen', () => {
        const engine = makeEngine(1, 1);
        playAtOnce(engine, 1);
        playAtOnce(engine, -1);
        expect(engine.switched).toEqual([]);
    });

    it('leaves a player without the HLS engine alone, and a quality it cannot tell', () => {
        expect(() => playAtOnce(null, 1)).not.toThrow();
        expect(() => playAtOnce(undefined, -1)).not.toThrow();
        const engine = makeEngine(1, 1);
        playAtOnce(engine, NaN);
        playAtOnce(engine, undefined);
        expect(engine.switched).toEqual([]);
    });

    it('is told as the engine counts the qualities, and as -1 when it is left to the player', () => {
        const renditions = new Renditions([rendition(0, 640, 360), rendition(1, 1280, 720), rendition(2, 1920, 1080)]);
        expect(picked(renditions)).toBe(-1);
        renditions.selectedIndex = 1;
        expect(picked(renditions)).toBe(1);
        expect(picked(undefined)).toBe(-1);
    });
});

describe('the qualities in the player', () => {
    let container, root, video, renditions, engine;

    const label = () => container.querySelector('.media-quality-playing')?.textContent ?? null;
    const options = () => [...container.querySelectorAll('[data-rendition]')];

    async function mount(items) {
        standIn();
        renditions = items ? new Renditions(items) : undefined;
        engine = { nextAutoLevel: items ? items.length - 1 : -1, switched: [] };
        Object.defineProperty(engine, 'currentLevel', { get: () => renditions.items.findIndex((item) => item.active), set: (level) => { engine.switched.push(level); } });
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
                            // a video played by the HLS engine of the player, which tells of its qualities
                            if (renditions) Object.assign(element, { videoRenditions: renditions, engine });
                        }} src="/master.m3u8" />
                    </VideoSkin>
                </Player>
            );
        });
    }

    const show = (index) => act(async () => renditions.show(index));
    const click = (element) => act(async () => { element.click(); });

    // the menu of the cog, and that of the qualities in it, which close again some time after a pick
    async function open() {
        const cog = container.querySelector('.media-settings-menu-trigger');
        if (cog.getAttribute('aria-expanded') !== 'true') await click(cog);
        if (options().length === 0) await click([...container.querySelectorAll('.media-menu-trigger-item')].find((item) => item.textContent.startsWith('Quality')));
    }

    afterEach(async () => {
        await act(async () => root.unmount());
        vi.restoreAllMocks();
        document.body.innerHTML = '';
        video = null;
    });

    it('shows the one playing beside the cog as the one picked by the player', async () => {
        await mount([rendition(0, 1280, 720), rendition(1, 1920, 1080)]);
        expect(label()).toBeNull();
        await show(1);
        expect(label()).toBe('Auto (1080p)');
        expect(container.querySelector('.media-settings-menu-trigger .media-quality-playing')).not.toBeNull();
    });

    it('follows the picture as it changes', async () => {
        await mount([rendition(0, 854, 480), rendition(1, 1280, 720)]);
        await show(0);
        expect(label()).toBe('Auto (480p)');
        await show(1);
        expect(label()).toBe('Auto (720p)');
    });

    it('lists them in the menu of the cog by the names they are shown by', async () => {
        await mount([rendition(0, 640, 360), rendition(1, 1280, 720), rendition(2, 1920, 800)]);
        await show(2);
        await open();
        expect(options().map((option) => option.textContent)).toEqual(['Auto (800p)', '360p', '720p', '800p']);
    });

    it('plays one picked in the menu at once, and shows it without "Auto" once it is on screen', async () => {
        await mount([rendition(0, 640, 360), rendition(1, 1280, 720), rendition(2, 1920, 1080)]);
        await show(2);
        await open();
        await click(options().find((option) => option.textContent === '720p'));
        expect(renditions.selectedIndex).toBe(1);
        expect(engine.switched).toEqual([1]);
        // the one before is on screen until the one picked is
        expect(label()).toBe('1080p');
        await show(1);
        expect(label()).toBe('720p');
        // and nothing is dropped for the player's own pick when it's the one on screen
        engine.nextAutoLevel = 1;
        await open();
        await click(options()[0]);
        expect(renditions.selectedIndex).toBe(-1);
        expect(engine.switched).toEqual([1]);
        expect(label()).toBe('Auto (720p)');
    });

    it('shows the automatic one of a video of a single quality', async () => {
        await mount([rendition(0, 1920, 1080)]);
        await show(0);
        expect(label()).toBe('Auto (1080p)');
    });

    it('shows nothing of a video that has no qualities to pick from', async () => {
        await mount();
        expect(label()).toBeNull();
        await click(container.querySelector('.media-settings-menu-trigger'));
        const item = [...container.querySelectorAll('.media-menu-trigger-item')].find((entry) => entry.textContent.startsWith('Quality'));
        expect(item.hidden).toBe(true);
    });
});
