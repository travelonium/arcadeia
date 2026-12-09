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
import reducer, { reportJob, removeJob, clearJobs, selectActiveJobs, selectFinishedJobs } from './slice';

const reduce = (...actions) => actions.reduce((state, action) => reducer(state, action), undefined);

describe('reportJob', () => {
    it('adds a job as active with the most recently started one first', () => {
        const state = reduce(reportJob({ id: 'a', kind: 'scan', title: 'Scanning' }), reportJob({ id: 'b', kind: 'update', title: 'Updating' }));
        expect(state.jobs.map(job => job.id)).toEqual(['b', 'a']);
        expect(state.jobs[1]).toMatchObject({ id: 'a', kind: 'scan', title: 'Scanning', state: 'active', progress: null });
    });

    it('ignores a report without an id', () => {
        expect(reduce(reportJob({ title: 'Scanning' })).jobs).toEqual([]);
    });

    it('updates a job in place so the list does not jump around', () => {
        const state = reduce(
            reportJob({ id: 'a', title: 'Scanning', progress: 0.1 }),
            reportJob({ id: 'b', title: 'Updating', progress: 0.1 }),
            reportJob({ id: 'a', detail: 'clip.mp4', progress: 0.5 }),
        );
        expect(state.jobs.map(job => job.id)).toEqual(['b', 'a']);
        expect(state.jobs[1]).toMatchObject({ title: 'Scanning', detail: 'clip.mp4', progress: 0.5 });
    });

    it('never moves the progress of an active job back, as the reports can arrive out of order', () => {
        const state = reduce(reportJob({ id: 'a', progress: 0.6 }), reportJob({ id: 'a', progress: 0.4, detail: 'late.mp4' }));
        expect(state.jobs[0]).toMatchObject({ progress: 0.6, detail: 'late.mp4' });
    });

    it('ignores the progress reported after the job has finished', () => {
        const state = reduce(
            reportJob({ id: 'a', progress: 0.9 }),
            reportJob({ id: 'a', progress: 1, state: 'succeeded', detail: '10 items' }),
            reportJob({ id: 'a', progress: 0.8, state: 'active', detail: 'late.mp4' }),
        );
        expect(state.jobs).toHaveLength(1);
        expect(state.jobs[0]).toMatchObject({ state: 'succeeded', progress: 1, detail: '10 items' });
    });

    it('moves a job to the top when it finishes', () => {
        const state = reduce(reportJob({ id: 'a' }), reportJob({ id: 'b' }), reportJob({ id: 'a', state: 'cancelled' }));
        expect(state.jobs.map(job => job.id)).toEqual(['a', 'b']);
    });

    it('keeps only the most recent finished jobs', () => {
        const actions = Array.from({ length: 25 }, (_, index) => reportJob({ id: `job-${index}`, state: 'succeeded' }));
        const state = reduce(reportJob({ id: 'running' }), ...actions);
        expect(selectFinishedJobs({ activity: state })).toHaveLength(20);
        expect(state.jobs[0].id).toBe('job-24');
        expect(selectActiveJobs({ activity: state }).map(job => job.id)).toEqual(['running']);
    });
});

describe('removeJob', () => {
    it('removes the job, running or not', () => {
        const state = reduce(reportJob({ id: 'a' }), reportJob({ id: 'b', state: 'failed' }), removeJob('a'));
        expect(state.jobs.map(job => job.id)).toEqual(['b']);
    });
});

describe('clearJobs', () => {
    it('removes the finished jobs and keeps the running ones', () => {
        const state = reduce(
            reportJob({ id: 'a' }),
            reportJob({ id: 'b', state: 'succeeded' }),
            reportJob({ id: 'c', state: 'failed' }),
            reportJob({ id: 'd', state: 'cancelled' }),
            clearJobs(),
        );
        expect(state.jobs.map(job => job.id)).toEqual(['a']);
    });
});
