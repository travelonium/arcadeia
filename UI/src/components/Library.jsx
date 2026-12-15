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

import cx from 'classnames';
import Spinner from './Spinner';
import Row from 'react-bootstrap/Row';
import Col from 'react-bootstrap/Col';
import UploadZone from './UploadZone';
import { connect } from "react-redux";
import { toast } from 'react-toastify';
import { reportJob } from '../features/activity/slice';
import MediaViewer from './MediaViewer';
import Uploads from './toolbar/Uploads';
import LibraryToolbar from './toolbar/LibraryToolbar';
import update from 'immutability-helper';
import React, { Component } from 'react';
import { isEqual, isEmpty } from 'lodash';
import Modal from 'react-bootstrap/Modal';
import Button from 'react-bootstrap/Button';
import MediaContainer from './MediaContainer';
import Details from './Details';
import AccessDialog from './AccessDialog';
import { readRestrictions } from '../features/restrictions/slice';
import { selectIsAdmin, selectUser } from '../features/auth/slice';
import Container from 'react-bootstrap/Container';
import Breadcrumb from 'react-bootstrap/Breadcrumb';
import Sized from './Sized';
import { Grid } from 'react-window';

// The fields returned for every result row (top-level and nested children/duplicates). Deliberately
// excludes "transcript" and "transcriptSegments": they're matched for relevance via `qf` below, but
// returning the full transcript text for every row (up to `rows: 10000` on a plain listing, or for
// each of a parent's nested children) would make responses enormous. "transcriptLanguage" and
// "subtitles" are kept - they're just a short language code and a small list of stream metadata.
const FIELDS = "id,name,type,parent,parentType,parents,description,path,fullPath,flags,views,size," +
               "checksum,thumbnailsId,dateAdded,dateCreated,dateModified,dateTaken,dateAccessed,contentType,extension," +
               "thumbnails,duration,width,height,sharpness,url,transcriptLanguage,subtitles,name_ngram,description_ngram,path_ngram";

import { findDuplicates, findHeirs, pickOriginal } from '../duplicates';
import { filterQueries } from '../filters';
import { groupSimilar, sortSimilar, pickKeeper, findBlurred, findSimilarCopies, tolerances } from '../similar';
import { setScrollPosition } from '../features/ui/slice';
import { clone, extract, size, querify, withRouter, isEqualExcluding, differenceWith, getFlag, encodePath } from '../utils';

// how many checksums of duplicates are sent to the index at once, well within what it takes in a request
const DUPLICATES_BATCH = 20000;

// how long after the items arrive their tiles are still staggered, and over how many steps at most
const ENTRANCE_WINDOW = 600;
const ENTRANCE_STEPS = 12;

// the windows too narrow or too short to spare the height of the bars above the grid, where the bars
// scroll away with the grid as one page instead of the grid scrolling on its own below them
const PAGED = '(max-width: 767.98px), (max-height: 499.98px)';

export class Library extends Component {

    static displayName = Library.name;

    constructor(props) {
        super(props);
        this.items = [];            // temporary storage for the state.items while the full results are being retrieved
        this.current = -1;          // the current item index being viewed in the MediaViewer
        this.viewing = false;       // indicates that a media is being viewed in the MediaViewer
        this.editing = false;       // indicates that text editing is in progress and should inhibit low level keyboard input capturing
        this.mediaContainers = {};  // stores the refs to MediaContainers with keys corresponding to indexes
        this.selected = new Set();  // stores the IDs of selected MediaContainers
        this.grid = React.createRef();
        this.cell = this.cell.bind(this);
        this.onScroll = this.onScroll.bind(this);
        this.onPaged = this.onPaged.bind(this);
        this.onPageScroll = this.onPageScroll.bind(this);
        this.gridView = this.gridView.bind(this);
        this.media = window.matchMedia?.(PAGED);  // tells whether the window is one the library scrolls as a page in
        this.layout = { columnCount: 1, rowCount: 0, rowHeight: 0 };  // how the grid was last laid out
        this.rendered = 0;          // how many times the library has been rendered, which its tiles are along with it
        this.requested = null;      // where the grid was last taken to and left, as opposed to scrolled to by hand
        this.size = null;           // the room the grid was last laid out in
        // bound once so that the very same listener that was installed can be removed
        this.onKeyDown = this.onKeyDown.bind(this);
        this.anchor = null;         // the index of the last individually selected MediaContainer, where a range starts from
        this.entered = 0;           // when the items of the displayed folder or search arrived, for the entrance of their tiles
        this.displayed = null;      // the folder or search the items of which are displayed
        this.uploads = React.createRef();
        this.uploadZone = React.createRef();
        this.gridWrapper = React.createRef();
        this.mediaViewer = React.createRef();
        this.controller = new AbortController();
        this.scrollToTopButton = React.createRef();
        this.storeScrollPositionTimeout = null;
        this.state = {
            loading: false,
            status: "",
            confirming: false,  // indicates that the deletion of the selected items is awaiting a confirmation
            paged: this.media?.matches ?? false,  // indicates that the bars scroll away with the grid, as one page
            items: null,    // a null value indicates that no search has yet been performed
            details: null,  // the id of the file whose details are shown beside the grid
            options: {
                videoPlayer: {
                    seekStep: {
                        small: 15,
                        medium: 30,
                        big: 60
                    },
                    volumeStep: 0.1
                },
                photoViewer: {
                    zoom: {
                        ratio: 0.1,
                        hasTooltip: true,
                    },
                }
            }
        };
    }

    get pathname() {
        try {
            return decodeURI(this.props?.location?.pathname || "");
        } catch (error) {
            console.error('Error decoding the URI:', error);
            return null;
        }
    }

    get path() {
        return this.getPath(this.props?.location?.pathname);
    }

    get name() {
        return this.getName(this.props?.location?.pathname)
    }

    get query() {
        return this.props.searchParams.get('query');
    }

    get favorite() {
        return this.getFlag(1);
    }

    get recursive() {
        return this.props.searchParams.get("recursive") === "true";
    }

    get searching() {
        return this.props.searchParams.get('query') ? true : false;
    }

    get duplicates() {
        return this.props.searchParams.get("duplicates") === "true";
    }

    // the photos that look alike, which the exact duplicates of a file take precedence over
    get similar() {
        return (this.props.searchParams.get("similar") === "true") && !this.duplicates;
    }

    // the id of the one file whose look-alikes are listed, when it isn't all of those that look alike
    get like() {
        return this.similar ? this.props.searchParams.get("like") : null;
    }

    componentDidMount() {
        console.debug("componentDidMount()");
        // what's hidden from the users is shown to the admins where they browse
        if (this.props.admin) this.props.dispatch(readRestrictions());
        // install the event handler for keydown keyboard events
        document.addEventListener('keydown', this.onKeyDown);
        // the page is what scrolls when the library does as one, and is told so for the stylesheet to go by
        this.media?.addEventListener('change', this.onPaged);
        window.addEventListener('scroll', this.onPageScroll, { passive: true });
        document.documentElement.classList.toggle('paged', this.state.paged);
        // where the page is scrolled to is restored by the library itself, by the item it was at
        if ('scrollRestoration' in window.history) window.history.scrollRestoration = 'manual';
        // perform a refresh on load
        this.refresh((succeeded) => {
            const name = this.name;
            if (succeeded) {
                const index = this.state.items.findIndex(x => x.name === name);
                if (index !== -1) {
                    this.view(this.state.items[index], index);
                }
            }
        })
    }

    componentWillUnmount() {
        console.debug("componentWillUnmount()");
        // remove the installed event handler
        document.removeEventListener('keydown', this.onKeyDown);
        this.media?.removeEventListener('change', this.onPaged);
        window.removeEventListener('scroll', this.onPageScroll);
        // what's shown instead of the library scrolls in its own way, and from its top
        document.documentElement.classList.remove('paged');
        if (this.state.paged) this.resetPage();
    }

    onPaged(event) {
        // the grid stays at the item it's at, which what scrolls it from now on is taken to once it's laid out anew
        const { columnCount, rowHeight } = this.layout;
        const index = rowHeight ? (Math.floor(this.scrollTop / rowHeight) * columnCount) : 0;
        document.documentElement.classList.toggle('paged', event.matches);
        if (!event.matches) this.resetPage();
        this.setState({ paged: event.matches }, () => {
            const frame = window.requestAnimationFrame ?? ((callback) => setTimeout(callback, 0));
            frame(() => frame(() => {
                if (!this.scrollToTopButton.current) return;
                // where it's taken to is stored as if scrolled to, over what the change itself has had stored
                this.showScrollToTop(false);
                this.scrollToItem(index, true);
            }));
        });
    }

    shouldComponentUpdate(nextProps, nextState) {
        const currentProps = this.props;
        const currentState = this.state;

        const excludedProps = ['dispatch', 'ref', 'forwardedRef', 'ui.uploads', 'ui.scrollPosition', 'signalRConnection'];
        const excludedState = [];

        const nextPath = this.getPath(nextProps?.location?.pathname);
        const currentPath = this.getPath(currentProps?.location?.pathname);

        const nextName = this.getName(nextProps?.location?.pathname);
        const currentName = this.getName(currentProps?.location?.pathname);

        let shouldUpdate = false;

        do {
            // was it the duplicates flag that triggered the update?
            const nextDuplicates = nextProps.searchParams.get("duplicates") === "true";
            const currentDuplicates = currentProps.searchParams.get("duplicates") === "true";
            if (currentDuplicates !== nextDuplicates) {
                shouldUpdate = true;
                break;
            }

            // or the one of the similar photos?
            if (currentProps.searchParams.get("similar") !== nextProps.searchParams.get("similar")) {
                shouldUpdate = true;
                break;
            }

            // check if significant differences exist in props or state, excluding specific keys
            const havePropsChanged = !isEqualExcluding(currentProps, nextProps, ...excludedProps);
            const hasStateChanged = !isEqualExcluding(currentState, nextState, ...excludedState);

            if (havePropsChanged || hasStateChanged) {

                // was this triggered by a browser back / forward?
                const wasBrowserBackOrForward = (nextProps?.navigationType === "POP");
                if (wasBrowserBackOrForward) {
                    shouldUpdate = true;
                    break;
                }

                // was it the onMediaViewerShow or onMediaViewerHide that caused the update?
                const wasMediaViewerShow = (currentPath != null && nextPath != null) && (currentName == null && nextName != null);
                const wasMediaViewerHide = (currentPath != null && nextPath != null) && (currentName != null && nextName == null);

                // if showing a file in duplicates mode, we need to reload the library
                const isShowingDuplicates = nextDuplicates && nextName != null;

                if (!wasMediaViewerShow && !wasMediaViewerHide) {
                    shouldUpdate = true;
                    break;
                } else if (isShowingDuplicates) {
                    // exception: allow update when showing duplicates of a specific file
                    shouldUpdate = true;
                    break;
                }
            }

        } while (false);

        if (import.meta.env.MODE === 'development') {
            const updatedProps = differenceWith(currentProps, nextProps, ...excludedProps);
            const updatedState = differenceWith(currentState, nextState, ...excludedState);

            if (shouldUpdate) console.group(`shouldComponentUpdate(${shouldUpdate})`); else console.groupCollapsed(`shouldComponentUpdate(${shouldUpdate})`);
            if (!isEmpty(updatedProps)) console.debug("Props: ", updatedProps);
            if (!isEmpty(updatedState)) console.debug("State: ", updatedState);
            console.groupEnd();
        }

        return shouldUpdate;
    }

    componentDidUpdate(prevProps) {
        console.debug("componentDidUpdate()");
        // who's signed in may be known only after the library is there
        if (this.props.admin && !prevProps.admin) this.props.dispatch(readRestrictions());
        // the details are of a file of the folder they were opened in
        if ((this.state.details !== null) && (this.getPath(prevProps.location?.pathname) !== this.path)) {
            this.setState({ details: null });
        }
        // the files that look alike are grouped again when how alike they have to look has changed,
        // without retrieving their fingerprints again
        if (this.similar && (prevProps.ui?.similar?.sensitivity !== this.props.ui?.similar?.sensitivity) && isEqualExcluding(prevProps.location, this.props.location, 'key')) {
            this.search({ regroup: true });
            return;
        }
        const currentName = this.name;
        const prevDuplicates = prevProps.searchParams.get("duplicates") === "true";
        const currentDuplicates = this.duplicates;

        if (this.state.items == null ||
            !isEqualExcluding(prevProps.location, this.props.location, 'key') ||
            !isEqual(prevProps.search, this.props.search) ||
            prevDuplicates !== currentDuplicates) {
            if (currentName && this.duplicates) {
                this.refresh();
            } else if (currentName && this.state.items != null) {
                // the path has not changed since last update, no refresh necessary
                const index = this.indexOf(currentName);
                if (index !== -1) {
                    this.view(this.state.items[index], index);
                }
            } else {
                // hide the media viewer in case this is a history event
                this.mediaViewer.current.hide();

                // the path has changed since last update refresh and view
                this.refresh((succeeded) => {
                    if (succeeded && currentName) {
                        const index = this.state.items.findIndex(x => x.name === currentName);
                        if (index !== -1) {
                            this.view(this.state.items[index], index);
                        }
                    }
                })
            }
        }
    }

    getPath(pathname) {
        try {
            const decodedPath = decodeURI(pathname || "");
            const components = decodedPath.match(/(.*\/)(.*)?/);
            if (components) return components[1];
            return null;
        } catch (error) {
            console.error('Error decoding the URI:', error);
            return null;
        }
    }

    getName(pathname) {
        try {
            const decodedPath = decodeURI(pathname || "");
            const components = decodedPath.match(/(.*\/)(.*)?/);
            if (components) return components[2];
            return null;
        } catch (error) {
            console.error('Error decoding the URI', error);
            return null;
        }
    }

    getFlag(bit) {
        const flags = parseInt(this.props.searchParams.get("flags") ?? 0);
        const values = parseInt(this.props.searchParams.get("values") ?? 0);
        return getFlag(flags, values, bit) ?? false;
    }

    set(index, source, refresh = true, callback = undefined) {
        // update the state and the virtual copies of the source
        const items = update(this.state.items, {
            [index]: {$merge: source}
        });
        if (refresh) {
            this.setState({
                items: items
            }, () => {
                callback?.(this.state.items[index], true);
            });
        } else {
            // eslint-disable-next-line
            this.state.items = items;
            this.mediaContainers[index]?.current?.set(source, () => {
                callback?.(this.state.items[index], true);
            });
        }
    }

    unset(index, callback = undefined) {
        // update the state and the virtual copies of the source
        const items = update(this.state.items, {
            $unset: [index]
        });
        this.setState({
            items: items
        }, () => {
            callback?.();
        });
    }

    refresh(callback = undefined) {
        console.debug("refresh()");
        this.search({
            path: this.path,
            name: this.duplicates ? this.name : undefined,
            start: 0,
            callback: (succeeded) => {
                callback?.(succeeded);
            }
        });
    }

    /**
     * Update a MediaContainer with new attributes.
     * @param {*} source The modified MediaContainer to update.
     * @param {boolean} refresh Forces a state update and a refresh following the modifications.
     * @param {(source, succeeded) => void} callback The callback function to call with either the updated or unmodified source when the operation is thorough.
     */
    update(source, refresh = true, callback = undefined) {
        let item = clone({
            // Avoid "One or more validation errors occurred." errors
            flags: [], // Avoid "The Flags field is required."
            ...source
        });
        const index = this.state.items.findIndex(x => x.id === item.id);
        if (index === -1) {
            toast.error("Unable to find the item that was to be updated.");
            return;
        }
        fetch("/api/library" + encodePath(item.fullPath), {
            method: "PATCH",
            headers: {
                accept: "application/json",
                "Content-Type": "application/json",
            },
            body: JSON.stringify(item)
        })
        .then((response) => {
            if (!response.ok) {
                return response.json().then((error) => {
                    throw new Error(error.message ?? error.detail);
                });
            } else {
                return response.json();
            }
        })
        .then((response) => {
            this.set(index, response, refresh, callback);
        })
        .catch(error => {
            console.error(error);
            toast.error(error.message);
            callback?.(this.state.items[index], false);
        });
    }

    /**
     * Make a MediaContainer a favorite.
     * @returns {Promise<boolean>} Whether it is one now.
     */
    favor(source) {
        const flags = source.flags ?? [];
        if (flags.includes('Favorite')) return Promise.resolve(true);
        return fetch("/api/library" + encodePath(source.fullPath), {
            method: "PATCH",
            headers: {
                accept: "application/json",
                "Content-Type": "application/json",
            },
            body: JSON.stringify({ ...clone(source), flags: [...flags, 'Favorite'] })
        })
        .then((response) => {
            if (!response.ok) throw new Error(`Failed to mark ${source.fullPath} as a favorite.`);
            return response.json();
        })
        .then((response) => new Promise((resolve) => {
            // it may not be among the files listed anymore, when another folder has been opened
            const index = (this.state.items ?? []).findIndex(x => x.id === source.id);
            if (index === -1) resolve(true); else this.set(index, response, true, () => resolve(true));
        }))
        .catch((error) => {
            console.error(error);
            return false;
        });
    }

    /**
     * Delete a MediaContainer or the selected MediaContainers.
     * @param {*} source The MediaContainer to delete and if undefined, all selected MediaContainers are deleted.
     * @param {(source, succeeded) => void} callback The callback function to call with the source and success status.
     * @returns {Promise} Promise that resolves with {source, success, message} when complete.
     */
    delete(source, callback = undefined) {
        if (!source) {
            const items = this.state.items.filter(item => this.selected.has(item.id));
            if (items.length === 0) {
                toast.error("No items selected for deletion.");
                return;
            }

            let completed = 0;
            const failed = [];
            const succeeded = [];
            const total = items.length;

            // the progress is shown in the activity panel
            const job = { id: `delete-${Date.now()}`, kind: 'delete', title: `Deleting ${total} ${(total === 1) ? "Item" : "Items"}` };
            this.props.dispatch(reportJob({ ...job, detail: items[0].name, progress: 0, state: 'active' }));

            // among the duplicates and the files that look alike, a favorite that's deleted while
            // others of its group stay is taken over by the one of them that would be kept
            const key = this.similar ? ((item) => item.group) : (this.duplicates ? ((item) => item.checksum) : null);
            const heirs = key ? findHeirs(this.state.items, new Set(items.map(item => item.id)), key, this.similar ? pickKeeper : pickOriginal) : [];
            const kept = new Set();
            let favored = 0;

            // delete items sequentially to show progress
            const start = async () => {
                // before anything is deleted, so no favorite is lost for a file that couldn't become
                // one, in which case the favorites it was for are left as they are
                for (const { heir, favorites } of heirs) {
                    if (await this.favor(heir)) favored++; else favorites.forEach(id => kept.add(id));
                }
                for (const item of items) {
                    if (kept.has(item.id)) {
                        failed.push(item);
                        completed++;
                        continue;
                    }
                    try {
                        this.props.dispatch(reportJob({ ...job, detail: item.name, progress: completed / total }));
                        const result = await this.delete(item);
                        if (result.success) {
                            succeeded.push(item);
                        } else {
                            failed.push(item);
                        }
                    } catch (error) {
                        console.error(`Failed to delete ${item.fullPath}:`, error);
                        failed.push(item);
                    }
                    completed++;
                }

                this.props.dispatch(reportJob({
                    ...job,
                    title: `Deleted ${succeeded.length} of ${total} ${(total === 1) ? "Item" : "Items"}`,
                    detail: (failed.length > 0) ? `${failed.length} failed` : null,
                    progress: 1,
                    state: (failed.length > 0) ? 'failed' : 'succeeded',
                }));

                // show final result
                if (succeeded.length > 0) {
                    toast.success(`Deleted ${succeeded.length} item${succeeded.length > 1 ? 's' : ''} successfully.`);
                    if (favored > 0) toast.info(`Kept ${favored} favorite${favored > 1 ? 's' : ''} by marking the ${favored > 1 ? 'files' : 'file'} that stayed.`);

                    // remove deleted items from state in one batch update
                    const deleted = new Set(succeeded.map(item => item.id));
                    this.setState(prevState => ({
                        items: (prevState.items ?? []).filter(item => !deleted.has(item.id))
                    }), () => {
                        // clear selection for deleted items
                        deleted.forEach(id => this.selected.delete(id));
                        // the indexes have shifted, a range can't start from where it did
                        this.anchor = null;
                        this.forceUpdate();
                    });
                }

                if (failed.length > 0) {
                    toast.error(`Failed to delete ${failed.length} item${failed.length > 1 ? 's' : ''}.`);
                }

                callback?.(succeeded.length, failed.length);
            };

            start();

            return;
        }

        // the file is deleted by its path whether it's still among the files listed or not, as the
        // rest of a selection is deleted after another folder has been opened as well
        return fetch("/api/library" + encodePath(source.fullPath), {
            method: "DELETE",
            headers: {
                accept: "application/json",
            },
        })
        .then(async (response) => {
            if (!response.ok) {
                // try to parse error response if available
                return response.json().then((error) => {
                    throw new Error(error.message ?? error.detail ?? error.title);
                });
            } else {
                // read the response anyway to avoid fetch a failure even though it's empty
                await response.text();
                callback?.(source, true);
                return { source, success: true };
            }
        })
        .catch(error => {
            console.error("Delete failed:", error);
            console.error("URL was:", "/api/library" + source.fullPath);
            console.error("Full error:", error);
            callback?.(source, false);
            return { source, success: false, error: error.message };
        });
    }

    /**
     * Create a new folder in the current folder.
     * @param {string} name The name of the new folder and if undefined, a unique "New Folder" name is generated by the server.
     * @param {(source, succeeded) => void} callback The callback function to call with the created folder and success status.
     */
    createFolder(name = undefined, callback = undefined) {
        const path = this.path;
        fetch("/api/library/folder" + encodePath(path), {
            method: "POST",
            headers: {
                accept: "application/json",
                "Content-Type": "application/json",
            },
            body: JSON.stringify({ name: name })
        })
        .then((response) => {
            if (!response.ok) {
                return response.json().then((error) => {
                    throw new Error(error.message ?? error.detail ?? error.title);
                });
            } else {
                return response.json();
            }
        })
        .then((source) => {
            toast.success(`Created "${source.name}".`);
            // the new folder may not belong in the search or duplicates results, so just refresh there
            if (this.searching || this.duplicates || path !== this.path) {
                this.refresh();
                callback?.(source, true);
                return;
            }
            source.duplicates = 0;
            source.children = [];
            const sort = this.props.search.sort[path] ?? this.props.search.sort;
            const index = this.insertionIndex(source, sort);
            const items = update(this.state.items, {
                $splice: [[index, 0, source]]
            });
            this.setState({ items: items }, () => {
                this.scrollToItem(index, true);
                callback?.(source, true);
            });
        })
        .catch(error => {
            console.error(error);
            toast.error(error.message);
            callback?.(null, false);
        });
    }

    /**
     * Select items based on a predicate function.
     * @param {(item) => boolean} predicate Function called for each item in this.items. Returns true to select the item, false otherwise.
     */
    select(predicate) {
        this.anchor = null;
        this.selected.clear();
        if (this.state.items) {
            this.state.items.forEach((item) => {
                if (predicate(item)) {
                    this.selected.add(item.id);
                }
            });
        }
        // force a re-render to update the visual selection state
        this.forceUpdate();
    }

    /**
     * Select the duplicate files, which are all but the one to keep of the files of the same content,
     * or of the photos that look alike when it's those that are listed.
     */
    selectDuplicates() {
        this.anchor = null;
        this.selected.clear();
        const duplicates = this.similar ? findSimilarCopies(this.state.items) : findDuplicates(this.state.items);
        duplicates.forEach(id => this.selected.add(id));
        // force a re-render to update the visual selection state
        this.forceUpdate();
    }

    retrieve(id, fullPath, callback = undefined) {
        if ((!id && !fullPath) || (id && fullPath)) throw new Error("Either id or fullPath needs to be provided.");
        const solrUrl = this.props.settings?.Solr?.URL;
        if (!solrUrl) return;
        const target = `${solrUrl}/select`;
        const input = {
            q: "*:*",
            fq: [
                id ? `id:'${id}'` : `fullPath:"${fullPath}"`
            ],
            "q.op": "AND",
            defType: "edismax",
            wt: "json",
        };
        fetch(target + "?" + querify(input).toString(), {
            credentials: 'include',
            headers: {
                'Accept': 'application/json',
            },
        })
        .then((response) => {
            if (response.ok) return response.json();
            let message = "Error querying the Solr index!";
            return response.text().then((data) => {
                try {
                    let json = JSON.parse(data);
                    let exception = extract(null, json, "error", "msg");
                    if (exception) message = exception;
                } catch (error) {}
                throw Error(message);
            });
        })
        .then((result) => {
            const numFound = result?.response?.numFound ?? 0;
            const docs = result?.response?.docs ?? [];
            callback?.(docs);
        })
        .catch(error => {
            console.error(error);
            callback?.();
        });
    }

    /**
     * Query the Solr index, in the address of the request or in its body when there's too much for an address.
     */
    request(input, signal, post = false) {
        const target = `${this.props.settings?.Solr?.URL}/select`;
        const parameters = querify(input);
        return fetch(post ? target : (target + "?" + parameters.toString()), {
            ...(post && { method: 'POST', body: parameters }),
            signal: signal,
            credentials: 'include',
            headers: {
                'Accept': 'application/json',
            },
        })
        .then((response) => {
            if (response.ok) return response.json();
            let message = "Error querying the Solr index!";
            return response.text().then((data) => {
                try {
                    let json = JSON.parse(data);
                    let exception = extract(null, json, "error", "msg");
                    if (exception) message = exception;
                } catch (error) {}
                throw Error(message);
            });
        });
    }

    /**
     * Find the checksums shared by two or more of the files a query matches, with how many share each.
     */
    findDuplicates(input, signal) {
        const { q, fq, qf, defType, wt } = input;
        return this.request({
            q, fq, qf, defType, wt,
            "q.op": input["q.op"],
            rows: 0,
            "json.facet": JSON.stringify({
                checksums: { type: "terms", field: "checksum", mincount: 2, limit: -1 }
            }),
        }, signal)
        .then((result) => {
            const buckets = result?.facets?.checksums?.buckets ?? [];
            return Object.fromEntries(buckets.map(bucket => [bucket.val, bucket.count]));
        });
    }

    /**
     * Retrieve all the files a query matches that have one of the given checksums.
     */
    /**
     * Find the photos and the videos that look alike among the files a query matches. Only their
     * ids, their fingerprints and what tells a video from a photo and its length are retrieved for
     * it, as there may be very many of them.
     * @returns The group and the size of it by the id of every file that looks like another, and
     * the count of the files that have a fingerprint at all.
     */
    async findSimilar(input, signal, regroup = false) {
        const { q, fq, qf, defType, wt, rows } = input;
        // the fingerprints retrieved last are grouped again when it's only the sensitivity that changed
        let photos = regroup ? this.fingerprints : null;
        if (!photos) {
            photos = [];
            for (let start = 0, numFound = 1; start < numFound; start += rows) {
                const result = await this.request({ q, fq, qf, defType, wt, "q.op": input["q.op"], fl: "id,fingerprint,type,duration", sort: "id asc", rows, start }, signal);
                numFound = result?.response?.numFound ?? 0;
                photos.push(...(result?.response?.docs ?? []));
            }
            this.fingerprints = photos;
        }
        const { photos: tolerance, videos: videoTolerance } = tolerances(this.props.ui?.similar?.sensitivity);
        return { groups: groupSimilar(photos, tolerance, videoTolerance), count: photos.length };
    }

    /**
     * @param {string} field The field the values are of, the checksum unless given.
     */
    async retrieveDuplicates(input, checksums, signal, field = "checksum") {
        const docs = [];
        // the checksums go in the body of the requests as they wouldn't fit in an address, and in
        // batches as the index only takes a body of a couple of megabytes
        for (let index = 0; index < checksums.length; index += DUPLICATES_BATCH) {
            const fq = [...input.fq, `{!terms f=${field}}` + checksums.slice(index, index + DUPLICATES_BATCH).join(",")];
            for (let start = 0, numFound = 1; start < numFound; start += input.rows) {
                const result = await this.request({ ...input, fq, start }, signal, true);
                numFound = result?.response?.numFound ?? 0;
                docs.push(...(result?.response?.docs ?? []));
            }
        }
        return { response: { numFound: docs.length, docs } };
    }

    search({path = this.path, name = undefined, start = 0, callback = undefined, regroup = false}) {
        const rows = 10000;
        const deleted = false;
        const searching = this.searching;
        const query = searching ? this.query : "*";
        const recursive = this.recursive;
        const favorite = this.favorite;
        const duplicates = this.duplicates;
        const similar = this.similar;
        const like = this.like;
        const solrUrl = this.props.settings?.Solr?.URL;
        if (!solrUrl) return;
        const sort = (searching ? this.props.search.sort['search'] : this.props.search.sort[path]) ?? this.props.search.sort;
        const input = {
            q: query,
            fq: [],
            rows: rows,
            start: start,
            fl: `${FIELDS},children:[subquery],duplicates:[subquery]`,
            "q.op": "AND",
            defType: "edismax",
            // the city, the region and the country a photo or a video was taken in are searched too
            qf: "name_ngram^20 description_ngram^10 path_ngram^5 url_ngram^3 transcript^2 city_ngram^8 region_ngram^4 country_ngram^4",
            // TODO: Replace qf with the following when parents filtering is properly in place fields are available
            // qf: "name_ngram^20 description_ngram^10",
            wt: "json",
            sort: this.sort(sort.fields, sort.direction),
            children: {
                q: "{!field f=parents v=$row.id}",
                fq: ["-type:Folder", "-type:Drive", "-type:Server"],
                sort: "views desc, dateAdded asc, name asc",
                rows: 3,
                fl: FIELDS,
            },
            duplicates: {
                q: "{!term f=checksum v=$row.checksum}",
                fq: [
                    "-id:{!term f=id v=$row.id}",
                    // a deleted file isn't one to be found as a duplicate, like it isn't listed
                    ...(deleted ? [] : ["-flags:Deleted"]),
                ],
                start: 0,
                rows: duplicates ? rows : 0,
                fl: FIELDS,
            }
        };
        if (duplicates && name) {
            input.fq.push("fullPath:\"" + path + name + "\"");
        } else {
            if (favorite) {
                input.fq.push("flags:Favorite");
            }
            if (deleted) {
                input.fq.push("flags:Deleted");
            } else {
                input.fq.push("-flags:Deleted");
            }
            // use recursive path filtering if:
            // - recursive flag is true AND (searching OR duplicates mode)
            if (recursive && (searching || duplicates || similar)) {
                input.fq.push("path:" + path.replace(/([+\-!(){}[\]^"~*?:\\/ ])/g, "\\$1") + "*");
                // TODO: Replace path with the following when parents filtering is properly in place
                // input.fq.push("{!join from=id to=parents}fullPath:\"" + path + "\"");
                // input.fq.push("path:" + path.replace(/([+\-!(){}[\]^"~*?:\\/ ])/g, "\\$1") + "*");
                // input.fq.push("{!join from=id to=parents}path:\"" + path + "\"");
            } else {
                input.fq.push("path:\"" + path + "\"");
            }
            if (duplicates) {
                // filter to only include items that have a checksum (required for duplicate detection)
                input.fq.push("checksum:[* TO *]");
            }
            if (similar) {
                // only the photos and the videos that have a fingerprint to go by
                input.fq.push("fingerprint:[* TO *]", "-fingerprint:none");
            }
            // what the files are narrowed down by, the duplicates and those that look alike as well
            input.fq.push(...filterQueries(this.props.searchParams));
        }
        // the files listed as duplicates are those sharing their checksum with another one among the
        // very files listed, so each of them is shown along with at least one of its duplicates
        // and the photos listed as similar are those that look like another one among them
        const grouping = (duplicates && !name) || similar;
        if (grouping) {
            // the count of each file comes with its checksum, there's nothing left to look up per file
            input.fl = `${FIELDS},children:[subquery]`;
            delete input.duplicates;
        }
        this.controller.abort();
        this.controller = new AbortController();
        const signal = this.controller.signal;
        // clear the update scroll position timeout, it's too late to do that
        if (this.storeScrollPositionTimeout !== null) clearTimeout(this.storeScrollPositionTimeout);
        if (!start) {
            this.items = [];
            this.mediaContainers = {};
            this.selected.clear();
            this.anchor = null;
        }
        this.setState({
            items: [],
            loading: true,
            status: "Requesting",
        }, () => {
            // the duplicates are found first, and then only the files that are among them are retrieved
            let checksums = {};
            let groups = new Map();
            let fingerprints = 0;
            const found = !grouping ? Promise.resolve() : (similar ? this.findSimilar(input, signal, regroup) : this.findDuplicates(input, signal));
            found.then((found) => {
                if (signal.aborted) throw new DOMException("Aborted", "AbortError");
                if (!grouping) return this.request(input, signal);
                if (similar) {
                    groups = found.groups;
                    fingerprints = found.count;
                    if (like) {
                        // only the group of the one file asked for, which is none when it looks
                        // like no other among the files listed
                        const group = groups.get(like)?.group;
                        groups = new Map([...groups].filter(([, entry]) => entry.group === group));
                    }
                    return this.retrieveDuplicates(input, [...groups.keys()], signal, "id");
                }
                checksums = found;
                return this.retrieveDuplicates(input, Object.keys(checksums), signal);
            })
            .then((result) => {
                this.setState({
                    status: "Loading",
                });
                return result;
            })
            .then((result) => {
                let numFound;
                let docs;

                numFound = result?.response?.numFound ?? 0;
                docs = (result?.response?.docs ?? []);

                if (duplicates && name) {
                    // when viewing duplicates of a specific file, show the file and all its duplicates
                    docs = docs.flatMap(doc => {
                        const duplicates = doc?.duplicates?.numFound ?? 0;
                        doc.children = doc?.children?.docs ?? [];
                        return [
                            ...[doc, ...(doc?.duplicates?.docs ?? [])].map((item) => {
                                item.duplicates = duplicates;
                                return item;
                            })
                        ];
                    });
                } else if (similar) {
                    // the photos retrieved are the ones that look like another one among the files
                    // listed, each with the group it's in and as many as there are others in it
                    docs = docs.filter(doc => groups.has(doc.id)).map((doc) => {
                        const { group, size } = groups.get(doc.id);
                        doc.group = group;
                        doc.similar = size - 1;
                        doc.duplicates = 0;
                        doc.children = doc?.children?.docs ?? [];
                        return doc;
                    });
                } else if (grouping) {
                    // when in duplicates mode without a specific file, the files retrieved are the ones
                    // with duplicates among the files listed and each has as many as share its checksum
                    // note: sorting by checksum will happen after all batches are fetched
                    docs = docs.map((doc) => {
                        doc.duplicates = Math.max((checksums[doc.checksum] ?? 1) - 1, 0);
                        doc.children = doc?.children?.docs ?? [];
                        return doc;
                    });
                } else {
                    // normal mode: just add duplicate counts
                    docs = docs.map((doc) => {
                        doc.duplicates = doc?.duplicates?.numFound ?? 0;
                        doc.children = doc?.children?.docs ?? [];
                        return doc;
                    });
                }
                // the duplicates have all been retrieved by now, whatever it took
                const more = !grouping && (numFound > (rows + start));
                this.items = this.items.concat(docs);

                // when all batches are fetched, sort by checksum in duplicates mode
                let finalItems = this.items;
                if (!more && grouping) {
                    finalItems = similar ? sortSimilar(this.items) : this.items.slice().sort((a, b) => {
                        // sort by checksum to group duplicates together, then by name
                        const checksumA = a.checksum || '';
                        const checksumB = b.checksum || '';
                        const checksumCompare = checksumA.localeCompare(checksumB);
                        if (checksumCompare !== 0) return checksumCompare;
                        // within same checksum group, sort by name
                        return (a.name || '').localeCompare(b.name || '');
                    });
                    if (similar) {
                        // the photos that aren't kept for being less sharp than another one like them
                        const blurred = findBlurred(finalItems);
                        finalItems.forEach((item) => { item.blurred = blurred.has(item.id); });
                    }
                }

                // the tiles make their entrance one after the other when another folder or search is
                // displayed, but not when the one already there is refreshed
                const displayed = this.pathname + this.props.location.search;
                if (!more && (displayed !== this.displayed)) {
                    this.displayed = displayed;
                    this.entered = Date.now();
                }

                this.setState(
                    {
                        loading: more,
                        // none of the files indexed before there were fingerprints has one until it's given one
                        status: docs.length ? "" : ((similar && !fingerprints) ? "Nothing Fingerprinted Yet" : "No Results"),
                        items: more ? this.state.items : finalItems
                    },
                    () => {
                        if (more) {
                            this.search({ path, name, start: start + rows, callback });
                        } else {
                            const index = (searching ? 0 : this.props.ui.scrollPosition[path]) ?? 0;
                            this.showScrollToTop(index && !searching);
                            this.scrollToItem(index);
                            this.items = [];

                            if (callback) callback(true);
                        }
                    }
                );
            })
            .catch(error => {
                if (error.name === 'AbortError') return;
                this.mediaContainers = {};
                this.items = [];
                this.setState({
                    loading: false,
                    status: error.message,
                    items: []
                }, () => {
                    callback?.(false);
                });
            });
        });
    }

    reload(id) {
        if (!id) {
            console.error("Invalid id was supplied to the reload() function!");
            return;
        }
        const index = this.state.items.findIndex(x => x.id === id);
        if (index === -1) {
            console.error("Unable to find the index for %s in the items!", id);
            return;
        }
        let query = "*";
        const solrUrl = this.props.settings?.Solr?.URL;
        if (!solrUrl) return;
        const target = `${solrUrl}/select`;
        const input = {
            q: query,
            fq: [
                "id:\"" + id + "\""
            ],
            wt: "json",
        };
        this.controller.abort();
        this.controller = new AbortController();
        fetch(target + "?" + querify(input).toString(), {
            signal: this.controller.signal,
            credentials: 'include',
            headers: {
                'Accept': 'application/json',
            },
        })
        .then((response) => {
            if (response.ok) return response.json();
            let message = "Error querying the Solr index!";
            return response.text().then((data) => {
                try {
                    let json = JSON.parse(data);
                    let exception = extract(null, json, "error", "msg");
                    if (exception) message = exception;
                } catch (error) {}
                throw Error(message);
            });
        })
        .then((result) => {
            const numFound = extract(0, result, "response", "numFound");
            const source = extract(null, result, "response", "docs", 0);
            if (numFound === 0) {
                // looks like the file has been deleted, refresh the grid and scroll to the previous item
                this.refresh((succeeded) => {
                    if (succeeded && this.state.items.length > 0) {
                        // scroll to the previous item
                        this.scrollToItem(Math.max(0, index - 1), true);
                    }
                })
            } else if (numFound === 1) {
                this.set(index, source, false);
            } else {
                throw Error("Reload request for " + id + " received duplicate results!");
            }
        })
        .catch(error => {
            if (error.name === 'AbortError') return;
            toast.error(error.message);
            console.error(error);
        });
    }

    /**
     * Compares two items using the same sort fields/direction as the current query, to
     * determine their relative order without having to ask Solr.
     */
    compare(a, b, sort) {
        const direction = (sort.direction === "desc") ? -1 : 1;
        const fields = sort.fields.filter(item => item.active).flatMap(item => item.value.split(' '));
        for (const field of fields) {
            const va = a[field];
            const vb = b[field];
            if (va === vb) continue;
            if (va == null) return 1;
            if (vb == null) return -1;
            const result = (typeof va === 'number' && typeof vb === 'number')
                ? va - vb
                : String(va).localeCompare(String(vb), undefined, { numeric: true, sensitivity: 'base' });
            if (result !== 0) return result * direction;
        }
        return 0;
    }

    /**
     * Finds the index at which an item should be inserted into the already-sorted
     * state.items to preserve the current sort order.
     */
    insertionIndex(source, sort) {
        const items = this.state.items;
        let low = 0;
        let high = items.length;
        while (low < high) {
            const mid = (low + high) >> 1;
            if (this.compare(items[mid], source, sort) <= 0) {
                low = mid + 1;
            } else {
                high = mid;
            }
        }
        return low;
    }

    /**
     * Fetches a single newly-added item by its full path and splices it into state.items
     * at the correct sorted position, instead of re-fetching the entire (possibly huge)
     * directory listing via refresh() just to reflect one new file.
     */
    insert(name, callback = undefined) {
        console.debug("insert()");
        const path = this.path;
        const fullPath = path + name;
        const solrUrl = this.props.settings?.Solr?.URL;
        if (!solrUrl) {
            callback?.(false);
            return;
        }
        const target = `${solrUrl}/select`;
        const input = {
            q: "*",
            fq: [
                "fullPath:\"" + fullPath + "\""
            ],
            rows: 1,
            start: 0,
            fl: `${FIELDS},children:[subquery]`,
            wt: "json",
            children: {
                q: "{!field f=parents v=$row.id}",
                fq: ["-type:Folder", "-type:Drive", "-type:Server"],
                sort: "views desc, dateAdded asc, name asc",
                rows: 3,
                fl: FIELDS,
            },
        };
        this.controller.abort();
        this.controller = new AbortController();
        fetch(target + "?" + querify(input).toString(), {
            signal: this.controller.signal,
            credentials: 'include',
            headers: {
                'Accept': 'application/json',
            },
        })
        .then((response) => {
            if (response.ok) return response.json();
            let message = "Error querying the Solr index!";
            return response.text().then((data) => {
                try {
                    let json = JSON.parse(data);
                    let exception = extract(null, json, "error", "msg");
                    if (exception) message = exception;
                } catch (error) {}
                throw Error(message);
            });
        })
        .then((result) => {
            const numFound = extract(0, result, "response", "numFound");
            const source = extract(null, result, "response", "docs", 0);
            if (numFound !== 1 || !source) {
                console.error("Unable to find the newly added item: %s", fullPath);
                callback?.(false);
                return;
            }
            source.duplicates = 0;
            source.children = source?.children?.docs ?? [];
            // if the item is already present (e.g. it was overwritten), just update it in place
            const existingIndex = this.state.items.findIndex(x => x.fullPath === fullPath);
            if (existingIndex !== -1) {
                this.set(existingIndex, source, true, () => callback?.(true, existingIndex));
                return;
            }
            const sort = this.props.search.sort[path] ?? this.props.search.sort;
            const index = this.insertionIndex(source, sort);
            const items = update(this.state.items, {
                $splice: [[index, 0, source]]
            });
            this.setState({ items: items }, () => callback?.(true, index));
        })
        .catch(error => {
            if (error.name === 'AbortError') {
                callback?.(false);
                return;
            }
            toast.error(error.message);
            console.error(error);
            callback?.(false);
        });
    }

    open(source) {
        let url;
        const params = new URLSearchParams(this.props.location.search);
        params.delete('duplicates');
        params.delete('query');
        // the one file whose look-alikes are listed isn't in the folder that's opened
        params.delete('like');
        if (typeof source === 'object') url = encodePath(source.fullPath) + "?" + params.toString();
        else url = encodePath(source) + "?" + params.toString();
        this.props.navigate(url);
    }

    /**
     * Open the folder an item is located in, leaving the search, the duplicates or the similar
     * files it was listed among, as it's the folder itself that's asked for.
     */
    locate(path) {
        const params = new URLSearchParams(this.props.location.search);
        ['query', 'duplicates', 'similar', 'like'].forEach((param) => params.delete(param));
        this.props.navigate(encodePath(path) + (params.size ? ("?" + params.toString()) : ""));
    }

    /**
     * Find the item the location refers to. The item being viewed is preferred when it matches,
     * as the names alone are not unique among the results of a search or the duplicates.
     */
    indexOf(name) {
        const items = this.state.items ?? [];
        const pathname = this.pathname;
        if (items[this.current]?.fullPath === pathname) return this.current;
        const index = items.findIndex(x => x.fullPath === pathname);
        return (index !== -1) ? index : items.findIndex(x => x.name === name);
    }

    /**
     * Whether an item can be shown in the media viewer.
     */
    viewable(source) {
        return (source?.type === "Photo") || (source?.type === "Video");
    }

    view(source, index = 0, player = true, time = null) {
        console.debug("view()");
        this.current = index;
        if (player) {
            const path = source.fullPath;
            // did the view request come from a direct link to the file?
            this.mediaViewer.current.view([source], 0, time);
            if (path !== this.pathname) {
                const url = encodePath(path) + this.props.location.search;
                // when switching from one item to another, keep where the first one was opened from
                // as that's where closing the viewer returns to, not the item viewed before this one
                const origin = (this.name && this.props.location.state?.path)
                    ? {path: this.props.location.state.path, search: this.props.location.state.search}
                    : {path: this.name ? this.path : this.pathname, search: this.props.location.search};
                this.props.navigate(url, {state: origin});
            }
        } else {
            switch (source.type) {
                case "Photo":
                    window.open(source.fullPath, "_blank");
                    break;
                case "Video":
                    window.open(source.fullPath, "_blank");
                    break;
                default:
                    break;
            }
        }
    }

    /**
     * View the closest item before (-1) or after (1) the one being viewed that the viewer can show.
     */
    step(direction) {
        if (!this.viewing || (this.current === -1)) return;
        const items = this.state.items ?? [];
        for (let index = this.current + direction; (index >= 0) && (index < items.length); index += direction) {
            if (this.viewable(items[index])) {
                this.view(items[index], index);
                return;
            }
        }
    }

    previous() {
        this.step(-1);
    }

    next() {
        this.step(1);
    }

    files() {
        const items = this.state.items ?? [];
        let count = items.reduce((count, item) => {
            if ((item.type === "Video") || (item.type === "Audio") || (item.type === "Photo")) return (count + 1);
            return count;
        }, 0);
        return (count === 0) ? '' : (count + ((count === 1) ? " File" : " Files"));
    }

    sort(fields, direction) {
        if (!fields || !direction) return null;
        let items = fields.filter(item => item.active).map(item => item.value);
        return items.map((item) => item.split(' ').map((field) => field + " " + direction)).join(',');
    }

    onMediaViewerShow() {
        console.debug("onMediaViewerShow()");
        this.viewing = true;
    }

    onMediaViewerHide() {
        console.debug("onMediaViewerHide()");
        this.viewing = false;
        const id = extract(null, this.state.items, this.current, 'id');
        const path = encodePath(this.props.location?.state?.path || this.path);
        const search = this.props.location?.state?.search || this.props.location.search;
        const url = path + search;
        this.props.navigate(url);
        this.reload(id);
    }

    /**
     * Select or deselect a single item, or with the range set, everything between it and the last
     * item that was selected individually.
     * @param {*} source The MediaContainer to select or deselect.
     * @param {number} index The index of the MediaContainer in the items.
     * @param {boolean} range Selects everything from the last individually selected item to this one.
     */
    /**
     * Play a video from the time given, in seconds, such as of a chapter of it in its details.
     */
    seek(source, time) {
        const index = (this.state.items ?? []).findIndex(x => x.id === source.id);
        this.view(source, Math.max(index, 0), true, time);
    }

    /**
     * Show the details of a file beside the grid, or hide them when they're of that file already.
     */
    toggleDetails(source) {
        this.setState((state) => ({ details: (state.details === source.id) ? null : source.id }));
    }

    toggleSelect(source, index, range = false) {
        const items = this.state.items ?? [];
        if (range && (this.anchor !== null) && (this.anchor < items.length)) {
            const [from, to] = (this.anchor < index) ? [this.anchor, index] : [index, this.anchor];
            for (let i = from; i <= to; i++) this.selected.add(items[i].id);
        } else {
            if (this.selected.has(source.id)) {
                this.selected.delete(source.id);
            } else {
                this.selected.add(source.id);
            }
            this.anchor = index;
        }
        this.forceUpdate();
    }

    onSelect(predicate) {
        console.debug("onSelect()");
        if (predicate === 'duplicates') {
            this.selectDuplicates();
        } else {
            this.select(predicate);
        }
    }

    showUploads() {
        console.debug("showUploads()");
        this.uploads.current?.show();
    }

    onUploadsShow(event) {
        console.debug("onUploadsShow()");
    }

    onUploadsOpen(target) {
        console.debug("onUploadsOpen()");
        if (target.startsWith('http')) {
            window.open(target, "_blank");
        } else {
            this.retrieve(null, target, (docs) => {
                if (docs?.length === 1) {
                    this.view(docs[0]);
                }
            });
        }
    }

    onUploadsHide() {
        console.debug("onUploadsHide()");
    }

    onKeyDown(event) {
        if (this.editing) return;
        let photoViewer = extract(null, this.mediaViewer, 'current', 'photoViewer', 'current', 'viewer');
        let videoPlayer = extract(null, this.mediaViewer, 'current', 'videoPlayer', 'current');
        if (this.viewing) {
            // handle the arrow up and down first
            switch (event.code) {
                case 'ArrowUp':
                    this.previous();
                    return;
                case 'ArrowDown':
                    this.next();
                    return;
                default:
                    break;
            }
            // doesn't seem to be a next/prev, what else could it be...
            if (videoPlayer)
            {
                videoPlayer.wake();
                let step = this.state.options.videoPlayer.seekStep.small;
                switch (event.code) {
                    case 'KeyF':
                        videoPlayer.toggleFullscreen();
                        break;
                    case 'KeyM':
                        videoPlayer.toggleMuted();
                        break;
                    case 'KeyK':
                    case 'Space':
                        videoPlayer.togglePaused();
                        break;
                    case 'ArrowLeft':
                        if (event.metaKey) step = this.state.options.videoPlayer.seekStep.medium;
                        if (event.shiftKey) step = this.state.options.videoPlayer.seekStep.big;
                        videoPlayer.seekBy(-step);
                        break;
                    case 'ArrowRight':
                        if (event.metaKey) step = this.state.options.videoPlayer.seekStep.medium;
                        if (event.shiftKey) step = this.state.options.videoPlayer.seekStep.big;
                        videoPlayer.seekBy(step);
                        break;
                    case 'ArrowUp':
                        videoPlayer.volumeBy(this.state.options.videoPlayer.volumeStep);
                        break;
                    case 'ArrowDown':
                        videoPlayer.volumeBy(-this.state.options.videoPlayer.volumeStep);
                        break;
                    default:
                        return;
                }
            } else if (photoViewer) {
                switch (event.code) {
                    case 'KeyF':
                        if (photoViewer.fulled) {
                            photoViewer.exit();
                        } else {
                            photoViewer.full();
                        }
                        break;
                    case 'ArrowLeft':
                        photoViewer.zoom(-this.state.options.photoViewer.zoom.ratio, this.state.options.photoViewer.zoom.hasTooltip);
                        break;
                    case 'ArrowRight':
                        photoViewer.zoom(this.state.options.photoViewer.zoom.ratio, this.state.options.photoViewer.zoom.hasTooltip);
                        break;
                    default:
                        return;
                }
            } else {
                return;
            }
        } else {
            if (!this.grid.current) return;
            // the keys that scroll the grid are the ones that move a slider when it's one that has them
            if (event.target?.type === 'range') return;
            let { rowCount, rowHeight } = this.layout;
            if (!rowCount) return;
            let pageRows = Math.ceil((this.scroller?.clientHeight ?? 0) / rowHeight);
            let currentRow = Math.floor(this.scrollTop / rowHeight);
            switch (event.code) {
                case 'Home':
                    this.scrollToItem(null, true, "start", 0);
                    break;
                case 'End':
                    this.scrollToItem(null, true, "end", rowCount);
                    break;
                case 'PageUp':
                    this.scrollToItem(null, true, "start", (currentRow - pageRows));
                    break;
                case 'PageDown':
                    this.scrollToItem(null, true, "start", (currentRow + pageRows));
                    break;
                case 'ArrowUp':
                    this.scrollToItem(null, true, "start", (currentRow - 1));
                    break;
                case 'ArrowDown':
                    this.scrollToItem(null, true, "start", (currentRow + 1));
                    break;
                default:
                    return;
            }
        }
        // it appears that the key has been handled, let's ensure no one else gets it
        event.preventDefault();
        event.stopPropagation();
    }

    /**
     * The page, which is what scrolls when the library does as one, along with the bars above the grid.
     */
    get page() {
        return document.scrollingElement ?? document.documentElement;
    }

    /**
     * Takes the page back to its top at once, where what no longer scrolls as one starts from.
     */
    resetPage() {
        const page = this.page;
        if (page.scrollTo) page.scrollTo({ top: 0, behavior: "instant" });
        else page.scrollTop = 0;
    }

    /**
     * What scrolls the grid: the grid itself, or the page.
     */
    get scroller() {
        return (this.state.paged ? this.page : this.grid.current?.element) ?? null;
    }

    /**
     * How far the grid is scrolled, which as a page is by how much of it is above the window.
     */
    get scrollTop() {
        const grid = this.grid.current?.element;
        if (!grid) return 0;
        if (!this.state.paged) return grid.scrollTop;
        return Math.max(0, -grid.getBoundingClientRect().top);
    }

    async scrollToItem(index, store=false, align="start", rowIndex=undefined) {
        console.debug("scrollToItem()");
        const grid = this.grid.current;
        const { columnCount, rowCount } = this.layout;
        // there's no row to scroll to in a grid that has none, which it won't be asked for one beyond its last either
        if (!grid?.element || !rowCount) return;
        rowIndex = Math.min(Math.max(rowIndex ?? Math.floor(index / columnCount), 0), rowCount - 1);
        if (this.state.paged && (rowIndex === 0) && (align === "start")) {
            // the first row of a page is below the bars, which the top of the page is the top of
            this.scroller?.scrollTo({ top: 0, behavior: "instant" });
        } else {
            grid.scrollToRow({ align: align, behavior: "instant", index: rowIndex });
        }
        // where the grid is left is how being taken to an item is told from scrolling to it by hand,
        // unless the position is to be stored as if it were
        this.requested = store ? null : (this.scroller?.scrollTop ?? null);
    }

    async storeScrollPosition(scrollTop, timeout=500) {
        // don't store the position when searching
        if (this.searching) return;
        // hide the scroll to top button, unless it's the way back to the bars that have scrolled away with the page
        this.showScrollToTop(this.state.paged && (scrollTop > 0));
        // make sure the user has stopped scrolling for now
        if (this.storeScrollPositionTimeout !== null) clearTimeout(this.storeScrollPositionTimeout);
        this.storeScrollPositionTimeout = setTimeout(() => {
            if (!this.grid.current) return;
            let { rowHeight, columnCount } = this.layout;
            if (!rowHeight) return;
            let firstVisibleRowIndex = Math.floor(scrollTop / rowHeight);
            let firstVisibleItemIndex = (firstVisibleRowIndex * columnCount);
            if (this.props.ui.scrollPosition[this.path] !== firstVisibleItemIndex) {
                this.props.dispatch(setScrollPosition({
                    path: this.path,
                    index: firstVisibleItemIndex,
                }));
            }
        }, timeout);
    }

    onPageScroll() {
        // the page scrolls the grid only when the library scrolls as one
        if (this.state.paged) this.onScroll();
    }

    onScroll() {
        // make sure the scroll update is the result of a user interaction, not of being taken to an item
        if (this.requested !== null) {
            if (this.scroller?.scrollTop === this.requested) return;
            this.requested = null;
        }
        // queue saving of the scroll position so the UI is not blocked by the work it entails
        this.storeScrollPosition(this.scrollTop);
    }

    showScrollToTop(show) {
        let self = this.scrollToTopButton.current;
        let parent = self.parentElement;
        if (show) {
            self.classList.remove("animate__fadeOutDown");
            parent.classList.remove("animate__fadeOut");
            self.classList.add("animate__fadeInUp");
            parent.classList.add("animate__fadeIn");
            parent.classList.remove("pe-none");
        } else {
            if (self.classList.contains("animate__fadeInUp")) {
                self.classList.remove("animate__fadeInUp");
                parent.classList.remove("animate__fadeIn");
                self.classList.add("animate__fadeOutDown");
                parent.classList.add("animate__fadeOut");
                parent.classList.add("pe-none");
            }
        }
    }

    onScrollToTop() {
        this.scrollToItem(0, true);
    }

    /**
     * Whether the grid is sitting at the top, i.e. the user hasn't scrolled down to browse.
     * Used to decide whether it's safe to auto-scroll to a newly inserted item without
     * yanking the viewport away from something the user is actively looking at.
     */
    get atRest() {
        return !this.scroller?.scrollTop;
    }

    onUploadComplete(name) {
        // while searching or viewing duplicates, the item may not even belong in the current
        // results (it might not match the query or have a duplicate), so fall back to a full
        // refresh() there; otherwise just fetch and insert the one new item, which avoids
        // re-fetching the entire (possibly huge) directory listing just to show one new file
        if (this.searching || this.duplicates || this.similar) {
            this.refresh((succeeded) => {
                if (succeeded) {
                    const index = this.state.items.findIndex(x => x.name === name);
                    if (index !== -1) this.scrollToItem(index, true);
                }
            });
        } else {
            // only auto-scroll if the user isn't already browsing elsewhere in the grid; clicking
            // the toast of a finished upload (see onUploadClick) scrolls to the item on demand
            // regardless of scroll position
            this.insert(name, (succeeded, index) => {
                if (succeeded && index != null && this.atRest) this.scrollToItem(index, true);
            });
        }
    }

    onUploadClick(name) {
        const index = this.state.items.findIndex(x => x.name === name);
        if (index !== -1) this.scrollToItem(index, true);
    }

    /**
     * The bands joining the tiles of the files that are duplicates of each other or look alike, as
     * they're listed one group after the other: which of the two tints the group of each item
     * takes, alternating from a group to the next, and whether the item begins or ends its group.
     * There are none unless there are groups to tell apart.
     */
    get bands() {
        const items = this.state.items ?? [];
        const key = this.similar ? ((item) => item.group) : (this.duplicates ? ((item) => item.checksum) : null);
        if (this.banded?.items === items && this.banded?.key === (this.similar ? "group" : (this.duplicates ? "checksum" : null))) return this.banded.bands;
        let bands = null;
        if (key && items.length) {
            let groups = 0;
            bands = items.map((item, index) => {
                const first = (index === 0) || (key(items[index - 1]) !== key(item));
                const last = (index === (items.length - 1)) || (key(items[index + 1]) !== key(item));
                if (first) groups++;
                return { odd: (groups % 2) === 1, first, last };
            });
            if (groups < 2) bands = null;
        }
        this.banded = { items, key: this.similar ? "group" : (this.duplicates ? "checksum" : null), bands };
        return bands;
    }

    /**
     * Render a cell of the grid. It has to be the same function on every render or the grid takes it
     * for a new component and remounts every visible MediaContainer, restarting their thumbnails.
     * The grid only renders a cell again when what it's given for it has changed, which is why it's
     * given how many times the library has been rendered: the cell reads what the library holds.
     */
    cell({ ariaAttributes, columnIndex, rowIndex, style, columnCount, view, located }) {
        const items = this.state.items ?? [];
        const index = (rowIndex * columnCount) + columnIndex;
        const source = items[index];
        if (source === undefined) return <div {...ariaAttributes} style={style}></div>;
        this.mediaContainers[index] = React.createRef();
        const band = this.bands?.[index];
        // only the tiles there when the items arrive are staggered, by how far they are from the first,
        // the ones scrolled to later, or restored further down the grid, simply fade in
        const entering = ((Date.now() - this.entered) < ENTRANCE_WINDOW) && this.atRest;
        return (
            <div {...ariaAttributes} className={cx("grid-item", band && ["band", band.odd ? "band-odd" : "band-even", { "band-first": band.first, "band-last": band.last }])} style={entering ? { ...style, '--i': Math.min(rowIndex + columnIndex, ENTRANCE_STEPS), '--rise': '0.75rem' } : style}>
                <MediaContainer ref={this.mediaContainers[index]} library={this.props.forwardedRef} view={view} located={located} source={source} index={index} selected={this.selected.has(source.id)} detailed={this.state.details === source.id} onDetails={this.toggleDetails.bind(this)} onAccess={(item) => this.setState({ access: item })} onSelect={this.toggleSelect.bind(this)} onOpen={this.open.bind(this)} onLocate={this.locate.bind(this)} onView={this.view.bind(this)} onUpdate={this.update.bind(this)} />
            </div>
        );
    }

    /**
     * Render the grid in the room there is for it, the width and the height of which it's given.
     * As a page the grid is as tall as its rows, and only its width is of that room.
     */
    gridView({ height, width }) {
        if (!this.gridWrapper.current) return null;
        const paged = this.state.paged;
        const items = this.state.items ?? [];
        let size = (window.innerWidth > 0) ? window.innerWidth : window.screen.width;
        let wrapper = this.gridWrapper.current.offsetWidth;
        // a room measured anew just as what scrolls the grid is about to change waits for it, the two taking effect together
        if (this.media && (this.media.matches !== paged) && this.size) ({ height, width, size, wrapper } = this.size);
        else this.size = { height, width, size, wrapper };
        // the grid reaches into the margin beside it, where its scrollbar is then out of the way of its tiles
        const offset = paged ? 0 : ((size - wrapper) / 2);
        // what's taken of the width beside the grid, by the details of a file, isn't counted for
        // its columns, which would otherwise be as many as with the whole width to themselves
        const taken = Math.max(0, wrapper - width);
        const columnCount = Math.max(1, Math.ceil((size - taken) / 400));
        const columnWidth = width / columnCount;
        const view = this.props.ui.view[this.searching ? "search" : this.path] ?? this.props.ui.view.default;
        // the thumbnails are square, the cards a 16:9 thumbnail with the name and the details below it,
        // which along with the padding around them are sized in rem in the stylesheet
        const rem = parseFloat(window.getComputedStyle(document.documentElement).fontSize) || 16;
        // the listings gathering the files of several folders say where each one is located, on a line of its own
        const located = this.searching || this.duplicates || this.similar;
        const rowHeight = (view === "thumbnail") ? columnWidth : Math.round(((columnWidth - (1.5 * rem)) * 9 / 16) + ((located ? 7.25 : 6) * rem));
        const rowCount = Math.ceil(items.length / columnCount);
        this.layout = { columnCount, rowCount, rowHeight };
        const style = paged ? { width: width } : { position: "absolute", top: 0, left: 0, height: height, width: width + offset, maxWidth: "none" };
        return (
            <Grid gridRef={this.grid} className="grid" cellComponent={this.cell} cellProps={{ columnCount, view, located, rendered: this.rendered }} columnCount={columnCount} columnWidth={columnWidth} rowCount={rowCount} rowHeight={rowHeight} overscanCount={1} scrollElement={paged ? "window" : undefined} style={style} onScroll={this.onScroll} />
        );
    }

    render() {
        this.rendered++;
        let location = "/";
        const status = this.state.status;
        const loading = this.state.loading;
        const items = this.state.items ?? [];
        const searching = this.searching ? true : false;
        let path = "Library".concat(this.path);
        const components = searching ? path.concat("/Search Results").split("/") : path.split("/");
        const files = this.files();
        const total = items.reduce((sum, item) => sum + (item.size ?? 0), 0);
        const selected = (this.selected.size > 0) ? items.filter(item => this.selected.has(item.id)) : [];
        // the details are hidden once their file is no longer listed, deleted or moved elsewhere
        const details = (this.state.details !== null) ? items.find(item => item.id === this.state.details) : undefined;
        return (
            <>
                <div className="library d-flex flex-column align-content-stretch" style={{flexGrow: 1, flexShrink: 1, flexBasis: 'auto'}}>
                    <div className="library-bar">
                        <Breadcrumb className="path">
                        {
                            components.filter((component) => component).map((component, index, array) => {
                                let link = location;
                                let active = false;
                                let last = (index === (array.length - 1));
                                if (index) {
                                    if (last && searching) {
                                        link = "";
                                        active = true;
                                    } else {
                                        location += component + "/";
                                        link = location;
                                    }
                                }
                                return (
                                    <Breadcrumb.Item key={"library-path-item-" + index} href={link} active={active} linkProps={{ link: link, className: "text-decoration-none" }} onClick={(event) => {
                                        event.preventDefault();
                                        event.stopPropagation();
                                        let link = event.target.getAttribute("link");
                                        if (link) {
                                            // remove the query parameter before navigating to the new path
                                            const params = new URLSearchParams(this.props.location.search);
                                            params.delete('query');
                                            params.delete('duplicates');
                                            params.delete('similar');
                                            params.delete('like');
                                            if (params.size) link += "?" + params.toString();
                                            this.props.navigate(link);
                                        }
                                    }} >{component}</Breadcrumb.Item>
                                );
                            })
                        }
                        </Breadcrumb>
                        {
                            (files) ?
                            <div className="statistics d-none d-md-block">
                                <span className="statistics-files">{files}</span>
                                <span className="statistics-size">{size(total, 2, ' · ')}</span>
                            </div> : <></>
                        }
                        <LibraryToolbar library={this.props.forwardedRef} />
                    </div>
                    <div ref={this.gridWrapper} className="grid-wrapper d-flex flex-grow-1 position-relative mx-3">
                        <div className="scroll-to-top position-absolute pe-none animate__animated animate__faster">
                            <Button ref={this.scrollToTopButton} className="animate__animated animate__faster" variant="light" title="Scroll To Top" aria-label="Scroll To Top" onClick={this.onScrollToTop.bind(this)}>
                                <i className="bi bi-arrow-up"></i>
                            </Button>
                        </div>
                        {
                            (selected.length > 0) ?
                            <div className="selection-bar" role="toolbar" aria-label="Selection">
                                <span className="count">{selected.length} selected</span>
                                <span className="size">{size(selected.reduce((sum, item) => sum + (item.size ?? 0), 0))}</span>
                                <Button variant="outline-secondary" onClick={() => this.select(() => true)} disabled={selected.length === items.length}>
                                    <i className="bi bi-check2-all"></i><span className="label">Select All</span>
                                </Button>
                                <Button variant="outline-secondary" onClick={() => this.select(() => false)}>
                                    <i className="bi bi-x-lg"></i><span className="label">Clear</span>
                                </Button>
                                <Button className="delete" variant="danger" onClick={() => this.setState({ confirming: true })}>
                                    <i className="bi bi-trash3"></i><span className="label">Delete</span>
                                </Button>
                            </div> : <></>
                        }
                        <Container fluid className={cx("loading", (loading || status) ? "d-flex" : "d-none", "flex-grow-1 position-absolute animate__animated animate__fadeIn animate__faster flex-column align-self-stretch align-items-center")}>
                            <Row className="mt-auto">
                                <Col className={cx(loading ? "d-flex" : "d-none", "text-center mb-2")}>
                                    <Spinner className="loading-spinner" role="status"/>
                                </Col>
                            </Row>
                            <Row className="mb-auto">
                                <Col className={cx(status ? "d-flex" : "d-none", "text-center")}>
                                    <p className="loading-status font-weight-light fs-6 text-body text-uppercase" >{status}</p>
                                </Col>
                            </Row>
                        </Container>
                        <UploadZone ref={this.uploadZone} signalRConnection={this.props.signalRConnection} onUploadComplete={this.onUploadComplete.bind(this)} onUploadClick={this.onUploadClick.bind(this)}>
                            <Sized>{this.gridView}</Sized>
                            <MediaViewer ref={this.mediaViewer} library={this.props.forwardedRef} uploadZone={this.uploadZone} onUpdate={this.update.bind(this)} onShow={this.onMediaViewerShow.bind(this)} onHide={this.onMediaViewerHide.bind(this)} />
                            <Modal className="confirm-delete" show={this.state.confirming && (selected.length > 0)} onHide={() => this.setState({ confirming: false })} size="sm" aria-labelledby="confirm-delete-title" centered>
                                <Modal.Body className="p-4">
                                    <h5 id="confirm-delete-title" className="mb-2">Delete {selected.length} {(selected.length === 1) ? "item" : "items"}?</h5>
                                    <p className="details mb-4">
                                        {(selected.length === 1) ? <span className="name">{selected[0].name}</span> : <span>{size(selected.reduce((sum, item) => sum + (item.size ?? 0), 0), 2, '', ' in total.', true)}</span>}
                                        {" This can't be undone."}
                                    </p>
                                    <div className="d-flex justify-content-end gap-2">
                                        <Button variant="outline-secondary" onClick={() => this.setState({ confirming: false })}>Cancel</Button>
                                        <Button variant="danger" autoFocus onClick={() => this.setState({ confirming: false }, () => this.delete())}>Delete</Button>
                                    </div>
                                </Modal.Body>
                            </Modal>
                            {/* made anew for what it's opened for, so nothing is left in it of the one before */}
                            <AccessDialog key={this.state.access?.id ?? "none"} item={this.state.access ?? null} show={!!this.state.access} onHide={() => this.setState({ access: null })} />
                            <Uploads ref={this.uploads} onShow={this.onUploadsShow.bind(this)} onHide={this.onUploadsHide.bind(this)} onUpload={() => this.uploadZone.current?.upload(null, true)} onCancel={(key) => this.uploadZone.current?.cancel(key)} onDismiss={(key) => this.uploadZone.current?.dismiss(key)} onCancelAll={() => this.uploadZone.current?.cancelAll()} onOpen={this.onUploadsOpen.bind(this)} />
                        </UploadZone>
                        <Details source={details} map={this.props.ui?.map} signalRConnection={this.props.signalRConnection} onClose={() => this.setState({ details: null })} onLocate={this.locate.bind(this)} onSeek={this.seek.bind(this)} />
                    </div>
                </div>
            </>
        );
    }
}

const mapStateToProps = (state) => ({
    ui: {
        view: state.ui.view,
        theme: state.ui.theme,
        scrollPosition: state.ui.scrollPosition,
        uploads: state.ui.uploads,
        similar: state.ui.similar,
        map: state.ui.map,
    },
    search: {
        sort: state.search.sort
    },
    settings: state.settings.current,
    // the admins of an instance with users are shown what's hidden from them
    admin: selectIsAdmin(state) && !!selectUser(state),
});

export default connect(mapStateToProps, null, null, { forwardRef: true })(
    withRouter(Library)
);
