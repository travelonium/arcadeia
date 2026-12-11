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

import { describe, it, expect } from 'vitest';
import { MAPS, MAP, mapProvider, mapLink } from './maps';

describe('mapProvider', () => {
    it('is the map of its value', () => {
        expect(mapProvider('apple').name).toBe('Apple Maps');
        expect(mapProvider('openstreetmap').name).toBe('OpenStreetMap');
    });

    it('is Google Maps when there is none of the value', () => {
        expect(MAP).toBe('google');
        expect(mapProvider().name).toBe('Google Maps');
        expect(mapProvider(null).name).toBe('Google Maps');
        expect(mapProvider('atlas').name).toBe('Google Maps');
    });

    it('names each of the maps and tells them apart', () => {
        expect(MAPS.map((map) => map.value)).toEqual(['google', 'apple', 'bing', 'openstreetmap']);
        expect(MAPS.every((map) => map.name && (typeof map.link === 'function'))).toBe(true);
    });
});

describe('mapLink', () => {
    it('links a location to the map set', () => {
        expect(mapLink(-33.85, 151.21, 'google')).toBe('https://www.google.com/maps/search/?api=1&query=-33.85,151.21');
        expect(mapLink(-33.85, 151.21, 'apple')).toBe('https://maps.apple.com/?ll=-33.85,151.21&q=-33.85,151.21');
        expect(mapLink(-33.85, 151.21, 'bing')).toBe('https://bing.com/maps/default.aspx?cp=-33.85~151.21&lvl=16&sp=point.-33.85_151.21_-33.85%2C%20151.21');
        expect(mapLink(-33.85, 151.21, 'openstreetmap')).toBe('https://www.openstreetmap.org/?mlat=-33.85&mlon=151.21#map=16/-33.85/151.21');
    });

    it('links a location to the south and to the west', () => {
        expect(mapLink(-22.9519, -43.2105, 'google')).toBe('https://www.google.com/maps/search/?api=1&query=-22.9519,-43.2105');
        expect(mapLink(-22.9519, -43.2105, 'bing')).toBe('https://bing.com/maps/default.aspx?cp=-22.9519~-43.2105&lvl=16&sp=point.-22.9519_-43.2105_-22.9519%2C%20-43.2105');
    });

    it('links to Google Maps when no map is set', () => {
        expect(mapLink(-33.85, 151.21)).toBe(mapLink(-33.85, 151.21, 'google'));
        expect(mapLink(-33.85, 151.21, 'atlas')).toBe(mapLink(-33.85, 151.21, 'google'));
    });
});
