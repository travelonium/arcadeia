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
import { MediaContainer } from './MediaContainer';

const photo = (extra = {}) => ({ id: 'a', name: 'a.jpg', type: 'Photo', path: '/photos/backup/2019/', fullPath: '/photos/backup/2019/a.jpg', flags: [], ...extra });

function makeInstance(source, props = {}) {
    return new MediaContainer({ view: 'card', source, index: 0, onOpen: vi.fn(), onLocate: vi.fn(), onView: vi.fn(), ...props });
}

// the texts of the folders above and of the folder itself, in the line saying where an item is located
function texts(element) {
    const children = [].concat(element.props.children ?? []);
    return ['above', 'folder'].map((name) => children.find((child) => child?.props?.className === name)?.props?.children);
}

describe('MediaContainer location', () => {
    it('says nothing of where the item is located unless asked to', () => {
        const instance = makeInstance(photo());
        expect(instance.location(photo()).props.className).toBeUndefined();
        expect(instance.render().props.className).not.toContain('located');
    });

    it('shows the folder the item is in apart from the ones above it', () => {
        const instance = makeInstance(photo(), { located: true });
        const element = instance.location(photo());
        expect(element.props.className).toBe('location');
        expect(element.props.title).toBe('Open /photos/backup/2019/');
        expect(texts(element)).toEqual(['photos/backup/', '2019']);
        expect(instance.render().props.className).toContain('located');
    });

    it('names the library for an item at its root', () => {
        const instance = makeInstance(photo({ path: '/' }), { located: true });
        expect(texts(instance.location(photo({ path: '/' })))).toEqual([undefined, 'Library']);
    });

    it('opens the folder instead of the item when clicked', () => {
        const instance = makeInstance(photo(), { located: true });
        const event = { preventDefault: vi.fn(), stopPropagation: vi.fn() };
        instance.location(photo()).props.onClick(event);
        expect(instance.props.onLocate).toHaveBeenCalledWith('/photos/backup/2019/');
        expect(event.stopPropagation).toHaveBeenCalled();
        expect(instance.props.onView).not.toHaveBeenCalled();
        expect(instance.props.onOpen).not.toHaveBeenCalled();
    });
});

describe('MediaContainer sharpness', () => {
    // the elements of a class anywhere in what is rendered
    function find(element, name, found = []) {
        if (!element || (typeof element !== 'object')) return found;
        if (Array.isArray(element)) {
            element.forEach((child) => find(child, name, found));
            return found;
        }
        if (String(element.props?.className ?? '').split(' ').includes(name)) found.push(element);
        find(element.props?.children, name, found);
        return found;
    }

    it('marks a photo that is less sharp than another one that looks like it', () => {
        const source = photo({ blurred: true });
        const marks = find(makeInstance(source).tile(source), 'blurred');
        expect(marks).toHaveLength(1);
        expect(marks[0].props.title).toBe('Less sharp than another photo that looks like this one');
    });

    it('marks no other photo', () => {
        expect(find(makeInstance(photo()).tile(photo()), 'blurred')).toHaveLength(0);
        expect(find(makeInstance(photo({ blurred: false })).tile(photo({ blurred: false })), 'blurred')).toHaveLength(0);
    });
});

describe('MediaContainer origin', () => {
    it('says nothing of where a file came from unless it was downloaded', () => {
        const instance = makeInstance(photo());
        expect(instance.origin(photo()).props.className).toBeUndefined();
    });

    it('names the site a file was downloaded from, with a button rather than a link inside the item', () => {
        const source = photo({ url: 'https://www.example.com/watch?v=abc' });
        const element = makeInstance(source).origin(source);
        expect(element.props.className).toBe('origin');
        const button = element.props.children;
        expect(button.type).toBe('button');
        expect(button.props.title).toBe('Open https://www.example.com/watch?v=abc');
        expect([].concat(button.props.children)).toContain('example.com');
    });

    it('opens the URL in a new tab instead of the file when clicked', () => {
        const open = vi.spyOn(window, 'open').mockImplementation(() => null);
        const source = photo({ url: 'https://example.com/a' });
        const instance = makeInstance(source);
        const button = instance.origin(source).props.children;
        const event = { preventDefault: vi.fn(), stopPropagation: vi.fn() };
        button.props.onClick(event);
        expect(open).toHaveBeenCalledWith('https://example.com/a', '_blank', 'noopener,noreferrer');
        expect(event.stopPropagation).toHaveBeenCalled();
        expect(instance.props.onView).not.toHaveBeenCalled();
        open.mockRestore();
    });

    it('opens nothing but a web address', () => {
        const script = photo({ url: 'javascript:alert(1)' });
        expect(makeInstance(script).origin(script).props.children).not.toContainEqual(expect.objectContaining({ type: 'button' }));
        const text = photo({ url: 'not a url' });
        const element = makeInstance(text).origin(text);
        expect(element.props.title).toBe('not a url');
        expect([].concat(element.props.children)).toContain('not a url');
    });
});
