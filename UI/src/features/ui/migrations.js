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

import uiInitialState from './initialState';

/**
 * Turn the upload settings stored before into the ones that replaced them. "skipExisting" became
 * "reupload", the other way round, which takes the place of the one of that name left out of the
 * settings that had no control, and "overwrite" and "duplicate" became "conflict". A file of a name
 * already in its folder was left out with neither of them, which isn't one of the choices any more,
 * so it's renamed as before.
 */
export function migrateUploadSettings(state) {
    const uploads = state?.ui?.uploads;
    if (!uploads) return state;
    const { skipExisting, overwrite, duplicate, ...rest } = uploads;
    return {
        ...state,
        ui: {
            ...state.ui,
            uploads: {
                ...rest,
                reupload: (skipExisting === undefined) ? uiInitialState.uploads.reupload : !skipExisting,
                conflict: (overwrite && !duplicate) ? 'overwrite' : uiInitialState.uploads.conflict,
            }
        }
    };
}
