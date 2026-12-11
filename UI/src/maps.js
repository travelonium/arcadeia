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

// the maps a location can be opened on, each with the link to it that drops a pin on the
// coordinates, which are in decimal degrees, negative to the south and to the west
export const MAPS = [
    {
        value: 'google',
        name: 'Google Maps',
        link: (latitude, longitude) => `https://www.google.com/maps/search/?api=1&query=${latitude},${longitude}`,
    },
    {
        value: 'apple',
        name: 'Apple Maps',
        link: (latitude, longitude) => `https://maps.apple.com/?ll=${latitude},${longitude}&q=${latitude},${longitude}`,
    },
    {
        value: 'bing',
        name: 'Bing Maps',
        // the pin is named, here after its coordinates, and what it's made of is set apart by underscores
        link: (latitude, longitude) => `https://bing.com/maps/default.aspx?cp=${latitude}~${longitude}&lvl=16&sp=point.${latitude}_${longitude}_${encodeURIComponent(`${latitude}, ${longitude}`)}`,
    },
    {
        value: 'openstreetmap',
        name: 'OpenStreetMap',
        link: (latitude, longitude) => `https://www.openstreetmap.org/?mlat=${latitude}&mlon=${longitude}#map=16/${latitude}/${longitude}`,
    },
];

// the map the locations are opened on unless another is set
export const MAP = 'google';

/**
 * The map of a value, which is the default one when there's none of it, as of a state saved before
 * there was one to set.
 */
export function mapProvider(value) {
    return MAPS.find((map) => map.value === value) ?? MAPS.find((map) => map.value === MAP);
}

/**
 * The link to a location on a map, opened from the page.
 */
export function mapLink(latitude, longitude, value) {
    return mapProvider(value).link(latitude, longitude);
}
