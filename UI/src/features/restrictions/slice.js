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

import { createSlice, createAsyncThunk } from '@reduxjs/toolkit';

/**
 * What the admins have hidden from the users: each a file or a folder with those it's hidden
 * from. It's read by the admins alone, to show what's hidden where they browse and to manage it.
 */
export const readRestrictions = createAsyncThunk(
    'restrictions/read',
    async (_, { rejectWithValue }) => {
        try {
            const response = await fetch("/api/restrictions", { headers: { accept: "application/json" } });
            if (!response.ok) return rejectWithValue(response.statusText);
            return await response.json();
        } catch (error) {
            return rejectWithValue(error.message);
        }
    }
);

// a path as it's told from another, however it's written at its end
export const plain = (path) => (path ?? "").replace(/\/+$/, "");

/**
 * What hides a path: what's set on it, or on a folder it's in, or nothing.
 * @param {Array} list The restrictions.
 * @param {string} path The full path of a file or a folder.
 */
export function hiding(list, path) {
    const asked = plain(path);
    if (!asked || !list?.length) return [];
    return list.filter((item) => (asked === item.path) || asked.startsWith(item.path + "/"));
}

const restrictionsSlice = createSlice({
    name: 'restrictions',
    initialState: {
        list: [],
        ready: false,
    },
    reducers: {},
    extraReducers: (builder) => {
        builder
        .addCase(readRestrictions.fulfilled, (state, action) => {
            state.list = Array.isArray(action.payload) ? action.payload : [];
            state.ready = true;
        })
        // an instance with no users has none of them
        .addCase(readRestrictions.rejected, (state) => {
            state.list = [];
            state.ready = true;
        });
    }
});

export default restrictionsSlice.reducer;
