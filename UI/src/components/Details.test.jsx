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
import { Details, date, web, exposure, coordinate, photoSections, videoSections, codec, bitrate, language, channels, transcriptLabel, transcriptProgress } from './Details';
import { MediaContainer } from './MediaContainer';
import { mapLink } from '../maps';

vi.mock('react-toastify', () => ({ toast: { success: vi.fn(), error: vi.fn(), info: vi.fn() } }));
import { toast } from 'react-toastify';

const video = (extra = {}) => ({
    id: 'v', name: 'clip.mp4', type: 'Video', extension: 'mp4', contentType: 'video/mp4',
    path: '/videos/downloads/', fullPath: '/videos/downloads/clip.mp4', size: 2048, width: 1920, height: 1080,
    duration: 767, views: 3, thumbnails: 5, checksum: 'abc123', dateAdded: '2026-12-08T21:14:00Z', flags: [], ...extra,
});

// the elements anywhere in what is rendered that match
function find(element, match, found = []) {
    if (!element || (typeof element !== 'object')) return found;
    if (Array.isArray(element)) {
        element.forEach((child) => find(child, match, found));
        return found;
    }
    if (match(element)) found.push(element);
    find(element.props?.children, match, found);
    return found;
}

const byClass = (name) => (element) => String(element.props?.className ?? '').split(' ').includes(name);
const labels = (element) => find(element, (e) => e.type === 'dt').map((e) => e.props.children);

describe('Details', () => {
    beforeEach(() => vi.clearAllMocks());

    it('shows nothing without a file', () => {
        expect(new Details({}).render().props.className).toBeUndefined();
    });

    it('lists what is known of a file and leaves out the rest', () => {
        const element = new Details({ source: video() }).render();
        expect(labels(element)).toEqual(['Location', 'Size', 'Type', 'Resolution', 'Duration', 'Views', 'Added']);
        const sparse = new Details({ source: video({ width: null, height: null, duration: 0, views: 0, dateAdded: null }) }).render();
        expect(labels(sparse)).toEqual(['Location', 'Size', 'Type']);
    });

    it('shows the URL a file was downloaded from as a link', () => {
        const element = new Details({ source: video({ url: 'https://example.com/watch?v=1' }) }).render();
        const origin = find(element, byClass('details-origin'));
        expect(origin).toHaveLength(1);
        const link = find(origin[0], (e) => e.type === 'a')[0];
        expect(link.props.href).toBe('https://example.com/watch?v=1');
        expect(link.props.target).toBe('_blank');
        expect(link.props.rel).toBe('noopener noreferrer');
    });

    it('says nothing of a URL for a file that was not downloaded', () => {
        expect(find(new Details({ source: video() }).render(), byClass('details-origin'))).toHaveLength(0);
    });

    it('links to nothing but a web address', () => {
        const element = new Details({ source: video({ url: 'javascript:alert(1)' }) }).render();
        expect(find(element, (e) => e.type === 'a')).toHaveLength(0);
        expect(web('javascript:alert(1)')).toBe(false);
        expect(web('not a url')).toBe(false);
        expect(web('http://example.com')).toBe(true);
    });

    it('copies the URL', async () => {
        const writeText = vi.fn(() => Promise.resolve());
        Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
        const element = new Details({ source: video({ url: 'https://example.com/a' }) }).render();
        const button = find(element, (e) => e.props?.['aria-label'] === 'Copy the URL')[0];
        button.props.onClick();
        await Promise.resolve();
        expect(writeText).toHaveBeenCalledWith('https://example.com/a');
        expect(toast.success).toHaveBeenCalledWith('Copied the URL.');
    });

    it('opens the folder of the file and closes', () => {
        const onLocate = vi.fn();
        const onClose = vi.fn();
        const element = new Details({ source: video(), onLocate, onClose }).render();
        find(element, byClass('link'))[0].props.onClick();
        expect(onLocate).toHaveBeenCalledWith('/videos/downloads/');
        find(element, byClass('close-details'))[0].props.onClick();
        expect(onClose).toHaveBeenCalled();
    });

    it('reads no date where there is none', () => {
        expect(date(null)).toBeNull();
        expect(date('not a date')).toBeNull();
        expect(date('2026-12-08T21:14:00Z')).toEqual(expect.any(String));
    });
});

const photo = (extra = {}) => ({
    make: 'FUJIFILM', model: 'X-T5', lens: 'XF23mmF1.4 R LM WR', aperture: 2.8, exposureTime: 0.004, iso: 400,
    focalLength: 23, focalLength35mm: 35, exposureBias: -0.6667, flash: false, latitude: -33.85, longitude: 151.21,
    altitude: 28.4, timeZone: '+10:00', bitDepth: 8, keywords: ['harbour', 'dusk'], ...extra,
});

describe('Details of a photo', () => {
    const titles = (sections) => sections.map((section) => section.title);
    const rows = (sections, title) => Object.fromEntries(sections.find((section) => section.title === title)?.rows ?? []);

    it('tells the shutter speed as a fraction of a second under one', () => {
        expect(exposure(0.004)).toBe('1/250 s');
        expect(exposure(1 / 3)).toBe('1/3 s');
        expect(exposure(2.5)).toBe('2.5 s');
        expect(exposure(30)).toBe('30 s');
        expect(exposure(0)).toBeNull();
        expect(exposure(undefined)).toBeNull();
    });

    it('tells the side of a coordinate', () => {
        expect(coordinate(59.329444, 'N', 'S')).toBe('59.32944° N');
        expect(coordinate(-18.068611, 'E', 'W')).toBe('18.06861° W');
    });

    it('reads the sections of what a photo says of itself', () => {
        const sections = photoSections(photo());
        expect(titles(sections)).toEqual(['Camera', 'Exposure', 'Location', 'Image', 'Authoring']);
        expect(rows(sections, 'Camera')).toEqual({ Camera: 'FUJIFILM X-T5', Lens: 'XF23mmF1.4 R LM WR', 'Time zone': 'UTC+10:00' });
        expect(rows(sections, 'Exposure')).toEqual({
            Aperture: 'ƒ/2.8', Shutter: '1/250 s', ISO: '400', 'Focal length': '23 mm (35 mm in 35 mm)',
            'Exposure bias': '-0.7 EV', Flash: 'Did not fire',
        });
        expect(rows(sections, 'Location')).toEqual({ Coordinates: '33.85000° S, 151.21000° E', Altitude: '28 m' });
        expect(sections.find((section) => section.title === 'Location').coordinates).toEqual({ latitude: -33.85, longitude: 151.21 });
        expect(rows(sections, 'Authoring')).toEqual({ Keywords: 'harbour, dusk' });
    });

    it('leaves out the make of the camera the model starts with', () => {
        expect(rows(photoSections({ make: 'Canon', model: 'Canon EOS R5' }), 'Camera').Camera).toBe('Canon EOS R5');
        expect(rows(photoSections({ make: 'Apple' }), 'Camera').Camera).toBe('Apple');
    });

    it('signs a positive exposure bias and none of zero', () => {
        expect(rows(photoSections({ exposureBias: 1 }), 'Exposure')['Exposure bias']).toBe('+1 EV');
        expect(rows(photoSections({ exposureBias: 0 }), 'Exposure')['Exposure bias']).toBe('0 EV');
    });

    it('leaves out an uncalibrated color space of a photo of a color profile', () => {
        expect(rows(photoSections({ colorSpace: 'Uncalibrated', colorProfile: 'Display P3' }), 'Image')).toEqual({ 'Color profile': 'Display P3' });
        expect(rows(photoSections({ colorSpace: 'Uncalibrated' }), 'Image')).toEqual({ 'Color space': 'Uncalibrated' });
    });

    it('says nothing of what a photo does not say', () => {
        expect(photoSections(null)).toEqual([]);
        expect(photoSections({})).toEqual([]);
        expect(titles(photoSections({ bitDepth: 8 }))).toEqual(['Image']);
        expect(titles(photoSections({ timeZone: '+01:00' }))).toEqual(['Camera']);
    });

    it('shows the sections of the photo it has read the metadata of', () => {
        const source = video({ id: 'p', type: 'Photo', name: 'harbour.jpg', duration: null });
        const details = new Details({ source });
        expect(find(details.render(), byClass('details-location'))).toHaveLength(0);
        details.state = { metadata: { photo: photo() }, metadataId: 'p' };
        const element = details.render();
        expect(labels(element)).toEqual(expect.arrayContaining(['Camera', 'Aperture', 'Coordinates', 'Keywords']));
        const location = find(element, byClass('details-location'))[0];
        const link = find(location, (e) => e.type === 'a')[0];
        expect(link.props.href).toBe('https://www.google.com/maps/search/?api=1&query=-33.85,151.21');
        expect(link.props['aria-label']).toBe('Show on Google Maps');
        expect(link.props.rel).toBe('noopener noreferrer');
        expect(find(location, (e) => e.props?.['aria-label'] === 'Copy the coordinates')).toHaveLength(1);
    });

    it('names the place the location is nearest to, of what is known of it', () => {
        const place = (values) => rows(photoSections(photo(values)), 'Location');
        expect(place({ city: 'Sydney', region: 'New South Wales', country: 'Australia' })).toEqual({
            City: 'Sydney', Region: 'New South Wales', Country: 'Australia', Coordinates: '33.85000° S, 151.21000° E', Altitude: '28 m',
        });
        // far from any place, of which the region and the country are told alone
        expect(Object.keys(place({ city: null, region: 'New South Wales', country: 'Australia' }))).toEqual(['Region', 'Country', 'Coordinates', 'Altitude']);
        // a place is of a location, and is nothing without one
        expect(photoSections({ city: 'Sydney', country: 'Australia' })).toEqual([]);
        expect(rows(videoSections({ latitude: 59.3293, longitude: 18.0686, city: 'Stockholm', country: 'Sweden' }), 'Location')).toEqual({
            City: 'Stockholm', Country: 'Sweden', Coordinates: '59.32930° N, 18.06860° E',
        });
    });

    it('links the location to the map set', () => {
        const details = new Details({ source: video({ id: 'p', type: 'Photo', name: 'harbour.jpg', duration: null }), map: 'openstreetmap' });
        details.state = { metadata: { photo: photo() }, metadataId: 'p' };
        const link = find(find(details.render(), byClass('details-location'))[0], (e) => e.type === 'a')[0];
        expect(link.props.href).toBe(mapLink(-33.85, 151.21, 'openstreetmap'));
        expect(link.props.title).toBe('Show on OpenStreetMap');
    });

    it('shows nothing of the metadata of another file', () => {
        const details = new Details({ source: video({ id: 'other', type: 'Photo' }) });
        details.state = { metadata: { photo: photo() }, metadataId: 'p' };
        expect(find(details.render(), byClass('details-camera'))).toHaveLength(0);
    });

    it('reads the metadata of a photo or a video alone, and drops what comes for a file no longer shown', async () => {
        const resolves = [];
        // where the transcript of a video is at is asked for too, which nothing comes of here
        globalThis.fetch = vi.fn((url) => url.includes('/metadata/') ? new Promise((done) => { resolves.push(done); }) : Promise.resolve({ ok: false }));
        const details = new Details({ source: video({ id: 'p', type: 'Photo' }) });
        details.setState = vi.fn((state) => { details.state = { ...details.state, ...state }; });
        details.componentDidMount();
        expect(globalThis.fetch).toHaveBeenLastCalledWith('/api/library/metadata/p');
        details.props = { source: video({ id: 'v' }) };
        details.componentDidUpdate({ source: video({ id: 'p', type: 'Photo' }) });
        expect(globalThis.fetch).toHaveBeenLastCalledWith('/api/library/metadata/v');
        resolves[0]({ ok: true, json: () => Promise.resolve({ photo: photo() }) });
        await new Promise((done) => setTimeout(done));
        expect(details.state.metadataId).toBeNull();
        resolves[1]({ ok: true, json: () => Promise.resolve({ video: {} }) });
        await new Promise((done) => setTimeout(done));
        expect(details.state.metadataId).toBe('v');
        details.props = { source: video({ id: 'a', type: 'Audio' }) };
        details.componentDidUpdate({ source: video({ id: 'v' }) });
        // the metadata of the photo, and the transcript and the metadata of the video
        expect(globalThis.fetch).toHaveBeenCalledTimes(3);
        expect(details.state.metadataId).toBeNull();
    });
});

describe('Details of the transcript of a video', () => {
    const status = (extra = {}) => ({ available: true, state: 'idle', transcribed: false, language: null, outcome: null, ...extra });
    const answer = (body, ok = true) => Promise.resolve({ ok, json: () => Promise.resolve(body) });
    const settle = async () => { for (let turn = 0; turn < 6; turn++) await Promise.resolve(); };

    // the details of a video as mounted, with what's asked of the server answered as given
    function mount(source, respond) {
        globalThis.fetch = vi.fn((url, options) => url.includes('/transcript/') ? respond(url, options) : Promise.resolve({ ok: false }));
        const details = new Details({ source });
        details.setState = vi.fn((state) => { details.state = { ...details.state, ...state }; });
        details.componentDidMount();
        return details;
    }

    const asked = () => globalThis.fetch.mock.calls.filter(([url]) => url.includes('/transcript/'));

    beforeEach(() => {
        vi.clearAllMocks();
        vi.useFakeTimers();
    });

    afterEach(() => vi.useRealTimers());

    it.each([
        [null, null],
        [status(), 'None'],
        [status({ state: 'queued' }), 'Waiting to be transcribed'],
        // its audio is read first, of which nothing is told
        [status({ state: 'running', transcribed: true, language: 'en' }), 'Preparing…'],
        [status({ state: 'running', progress: null }), 'Preparing…'],
        [status({ state: 'running', progress: 0 }), 'Transcribing… 0%'],
        [status({ state: 'running', progress: 35 }), 'Transcribing… 35%'],
        [status({ state: 'running', progress: 100 }), 'Transcribing… 100%'],
        // how far one before it got is nothing to one waiting
        [status({ state: 'queued', progress: 35 }), 'Waiting to be transcribed'],
        [status({ transcribed: true, language: 'sv' }), 'Transcribed · Swedish'],
        [status({ transcribed: true }), 'Transcribed'],
        [status({ transcribed: true, language: 'en', outcome: 'transcribed' }), 'Transcribed · English'],
        // transcribed, of which what's stored is yet to say so
        [status({ outcome: 'transcribed' }), 'Transcribed'],
        [status({ outcome: 'noSpeech' }), 'No speech found'],
        [status({ outcome: 'noAudio' }), 'No audio'],
        [status({ outcome: 'failed' }), 'Failed'],
        [status({ outcome: 'failed', transcribed: true, language: 'en' }), 'Failed; the one before is kept'],
    ])('tells where the transcript %j is at as %s', (transcript, label) => {
        expect(transcriptLabel(transcript)).toBe(label);
    });

    it.each([
        [null, null],
        [status(), null],
        [status({ state: 'running' }), null],
        [status({ state: 'running', progress: null }), null],
        [status({ state: 'running', progress: 0 }), 0],
        [status({ state: 'running', progress: 35 }), 35],
        [status({ state: 'running', progress: 34.6 }), 35],
        [status({ state: 'running', progress: 250 }), 100],
        [status({ state: 'running', progress: -5 }), 0],
        [status({ state: 'running', progress: '35' }), null],
        [status({ state: 'queued', progress: 35 }), null],
        [status({ transcribed: true, outcome: 'transcribed', progress: 100 }), null],
    ])('tells how far the transcript %j is as %s', (transcript, progress) => {
        expect(transcriptProgress(transcript)).toBe(progress);
    });

    it('shows how far a transcript being made is under what is said of it, once it says', async () => {
        const bar = (details) => find(details.render(), byClass('transcript-progress'));
        const answers = [status({ state: 'running' }), status({ state: 'running', progress: 35 }), status({ transcribed: true, language: 'en', outcome: 'transcribed' })];
        const details = mount(video(), () => answer(answers.shift()));
        await settle();
        // none while its audio is read
        expect(bar(details)).toHaveLength(0);
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
        await settle();
        expect(bar(details)).toHaveLength(1);
        expect(bar(details)[0].props).toMatchObject({ role: 'progressbar', 'aria-valuenow': 35, 'aria-valuemin': 0, 'aria-valuemax': 100 });
        expect(bar(details)[0].props.children.props.style).toEqual({ width: '35%' });
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
        await settle();
        // nor once it's made
        expect(bar(details)).toHaveLength(0);
    });

    it('asks where the transcript of a video is at and shows it with a button to transcribe it', async () => {
        const details = mount(video(), () => answer(status()));
        await settle();
        expect(asked()).toEqual([['/api/library/transcript/v']]);
        const section = find(details.render(), byClass('details-transcript'))[0];
        expect(labels(section)).toEqual(['Status']);
        // with nothing under it of how far it is, as none is being made
        expect(find(section, (e) => e.type === 'dd')[0].props.children).toEqual(['None', null]);
        const button = find(section, byClass('transcribe'))[0];
        expect(button.props.disabled).toBe(false);
        expect(find(button, (e) => e.type === 'span')[0].props.children).toBe('Transcribe');
    });

    it('offers to transcribe a video again that has a transcript', async () => {
        const details = mount(video(), () => answer(status({ transcribed: true, language: 'en' })));
        await settle();
        const button = find(details.render(), byClass('transcribe'))[0];
        expect(find(button, (e) => e.type === 'span')[0].props.children).toBe('Transcribe Again');
    });

    it('shows nothing of a transcript of a video of subtitles of its own, of a photo or of another video', async () => {
        let details = mount(video(), () => answer(status({ available: false })));
        await settle();
        expect(find(details.render(), byClass('details-transcript'))).toHaveLength(0);
        details = mount(video({ id: 'p', type: 'Photo' }), () => answer(status()));
        await settle();
        expect(asked()).toHaveLength(0);
        expect(find(details.render(), byClass('details-transcript'))).toHaveLength(0);
        details = mount(video(), () => answer(null, false));
        await settle();
        expect(find(details.render(), byClass('details-transcript'))).toHaveLength(0);
        details.state = { ...details.state, transcript: status(), transcriptId: 'other' };
        expect(find(details.render(), byClass('details-transcript'))).toHaveLength(0);
    });

    it('asks again in a while for as long as a transcript is being made, with the button disabled', async () => {
        const answers = [status({ state: 'queued' }), status({ state: 'running' }), status({ transcribed: true, language: 'en', outcome: 'transcribed' })];
        const details = mount(video(), () => answer(answers.shift()));
        await settle();
        expect(find(details.render(), byClass('transcribe'))[0].props.disabled).toBe(true);
        expect(asked()).toHaveLength(1);
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
        await settle();
        expect(details.state.transcript.state).toBe('running');
        expect(asked()).toHaveLength(2);
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
        await settle();
        expect(details.state.transcript.state).toBe('idle');
        expect(find(details.render(), byClass('transcribe'))[0].props.disabled).toBe(false);
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL * 4);
        await settle();
        expect(asked()).toHaveLength(3);
        // it wasn't asked for from here, so what came of it isn't said
        expect(toast.success).not.toHaveBeenCalled();
    });

    it('asks no more once the details are closed or show another file', async () => {
        let details = mount(video(), () => answer(status({ state: 'running' })));
        await settle();
        details.componentWillUnmount();
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL * 4);
        await settle();
        expect(asked()).toHaveLength(1);

        details = mount(video(), (url) => answer(status({ state: url.endsWith('/v') ? 'running' : 'idle' })));
        await settle();
        details.props = { source: video({ id: 'w' }) };
        details.componentDidUpdate({ source: video() });
        await settle();
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL * 4);
        await settle();
        expect(asked().map(([url]) => url)).toEqual(['/api/library/transcript/v', '/api/library/transcript/w']);
        expect(details.state.transcriptId).toBe('w');
    });

    it('drops where the transcript of a video no longer shown is at', async () => {
        const resolves = [];
        const details = mount(video(), () => new Promise((done) => { resolves.push(done); }));
        details.props = { source: video({ id: 'w' }) };
        details.componentDidUpdate({ source: video() });
        resolves[0]({ ok: true, json: () => Promise.resolve(status({ state: 'running' })) });
        await settle();
        expect(details.state.transcriptId).toBeNull();
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL * 2);
        await settle();
        expect(asked()).toHaveLength(2);
    });

    it.each([
        [status({ transcribed: true, language: 'en', outcome: 'transcribed' }), 'success', 'Transcribed clip.mp4.'],
        [status({ transcribed: true, language: 'en' }), 'success', 'Transcribed clip.mp4.'],
        [status({ outcome: 'transcribed' }), 'success', 'Transcribed clip.mp4.'],
        [status({ outcome: 'noSpeech' }), 'info', 'No speech was found in clip.mp4.'],
        [status({ outcome: 'noAudio' }), 'info', 'clip.mp4 has no audio to transcribe.'],
        [status({ outcome: 'failed' }), 'error', 'Unable to transcribe clip.mp4.'],
        [status({ outcome: 'failed', transcribed: true }), 'error', 'Unable to transcribe clip.mp4.'],
        // what came of it is forgotten, as after a restart, and there's no transcript
        [status(), 'error', 'Unable to transcribe clip.mp4.'],
    ])('asks for a video to be transcribed and says what came of it once: %j', async (done, kind, message) => {
        const answers = [status(), status({ state: 'queued' }), status({ state: 'running' }), done, done];
        const details = mount(video(), () => answer(answers.shift()));
        await settle();
        find(details.render(), byClass('transcribe'))[0].props.onClick();
        await settle();
        expect(asked()[1]).toEqual(['/api/library/transcript/v', { method: 'POST' }]);
        expect(details.state.transcript.state).toBe('queued');
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
        await settle();
        expect(toast[kind]).not.toHaveBeenCalled();
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
        await settle();
        expect(toast[kind]).toHaveBeenCalledWith(message);
        expect(toast.success.mock.calls.length + toast.info.mock.calls.length + toast.error.mock.calls.length).toBe(1);
        // asked where it's at again from elsewhere, it's not said twice
        await details.ask('v');
        await settle();
        expect(toast.success.mock.calls.length + toast.info.mock.calls.length + toast.error.mock.calls.length).toBe(1);
    });

    it('asks again after a transcript being made when it could not be asked this once', async () => {
        const answers = [
            () => answer(status({ state: 'running' })),
            () => answer(null, false),
            () => Promise.reject(new Error('offline')),
            () => answer(status({ transcribed: true, language: 'en', outcome: 'transcribed' })),
        ];
        const details = mount(video(), () => answers.shift()());
        await settle();
        for (let turn = 0; turn < 2; turn++) {
            vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
            await settle();
            expect(details.state.transcript.state).toBe('running');
        }
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
        await settle();
        expect(asked()).toHaveLength(4);
        expect(details.state.transcript.state).toBe('idle');
        expect(find(details.render(), byClass('transcribe'))[0].props.disabled).toBe(false);
    });

    it('asks no more of a transcript that could not be asked of when none was being made', async () => {
        const details = mount(video(), () => answer(null, false));
        await settle();
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL * 4);
        await settle();
        expect(asked()).toHaveLength(1);
        expect(details.state.transcript).toBeNull();
    });

    it('shows nothing more of the transcript of a video that is no more', async () => {
        const answers = [() => answer(status({ state: 'running' })), () => Promise.resolve({ ok: false, status: 404, json: () => Promise.resolve(null) })];
        const details = mount(video(), () => answers.shift()());
        await settle();
        expect(find(details.render(), byClass('details-transcript'))).toHaveLength(1);
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
        await settle();
        expect(find(details.render(), byClass('details-transcript'))).toHaveLength(0);
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL * 4);
        await settle();
        expect(asked()).toHaveLength(2);
    });

    // a connection to the server as SignalR gives it, with what's listened to through it
    const connection = (state = 'Connected') => {
        const handlers = {};
        return {
            state, handlers,
            on: vi.fn((name, handler) => { handlers[name] = handler; }),
            off: vi.fn((name, handler) => { if (handlers[name] === handler) delete handlers[name]; }),
        };
    };

    function mountWith(source, signalRConnection, respond) {
        globalThis.fetch = vi.fn((url, options) => url.includes('/transcript/') ? respond(url, options) : Promise.resolve({ ok: false }));
        const details = new Details({ source, signalRConnection });
        details.setState = vi.fn((state) => { details.state = { ...details.state, ...state }; });
        details.componentDidMount();
        return details;
    }

    it('asks where the transcript is at when the server tells it has changed, rather than every while', async () => {
        const hub = connection();
        const answers = [status({ state: 'queued' }), status({ state: 'running' }), status({ transcribed: true, language: 'en', outcome: 'transcribed' })];
        const details = mountWith(video(), hub, () => answer(answers.shift()));
        await settle();
        expect(hub.on).toHaveBeenCalledWith('TranscriptionChanged', expect.any(Function));
        expect(asked()).toHaveLength(1);
        // it isn't asked after as often as without a connection
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL * 3);
        await settle();
        expect(asked()).toHaveLength(1);
        hub.handlers.TranscriptionChanged('v');
        await settle();
        expect(asked()).toHaveLength(2);
        expect(details.state.transcript.state).toBe('running');
        hub.handlers.TranscriptionChanged('v');
        await settle();
        expect(details.state.transcript.state).toBe('idle');
        // and no more once it's done
        vi.advanceTimersByTime(Details.TRANSCRIPT_FALLBACK_INTERVAL * 2);
        await settle();
        expect(asked()).toHaveLength(3);
    });

    it('asks nothing when told of another video, of a photo or of no video', async () => {
        const hub = connection();
        let details = mountWith(video(), hub, () => answer(status()));
        await settle();
        hub.handlers.TranscriptionChanged('other');
        hub.handlers.TranscriptionChanged(undefined);
        await settle();
        expect(asked()).toHaveLength(1);
        details.componentWillUnmount();

        details = mountWith(video({ id: 'p', type: 'Photo' }), hub, () => answer(status()));
        hub.handlers.TranscriptionChanged('p');
        await settle();
        expect(asked()).toHaveLength(0);
    });

    it('still asks after a transcript being made now and then, in case of a change it was not told of', async () => {
        const hub = connection();
        const answers = [status({ state: 'running' }), status({ state: 'running' }), status({ transcribed: true, language: 'en' })];
        const details = mountWith(video(), hub, () => answer(answers.shift()));
        await settle();
        vi.advanceTimersByTime(Details.TRANSCRIPT_FALLBACK_INTERVAL - 1);
        await settle();
        expect(asked()).toHaveLength(1);
        vi.advanceTimersByTime(1);
        await settle();
        expect(asked()).toHaveLength(2);
        vi.advanceTimersByTime(Details.TRANSCRIPT_FALLBACK_INTERVAL);
        await settle();
        expect(details.state.transcript.state).toBe('idle');
        expect(asked()).toHaveLength(3);
    });

    it('asks as often as without a connection through one that is not connected', async () => {
        const hub = connection('Reconnecting');
        mountWith(video(), hub, () => answer(status({ state: 'running' })));
        await settle();
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
        await settle();
        expect(asked()).toHaveLength(2);
        // and as seldom again once it's connected
        hub.state = 'Connected';
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL);
        await settle();
        expect(asked()).toHaveLength(3);
        vi.advanceTimersByTime(Details.TRANSCRIPT_INTERVAL * 3);
        await settle();
        expect(asked()).toHaveLength(3);
    });

    it('asks once after being told while it waits to ask, and not once for each', async () => {
        const hub = connection();
        mountWith(video(), hub, () => answer(status({ state: 'running' })));
        await settle();
        hub.handlers.TranscriptionChanged('v');
        await settle();
        expect(asked()).toHaveLength(2);
        vi.advanceTimersByTime(Details.TRANSCRIPT_FALLBACK_INTERVAL);
        await settle();
        expect(asked()).toHaveLength(3);
    });

    it('drops what comes of an asking that was asked again since', async () => {
        const hub = connection();
        const resolves = [];
        const details = mountWith(video(), hub, () => new Promise((done) => { resolves.push(done); }));
        hub.handlers.TranscriptionChanged('v');
        expect(resolves).toHaveLength(2);
        // the newer comes first, and the older after it
        resolves[1]({ ok: true, json: () => Promise.resolve(status({ transcribed: true, language: 'en', outcome: 'transcribed' })) });
        await settle();
        resolves[0]({ ok: true, json: () => Promise.resolve(status({ state: 'running' })) });
        await settle();
        expect(details.state.transcript.state).toBe('idle');
        vi.advanceTimersByTime(Details.TRANSCRIPT_FALLBACK_INTERVAL * 2);
        await settle();
        expect(asked()).toHaveLength(2);
    });

    it('is not told it failed by where it was at before it was asked for', async () => {
        const hub = connection();
        const resolves = [];
        const details = mountWith(video(), hub, (url, options) => options?.method === 'POST' ? answer(status({ state: 'queued' })) : new Promise((done) => { resolves.push(done); }));
        resolves[0]({ ok: true, json: () => Promise.resolve(status()) });
        await settle();
        // told of a change of another kind, which is asked after and yet to be answered
        hub.handlers.TranscriptionChanged('v');
        await details.transcribe();
        await settle();
        resolves[1]({ ok: true, json: () => Promise.resolve(status()) });
        await settle();
        expect(details.state.transcript.state).toBe('queued');
        expect(toast.error).not.toHaveBeenCalled();
    });

    it('listens no more once the details are closed, and through another connection once given one', async () => {
        const first = connection();
        const second = connection();
        const details = mountWith(video(), first, () => answer(status()));
        await settle();
        details.props = { ...details.props, signalRConnection: second };
        details.componentDidUpdate({ source: video(), signalRConnection: first });
        expect(first.handlers.TranscriptionChanged).toBeUndefined();
        expect(second.handlers.TranscriptionChanged).toBeInstanceOf(Function);
        const handler = second.handlers.TranscriptionChanged;
        details.componentWillUnmount();
        expect(second.handlers.TranscriptionChanged).toBeUndefined();
        handler('v');
        await settle();
        expect(asked()).toHaveLength(1);
    });

    it.each([
        [{ title: 'Permission Denied', detail: 'The library is read-only.' }, 'The library is read-only.'],
        [null, 'Unable to ask for the video to be transcribed.'],
    ])('says why a video is not to be transcribed: %j', async (problem, message) => {
        const details = mount(video(), (url, options) => options?.method === 'POST' ? answer(problem, false) : answer(status()));
        await settle();
        await details.transcribe();
        await settle();
        expect(toast.error).toHaveBeenCalledWith(message);
        expect(details.state.transcript.state).toBe('idle');
        // and nothing is said of a transcription that was never asked for
        await details.ask('v');
        await settle();
        expect(toast.error).toHaveBeenCalledTimes(1);
    });
});

const clip = (extra = {}) => ({
    format: 'QuickTime / MOV', bitrate: 48851339, timecode: '01:00:00:00', encoder: 'Lavf61.7.100', recorded: '2026-06-01T14:30:00+10:00',
    make: 'Apple', model: 'iPhone 17 Pro', software: '27.2', latitude: -33.8568, longitude: 151.2153, altitude: 12.5,
    video: [{ codec: 'hevc', profile: 'Main 10', width: 3840, height: 2160, frameRate: 30000 / 1001, bitrate: 48520113, bitDepth: 10, chroma: '4:2:0', hdr: 'HLG', rotation: 90 }],
    audio: [
        { codec: 'aac', channels: 2, channelLayout: 'stereo', sampleRate: 48000, bitrate: 187383, language: 'eng', default: true },
        { codec: 'eac3', channels: 6, channelLayout: '5.1(side)', sampleRate: 48000, language: 'swe', title: 'Commentary', default: false },
        { codec: 'opus', channels: 1, default: false },
    ],
    subtitles: [{ codec: 'subrip', language: 'swe', forced: true, default: false }],
    chapters: [{ start: 0, end: 312.5, title: 'Opening' }, { start: 312.5, end: 640 }],
    ...extra,
});

describe('Details of a video', () => {
    const titles = (sections) => sections.map((section) => section.title);
    const rows = (sections, title) => Object.fromEntries(sections.find((section) => section.title === title)?.rows ?? []);

    it('names the codecs, the bitrates, the languages and the channels', () => {
        expect(codec('hevc')).toBe('HEVC');
        expect(codec('pcm_s16le')).toBe('PCM');
        expect(codec('weird')).toBe('WEIRD');
        expect(codec(null)).toBeNull();
        expect(bitrate(48520113)).toBe('48.5 Mb/s');
        expect(bitrate(187383)).toBe('187 kb/s');
        expect(bitrate(0)).toBeNull();
        expect(language('eng')).toBe('English');
        expect(language('xx1')).toBe('xx1');
        expect(channels({ channelLayout: '5.1(side)', channels: 6 })).toBe('5.1');
        expect(channels({ channelLayout: 'stereo' })).toBe('Stereo');
        expect(channels({ channels: 1 })).toBe('Mono');
        expect(channels({ channels: 8 })).toBe('8 channels');
        expect(channels({})).toBeNull();
    });

    it('reads the sections of what a video says of itself', () => {
        const sections = videoSections(clip());
        expect(titles(sections)).toEqual(['Video', 'Audio', 'Subtitles', 'Chapters', 'Camera', 'Location', 'Container']);
        expect(rows(sections, 'Video')).toEqual({
            Codec: 'HEVC · Main 10', 'Frame rate': '29.97 fps', Bitrate: '48.5 Mb/s', Color: '10-bit · 4:2:0', HDR: 'HLG', Rotation: '90° clockwise',
        });
        expect(rows(sections, 'Audio')).toEqual({
            English: 'AAC · Stereo · 48 kHz · 187 kb/s · Default',
            Commentary: 'E-AC-3 · 5.1 · 48 kHz · Swedish',
            'Track 3': 'Opus · Mono',
        });
        expect(rows(sections, 'Subtitles')).toEqual({ Swedish: 'SRT · Forced' });
        expect(rows(sections, 'Chapters')).toEqual({ '00:00': 'Opening', '05:12': 'Chapter 2' });
        expect(rows(sections, 'Camera')).toEqual({ Camera: 'Apple iPhone 17 Pro', Software: '27.2' });
        expect(rows(sections, 'Location')).toEqual({ Coordinates: '33.85680° S, 151.21530° E', Altitude: '13 m' });
        expect(rows(sections, 'Container')).toEqual({
            Format: 'QuickTime / MOV', Bitrate: '48.9 Mb/s', Timecode: '01:00:00:00', Encoder: 'Lavf61.7.100',
        });
    });

    it('numbers the streams of a video of several and tells their resolutions apart', () => {
        const sections = videoSections(clip({ video: [{ codec: 'h264', width: 1920, height: 1080 }, { codec: 'h264', width: 640, height: 360 }] }));
        expect(titles(sections).slice(0, 2)).toEqual(['Video 1', 'Video 2']);
        expect(rows(sections, 'Video 2').Resolution).toBe('640 × 360');
        expect(rows(videoSections(clip()), 'Video').Resolution).toBeUndefined();
    });

    it('shows every track of a language of several', () => {
        const english = { codec: 'aac', language: 'eng' };
        const details = new Details({ source: video({ id: 'v' }) });
        details.state = { metadata: { video: { video: [], audio: [english, english], subtitles: [english, english], chapters: [{ start: 1 }, { start: 1.5 }] } }, metadataId: 'v' };
        const element = details.render();
        for (const name of ['details-audio', 'details-subtitles', 'details-chapters']) {
            const rendered = find(find(element, byClass(name))[0], (e) => e.type === 'div' && e.key !== null && e.key !== undefined);
            expect(rendered.map((e) => e.key)).toEqual(['0', '1']);
        }
        details.state = { metadata: { video: { video: [{ codec: 'h264' }, { codec: 'h264' }] } }, metadataId: 'v' };
        expect(find(details.render(), byClass('details-video-2'))).toHaveLength(1);
    });

    it('lists the subtitles beside a video after the ones in it', () => {
        const sections = videoSections(clip({ subtitles: [
            { codec: 'subrip', language: 'swe', forced: true },
            { codec: 'webvtt', language: 'en', file: 'clip.en.vtt' },
            { codec: 'subrip', language: 'eng', title: 'sdh', file: 'clip.eng.sdh.srt' },
            { codec: 'ass', file: 'clip.ass' },
        ] }));
        expect(sections.find((section) => section.title === 'Subtitles').rows).toEqual([
            ['Swedish', 'SRT · Forced'],
            ['English', 'WebVTT · External'],
            ['sdh', 'SRT · English · External'],
            // told by the name of its file alone, which has all of the width of its row
            ['clip.ass', 'ASS · External', null, true],
        ]);
    });

    it('gives a subtitle told by the name of its file a row of all the width, and no other', () => {
        const details = new Details({ source: video() });
        details.state = { metadataId: 'v', metadata: { video: { subtitles: [
            { codec: 'subrip', language: 'swe' },
            { codec: 'subrip', file: 'No.Hard.Feelings.2023.1080p.WEBRip.x265.10bit.AAC5.1-[YTS.MX].srt' },
            { codec: 'subrip' },
        ] } } };
        const section = find(details.render(), byClass('details-subtitles'))[0];
        const rows = find(section, (e) => e.type === 'div' && find(e.props.children, (c) => c.type === 'dt').length === 1 && e.props.className !== 'heading');
        expect(rows.map((row) => [find(row, (e) => e.type === 'dt')[0].props.children, row.props.className])).toEqual([
            ['Swedish', undefined],
            ['No.Hard.Feelings.2023.1080p.WEBRip.x265.10bit.AAC5.1-[YTS.MX].srt', 'wide'],
            ['Track 3', undefined],
        ]);
    });

    it('plays the video from a chapter chosen', () => {
        const onSeek = vi.fn();
        const source = video({ id: 'v' });
        const details = new Details({ source, onSeek });
        details.state = { metadata: { video: clip() }, metadataId: 'v' };
        const chapters = find(details.render(), byClass('details-chapters'))[0];
        const buttons = find(chapters, (e) => e.type === 'button');
        expect(buttons.map((button) => button.props.children)).toEqual(['Opening', 'Chapter 2']);
        buttons[1].props.onClick();
        expect(onSeek).toHaveBeenCalledWith(source, 312.5);
        // and no more than its other rows are buttons
        expect(find(find(details.render(), byClass('details-audio'))[0], (e) => e.type === 'button')).toHaveLength(0);
    });

    it('lists the chapters alone without a player to play them from', () => {
        const details = new Details({ source: video({ id: 'v' }) });
        details.state = { metadata: { video: clip() }, metadataId: 'v' };
        expect(find(find(details.render(), byClass('details-chapters'))[0], (e) => e.type === 'button')).toHaveLength(0);
    });

    it('says nothing of what a video does not say', () => {
        expect(videoSections(null)).toEqual([]);
        expect(videoSections({ video: [], audio: [], subtitles: [], chapters: [] })).toEqual([]);
        expect(titles(videoSections({ video: [{ codec: 'h264' }], audio: [], subtitles: [], chapters: [] }))).toEqual(['Video']);
    });

    it('shows when a video was recorded among the dates', () => {
        const source = video({ id: 'v' });
        const details = new Details({ source });
        expect(labels(details.render())).not.toContain('Recorded');
        details.state = { metadata: { video: clip() }, metadataId: 'v' };
        const element = details.render();
        expect(labels(element)).toContain('Recorded');
        expect(find(element, byClass('details-location'))).toHaveLength(1);
        expect(find(element, byClass('details-chapters'))).toHaveLength(1);
    });

    it('shows when a video was recorded by the clock of a camera that says nothing of its time zone', () => {
        const details = new Details({ source: video({ id: 'v' }) });
        // as a DV camcorder: the time is told as it is, of whatever zone it's read in
        details.state = { metadataId: 'v', metadata: { video: { timecode: '00:09:04:23', recordedLocal: '2003-05-20T11:08:01', video: [{ codec: 'dvvideo' }] } } };
        const element = details.render();
        const rows = find(element, (e) => e.type === 'div' && find(e.props.children, (c) => c.type === 'dt').length === 1);
        const value = (label) => find(rows.find((row) => find(row, (e) => e.type === 'dt')[0].props.children === label), (e) => e.type === 'dd')[0].props.children;
        expect(value('Recorded')).toBe(date('2003-05-20T11:08:01'));
        expect(value('Recorded')).toBe(new Date(2003, 4, 20, 11, 8, 1).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' }));
        expect(value('Timecode')).toBe('00:09:04:23');
        // and of a camera that does say, it's that which is shown
        details.state.metadata.video.recorded = '2026-06-01T14:30:00+10:00';
        const again = details.render();
        const shown = find(find(again, (e) => e.type === 'div' && find(e.props.children, (c) => c.type === 'dt')[0]?.props.children === 'Recorded')[0], (e) => e.type === 'dd')[0].props.children;
        expect(shown).toBe(date('2026-06-01T14:30:00+10:00'));
    });
});

describe('MediaContainer details button', () => {
    const make = (source, props = {}) => new MediaContainer({ view: 'card', source, index: 0, onOpen: vi.fn(), onView: vi.fn(), onDetails: vi.fn(), ...props });

    it('shows the details of a file instead of opening it', () => {
        const instance = make(video());
        const button = find(instance.render(), byClass('details'))[0];
        const event = { preventDefault: vi.fn(), stopPropagation: vi.fn() };
        button.props.onClick(event);
        expect(instance.props.onDetails).toHaveBeenCalledWith(instance.state.current);
        expect(event.stopPropagation).toHaveBeenCalled();
        expect(instance.props.onView).not.toHaveBeenCalled();
    });

    it('marks the file whose details are shown', () => {
        const button = find(make(video(), { detailed: true }).render(), byClass('details'))[0];
        expect(button.props.className).toContain('open');
        expect(button.props['aria-pressed']).toBe(true);
    });

    it('has no details button on a folder', () => {
        expect(find(make({ id: 'f', name: 'f', type: 'Folder', flags: [] }).render(), byClass('details'))).toHaveLength(0);
    });
});
