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

export const initialState = {
    // whether who's signed in has been asked for yet
    ready: false,
    // whether the users are to sign in at all, which they aren't on a public instance
    enabled: false,
    // whether the first admin is yet to be created
    setup: false,
    // who's signed in: the id, the username and the role
    user: null,
};

async function request(url, body = undefined) {
    const response = await fetch(url, {
        method: (body === undefined) ? "GET" : "POST",
        headers: {
            accept: "application/json",
            ...((body !== undefined) && { "Content-Type": "application/json" }),
        },
        ...((body !== undefined) && { body: JSON.stringify(body) }),
    });
    if (!response.ok) {
        let error = null;
        try { error = await response.json(); } catch { /* an answer with nothing in it */ }
        if (response.status === 429) throw new Error("Too many attempts. Try again in a minute.");
        throw new Error(error?.message ?? error?.detail ?? error?.title ?? "The request failed.");
    }
    const text = await response.text();
    return text ? JSON.parse(text) : null;
}

const thunk = (type, call) => createAsyncThunk(type, async (argument, thunkAPI) => {
    try {
        return await call(argument, thunkAPI);
    } catch (error) {
        return thunkAPI.rejectWithValue(error.message);
    }
});

export const readStatus = thunk("auth/status", () => request("/api/auth/status"));

export const signIn = thunk("auth/login", (credentials) => request("/api/auth/login", credentials));

export const setUp = thunk("auth/setup", (credentials) => request("/api/auth/setup", credentials));

export const signOut = thunk("auth/logout", async (_, thunkAPI) => {
    await request("/api/auth/logout", {});
    return await thunkAPI.dispatch(readStatus()).unwrap();
});

// the picture is set to one made of an image file, or removed when there's none given
export const setPicture = thunk("auth/picture", async (file) => {
    let options = { method: "DELETE", headers: { accept: "application/json" } };
    if (file) {
        const body = new FormData();
        body.append("picture", file);
        options = { method: "PUT", headers: { accept: "application/json" }, body };
    }
    const response = await fetch("/api/auth/picture", options);
    if (!response.ok) {
        let error = null;
        try { error = await response.json(); } catch { /* an answer with nothing in it */ }
        if (response.status === 413) throw new Error("The image is too large. A picture is an image of up to 8 MB.");
        throw new Error(error?.message ?? error?.detail ?? error?.title ?? "The request failed.");
    }
    return await response.json();
});

// what the user is called is by their username when it's set to nothing
export const setNickname = thunk("auth/nickname", async (nickname) => {
    const response = await fetch("/api/auth/profile", {
        method: "PATCH",
        headers: { accept: "application/json", "Content-Type": "application/json" },
        body: JSON.stringify({ nickname: nickname ?? "" }),
    });
    if (!response.ok) {
        let error = null;
        try { error = await response.json(); } catch { /* an answer with nothing in it */ }
        throw new Error(error?.message ?? error?.detail ?? error?.title ?? "The request failed.");
    }
    return await response.json();
});

export const changePassword = thunk("auth/password", (change) => request("/api/auth/password", change));

const apply = (state, action) => {
    state.ready = true;
    state.enabled = action.payload?.enabled ?? false;
    state.setup = action.payload?.setup ?? false;
    state.user = action.payload?.user ?? null;
};

export const authSlice = createSlice({
    name: 'auth',
    initialState: initialState,
    reducers: {},
    extraReducers: (builder) => {
        builder
        .addCase(readStatus.fulfilled, apply)
        // the server couldn't be asked: there's nothing to show but that it's being waited for
        .addCase(readStatus.rejected, (state) => { state.ready = false; })
        .addCase(signIn.fulfilled, apply)
        .addCase(setUp.fulfilled, apply)
        .addCase(signOut.fulfilled, apply)
        // the user as they are now, with the picture they have or without one
        .addCase(setPicture.fulfilled, (state, action) => { if (state.user && action.payload) state.user = action.payload; })
        .addCase(setNickname.fulfilled, (state, action) => { if (state.user && action.payload) state.user = action.payload; });
    }
});

/** Whether the one signed in is an admin, which anyone is taken for on a public instance. */
export const selectIsAdmin = (state) => !state.auth.enabled || (state.auth.user?.role === "Admin");

// what a user is called where they're shown: by their nickname when they have one, and by the
// username they sign in with otherwise
export const nameOf = (user) => user?.nickname || user?.username || "";

export const selectUser = (state) => state.auth.enabled ? state.auth.user : null;

export default authSlice.reducer;
