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

// The speed of a job is that of its last half a minute, as a scan goes through the files at one
// speed and removes what's gone from them at another, and how long an item takes varies with it.
export const WINDOW = 30000;

// how long a job is followed before its speed is told, so that it doesn't start off with a wild guess
export const SETTLING = 5000;

/**
 * Adds how far a job is at a time to what's known of it, and leaves out what's older than the window.
 *
 * @param {Array<{time: number, index: number}>} samples What's known of the job so far.
 * @param {number} time When the job was at the index, in ms.
 * @param {number} index The index of the item the job is at.
 * @returns {Array<{time: number, index: number}>} The samples of the window.
 */
export function sample(samples, time, index) {
    // the items are gone through in parallel, so their reports can arrive out of order
    const last = samples?.at(-1);
    const next = [...(samples ?? []), { time, index: Math.max(index, last?.index ?? index) }];
    // the oldest sample in the window is measured from, so the one right before it is kept as well
    const start = next.findIndex(value => time - value.time <= WINDOW);
    return next.slice(Math.max(0, start - 1));
}

/**
 * Estimates the speed of a job and how long it has left out of what's known of it.
 *
 * @param {Array<{time: number, index: number}>} samples What's known of the job.
 * @param {number} total The number of items the job has.
 * @returns {{rate: number, eta: number} | null} The items it goes through a second and the seconds
 *          it has left, or null as long as it's too early to tell or it isn't going anywhere.
 */
export function estimate(samples, total) {
    if (!samples || samples.length < 2) return null;
    const first = samples[0];
    const last = samples.at(-1);
    const elapsed = last.time - first.time;
    if (elapsed < SETTLING) return null;
    const rate = (last.index - first.index) / (elapsed / 1000);
    if (!(rate > 0)) return null;
    const remaining = Math.max(0, total - last.index - 1);
    return { rate, eta: remaining / rate };
}

/**
 * Tells the speed of a job in the unit that suits it, e.g. "42 items/s" or "12 items/min".
 */
export function formatRate(rate) {
    if (rate >= 1) return `${Math.round(rate)} ${(Math.round(rate) === 1) ? "item" : "items"}/s`;
    const minute = Math.round(rate * 60);
    if (minute >= 1) return `${minute} ${(minute === 1) ? "item" : "items"}/min`;
    const hour = Math.max(1, Math.round(rate * 3600));
    return `${hour} ${(hour === 1) ? "item" : "items"}/h`;
}

/**
 * Tells how long a job has left, roughly, as that's all it can be, e.g. "about 3 min left".
 */
export function formatEta(seconds) {
    if (seconds < 60) return "less than a minute left";
    const minutes = Math.round(seconds / 60);
    if (minutes < 60) return `about ${minutes} min left`;
    const hours = Math.floor(minutes / 60);
    const rest = minutes % 60;
    return `about ${hours} h${(rest > 0) ? ` ${rest} min` : ""} left`;
}
