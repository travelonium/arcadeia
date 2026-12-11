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

const initialState = {
    view: {
        default: "card",
    },
    theme: "light",
    player: {
        // the sound of the last player used, which the next one starts with
        volume: 1,
        muted: false,
    },
    scrollPosition: {},
    similar: {
        // how alike the files listed as similar have to look, as one of the levels of similar.js
        sensitivity: 4,
    },
    // the map the location of a photo or a video is opened on, as one of the maps of maps.js
    map: "google",
    uploads: {
        items: [
            /*
            {
                state: 'queued' | 'active' | 'failed' | 'succeeded' | 'skipped'
                key: a unique key identifying the upload item in the dictionary
                name: the specified or designated file name of the uploaded item
                url: the URL of the upload item when the dropped item is a URL
                file: the File object of the upload item when the dropped item is file
                path: the destination path where the item is to be uploaded to
                timestamp: unix epoch when the item was inserted or changed state
                toast: the toast id related to the active upload item,
                status: the last updated status of the upload item,
                error: the last reported error message,
                existing: the name, path and fullPath of the file of the library with the same content, of a skipped item,
                force: whether the item is to be uploaded even when it's in the library already,
            }
            */
        ],
        progress: {
            /*
            [key]: {
                value: the progress of the active upload item,
                timestamp: unix epoch when the progress was updated
            }
            */
        },
        simultaneous: 4,
        // what's done with a file of the name of one already in its folder: 'rename' saves it to the
        // name with a number added and 'overwrite' replaces the one there
        conflict: 'rename',
        // whether the files and URLs already in the library are uploaded again rather than left out
        reupload: false,
        paused: false,
    },
    history: {
        items: 100,
    }
};

export default initialState;
