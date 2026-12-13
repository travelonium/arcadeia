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

import { createSlice, createSelector } from '@reduxjs/toolkit';

// the number of finished jobs to keep around for the activity panel
const FINISHED_LIMIT = 20;

const FINISHED = ['succeeded', 'failed', 'cancelled'];

const initialState = {
    jobs: [
        /*
        {
            id: a unique identifier of the job, e.g. the uuid the server reports the progress with
            kind: 'scan' | 'update' | 'delete'
            title: what the job is doing
            detail: the item the job is currently processing or a summary once it has finished
            progress: the progress of the job from 0.0 to 1.0 or null when it's not known
            rate: the items it goes through a second, or null as long as that's not known
            eta: the seconds it has left, or null as long as that's not known
            state: 'active' | 'succeeded' | 'failed' | 'cancelled'
            timestamp: unix epoch when the job was last reported
        }
        */
    ],
};

export const activitySlice = createSlice({
    name: 'activity',
    initialState: initialState,
    reducers: {
        /**
         * Add a job or update the one with the same id, the most recently reported job first.
         */
        reportJob: (state, action) => {
            const { id, ...value } = action.payload ?? {};
            if (!id) return;
            const index = state.jobs.findIndex(job => job.id === id);
            const existing = (index !== -1) ? state.jobs[index] : null;
            const next = value.state ?? existing?.state ?? 'active';
            if (existing && FINISHED.includes(existing.state) && !FINISHED.includes(next)) {
                // the progress of a job is reported by parallel tasks, the reports of which can
                // arrive after the one that finished it
                return;
            }
            const job = { kind: 'job', title: null, detail: null, progress: null, rate: null, eta: null, ...existing, ...value, id, state: next, timestamp: Date.now() };
            if (existing && (next === 'active') && (existing.progress != null) && (job.progress != null)) {
                // for the same reason, the progress of an active job never goes back
                job.progress = Math.max(existing.progress, job.progress);
            }
            if (existing && (existing.state === next)) {
                // keep the position of the job so the list doesn't jump around on every report
                state.jobs[index] = job;
            } else {
                if (existing) state.jobs.splice(index, 1);
                state.jobs.unshift(job);
            }
            // drop the oldest finished jobs once there are too many of them
            let finished = 0;
            state.jobs = state.jobs.filter(job => !FINISHED.includes(job.state) || (++finished <= FINISHED_LIMIT));
        },
        removeJob: (state, action) => {
            state.jobs = state.jobs.filter(job => job.id !== action.payload);
        },
        /**
         * Remove the finished jobs, the active ones can only be dismissed one by one.
         */
        clearJobs: (state) => {
            state.jobs = state.jobs.filter(job => !FINISHED.includes(job.state));
        },
    },
});

export const selectJobs = (state) => state.activity.jobs;

export const selectActiveJobs = createSelector([selectJobs], (jobs) => jobs.filter(job => job.state === 'active'));

export const selectFinishedJobs = createSelector([selectJobs], (jobs) => jobs.filter(job => FINISHED.includes(job.state)));

const { actions, reducer } = activitySlice;
export const { reportJob, removeJob, clearJobs } = actions;
export default reducer;
