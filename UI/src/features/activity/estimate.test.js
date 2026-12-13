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
import { sample, estimate, formatRate, formatEta, WINDOW, SETTLING } from './estimate';

const samples = (...values) => values.reduce((result, [time, index]) => sample(result, time, index), undefined);

describe('sample', () => {
    it('keeps the samples of the window and the one right before it', () => {
        const result = samples([0, 0], [10000, 10], [WINDOW + 5000, 50], [WINDOW + 20000, 80]);
        expect(result.map(value => value.time)).toEqual([10000, WINDOW + 5000, WINDOW + 20000]);
    });

    it('never goes back, as the reports of parallel items can arrive out of order', () => {
        const result = samples([0, 10], [1000, 8]);
        expect(result.at(-1).index).toBe(10);
    });
});

describe('estimate', () => {
    it('is not told before the job has been followed for a while', () => {
        expect(estimate(undefined, 100)).toBeNull();
        expect(estimate(samples([0, 0]), 100)).toBeNull();
        expect(estimate(samples([0, 0], [SETTLING - 1, 10]), 100)).toBeNull();
    });

    it('is not told of a job that is not going anywhere', () => {
        expect(estimate(samples([0, 5], [SETTLING, 5]), 100)).toBeNull();
    });

    it('is the speed of the window and the time the rest takes at it', () => {
        // a slow start that's out of the window is left out of the speed, all but the sample right before it
        const result = estimate(samples([0, 0], [5000, 10], [20000, 50], [WINDOW + 15000, 410]), 1411);
        expect(result.rate).toBe(10);
        expect(result.eta).toBe(100);
    });

    it('has no time left once the last item is reached', () => {
        expect(estimate(samples([0, 0], [SETTLING, 99]), 100).eta).toBe(0);
    });
});

describe('formatRate', () => {
    it('tells the speed in the unit that suits it', () => {
        expect(formatRate(42.4)).toBe('42 items/s');
        expect(formatRate(1)).toBe('1 item/s');
        expect(formatRate(0.2)).toBe('12 items/min');
        expect(formatRate(1 / 60)).toBe('1 item/min');
        expect(formatRate(1 / 600)).toBe('6 items/h');
        expect(formatRate(1 / 360000)).toBe('1 item/h');
    });
});

describe('formatEta', () => {
    it('tells the time left roughly', () => {
        expect(formatEta(0)).toBe('less than a minute left');
        expect(formatEta(59)).toBe('less than a minute left');
        expect(formatEta(170)).toBe('about 3 min left');
        expect(formatEta(3599)).toBe('about 1 h left');
        expect(formatEta(3600 + 20 * 60)).toBe('about 1 h 20 min left');
    });
});
