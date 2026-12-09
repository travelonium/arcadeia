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
import { FILTERS, activeFilters, filterQueries, customRange, clearFilters } from './filters';

const params = (search) => new URLSearchParams(search);

describe('filterQueries', () => {
    it('is empty when no filter is set', () => {
        expect(filterQueries(params('?recursive=true&similar=true'))).toEqual([]);
    });

    it('filters by the type', () => {
        expect(filterQueries(params('?type=video'))).toEqual(['type:Video']);
        expect(filterQueries(params('?type=photo'))).toEqual(['type:Photo']);
        expect(filterQueries(params('?type=folder'))).toEqual(['type:Folder']);
    });

    it('filters by the size from a bound up to, but not including, the next', () => {
        expect(filterQueries(params('?size=small'))).toEqual(['size:[* TO 10485760}']);
        expect(filterQueries(params('?size=medium'))).toEqual(['size:[10485760 TO 104857600}']);
        expect(filterQueries(params('?size=large'))).toEqual(['size:[104857600 TO 1073741824}']);
        expect(filterQueries(params('?size=huge'))).toEqual(['size:[1073741824 TO *]']);
    });

    it('filters by the duration in seconds', () => {
        expect(filterQueries(params('?duration=short'))).toEqual(['duration:[* TO 60}']);
        expect(filterQueries(params('?duration=medium'))).toEqual(['duration:[60 TO 600}']);
        expect(filterQueries(params('?duration=long'))).toEqual(['duration:[600 TO 3600}']);
        expect(filterQueries(params('?duration=feature'))).toEqual(['duration:[3600 TO *]']);
    });

    it('filters by when a file was added, from the start of a day of the browser', () => {
        const now = new Date(2026, 11, 9, 15, 30, 12);
        expect(filterQueries(params('?added=today'), now)).toEqual([`dateAdded:[${new Date(2026, 11, 9).toISOString()} TO *]`]);
        expect(filterQueries(params('?added=week'), now)).toEqual([`dateAdded:[${new Date(2026, 11, 2).toISOString()} TO *]`]);
        expect(filterQueries(params('?added=month'), now)).toEqual([`dateAdded:[${new Date(2026, 10, 9).toISOString()} TO *]`]);
        expect(filterQueries(params('?added=year'), now)).toEqual([`dateAdded:[${new Date(2025, 11, 9).toISOString()} TO *]`]);
    });

    it('gives the same query all through a day, so it is not another search every time', () => {
        expect(filterQueries(params('?added=week'), new Date(2026, 11, 9, 0, 0, 1))).toEqual(filterQueries(params('?added=week'), new Date(2026, 11, 9, 23, 59, 59)));
    });

    it('combines the filters that are set', () => {
        expect(filterQueries(params('?type=video&size=huge&duration=feature'))).toEqual(['type:Video', 'size:[1073741824 TO *]', 'duration:[3600 TO *]']);
    });

    it('ignores what is none of the options of a filter, as anything may be in an address', () => {
        expect(filterQueries(params('?type=Video OR *:*&size=&duration=forever'))).toEqual([]);
    });
});

describe('the resolution', () => {
    it('goes by the shorter side, so what is held upright is of the resolution it is of on its side', () => {
        expect(filterQueries(params('?resolution=sd'))).toEqual(['{!frange l=1 u=720 incu=false}min(def(width,0),def(height,0))']);
        expect(filterQueries(params('?resolution=hd'))).toEqual(['{!frange l=720 u=1080 incu=false}min(def(width,0),def(height,0))']);
        expect(filterQueries(params('?resolution=fullhd'))).toEqual(['{!frange l=1080 u=2160 incu=false}min(def(width,0),def(height,0))']);
        expect(filterQueries(params('?resolution=uhd'))).toEqual(['{!frange l=2160}min(def(width,0),def(height,0))']);
    });
});

describe('the days a file was added from and to', () => {
    const iso = (year, month, date) => new Date(year, month - 1, date).toISOString();

    it('includes both days', () => {
        expect(filterQueries(params('?from=2026-01-01&to=2026-03-31'))).toEqual([`dateAdded:[${iso(2026, 1, 1)} TO ${iso(2026, 4, 1)}}`]);
    });

    it('takes either one alone', () => {
        expect(filterQueries(params('?from=2026-01-01'))).toEqual([`dateAdded:[${iso(2026, 1, 1)} TO *]`]);
        expect(filterQueries(params('?to=2026-03-31'))).toEqual([`dateAdded:[* TO ${iso(2026, 4, 1)}}`]);
    });

    it('is of a single day when both are the same', () => {
        expect(filterQueries(params('?from=2026-12-09&to=2026-12-09'))).toEqual([`dateAdded:[${iso(2026, 12, 9)} TO ${iso(2026, 12, 10)}}`]);
    });

    it('counts as the one filter of when a file was added', () => {
        const active = activeFilters(params('?from=2026-01-01&to=2026-03-31&type=video'));
        expect(Object.keys(active)).toEqual(['type', 'added']);
        expect(active.added).toMatchObject({ key: 'custom', from: '2026-01-01', to: '2026-03-31' });
    });

    it('gives way to an option of when a file was added', () => {
        expect(activeFilters(params('?added=week&from=2026-01-01')).added.key).toBe('week');
    });

    it('ignores what is no day, as anything may be in an address', () => {
        expect(customRange(params('?from=yesterday&to=2026-02-31'))).toBe(null);
        expect(customRange(params('?from=2026-13-01'))).toBe(null);
        expect(customRange(params('?from=*] OR *:[*'))).toBe(null);
        expect(filterQueries(params('?from=2026-01-01&to=soon'))).toEqual([`dateAdded:[${iso(2026, 1, 1)} TO *]`]);
    });

    it('ignores the day it is to when that is before the one it is from', () => {
        expect(customRange(params('?from=2026-03-01&to=2026-01-01'))).toMatchObject({ from: '2026-03-01', to: '' });
    });

    it('is none when neither is set', () => {
        expect(customRange(params('?added=week'))).toBe(null);
        expect(customRange(undefined)).toBe(null);
    });
});

describe('clearFilters', () => {
    it('takes the filters out of the address and leaves the rest', () => {
        expect(clearFilters(params('?recursive=true&type=video&resolution=hd&from=2026-01-01&to=2026-02-01&similar=true')).toString()).toBe('recursive=true&similar=true');
    });
});

describe('activeFilters', () => {
    it('gives the option set of each filter by its key', () => {
        const active = activeFilters(params('?type=video&added=week'));
        expect(Object.keys(active)).toEqual(['type', 'added']);
        expect(active.type.label).toBe('Videos');
    });

    it('copes with no parameters', () => {
        expect(activeFilters(undefined)).toEqual({});
    });
});

describe('FILTERS', () => {
    it('has keys that are none of the other parameters of the address', () => {
        const taken = ['query', 'recursive', 'duplicates', 'similar', 'like', 'flags', 'values', 'from', 'to'];
        FILTERS.forEach((filter) => expect(taken).not.toContain(filter.key));
        expect(new Set(FILTERS.map(filter => filter.key)).size).toBe(FILTERS.length);
    });
});
