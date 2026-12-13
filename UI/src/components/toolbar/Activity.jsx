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
import pb from 'path-browserify';
import { toast } from 'react-toastify';
import Badge from 'react-bootstrap/Badge';
import Tooltip from 'react-bootstrap/Tooltip';
import Dropdown from 'react-bootstrap/Dropdown';
import ProgressBar from 'react-bootstrap/ProgressBar';
import { useEffect, useRef, useState } from 'react';
import OverlayTrigger from 'react-bootstrap/OverlayTrigger';
import { useDispatch, useSelector, useStore } from 'react-redux';
import { selectActive, selectProgress } from '../../features/ui/selectors';
import { selectActiveJobs, selectFinishedJobs, removeJob, clearJobs } from '../../features/activity/slice';
import { formatRate, formatEta } from '../../features/activity/estimate';

// how long to wait for the rest of a batch to be queued before announcing it
const BATCH_DELAY = 400;

const ICONS = {
    scan: 'bi-search',
    update: 'bi-arrow-repeat',
    delete: 'bi-trash3',
    upload: 'bi-cloud-arrow-up',
};

const STATES = {
    succeeded: { icon: 'bi-check-circle-fill', label: "Finished" },
    failed: { icon: 'bi-exclamation-circle-fill', label: "Failed" },
    cancelled: { icon: 'bi-slash-circle', label: "Cancelled" },
};

const count = (state, ...states) => state.ui.uploads.items.reduce((total, item) => total + (states.includes(item.state) ? 1 : 0), 0);

const plural = (value, singular, plural) => `${value} ${(value === 1) ? singular : plural}`;

/**
 * Announce the uploads in batches, once when they start and once when the last of them is through,
 * instead of following every single one of them with a toast of its own.
 */
function useUploadToasts(pending, onShow, onLocate) {
    const store = useStore();
    const batch = useRef(undefined);
    const timer = useRef(null);
    const handlers = useRef({});
    handlers.current = { onShow, onLocate };

    useEffect(() => {
        const items = store.getState().ui.uploads.items;
        if (batch.current === undefined) {
            // the uploads left from the previous session need no announcement, only an outcome
            batch.current = (pending > 0) ? { started: Date.now() } : null;
            return;
        }
        if ((pending > 0) && !batch.current) {
            const waiting = items.filter(item => (item.state === 'queued') || (item.state === 'active'));
            batch.current = { started: Math.min(...waiting.map(item => item.timestamp)) };
            timer.current = setTimeout(() => {
                timer.current = null;
                const total = count(store.getState(), 'queued', 'active');
                if (total > 0) toast.info(`Uploading ${plural(total, "item", "items")}…`, { toastId: 'uploads-started' });
            }, BATCH_DELAY);
        } else if ((pending === 0) && batch.current) {
            const { started } = batch.current;
            batch.current = null;
            if (timer.current) clearTimeout(timer.current);
            timer.current = null;
            toast.dismiss('uploads-started');
            const succeeded = items.filter(item => (item.state === 'succeeded') && (item.timestamp >= started));
            const failed = items.filter(item => (item.state === 'failed') && (item.timestamp >= started));
            const skipped = items.filter(item => (item.state === 'skipped') && (item.timestamp >= started));
            if (succeeded.length === 1) {
                const name = succeeded[0].name;
                toast.success(`Uploaded “${name}”.`, { onClick: () => handlers.current.onLocate?.(name) });
            } else if (succeeded.length > 1) {
                toast.success(`Uploaded ${succeeded.length} items.`, { onClick: () => handlers.current.onShow?.() });
            }
            if (failed.length === 1) {
                const { name, url, error, status } = failed[0];
                const reason = error ?? status;
                toast.error(`Failed to upload “${name ?? url}”${reason ? `: ${reason}` : "."}`, { onClick: () => handlers.current.onShow?.() });
            } else if (failed.length > 1) {
                toast.error(`${failed.length} uploads failed.`, { onClick: () => handlers.current.onShow?.() });
            }
            if (skipped.length === 1) {
                toast.info(`“${skipped[0].name}” is already in the library.`, { onClick: () => handlers.current.onShow?.() });
            } else if (skipped.length > 1) {
                toast.info(`Skipped ${skipped.length} items already in the library.`, { onClick: () => handlers.current.onShow?.() });
            }
        }
    }, [pending, store]);

    useEffect(() => () => {
        if (timer.current) clearTimeout(timer.current);
    }, []);
}

function Row({ icon, state, title, detail, hint, status, progress, rate, eta, onDismiss }) {
    const value = (progress == null) ? null : Math.min(1, Math.max(0, progress));
    const estimate = [(rate != null) ? formatRate(rate) : null, (eta != null) ? formatEta(eta) : null].filter(Boolean).join(" · ");
    return (
        <li className={cx("activity-row", state)}>
            <i className={cx("kind bi", STATES[state]?.icon ?? icon)} title={STATES[state]?.label} />
            <div className="content">
                <div className="title" title={title}>{title}</div>
                {
                    detail ? <div className="detail" title={hint ?? detail}>{detail}</div> : <></>
                }
                {
                    (state === 'active') ?
                    <div className="status">
                        {
                            status ? <span className="label">{status}</span> : <></>
                        }
                        <ProgressBar className={cx({ indeterminate: value == null })} min={0.0} now={value ?? 1.0} max={1.0} animated={false} />
                        {
                            (value != null) ? <span className="percentage">{`${Math.round(value * 100)}%`}</span> : <></>
                        }
                    </div>
                    : <></>
                }
                {
                    ((state === 'active') && estimate) ? <div className="estimate">{estimate}</div> : <></>
                }
            </div>
            {
                onDismiss ?
                <button type="button" className="dismiss" title="Dismiss" aria-label="Dismiss" onClick={onDismiss}><i className="bi bi-x-lg" /></button>
                : <></>
            }
        </li>
    );
}

/**
 * The contents of the panel, kept apart so that the progress is only followed while it's open.
 */
function Panel({ library, onShowUploads }) {
    const dispatch = useDispatch();
    const jobs = useSelector(selectActiveJobs);
    const finished = useSelector(selectFinishedJobs);
    const uploads = useSelector(selectActive);
    const progress = useSelector(selectProgress);
    const queued = useSelector((state) => count(state, 'queued'));
    const failed = useSelector((state) => count(state, 'failed'));
    const succeeded = useSelector((state) => count(state, 'succeeded'));
    const skipped = useSelector((state) => count(state, 'skipped'));
    const paused = useSelector((state) => state.ui.uploads.paused);

    const summary = [
        (queued > 0) ? `${queued} queued${paused ? " (paused)" : ""}` : null,
        (failed > 0) ? `${failed} failed` : null,
        (succeeded > 0) ? `${succeeded} uploaded` : null,
        (skipped > 0) ? `${skipped} skipped` : null,
    ].filter(Boolean);

    const empty = (jobs.length === 0) && (uploads.length === 0) && (finished.length === 0) && (summary.length === 0);

    return (
        <>
            <div className="activity-header">
                <span className="heading">Activity</span>
                {
                    (finished.length > 0) ?
                    <button type="button" className="clear" onClick={() => dispatch(clearJobs())}>Clear Finished</button>
                    : <></>
                }
            </div>
            {
                empty ?
                <div className="activity-empty">
                    <i className="bi bi-check2-circle" />
                    <span>Nothing is running right now.</span>
                </div>
                : <></>
            }
            <ul className="activity-list">
            {
                jobs.map(job => (
                    <Row key={job.id} icon={ICONS[job.kind] ?? 'bi-gear'} state="active" title={job.title} detail={job.detail ? pb.basename(job.detail) : null} hint={job.detail} progress={job.progress} rate={job.rate} eta={job.eta} onDismiss={() => dispatch(removeJob(job.id))} />
                ))
            }
            {
                uploads.map(upload => (
                    <Row key={upload.key} icon={ICONS.upload} state="active" title={upload.name ?? upload.url} detail={upload.path} status={(upload.status ?? "Starting").replace(/(\.\.\.|…)$/, '')} progress={progress[upload.key]?.value ?? null} />
                ))
            }
            {
                (summary.length > 0) ?
                <li className="activity-row uploads-summary">
                    <i className={cx("kind bi", ICONS.upload)} />
                    <div className="content">
                        <div className="title">Uploads</div>
                        <div className="detail">{summary.join(" · ")}</div>
                    </div>
                    {
                        library ?
                        <button type="button" className="show-uploads" onClick={onShowUploads}>Show</button>
                        : <></>
                    }
                </li>
                : <></>
            }
            {
                finished.map(job => (
                    <Row key={job.id} icon={ICONS[job.kind] ?? 'bi-gear'} state={job.state} title={job.title} detail={job.detail} onDismiss={() => dispatch(removeJob(job.id))} />
                ))
            }
            </ul>
        </>
    );
}

/**
 * The button of the app bar showing how much is going on, with the panel listing the running
 * and the finished jobs, i.e. the scans and the updates of the server, the deletions and the uploads.
 *
 * @param {object} props
 * @param {React.RefObject} props.library The library, which shows the Uploads dialog and the uploaded items.
 * @param {boolean} props.available Whether the library is currently displayed.
 */
export default function Activity({ library, available = true }) {
    const [open, setOpen] = useState(false);
    const jobs = useSelector((state) => selectActiveJobs(state).length);
    const pending = useSelector((state) => count(state, 'queued', 'active'));
    const failed = useSelector((state) => count(state, 'failed'));
    const running = jobs + pending;

    const onShowUploads = () => {
        setOpen(false);
        library?.current?.showUploads();
    };

    useUploadToasts(pending, onShowUploads, (name) => library?.current?.onUploadClick?.(name));

    return (
        <Dropdown className="activity-dropdown d-inline" autoClose="outside" show={open} onToggle={(value) => setOpen(value)} align="end">
            <OverlayTrigger placement="bottom" show={(!open) ? undefined : false} overlay={
                <Tooltip id="tooltip-activity">{(running > 0) ? `${plural(running, "job", "jobs")} running` : "Activity"}</Tooltip>
            }>
                <Dropdown.Toggle id="activity-toggle" className={cx("button position-relative border-0 shadow-none", { running: running > 0 })} variant="outline-secondary" aria-label="Activity">
                    <i className="icon bi bi-activity"></i>
                    {
                        (running > 0) ?
                        <Badge key={running} className="bottom-right" bg="primary" title="Running" pill>
                            {running}
                        </Badge>
                        : <></>
                    }
                    {
                        (failed > 0 && running === 0) ?
                        <Badge className="bottom-left" bg="danger" title="Failed Uploads" pill>
                            {failed}
                        </Badge>
                        : <></>
                    }
                </Dropdown.Toggle>
            </OverlayTrigger>
            <Dropdown.Menu className="activity-panel position-absolute" aria-label="Activity">
            {
                open ? <Panel library={available ? library : null} onShowUploads={onShowUploads} /> : <></>
            }
            </Dropdown.Menu>
        </Dropdown>
    );
}
