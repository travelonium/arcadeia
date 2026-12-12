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

import { readStatus } from './slice';

/**
 * Has it asked who's signed in whenever the API answers that nobody is, which is what happens once
 * a session has ended. Every request goes through fetch on its own, so it's there that it's seen.
 */
export function watchUnauthorized(store, target = window) {
    const original = target.fetch;
    let asking = null;
    target.fetch = async function (...parameters) {
        const response = await original.apply(this, parameters);
        if (response.status === 401) {
            let url = "";
            try { url = new URL(response.url || String(parameters[0]?.url ?? parameters[0]), target.location?.href).pathname; } catch { /* not an address */ }
            // what's asked of the signing in itself tells so in its own answer
            if (url.startsWith("/api/") && !url.startsWith("/api/auth/") && !asking) {
                asking = Promise.resolve(store.dispatch(readStatus())).finally(() => { asking = null; });
            }
        }
        return response;
    };
    return () => { target.fetch = original; };
}
