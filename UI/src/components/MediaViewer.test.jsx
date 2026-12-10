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
import { MediaViewer } from './MediaViewer';

function makeViewer() {
    const instance = new MediaViewer({});
    instance.setState = vi.fn((state) => { instance.state = { ...instance.state, ...state }; });
    return instance;
}

describe('MediaViewer', () => {
    const clip = { id: 'v', type: 'Video', name: 'c.mp4' };
    const photo = { id: 'p', type: 'Photo', name: 'a.jpg' };

    it('starts a video at the time it is viewed from', () => {
        const instance = makeViewer();
        instance.view([clip], 0, 312.5);
        expect(instance.state.start).toEqual({ id: 'v', time: 312.5 });
        const first = instance.state.start;
        instance.view([clip], 0, 312.5);
        // a new one each time, for the player to seek to it again
        expect(instance.state.start).not.toBe(first);
    });

    it('starts a video viewed without a time and a photo from nowhere', () => {
        const instance = makeViewer();
        instance.view([clip], 0, 60);
        instance.view([clip], 0);
        expect(instance.state.start).toBeNull();
        instance.view([photo], 0, 60);
        expect(instance.state.start).toBeNull();
    });
});
