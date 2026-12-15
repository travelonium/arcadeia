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
import Tab from 'react-bootstrap/Tab';
import { shorten } from '../../utils';
import Tabs from 'react-bootstrap/Tabs';
import Modal from 'react-bootstrap/Modal';
import Button from 'react-bootstrap/Button';
import ListGroup from 'react-bootstrap/ListGroup';
import { isEqual } from 'lodash';
import { List } from 'react-window';
import ProgressBar from 'react-bootstrap/ProgressBar';
import { Container, Row, Col } from 'react-bootstrap';
import { useDispatch, useSelector } from 'react-redux';
import React, { useState, useMemo, useCallback, forwardRef, useImperativeHandle } from 'react';
import Form from 'react-bootstrap/Form';
import { switchUploadStateThunk, removeUploads, pauseUploads, updateUpload, setReupload } from '../../features/ui/slice';
import { selectAll, selectActive, selectQueued, selectSucceeded, selectFailed, selectSkipped, selectReupload, selectProgress } from '../../features/ui/selectors';

// the row heights fit up to two lines of name, the path and, for active uploads, the status row
const ITEM_HEIGHT = 90;
const ACTIVE_ITEM_HEIGHT = 120;
// and for failed ones, the reason they failed
const FAILED_ITEM_HEIGHT = 110;

/** Whether an upload can be started again: a URL, or a file this page still has, which it doesn't once it's been reloaded. */
function resendable(upload) {
    return !!upload.url || (upload.file instanceof File);
}

/** Whether an active upload can still be stopped, which it can't once it's being added to the library. */
function cancellable(upload) {
    return !upload.status?.startsWith("Processing");
}

const Upload = React.memo(({ upload, progress, style, onOpen, onRetry, onForce, onRemove, onCancel, onDismiss, ...aria }) => {
    // guard against out of range progress reports
    const value = Math.min(1, Math.max(0, progress?.value ?? 0));
    let icon = null;
    let color = null;
    switch (upload.state) {
        case 'queued':
            color = 'text-secondary';
            icon = 'bi bi-circle';
            break;
        case 'active':
            color = 'text-info';
            icon = 'bi bi-circle-fill';
            break;
        case 'succeeded':
            color = 'text-success';
            icon = 'bi-check-circle';
            break;
        case 'failed':
            color = 'text-danger';
            icon = 'bi-x-circle';
            break;
        case 'skipped':
            color = 'text-warning';
            icon = 'bi-files';
            break;

        default:
            break;
    }

    return (
        <ListGroup.Item key={upload.key} className="d-flex px-4" style={style} {...aria}>
            <Container className="d-flex flex-grow-1" fluid>
                <Row className="flex-grow-1 flex-nowrap align-items-center">
                    <Col className={cx("d-flex h4 mb-0 ps-0 align-items-center", color)} xs="auto">
                        <i className={cx("bi", icon)} title={upload?.error} />
                    </Col>
                    <Col className="d-flex align-items-center gx-0">
                        <Container fluid>
                            <Row>
                                <Col className="name gx-0" xs={12} title={upload.name ?? upload.url}>
                                {
                                    (upload.state === 'succeeded') ?
                                        <a href={pb.join(upload.path, upload.name)} className="text-decoration-none text-body" onClick={() => onOpen(upload.path, upload.name)}><strong>{shorten(upload.name ?? upload.url, 120)}</strong></a>
                                        : <strong>{shorten(upload.name ?? upload.url, 120)}</strong>
                                }
                                </Col>
                                <Col className="gx-0 small text-muted text-truncate" xs={12}>
                                {
                                    (upload.url) ?
                                        <a href={upload.url} className="text-truncate d-inline-block mw-100 align-bottom text-decoration-none" onClick={() => onOpen(null, null, upload.url)}>{shorten(upload.url, 60)}</a>
                                        : <></>
                                }
                                {
                                    (upload.state === 'skipped' && upload.existing) ?
                                        <span title={upload.existing.fullPath}>Already in the library as <a href={upload.existing.fullPath} className="text-decoration-none" onClick={() => onOpen(upload.existing.path, upload.existing.name)}>{shorten(upload.existing.fullPath, 60)}</a></span>
                                        : <></>
                                }
                                {
                                    (!upload.url && upload.path && upload.state !== 'skipped') ? upload.path : <></>
                                }
                                </Col>
                                {
                                    (upload.state === 'failed' && upload.error) ?
                                        <Col className="error gx-0 small text-danger text-truncate" xs={12} title={upload.error}>{upload.error}</Col>
                                        : <></>
                                }
                            </Row>
                            {
                                (upload.state === 'active') ?
                                    <Row className="status flex-nowrap align-items-center small">
                                        <Col className="gx-0 text-info text-nowrap text-uppercase" xs="auto">
                                            {/* the ellipsis of the toast titles is redundant next to the progress bar */}
                                            {(upload.status ?? "Starting").replace(/(\.\.\.|…)$/, '')}
                                        </Col>
                                        {
                                            (progress != null) ?
                                                <>
                                                    <Col className="px-2">
                                                        <ProgressBar variant="info" min={0.0} now={value} max={1.0} animated={false} />
                                                    </Col>
                                                    <Col className="percentage gx-0 text-muted text-end" xs="auto">
                                                        {`${Math.round(value * 100)}%`}
                                                    </Col>
                                                </>
                                                : <></>
                                        }
                                    </Row>
                                    : <></>
                            }
                        </Container>
                    </Col>
                    <Col className="d-flex align-items-center gx-0" xs="auto">
                        <Container className="justify-content-center pe-0" fluid>
                        {
                            // an upload can be stopped until it's being added to the library, which isn't stopped half-way
                            (upload.state === 'active' && onCancel && cancellable(upload)) ?
                            <Row className={cx("flex-grow-1", onDismiss ? "mb-2" : null)}>
                                <Col className="d-flex flex-grow-1 justify-content-center" xs="auto">
                                    <Button className="flex-grow-1" variant="outline-danger" size="sm" title={upload.url ? "Stop downloading it, on the server too" : "Stop uploading it"} onClick={() => onCancel(upload.key)}>Cancel</Button>
                                </Col>
                            </Row>
                            : <></>
                        }
                        {
                            // one nothing more is heard of, or that the server won't cancel, would otherwise stay for good
                            (upload.state === 'active' && onDismiss) ?
                            <Row className="flex-grow-1">
                                <Col className="d-flex flex-grow-1 justify-content-center" xs="auto">
                                    <Button className="flex-grow-1" variant="outline-secondary" size="sm" title={(upload.url || !cancellable(upload)) ? "Take it off the list, the server carries on with it" : "Stop uploading it and take it off the list"} onClick={() => onDismiss(upload.key)}>Remove</Button>
                                </Col>
                            </Row>
                            : <></>
                        }
                        {
                            (upload.url && upload.state === 'failed') ?
                            <Row className="flex-grow-1 mb-2">
                                <Col className="d-flex flex-grow-1 justify-content-center" xs="auto">
                                    <Button className="flex-grow-1" variant="outline-info" size="sm" onClick={() => onRetry(upload.key)}>Retry</Button>
                                </Col>
                            </Row>
                            : <></>
                        }
                        {
                            // the file itself is gone once the page has been reloaded, unlike a URL
                            (upload.state === 'skipped' && resendable(upload)) ?
                            <Row className="flex-grow-1 mb-2">
                                <Col className="d-flex flex-grow-1 justify-content-center" xs="auto">
                                    <Button className="flex-grow-1 text-nowrap" variant="outline-info" size="sm" title="Upload it even though its content is in the library already" onClick={() => onForce(upload.key)}>Upload Anyway</Button>
                                </Col>
                            </Row>
                            : <></>
                        }
                        {
                            (upload.state === 'queued' || upload.state === 'succeeded' || upload.state === 'failed' || upload.state === 'skipped') ?
                            <Row className="flex-grow-1">
                                <Col className="d-flex flex-grow-1 justify-content-center" xs="auto">
                                    <Button className="flex-grow-1" variant="outline-danger" size="sm" onClick={() => onRemove(upload.key)}>Remove</Button>
                                </Col>
                            </Row>
                            : <></>
                        }
                        </Container>
                    </Col>
                </Row>
            </Container>
        </ListGroup.Item>
    )
}, (previous, next) => {
    // the list hands a row a new style whenever anything it's given changes, be it the same as before,
    // which would have every row rendered again for the progress of one
    const keys = Object.keys(next);
    return (keys.length === Object.keys(previous).length) && keys.every((key) => (key === 'style') ? isEqual(previous.style, next.style) : (previous[key] === next[key]));
});

Upload.displayName = "Upload";

// defined once so that the list keeps its rows, and with them its scroll position, across updates
function UploadRow({ ariaAttributes, index, style, uploads, progress, onOpen, onRetry, onForce, onRemove, onCancel, onDismiss }) {
    const upload = uploads[index];
    return <Upload upload={upload} progress={progress[upload.key]} style={style} {...ariaAttributes} onOpen={onOpen} onRetry={onRetry} onForce={onForce} onRemove={onRemove} onCancel={onCancel} onDismiss={onDismiss} />;
}

// the row heights depend on the upload states, which the list works out again as the uploads change
function uploadRowHeight(index, { uploads }) {
    const upload = uploads[index];
    if (upload.state === 'active') return ACTIVE_ITEM_HEIGHT;
    if (upload.state === 'failed' && upload.error) return FAILED_ITEM_HEIGHT;
    return ITEM_HEIGHT;
}

function uploadRowKey(index, { uploads }) {
    return uploads[index].key;
}

// the list fills the group it's in, which what's in the list has no say in the height of
const LIST_STYLE = { position: 'absolute', inset: 0 };

const UploadListGroup = React.memo(({ uploads, clear, retry, cancel, onOpen, onRetry, onForce, onRemove, onCancel, onDismiss, onCancelAll }) => {
    const dispatch = useDispatch();
    // read the progress here rather than in the dialog so its updates only re-render the rows
    const progress = useSelector(selectProgress);

    const data = useMemo(() => ({ uploads, progress, onOpen, onRetry, onForce, onRemove, onCancel, onDismiss }), [uploads, progress, onOpen, onRetry, onForce, onRemove, onCancel, onDismiss]);

    if (uploads.length === 0) return <></>;
    else return (
        <>
            <ListGroup className="flex-grow-1 position-relative" variant="flush">
                <List
                    style={LIST_STYLE}
                    rowComponent={UploadRow}
                    rowProps={data}
                    rowCount={uploads.length}
                    rowKey={uploadRowKey}
                    rowHeight={uploadRowHeight}
                    overscanCount={2}
                />
            </ListGroup>
            <Container className="mt-2 px-4" fluid>
                <Row className="pt-1">
                {
                    (retry) ?
                    <Col className="d-flex align-items-center">
                        <Button variant="info" className="d-flex flex-grow-1 justify-content-center" disabled={!uploads.some(resendable)} onClick={() => {
                            uploads.filter(resendable).forEach(upload => onRetry(upload.key));
                        }}>Retry</Button>
                    </Col> : <></>
                }
                {
                    (cancel && onCancelAll) ?
                    <Col className="d-flex align-items-center">
                        <Button variant="danger" className="d-flex flex-grow-1 justify-content-center" title="Stop all of them that are not being added to the library already, the downloads on the server too" disabled={!uploads.some(cancellable)} onClick={() => onCancelAll()}>Cancel All</Button>
                    </Col> : <></>
                }
                {
                    (clear) ?
                    <Col className="d-flex align-items-center">
                        <Button variant="danger" className="d-flex flex-grow-1 justify-content-center" onClick={() => {
                            clear.forEach(state => {
                                dispatch(removeUploads({ state: state }))
                            });
                        }}>Clear</Button>
                    </Col> : <></>
                }
                </Row>
            </Container>
        </>
    );
});

UploadListGroup.displayName = "UploadListGroup";

// the tabs of the dialog by the state of their uploads, each with what can be done to all of them
const TABS = [
    { key: 'all', title: "All", clear: ["queued", "succeeded", "failed", "skipped"] },
    { key: 'queued', title: "Queued", icon: "bi-circle text-secondary", clear: ["queued"] },
    { key: 'active', title: "Active", icon: "bi-circle-fill text-info", cancel: true },
    { key: 'succeeded', title: "Succeeded", icon: "bi-check-circle text-success", clear: ["succeeded"] },
    { key: 'failed', title: "Failed", icon: "bi-check-circle text-danger", clear: ["failed"], retry: true },
    { key: 'skipped', title: "Skipped", icon: "bi-files text-warning", clear: ["skipped"] },
];

const Uploads = forwardRef((props, ref) => {
    const dispatch = useDispatch();

    const [state, setState] = useState(false);
    const [tab, setTab] = useState('all');

    const all = useSelector(selectAll);
    const active = useSelector(selectActive);
    const queued = useSelector(selectQueued);
    const failed = useSelector(selectFailed);
    const succeeded = useSelector(selectSucceeded);
    const skipped = useSelector(selectSkipped);
    const reupload = useSelector(selectReupload);
    const paused = useSelector((state) => state.ui.uploads.paused);

    useImperativeHandle(ref, () => ({
        show() {
            setState(true);
        },
        get open() {
            return state;
        },
    }));

    function onShow() {
        props.onShow?.();
    }

    function onHide() {
        setState(false);
        props.onHide?.();
    }

    const onUpload = props.onUpload;
    const onOpenItem = props.onOpen;

    const onRetry = useCallback((key) => {
        dispatch(switchUploadStateThunk(key, 'queued')).then(() => {
            onUpload?.();
        });
    }, [dispatch, onUpload]);

    const onForce = useCallback((key) => {
        dispatch(updateUpload({ key: key, value: { force: true } }));
        dispatch(switchUploadStateThunk(key, 'queued')).then(() => {
            onUpload?.();
        });
    }, [dispatch, onUpload]);

    const onRemove = useCallback((key) => {
        dispatch(removeUploads({ key: key }));
    }, [dispatch]);

    function onPause() {
        dispatch(pauseUploads(!paused));
        // pick up where the queue left off
        if (paused) onUpload?.();
    }

    const onOpen = useCallback((path, name, url) => {
        if (path && name) {
            onOpenItem?.(pb.join(path, name));
        } else if (path) {
            onOpenItem?.(path);
        } else if (url) {
            onOpenItem?.(url);
        }
    }, [onOpenItem]);

    const onCancel = props.onCancel;
    const onCancelAll = props.onCancelAll;
    const onDismiss = props.onDismiss;

    const lists = { all, queued, active, succeeded, failed, skipped };
    const handlers = { onOpen, onRetry, onForce, onRemove, onCancel, onDismiss, onCancelAll };

    return (
        <Modal className="uploads" show={state} onShow={onShow} onHide={onHide} backdrop={true} animation={props.animation ?? true} size={"lg"} aria-labelledby="contained-modal-title-vcenter" centered>
            <Modal.Header className="flex-row align-items-center me-3" closeButton>
                <Modal.Title className="ms-2 flex-grow-1" id="contained-modal-title-vcenter">
                    Uploads
                </Modal.Title>
                <Form.Check id="uploads-reupload" className="me-3 small text-nowrap" type="switch" label="Reupload what's already in the library" title="Upload the files whose content is in the library already, whatever their name or folder, and the URLs of pages a file was downloaded from already, rather than leave them out" checked={reupload} onChange={(event) => dispatch(setReupload(event.target.checked))} />
                {
                    (queued.length > 0) ?
                    <Button className="me-3" variant={paused ? "outline-info" : "outline-secondary"} size="sm" onClick={onPause} title={paused ? "Resume starting queued uploads" : "Stop starting queued uploads, the active ones will finish"}>
                        <i className={cx("bi pe-1", paused ? "bi-play-fill" : "bi-pause-fill")} />{paused ? "Resume" : "Pause"}
                    </Button>
                    : <></>
                }
            </Modal.Header>
            <Modal.Body className="d-flex flex-column p-0">
                <Tabs id="uploads-tabs" className="flex-row mb-2 px-2 pt-2" activeKey={tab} onSelect={(tab) => setTab(tab)} variant="tabs" navbar justify>
                {
                    TABS.map(({ key, title, icon, ...actions }) => (
                        <Tab key={key} id={`tab-${key}`} className="flex-column flex-grow-1" eventKey={key} title={
                            <>
                                <p className="mb-1 text-nowrap">{icon ? <i className={cx("bi pe-2", icon)}/> : null}{title}</p>
                                <span>{`(${lists[key].length})`}</span>
                            </>
                        }>
                            <UploadListGroup uploads={lists[key]} {...actions} {...handlers} />
                        </Tab>
                    ))
                }
                </Tabs>
            </Modal.Body>
        </Modal>
    );
});

Uploads.displayName = "Uploads";

export default Uploads;
