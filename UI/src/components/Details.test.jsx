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
import { Details, date, web } from './Details';
import { MediaContainer } from './MediaContainer';

vi.mock('react-toastify', () => ({ toast: { success: vi.fn(), error: vi.fn() } }));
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
