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

const MB = 1024 * 1024;
const GB = 1024 * MB;

// the start of the day so many days before the given moment, in the time of the browser, as the
// index takes it
function daysAgo(now, days) {
    const date = new Date(now);
    date.setHours(0, 0, 0, 0);
    date.setDate(date.getDate() - days);
    return date.toISOString();
}

// a range of a field of the index from a value up to, but not including, another one
const range = (field, from, to) => `${field}:[${from ?? '*'} TO ${to ?? '*'}${(to == null) ? ']' : '}'}`;

// the shorter side of a photo or a video from a number of pixels up to, but not including, another
// one, so one held upright is of the resolution it's of on its side. What has neither a width nor a
// height, like a folder, counts as nothing and is left out by the lower bound.
const shorter = (from, to) => `{!frange l=${from}${(to == null) ? '' : ` u=${to} incu=false`}}min(def(width,0),def(height,0))`;

// a day as it's in the address and in a date field, e.g. 2026-12-09
const DAY = /^\d{4}-\d{2}-\d{2}$/;

// the start of a day of the address in the time of the browser, or of the one so many days after it
function day(value, days = 0) {
    if (!DAY.test(value ?? '')) return null;
    const [year, month, date] = value.split('-').map(Number);
    const result = new Date(year, month - 1, date + days);
    // a day there is none of, like the 31st of a month of 30, would be one of the month after
    if ((result.getMonth() !== month - 1) && !days) return null;
    return Number.isNaN(result.getTime()) ? null : result;
}

// the parameters of the address the days a file was added from and to are kept in
export const FROM = "from";
export const TO = "to";

/**
 * What the files listed can be narrowed down by. Each filter is a parameter of the address by its
 * key with the key of one of its options as the value, and each option gives the filter query of
 * the index that leaves only the files it's of.
 */
export const FILTERS = [
    {
        key: "type",
        label: "Type",
        options: [
            { key: "photo", label: "Photos", query: () => "type:Photo" },
            { key: "video", label: "Videos", query: () => "type:Video" },
            { key: "folder", label: "Folders", query: () => "type:Folder" },
        ],
    },
    {
        key: "added",
        label: "Added",
        options: [
            { key: "today", label: "Today", query: (now) => range("dateAdded", daysAgo(now, 0)) },
            { key: "week", label: "Last 7 Days", query: (now) => range("dateAdded", daysAgo(now, 7)) },
            { key: "month", label: "Last 30 Days", query: (now) => range("dateAdded", daysAgo(now, 30)) },
            { key: "year", label: "Last 365 Days", query: (now) => range("dateAdded", daysAgo(now, 365)) },
        ],
    },
    {
        key: "size",
        label: "Size",
        options: [
            { key: "small", label: "Under 10 MB", query: () => range("size", null, 10 * MB) },
            { key: "medium", label: "10 to 100 MB", query: () => range("size", 10 * MB, 100 * MB) },
            { key: "large", label: "100 MB to 1 GB", query: () => range("size", 100 * MB, GB) },
            { key: "huge", label: "Over 1 GB", query: () => range("size", GB) },
        ],
    },
    {
        key: "resolution",
        label: "Resolution",
        options: [
            { key: "sd", label: "Below HD", query: () => shorter(1, 720) },
            { key: "hd", label: "HD (720p)", query: () => shorter(720, 1080) },
            { key: "fullhd", label: "Full HD (1080p)", query: () => shorter(1080, 2160) },
            { key: "uhd", label: "4K and Up", query: () => shorter(2160) },
        ],
    },
    {
        // only the videos have one, so any of these leaves nothing but videos
        key: "duration",
        label: "Duration",
        options: [
            { key: "short", label: "Under 1 Minute", query: () => range("duration", null, 60) },
            { key: "medium", label: "1 to 10 Minutes", query: () => range("duration", 60, 600) },
            { key: "long", label: "10 to 60 Minutes", query: () => range("duration", 600, 3600) },
            { key: "feature", label: "Over an Hour", query: () => range("duration", 3600) },
        ],
    },
];

/**
 * The days a file was added from and to that are set in the parameters of an address, as an option
 * of the filter of when a file was added, or null when neither is a day. The day it's to is
 * included, and one that's before the day it's from is ignored.
 */
export function customRange(params) {
    const from = day(params?.get(FROM));
    let to = day(params?.get(TO));
    if (from && to && (to < from)) to = null;
    if (!from && !to) return null;
    return {
        key: "custom",
        label: "Custom",
        from: from ? params.get(FROM) : "",
        to: to ? params.get(TO) : "",
        query: () => range("dateAdded", from?.toISOString(), to ? day(params.get(TO), 1).toISOString() : null),
    };
}

/**
 * The options of the filters that are set in the parameters of an address, by the key of each
 * filter. A value that's none of the options of its filter is ignored, and the days a file was
 * added from and to only count when none of the options of when it was added is set.
 */
export function activeFilters(params) {
    const active = {};
    FILTERS.forEach((filter) => {
        let option = filter.options.find((option) => option.key === params?.get(filter.key));
        if (!option && (filter.key === "added")) option = customRange(params);
        if (option) active[filter.key] = option;
    });
    return active;
}

/**
 * Take all the filters out of the parameters of an address.
 */
export function clearFilters(params) {
    FILTERS.forEach((filter) => params.delete(filter.key));
    params.delete(FROM);
    params.delete(TO);
    return params;
}

/**
 * The filter queries of the index for the filters set in the parameters of an address.
 * @param {URLSearchParams} params The parameters of the address.
 * @param {Date|number} now The moment the dates are counted back from.
 */
export function filterQueries(params, now = Date.now()) {
    return Object.values(activeFilters(params)).map((option) => option.query(now));
}
