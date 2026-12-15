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

import axios from 'axios';
import cx from 'classnames';
import pb from 'path-browserify';
import { Component } from 'react';
import { connect } from "react-redux";
import { toast } from 'react-toastify';
import Badge from 'react-bootstrap/Badge';
import { readUploadLines, readDirectoryEntries } from '../uploadStream';
import { checksum, findExisting, findByFullPath, findUploaded } from '../checksum';
import { extract, withRouter, encodePath } from '../utils';
import { Container, Row, Col } from 'react-bootstrap';
import { selectAll, selectActive, selectQueued, selectFailed, selectReupload, selectConflict } from '../features/ui/selectors';
import { queueUpload, startUploadThunk, updateUpload, clearUploadProgress, removeUploads, switchUploadState, switchUploadStateThunk, pauseUploads } from '../features/ui/slice';

// The URL downloads this page is reading the progress of, which carry on while the upload zone is
// unmounted (e.g. for the settings) and aren't to be watched another way when it's mounted again,
// each with what stops reading it when it's cancelled
const streaming = new Map();

// The files this page is uploading, from being checked against the library until the server has them,
// each with what stops it when it's cancelled. One that's active and not here was lost with the page.
const sending = new Map();

// The upload zone that's mounted, if any, which the URL downloads read since an earlier one hand over
// to when their progress is lost, as the one that started them isn't there to ask after them
let mounted = null;

// How far the clocks of the page and of the server may be apart, when what the server did is told
// apart from what it did before an upload started
const CLOCK_SKEW = 2 * 60 * 1000;

// The file uploads and URL downloads taken off the list while the server carried on with them, by what
// stops them, which have nothing left to tell the list
const dismissed = new WeakSet();

// How long the address of the index is waited for, to tell whether a lost file upload made it
const SETTLE_ATTEMPTS = 10;
const SETTLE_INTERVAL = 1000;

// How many times and how often a lost file upload is looked for in the library, as the server may
// still be adding it
const SETTLE_LOOKUPS = 24;
const SETTLE_LOOKUP_INTERVAL = 5000;

// How often a URL download this page has lost the progress of is asked after, how much longer apart
// at most while there's no telling, and how many times in a row there may be none before it's given up
const WATCH_INTERVAL = 5000;
const WATCH_INTERVAL_MAX = 60000;
const WATCH_ATTEMPTS = 10;

// What tells the queue is paused, shown once at a time
const PAUSED_TOAST = "uploads-paused";

// The images and videos a dropped link may be of, by their MIME type, with the extension of each
const MEDIA_EXTENSIONS = {
    'image/jpeg': '.jpg',
    'image/png': '.png',
    'image/gif': '.gif',
    'image/bmp': '.bmp',
    'image/svg+xml': '.svg',
    'image/webp': '.webp',
    'image/tiff': '.tiff',
    'image/heic': '.heic',
    'video/mp4': '.mp4',
    'video/mpeg': '.mpeg',
    'video/quicktime': '.mov',
    'video/webm': '.webm',
    'video/ogg': '.ogv',
    'video/x-msvideo': '.avi',
    'video/x-ms-wmv': '.wmv',
    'video/3gpp': '.3gp',
    'video/3gpp2': '.3g2',
    'video/x-matroska': '.mkv'
};

export class UploadZone extends Component {

    static displayName = UploadZone.name;

    constructor(props) {
        super(props);
        this.uploadTimeout = null;
        // the URL downloads being asked after, by their key, each with its timer
        this.watching = new Map();

        // and of the file uploads lost with the page, waiting for the address of the index
        this.settling = new Map();
        // the files taken from the queue so far in their order, as the ones on their way to the server
        // or just arrived aren't in the index yet
        this.taken = [];
        this.state = {
            dragging: false,
            timestamp: null,
        };
    }

    get path() {
        const pathname = this.props?.location?.pathname;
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

    get all() {
        return this.props.ui.uploads.all.filter(item => item.timestamp >= this.state.timestamp);
    }

    get queued() {
        return this.props.ui.uploads.queued.filter(item => item.timestamp >= this.state.timestamp);
    }

    get active() {
        return this.props.ui.uploads.active.filter(item => item.timestamp >= this.state.timestamp);
    }

    get failed() {
        return this.props.ui.uploads.failed.filter(item => item.timestamp >= this.state.timestamp);
    }

    async fetchSessionStartedTimestamp() {
        try {
            const response = await fetch("/api/session/started", { credentials: "include" });
            if (response.ok) {
                const data = await response.json();
                return new Date(data.SessionStarted).getTime();
            }
        } catch (error) {
            console.error("Error fetching session started timestamp:", error);
        }
        console.warn("Couldn't determine the session start timestamp.");
        return Date.now();
    };

    async sessionStartedTimestamp() {
        const cookies = document.cookie.split("; ");
        const sessionCookie = cookies.find((row) => row.startsWith("SessionStarted="));
        if (sessionCookie) {
            const timestamp = decodeURIComponent(sessionCookie.split("=")[1])
            return new Date(timestamp).getTime();
        }
        return await this.fetchSessionStartedTimestamp();
    }

    async componentDidMount() {
        mounted = this;
        const started = await this.sessionStartedTimestamp();
        const active = this.props.ui.uploads.active.filter(item => item.timestamp < started);
        const queued = this.props.ui.uploads.queued.filter(item => item.timestamp < started);
        // URL uploads of this session may still be running on the server, keep them in the current batch
        const running = this.props.ui.uploads.active.filter(item => item.url && item.timestamp >= started);
        // and so may the uploads of this session still waiting in the queue, e.g. while it's paused
        const waiting = this.props.ui.uploads.queued.filter(item => item.timestamp >= started);
        this.setState({
            // start a fresh batch so the previously finished uploads don't count toward its total
            timestamp: Math.min(Date.now(), ...running.map(item => item.timestamp), ...waiting.map(item => item.timestamp))
        }, () => {
            // the URL downloads whose progress was lost with the page, of an earlier session or of this
            // one, are asked after until the server is done with them
            [...active, ...running].forEach((item) => {
                if (item.url && !streaming.has(item.path + item.url)) this.watch(item);
            });
            // the file uploads lost with the page are found in the library, or failed
            this.props.ui.uploads.active.forEach((item) => {
                if (!item.url && !sending.has(item.key)) {
                    // nor is how far it had been sent how far it is
                    this.props.dispatch(clearUploadProgress({ key: item.key }));
                    this.settle(item);
                }
            });
            // and the queued files have nothing left to send once the page was closed
            this.props.ui.uploads.queued.forEach((item) => {
                if (!item.url && !(item.file instanceof File)) {
                    this.fail(item.key, "The page was closed before it was uploaded, so the file is to be picked again.");
                }
            });
            // update the timestamps of the queued items to enable them to be processed
            queued.forEach((item) => {
                if (item.url) {
                    const key = item.path + item.url;
                    // set the item's state to 'queued' forcing timestamp update and start uploading
                    this.props.dispatch(switchUploadStateThunk(key, 'queued')).then(() => {
                        this.upload(null, true);
                    });
                }
            });
        });
    }

    componentWillUnmount() {
        if (mounted === this) mounted = null;
        this.watching.forEach(entry => clearTimeout(entry.timer));
        this.watching.clear();
        this.settling.forEach(timer => clearTimeout(timer));
        this.settling.clear();
    }

    /**
     * Ask after a URL download whose progress this page lost, e.g. with a reload or a broken
     * connection, until the server is done with it, and leave it as it ended there.
     * @param {string} lost What's said of it when the server knows nothing of it, if not that its
     * progress was lost.
     */
    watch(item, lost = undefined) {
        const key = item.path + item.url;
        if (this.watching.has(key)) return;
        // what tells this watch from one of the same download started after it, e.g. by a cancellation
        // that came too late, so that an answer still on its way to this one doesn't go on asking
        const entry = { timer: null, failures: 0 };
        const end = (outcome) => {
            this.watching.delete(key);
            this.conclude(key, item.path, outcome);
            // its slot is free again
            this.upload(null, true);
        };
        const check = () => {
            this.downloadStatus(item.url, item.path).then((outcome) => {
                // unmounted, watched no longer or watched anew
                if (this.watching.get(key) !== entry) return;
                if (outcome === null) {
                    // a blip mustn't fail it, so it's asked again, later each time and not forever
                    if (++entry.failures >= WATCH_ATTEMPTS) return end({ state: 'unreachable' });
                    entry.timer = setTimeout(check, Math.min(WATCH_INTERVAL * 2 ** (entry.failures - 1), WATCH_INTERVAL_MAX));
                    return;
                }
                entry.failures = 0;
                if (outcome.state === 'running') {
                    this.props.dispatch(updateUpload({ key: key, value: { status: "Running on the Server..." } }));
                    entry.timer = setTimeout(check, WATCH_INTERVAL);
                    return;
                }
                outcome = this.attempt(item, outcome);
                end((outcome.state === 'unknown' && lost) ? { ...outcome, reason: lost } : outcome);
            });
        };
        this.watching.set(key, entry);
        // how far it was when it was last heard of isn't how far it is, which the server doesn't tell
        this.props.dispatch(clearUploadProgress({ key }));
        check();
    }

    /**
     * How the attempt of an item at a URL download ended by what the server says of the URL, which
     * is of an unknown state when that's how an earlier attempt ended.
     */
    attempt(item, outcome) {
        const earlier = outcome.endedAt && (Date.parse(outcome.endedAt) < item.timestamp - CLOCK_SKEW);
        return earlier ? { state: 'unknown' } : outcome;
    }

    /**
     * Leave an upload failed, saying why.
     * @param {string} status What it's shown to be at, if not what it was at last.
     */
    fail(key, error, status = undefined) {
        this.props.dispatch(switchUploadState({ key, to: 'failed' }));
        this.props.dispatch(updateUpload({ key, value: status ? { status, error } : { error } }));
    }

    /**
     * Leave an upload skipped for the file of the library that has its content.
     */
    skip(key, existing) {
        this.props.dispatch(switchUploadState({ key, to: 'skipped' }));
        this.props.dispatch(updateUpload({ key, value: { existing, status: "Already in the Library" } }));
    }

    /**
     * Leave an upload succeeded, by the name it has in the library if that's known.
     */
    succeed(key, name = undefined) {
        this.props.dispatch(switchUploadState({ key, to: 'succeeded' }));
        this.props.dispatch(updateUpload({ key, value: { status: "Upload Complete", ...(name ? { name } : {}) } }));
    }

    /**
     * Have the grid reloaded for a file that arrived in the current folder or one right under it.
     */
    arrived(path, name) {
        if ((path === this.path) || pb.normalize(pb.dirname(path) + "/") === this.path) this.props.onUploadComplete?.(name);
    }

    /**
     * Leave an upload as the server says it ended.
     * @param {object} outcome The state it ended in, with the reason it failed or the file it's in the
     * library as, or one of an unknown state when nothing's known of it.
     */
    conclude(key, path, outcome) {
        switch (outcome.state) {
            case 'succeeded':
                this.succeed(key, outcome.name);
                this.arrived(path, outcome.name);
                break;
            case 'skipped':
                this.skip(key, { name: outcome.name, path: outcome.path, fullPath: outcome.fullPath });
                break;
            case 'cancelled':
                this.fail(key, "Cancelled.", "Cancelled");
                break;
            case 'failed':
                this.fail(key, outcome.reason || "It failed on the server.");
                break;
            case 'unreachable':
                this.fail(key, "The server couldn't be asked how it ended. A retry skips it if it made it to the library.");
                break;
            default:
                this.fail(key, outcome.reason || "Its progress was lost with the page, and the server no longer knows how it ended. A retry skips it if it made it to the library.");
                break;
        }
    }

    /**
     * Settle a file upload whose progress was lost with the page, which can't go on as the file is gone
     * with it: it made it if the library has a file of its size written to its folder since, whatever
     * the server named it, otherwise it failed. The server may still be adding it, so it's looked for
     * a while before it's given up on.
     */
    settle(item, attempt = 0, lookup = 0) {
        const key = item.key;
        const solr = this.props.settings?.Solr?.URL;
        // the settings may not be in yet when the page is opened
        if (!solr && attempt < SETTLE_ATTEMPTS) {
            this.settling.set(key, setTimeout(() => this.settle(item, attempt + 1), SETTLE_INTERVAL));
            return;
        }
        this.settling.delete(key);
        const fail = (error) => {
            this.fail(key, error);
            this.upload(null, true);
        };
        if (!solr || !item.name || !item.path) return fail("The page was closed before it was known whether it was uploaded.");
        // whether it's still this one's to settle: not unmounted, and neither cancelled nor taken off
        // the list while it was looked for
        const pending = () => (mounted === this) && this.props.ui.uploads.active.some(active => active.key === key);
        // looked for again unless that's been done long enough
        const again = (error) => {
            if (lookup + 1 >= SETTLE_LOOKUPS) return fail(error);
            this.props.dispatch(updateUpload({ key: key, value: { status: "Looking for It in the Library..." } }));
            this.settling.set(key, setTimeout(() => this.settle(item, attempt, lookup + 1), SETTLE_LOOKUP_INTERVAL));
        };
        const since = item.timestamp - CLOCK_SKEW;
        // by the name it was sent with, which a file that was there before it isn't the one uploaded,
        // then by its size as the server gave it another name when there was one, if its size was kept
        findByFullPath(pb.join(item.path, item.name), solr)
        .then(found => (Date.parse(found?.dateModified) >= since) ? found : null)
        .then(found => (found || !(item.size > 0)) ? found : findUploaded({ path: item.path, name: item.name, size: item.size, since }, solr))
        .then((found) => {
            if (!pending()) return;
            if (!found) return again("The page was closed before it was uploaded, unless it's still being added to the library.");
            this.succeed(key, found.name ?? item.name);
            this.upload(null, true);
        })
        .catch((error) => {
            console.warn("Failed to look the file up in the library:", error);
            if (!pending()) return;
            again("The page was closed before it was known whether it was uploaded.");
        });
    }

    /**
     * Cancel everything that's active and can still be stopped, as each is by {@link cancel}.
     */
    cancelAll() {
        // the queued ones would start in the slots freed, so they wait to be resumed, which is said as
        // what's added later waits behind them
        if (this.props.ui.uploads.queued.length > 0) {
            this.props.dispatch(pauseUploads(true));
            this.tellPaused();
        }
        this.props.ui.uploads.active
            .filter(item => !item.status?.startsWith("Processing"))
            .forEach(item => this.cancel(item.key));
    }

    /**
     * Tell that the queue is paused, for whoever has left the Uploads dialog where it's resumed.
     */
    tellPaused() {
        toast.info("The queued uploads are paused. Resume them in the Uploads dialog.", { toastId: PAUSED_TOAST });
    }

    /**
     * Stop following an active upload on this page, be it read, sent, asked after or looked for.
     * @param {boolean} abort Whether its request is dropped too, rather than left as it is.
     * @returns What stops its request, if it has one.
     */
    release(item, abort = true) {
        const key = item.key;
        const requests = item.url ? streaming : sending;
        const controller = requests.get(key);
        if (abort) controller?.abort();
        requests.delete(key);
        if (item.url) {
            clearTimeout(this.watching.get(key)?.timer);
            this.watching.delete(key);
        } else {
            clearTimeout(this.settling.get(key));
            this.settling.delete(key);
        }
        return controller;
    }

    /**
     * The address a URL download is asked after or cancelled at.
     */
    downloadTarget(url, path) {
        const target = new URL("/api/downloads", window.location.origin);
        target.searchParams.set('path', path);
        target.searchParams.set('url', url);
        return target.toString();
    }

    /**
     * Take an active upload off the list whatever it's at, e.g. one nothing more is heard of or that
     * the server won't cancel. A file still being sent is stopped, as it wouldn't be heard of again;
     * what the server has is left to it: a file sent in whole or a URL download, which it carries on with.
     */
    dismiss(key) {
        const item = this.props.ui.uploads.active.find(item => item.key === key);
        if (!item) return;
        const controller = (item.url ? streaming : sending).get(key);
        if (controller) dismissed.add(controller);
        // reading the progress of a URL download is all that's stopped, and a file sent in whole has
        // its request left as it is for the server to add it to the library
        this.release(item, !!item.url || !item.status?.startsWith("Processing"));
        this.taken = this.taken.filter(taken => taken.key !== key);
        this.props.dispatch(removeUploads({ key: key }));
        // its slot is free again
        this.upload(null, true);
    }

    /**
     * Cancel an upload: stop sending a file, which leaves nothing on the server as it only takes it
     * in whole, or stop following a URL download and have the server stop it, and leave it failed
     * saying why.
     */
    async cancel(key) {
        const item = this.props.ui.uploads.active.find(item => item.key === key);
        if (!item) return;
        if (!item.url) {
            // sent in whole, it's the server's to add to the library, which dropping the request
            // now may or may not stop
            if (item.status?.startsWith("Processing")) return;
            this.release(item);
            this.taken.filter(taken => taken.key === key).forEach(taken => taken.finish?.(null));
            this.taken = this.taken.filter(taken => taken.key !== key);
            this.fail(key, "Cancelled.", "Cancelled");
            this.upload(null, true);
            return;
        }
        this.release(item);
        let error = "Cancelled.";
        try {
            const response = await fetch(this.downloadTarget(item.url, item.path), { method: "DELETE" });
            if (response.status === 409) {
                // its file is being added to the library, which isn't stopped half-way: it's followed
                // as one whose progress was lost, as reading it was stopped already
                this.props.dispatch(updateUpload({ key: key, value: { status: "Too Late to Cancel..." } }));
                this.watch(item);
                return;
            }
            if (response.status === 404) {
                // the server never had it or had just finished with it, in which case it's left as it
                // ended there rather than cancelled, as reading how it ended was stopped already
                const outcome = await this.downloadStatus(item.url, item.path);
                const ended = outcome ? this.attempt(item, outcome) : null;
                if (ended?.state === 'running') return this.watch(item);
                if (['succeeded', 'skipped', 'failed'].includes(ended?.state)) {
                    this.conclude(key, item.path, ended);
                    this.upload(null, true);
                    return;
                }
            } else if (!response.ok) throw new Error(response.statusText);
        } catch (e) {
            console.error("Failed to cancel the download on the server:", e);
            error = "Cancelled here, but the server couldn't be told and may finish it anyway.";
        }
        this.fail(key, error, "Cancelled");
        // its slot is free again
        this.upload(null, true);
    }

    isValidHttpUrl(string) {
        let url;
        try {
            url = new URL(string);
        } catch (_) {
            return false;
        }
        return url.protocol === "http:" || url.protocol === "https:";
    }

    /**
     * Where the server is at with a URL download: running, or how it ended, of an unknown state when
     * it knows nothing of it, or null when there's no telling, e.g. offline.
     */
    async downloadStatus(url, path) {
        try {
            const response = await fetch(this.downloadTarget(url, path), { headers: { 'Accept': 'application/json' } });
            if (response.ok) return await response.json();
            if (response.status === 404) return { state: 'unknown' };
            // signed out or not allowed, which asking again doesn't change
            if (response.status === 401 || response.status === 403) return { state: 'unreachable' };
            throw new Error(response.statusText);
        } catch (error) {
            console.error(error.message);
            return null;
        }
    }

    renderErrorToast(title, subtitle) {
        return (
            <>
                <div>
                    <strong>{title}</strong>
                </div>
                <small>{subtitle}</small>
            </>
        );
    }

    upload(items = null, defer = false) {
        if (defer) {
            if (this.uploadTimeout !== null) clearTimeout(this.uploadTimeout);
            this.uploadTimeout = setTimeout(() => this.upload(), 100);
            return;
        }
        if (items) {
            let queue = (item, path) => {
                if (typeof item === 'string') {
                    this.props.dispatch(queueUpload({
                        key: path + item,
                        value: {
                            url: item,
                            path: path
                        }
                    }));
                } else {
                    this.props.dispatch(queueUpload({
                        key: pb.join(path, item.name),
                        value: {
                            name: item.name,
                            // kept to find it in the library by, should it be lost with the page
                            size: item.size,
                            file: item,
                            path: path,
                        }
                    }));
                }
                // it won't start until the queue is resumed
                if (this.props.ui.uploads.paused) this.tellPaused();
                this.upload(null, true);
            }
            let process = (item, path) => {
                if (typeof item !== 'string') {
                    // the item is a file object, normalize its path before queueing it
                    if (item.webkitRelativePath) {
                        path = pb.normalize(pb.dirname(pb.join(path, item.webkitRelativePath)) + "/");
                    }
                }
                queue(item, path);
            };
            let traverse = (item, path = this.path) => {
                if (item.isFile) {
                    item.file(file => {
                        // build the full path including subdirectories
                        const filePath = pb.normalize(pb.join(path, file.name));
                        const fileDir = pb.normalize(pb.dirname(filePath) + "/");
                        queue(file, fileDir);
                    });
                } else if (item.isDirectory) {
                    let dirReader = item.createReader();
                    const subPath = pb.normalize(pb.join(path, item.name) + "/");
                    readDirectoryEntries(dirReader, entries => {
                        entries.forEach(entry => traverse(entry, subPath));
                    }).catch(error => toast.error(`Could not read folder ${item.name}: ${error.message}`));
                }
            };
            items.forEach(item => {
                if (item.webkitGetAsEntry) item = item.webkitGetAsEntry();
                if (item === null) return;
                if (typeof item === 'string') {
                    process(item, this.path);
                } else if (item.isDirectory) {
                    traverse(item);
                } else {
                    if (item instanceof File) process(item, this.path);
                    else item.file(file => process(file, this.path));
                }
            });
            return;
        }
        // do we already have the maximum simultaneous number of active uploads?
        const active = this.active.length;
        if (active >= this.props.ui.uploads.simultaneous) return;
        // nope, do we have any items in the queue? if not, log the list of failed uploads if any
        const queued = this.queued.length;
        if (queued === 0) {
            // if no uploads are currently active either, reset the timestamp
            if (active === 0) {
                const failed = this.failed;
                if (failed.length > 0) console.warn("Failed Uploads:", failed);
                this.setState({
                    timestamp: Date.now()
                });
            }
            return;
        }
        // leave the queue untouched while paused, the active uploads carry on regardless
        if (this.props.ui.uploads.paused) return;
        // yes, we can start one more
        // dequeue the oldest queued item and start uploading it
        this.props.dispatch(startUploadThunk()).then(({ key, item }) => {
            if (key) {
                const url = item?.url;
                const file = item?.file;
                const path = item?.path;
                if (file) {
                    this.uploadFile(file, key, path, item?.force);
                } else if (url) {
                    this.uploadUrl(url, key, path, item?.force);
                } else {
                    console.error("Neither the file nor the URL were valid!");
                }
            } else {
                console.error("Failed to start an upload!");
            }
        });
    }

    /**
     * Find a file with the very content of one about to be uploaded, in the library or among the files
     * sent to it since the page was opened.
     * @returns The name, the path and the fullPath of the file found, or null.
     */
    async findExisting(file, onProgress = undefined) {
        const existing = await findExisting(file, this.props.settings?.Solr?.URL, onProgress);
        if (existing) return existing;
        // the files of the same size taken from the queue before it are compared by their content as
        // well, and only those before it so that two of the same content aren't both left out
        const index = this.taken.findIndex(item => item.file === file);
        const earlier = this.taken.slice(0, Math.max(index, 0)).filter(item => !item.skipped && (item.file !== file) && (item.file.size === file.size));
        if (!earlier.length) return null;
        const value = await checksum(file, onProgress);
        for (const item of earlier) {
            item.checksum ??= await checksum(item.file);
            if (item.checksum === value) {
                const uploaded = await item.completion;
                if (uploaded) return uploaded;
            }
        }
        return null;
    }

    /**
     * Upload a file, unless its content is in the library already and such files are to be left out.
     * @param {boolean} force Whether to upload it even then.
     */
    uploadFile(file, key, path, force = false) {
        const taken = { file, path, key, skipped: false };
        taken.completion = new Promise(resolve => { taken.finish = resolve; });
        this.taken.push(taken);
        const controller = new AbortController();
        sending.set(key, controller);
        const send = () => this.sendFile(file, key, path, controller).then(taken.finish, () => taken.finish(null));
        if (force || this.props.ui.uploads.reupload) return send();
        this.props.dispatch(updateUpload({
            key: key,
            value: {
                name: file.name,
                path: path
            }
        }));
        this.onUploadProgress(key, "Checking...", file.name, 0.0);
        this.findExisting(file, this.onUploadProgress.bind(this, key, "Checking...", file.name))
        .catch((error) => {
            // it's uploaded like any other when there's no telling
            console.warn("Failed to look the file up in the library:", error);
            return null;
        })
        .then((existing) => {
            // cancelled while it was being checked, which has seen to the item itself
            if (controller.signal.aborted) { taken.finish(null); return; }
            if (!existing) return send();
            sending.delete(key);
            console.log("Already in the Library:", file.name, "as", existing.fullPath);
            taken.skipped = true;
            taken.finish(existing);
            this.skip(key, existing);
            // next!
            this.upload(null, true);
        });
        // process any remaining queued items
        this.upload(null, true);
    }

    sendFile(file, key, path, controller = new AbortController()) {
        sending.set(key, controller);
        let data = new FormData();
        data.append('files', file, pb.join(path, file.name));
        this.props.dispatch(updateUpload({
            key: key,
            value: {
                name: file.name,
                path: path
            }
        }));
        this.onUploadProgress(key, "Uploading...", file.name, 0.0);
        let subtitle = file.name;
        let config = {
            headers: {
                'Content-Type': 'multipart/form-data',
            },
            validateStatus: (status) => {
                return (status === 200);
            },
            onUploadProgress: this.onUploadFileProgress.bind(this, key, "Uploading...", subtitle),
            signal: controller.signal,
        };
        const onShowUploadProgress = (item, fullPath, progress) => {
            if (item === key && !dismissed.has(controller)) {
                this.onUploadFileProgress(key, "Processing...", pb.basename(fullPath), progress);
            }
        };
        const connection = this.props.signalRConnection;
        connection?.on("ShowUploadProgress", onShowUploadProgress);
        const target = new URL("/api/library" + encodePath(path), window.location.origin);
        target.searchParams.set('conflict', this.props.ui.uploads.conflict);
        const request = axios.post(target.toString(), data, config)
        .then((response) => {
            const uploaded = response.data?.[0];
            if (!uploaded?.name || !uploaded?.fullPath) throw new Error("The server did not confirm the uploaded file.");
            // taken off the list meanwhile, where another of its key may be by now
            if (dismissed.has(controller)) {
                this.arrived(path, uploaded.name);
                return uploaded;
            }
            subtitle = uploaded.name;
            this.onUploadFileProgress(key, "Upload Complete", subtitle, 1.0);
            this.props.dispatch(switchUploadState({ key: key, to: 'succeeded' }));
            this.arrived(path, uploaded.name);
            // next!
            this.upload(null, true);
            return uploaded;
        })
        .catch(error => {
            // cancelled or taken off the list, which has seen to the item itself
            if (controller.signal.aborted || dismissed.has(controller)) return;
            console.error(error);
            let message = "Upload Failed";
            // the title of the error response the client was given (5xx, 4xx), if it was given one
            const title = error.response ? extract(null, error.response, 'data', 'title') : null;
            if (title) message += " (" + title + ")";
            this.onUploadFileProgress(key, message, subtitle, null);
            // it didn't make it to the library, so the files after it aren't left out for it
            this.taken = this.taken.filter(item => item.file !== file);
            this.fail(key, message);
            // process any remaining queued items
            this.upload(null, true);
        })
        .finally(() => {
            if (sending.get(key) === controller) sending.delete(key);
            connection?.off("ShowUploadProgress", onShowUploadProgress);
        });
        // process any remaining queued items
        this.upload(null, true);
        return request;
    }

    /**
     * Have the server download a URL. Whether it's in the library already is for the server to tell,
     * by the page a file was downloaded from or by the content once it's downloaded, so it's the server
     * that leaves it out unless it's to be uploaded again.
     * @param {boolean} force Whether to upload it again even then.
     */
    uploadUrl(url, key, path, force = false) {
        this.props.dispatch(updateUpload({
            key: key,
            value: {
                url: url,
                path: path
            }
        }));
        this.onUploadProgress(key, "Resolving...", url, 0.0);
        let title;
        // what the server says it's in the library as, without which it isn't known to have made it
        let result;
        let fileName;
        let subtitle = url;
        let progress = null;
        let existing = null;
        // what the server said went wrong, more telling than the failure it ends with
        let reason = null;
        const target = new URL("/api/library/upload", window.location.origin);
        target.searchParams.set('reupload', force || this.props.ui.uploads.reupload);
        target.searchParams.set('conflict', this.props.ui.uploads.conflict);
        target.searchParams.set('path', path);
        target.searchParams.set('url', url);
        const controller = new AbortController();
        streaming.set(key, controller);
        fetch(target.toString(), { signal: controller.signal })
        .then(async (response) => {
            if (response.ok === false) {
                // the server says why in a line of its own, which what a proxy answers with isn't
                let why = null;
                try {
                    why = (await response.text?.())?.split('\n').map(line => line.trim().match(/^Failed:\s(.+)$/)?.[1]).find(Boolean) ?? null;
                } catch { /* nothing more is known than the status */ }
                throw Object.assign(new Error(why ?? `Upload request failed (${response.status}).`), { told: true });
            }
            let show = true;
            for await (const line of readUploadLines(response.body)) {
                const regex = /^([\w\s]+):\s(.+)$/;
                const match = line.trim().match(regex);
                if (match) {
                    const k = match[1].trim();
                    const v = match[2].trim();
                    if (k === 'Name' || k === 'Merging' || k === 'Moving') {
                        // a stage of it that starts over, with the name of the file as it is by then
                        progress = 0;
                        title = (k === 'Name') ? "Starting..." : `${k}...`;
                        subtitle = fileName = v;
                    } else if (k === 'Starting') {
                        // nothing was learnt of the URL ahead of its download, which has begun anyway
                        progress = 0;
                        title = "Starting...";
                    } else if (k === 'Downloading') {
                        title = "Downloading...";
                        if (!isNaN(v)) {
                            progress = parseFloat(v) !== 1.0 ? parseFloat(v) : 0;
                        }
                    } else if (k === 'Processing') {
                        // what went wrong on the way didn't keep it from arriving
                        reason = null;
                        title = "Processing...";
                        if (!isNaN(v)) {
                            progress = parseFloat(v);
                        }
                    } else if (k === 'Result') {
                        progress = 1.0;
                        title = "Complete";
                        result = JSON.parse(v);
                        show = false;
                    } else if (k === 'Skipped') {
                        existing = JSON.parse(v);
                        show = false;
                    } else if (k === 'Error') {
                        console.warn("Error Uploading:", url, v);
                        reason = v;
                        // update the failed upload item's error
                        this.props.dispatch(updateUpload({
                            key: key,
                            value: {
                                error: v,
                            }
                        }));
                    } else if (k === 'Failed') {
                        // reject the promise to propagate the error, as one the server told
                        return Promise.reject(Object.assign(new Error(v), { told: true }));
                    }
                    // update the progress
                    if (show) this.onUploadProgress(key, title, subtitle, progress);
                }
            }

            if (controller.signal.aborted) return;
            if (existing) {
                this.skip(key, existing);
            } else {
                if (!result) throw new Error("The connection to the server was lost.");
                this.onUploadProgress(key, "Upload Complete", result.name || subtitle, 1.0);
                this.props.dispatch(switchUploadState({ key, to: 'succeeded' }));
                this.arrived(path, result.name || fileName);
            }
            this.upload(null, true);
        })
        .catch(error => {
            // cancelled, which has seen to the item itself
            if (controller.signal.aborted) return;
            console.error(error);
            if (!error.told) {
                // its progress was lost on the way here, which isn't the download failing: the server
                // may be carrying on with it, so it's asked how it ends, by the upload zone that's there
                // now. With none, that's left for the next one, which asks after every download that
                // isn't read any more as it's mounted.
                const zone = mounted;
                const item = zone?.props.ui.uploads.active.find(item => item.key === key);
                if (item) zone.watch(item, `${error.message || "The connection to the server was lost."} The server doesn't know how it ended. A retry skips it if it made it to the library.`);
                return;
            }
            this.onUploadProgress(key, error.message, subtitle, null);
            this.fail(key, reason ?? error.message);
            // process any remaining queued items
            this.upload(null, true);
        })
        .finally(() => {
            if (streaming.get(key) === controller) streaming.delete(key);
        });
        // process any remaining queued items
        this.upload(null, true);
    }

    onChange(event) {
        event.preventDefault();
    }

    /**
     * Keep a click in the zone from opening the file picker, its label's input. A click in what's
     * rendered elsewhere, e.g. in a dialog, which a portal bubbles up to here nonetheless, is left
     * be: cancelling it would undo the ticking of a checkbox in it.
     */
    onLabelClick(event) {
        if (event.currentTarget.contains(event.target)) event.preventDefault();
    }

    onDrag(event) {
        event.preventDefault();
        event.stopPropagation();
        let dragging = this.state.dragging;
        // are file(s) being dragged or else?
        if (event.dataTransfer.types) {
            for (const type of event.dataTransfer.types) {
                if ((type === "Files") || (type.match('^text/plain') || type.match('^text/uri-list'))) {
                    dragging = true;
                }
            }
        }
        if (event.type === "dragenter" || event.type === "dragover") dragging &= true;
        else if (event.type === "dragleave" || event.type === "dragexit") dragging = false;
        this.setState({
            dragging: dragging
        });
    }

    onDrop(event) {
        event.preventDefault();
        event.stopPropagation();
        this.setState({
            dragging: false
        }, () => {
            const items = [];
            const dataTransfer = event.dataTransfer;
            for (const item of dataTransfer.items) {
                if (item.kind === 'string' && item.type.match('^text/plain') || item.type.match('^text/uri-list')) {
                    // the item is a URL
                    item.getAsString(async (url) => {
                        const items = []; // only valid and processed inside this block
                        if (!this.isValidHttpUrl(url)) return;
                        if (new URL(url).origin === window.location.origin) return; // ignore URLs from the same origin
                        try {
                            const response = await fetch(url);
                            const blob = await response.blob();
                            // attempt to extract a filename from the URL
                            const components = new URL(url);
                            let filename = pb.basename(components.pathname).toLowerCase();
                            let extension = pb.extname(components.pathname).toLowerCase();
                            // is the downloaded file an html file?
                            if (blob.type.match('^text/html')) {
                                items.push(url);
                            } else {
                                // nope, not an html file: its extension is to be a supported one, or is
                                // inferred from its MIME type when that's supported
                                const supported = extension && Object.values(MEDIA_EXTENSIONS).includes(extension);
                                if (!supported && (extension = MEDIA_EXTENSIONS[blob.type])) filename += extension;
                                if (supported || extension) {
                                    // pass it on to the uploader as a file
                                    items.push(new File([blob], filename, { type: blob.type }));
                                } else {
                                    // nope, it's an unsupported file type, ignore it
                                    const title = "Unsupported Media Type";
                                    const message = "Media file type is unsupported.";
                                    console.error(title, message);
                                    toast.error(this.renderErrorToast(title, message));
                                }
                            }
                        } catch (error) {
                            console.warn(error.message);
                            // toast.error(this.renderErrorToast("Fetch Error",  error.message));
                            // as a last resort, pass on the URL to the uploader
                            items.push(url);
                        }
                        // process the list of items to be uploaded
                        this.upload(items);
                    });
                } else {
                    items.push(item);
                }
            }
            this.upload(items);
        });
    }

    onUploadFileProgress(key, title, subtitle, progressEvent) {
        let progress = 0.0;
        if (typeof progressEvent === 'object' && progressEvent !== null) {
            if (progressEvent.progress === 1.0) {
                progress = 0.0;
                title = "Processing...";
            } else {
                progress = progressEvent.progress;
            }
        } else {
            progress = progressEvent;
        }
        this.onUploadProgress(key, title, subtitle, progress);
    }

    /**
     * Record the progress of an upload, which the activity panel and the Uploads dialog show.
     */
    onUploadProgress(key, title, subtitle, progress) {
        this.props.dispatch(updateUpload({
            key: key,
            progress: progress,
            value: {
                status: title,
                name: subtitle,
            },
        }));
    }

    render() {
        return (
            <form id="upload-zone-form"
                className={cx("upload-zone d-flex flex-grow-1", this.props.className)}
                onSubmit={(event) => event.preventDefault()}
                onDragEnter={this.onDrag.bind(this)}
                onDragOver={this.onDrag.bind(this)}
                onDragExit={this.onDrag.bind(this)}
                onDrop={this.onDrop.bind(this)}
            >
                <input type="file" id="upload-zone-input" className="d-none" name="files" webkitdirectory="true" multiple={true} onChange={this.onChange.bind(this)} />
                <label id="upload-zone-label" htmlFor="upload-zone-input" className="d-flex position-relative flex-grow-1" onClick={this.onLabelClick.bind(this)}>
                    <Container className={cx("upload-zone-overlay justify-content-center align-items-center", this.state.dragging ? "dragging" : "d-none")} fluid>
                        <Badge className="upload-zone-overlay-badge d-flex align-items-center animate__animated animate__fadeIn animate__zoomIn" bg="light">
                            <Row className="align-items-center gx-0 pt-5">
                                <Col className="d-flex align-items-center justify-content-center" xs={12}>
                                    <span className="upload-zone-box d-flex align-items-center justify-content-center">
                                        <svg className="animate__animated animate__fadeOutUp animate__infinite" width="35" height="35">
                                            <use xmlnsXlink="http://www.w3.org/1999/xlink" xlinkHref="#upload-icon-fill"></use>
                                        </svg>
                                    </span>
                                </Col>
                                <Col className="d-flex align-items-center justify-content-center pt-4 pb-4" xs={12}>
                                    <p className="d-flex fw-bold text-dark text-uppercase h5">
                                        UPLOAD ZONE
                                    </p>
                                </Col>
                            </Row>
                        </Badge>
                    </Container>
                    <div className={cx("upload-zone-content d-flex flex-grow-1", this.state.dragging ? "dragging" : "")}>
                        {this.props.children}
                    </div>
                </label>
            </form>
        );
    }
}

const mapStateToProps = (state) => ({
    ui: {
        uploads: {
            ...state.ui.uploads,
            reupload: selectReupload(state),
            conflict: selectConflict(state),
            all: selectAll(state),
            queued: selectQueued(state),
            active: selectActive(state),
            failed: selectFailed(state)
        },
    },
    settings: state.settings?.current,
});

export default connect(mapStateToProps, null, null, { forwardRef: true })(
    withRouter(UploadZone)
);
