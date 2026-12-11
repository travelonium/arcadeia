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

import SettingsHelp from './SettingsHelp';
import Form from 'react-bootstrap/Form';
import Card from 'react-bootstrap/Card';
import Badge from 'react-bootstrap/Badge';
import Button from 'react-bootstrap/Button';
import { toast } from 'react-toastify';
import { useState, useEffect } from 'react';
import { Container, Row, Col } from 'react-bootstrap';
import { useDispatch, useSelector } from 'react-redux';
import ToggleButton from 'react-bootstrap/ToggleButton';
import { readSettings, writeSettings } from '../../features/settings/slice';
import ToggleButtonGroup from 'react-bootstrap/ToggleButtonGroup';

export default function Scanner() {
    const dispatch = useDispatch();

    const settings = useSelector((state) => state.settings.current);
    const readOnly = useSelector((state) => state.settings.current?.Security?.Settings?.ReadOnly);
    const libraryReadOnly = useSelector((state) => state.settings.current?.Security?.Library?.ReadOnly);
    const scanning = useSelector((state) => state.settings.current?.Scanner?.Scanning);
    const updating = useSelector((state) => state.settings.current?.Scanner?.Updating);
    const cleaning = useSelector((state) => state.settings.current?.Scanner?.Cleaning);

    const [startupScan, setStartupScan] = useState(null);
    const [startupUpdate, setStartupUpdate] = useState(null);
    const [startupCleanup, setStartupCleanup] = useState(null);
    const [forceGenerateMissingThumbnails, setForceGenerateMissingThumbnails] = useState(null);
    const [forceDetectMissingSubtitles, setForceDetectMissingSubtitles] = useState(null);
    const [forceGenerateMissingFingerprints, setForceGenerateMissingFingerprints] = useState(null);
    const [forceReadMissingLocations, setForceReadMissingLocations] = useState(null);
    const [periodicScanIntervalMilliseconds, setPeriodicScanIntervalMilliseconds] = useState(null);
    const [parallelScannerTasks, setParallelScannerTasks] = useState(null);
    const [starting, setStarting] = useState(null);

    useEffect(() => {
        setStartupScan(settings?.Scanner?.StartupScan);
        setStartupUpdate(settings?.Scanner?.StartupUpdate);
        setStartupCleanup(settings?.Scanner?.StartupCleanup);
        setForceGenerateMissingThumbnails(settings?.Scanner?.ForceGenerateMissingThumbnails);
        setForceDetectMissingSubtitles(settings?.Scanner?.ForceDetectMissingSubtitles);
        setForceGenerateMissingFingerprints(settings?.Scanner?.ForceGenerateMissingFingerprints);
        setForceReadMissingLocations(settings?.Scanner?.ForceReadMissingLocations);
        setPeriodicScanIntervalMilliseconds(settings?.Scanner?.PeriodicScanIntervalMilliseconds);
        setParallelScannerTasks(settings?.Scanner?.ParallelScannerTasks);
    }, [settings]);

    // Poll for the scanning/updating/cleaning status so the "Start Now" buttons
    // reflect a task that's already running (e.g. started from another tab, or
    // still going from before this page was loaded) and re-enable once it ends.
    useEffect(() => {
        const interval = setInterval(() => dispatch(readSettings()), 3000);
        return () => clearInterval(interval);
    }, [dispatch]);

    async function start(action, label) {
        setStarting(action);
        try {
            const response = await fetch(`/api/settings/scanner/${action}`, {
                method: "POST",
                headers: {
                    accept: "application/json",
                },
            });
            if (!response.ok) {
                const error = await response.json();
                throw new Error(error.message ?? error.detail ?? error.title ?? response.statusText);
            }
            toast.info(`${label} queued.`);
        } catch (error) {
            toast.error(error.message);
        } finally {
            setStarting(null);
        }
    }

    function onChange(setting, value) {
        switch (setting) {
            case 'StartupScan':
                setStartupScan(value);
                dispatch(writeSettings({ Scanner: { StartupScan: value } }));
                break;

            case 'StartupUpdate':
                setStartupUpdate(value);
                dispatch(writeSettings({ Scanner: { StartupUpdate: value } }));
                break;

            case 'StartupCleanup':
                setStartupCleanup(value);
                dispatch(writeSettings({ Scanner: { StartupCleanup: value } }));
                break;

            case 'ForceGenerateMissingThumbnails':
                setForceGenerateMissingThumbnails(value);
                dispatch(writeSettings({ Scanner: { ForceGenerateMissingThumbnails: value } }));
                break;

            case 'ForceDetectMissingSubtitles':
                setForceDetectMissingSubtitles(value);
                dispatch(writeSettings({ Scanner: { ForceDetectMissingSubtitles: value } }));
                break;

            case 'ForceGenerateMissingFingerprints':
                setForceGenerateMissingFingerprints(value);
                dispatch(writeSettings({ Scanner: { ForceGenerateMissingFingerprints: value } }));
                break;
            case 'ForceReadMissingLocations':
                setForceReadMissingLocations(value);
                dispatch(writeSettings({ Scanner: { ForceReadMissingLocations: value } }));
                break;

            case 'PeriodicScanIntervalMilliseconds':
                setPeriodicScanIntervalMilliseconds(value * 60 * 60 * 1000);
                dispatch(writeSettings({ Scanner: { PeriodicScanIntervalMilliseconds: value * 60 * 60 * 1000 } }));
                break;

            case 'ParallelScannerTasks':
                setParallelScannerTasks(value);
                dispatch(writeSettings({ Scanner: { ParallelScannerTasks: value } }));
                break;

            default:
                console.error(`${setting} is not implemented!`);
                break;
        }
    }

    return (
        <Container>
            <Row className="align-items-center mb-2">
                <Col className="my-1">
                    <h2>Media Scanner</h2>
                </Col>
            </Row>
            <SettingsHelp section="scanner" />
            <Row>
                <Col>
                    <Container>
                        <Row className="startup-scan align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Startup Scan</b></Col>
                                        <Col xs="auto">
                                            <Button className="shadow-none me-2" variant="outline-info" size="sm"
                                                disabled={starting != null || libraryReadOnly || scanning}
                                                onClick={() => start('scan', 'Scan')}>
                                                {scanning ? 'Running…' : starting === 'scan' ? 'Starting…' : 'Start Now'}
                                            </Button>
                                            <ToggleButtonGroup name="startup-scan" value={startupScan ? 1 : 0} onChange={(value) => onChange('StartupScan', value > 0)}>
                                                <ToggleButton type="radio" size="sm" id="startup-scan-off" variant="outline-secondary" name="radio" disabled={startupScan == null || readOnly} value={0}>OFF</ToggleButton>
                                                <ToggleButton type="radio" size="sm" id="startup-scan-on" variant="outline-info" name="radio" disabled={startupScan == null || readOnly} value={1}>ON</ToggleButton>
                                            </ToggleButtonGroup>
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Find new and modified media in configured folders when the scanner starts. Default: ON. Start Now queues a scan immediately.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="startup-update align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Startup Update</b></Col>
                                        <Col xs="auto">
                                            <Button className="shadow-none me-2" variant="outline-info" size="sm"
                                                disabled={starting != null || libraryReadOnly || updating}
                                                onClick={() => start('update', 'Update')}>
                                                {updating ? 'Running…' : starting === 'update' ? 'Starting…' : 'Start Now'}
                                            </Button>
                                            <ToggleButtonGroup name="startup-update" value={startupUpdate ? 1 : 0} onChange={(value) => onChange('StartupUpdate', value > 0)}>
                                                <ToggleButton type="radio" size="sm" id="startup-update-off" variant="outline-secondary" name="radio" value={0} disabled={startupScan == null || readOnly}>OFF</ToggleButton>
                                                <ToggleButton type="radio" size="sm" id="startup-update-on" variant="outline-info" name="radio" value={1} disabled={startupScan == null || readOnly}>ON</ToggleButton>
                                            </ToggleButtonGroup>
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Revisit indexed media and remove entries for deleted files when the scanner starts. Default: ON. Start Now queues an update without deleting original files.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="startup-cleanup align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Startup Cleanup</b></Col>
                                        <Col xs="auto">
                                            <Button className="shadow-none me-2" variant="outline-info" size="sm"
                                                disabled={starting != null || libraryReadOnly || cleaning}
                                                onClick={() => start('cleanup', 'Cleanup')}>
                                                {cleaning ? 'Running…' : starting === 'cleanup' ? 'Starting…' : 'Start Now'}
                                            </Button>
                                            <ToggleButtonGroup name="startup-cleanup" value={startupCleanup ? 1 : 0} onChange={(value) => onChange('StartupCleanup', value > 0)}>
                                                <ToggleButton type="radio" size="sm" id="startup-cleanup-off" variant="outline-secondary" name="radio" value={0} disabled={startupScan == null || readOnly}>OFF</ToggleButton>
                                                <ToggleButton type="radio" size="sm" id="startup-cleanup-on" variant="outline-info" name="radio" value={1} disabled={startupScan == null || readOnly}>ON</ToggleButton>
                                            </ToggleButtonGroup>
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Remove thumbnail records with no matching media entry in the search index. Default: OFF. Original files are kept; existing previews are not rebuilt.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="force-generate-missing-thumbnails align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Force Generate Missing Thumbnails</b></Col>
                                        <Col xs="auto">
                                            <ToggleButtonGroup name="force-generate-missing-thumbnails" value={forceGenerateMissingThumbnails ? 1 : 0} onChange={(value) => onChange('ForceGenerateMissingThumbnails', value > 0)}>
                                                <ToggleButton type="radio" size="sm" id="force-generate-missing-thumbnails-off" variant="outline-secondary" name="radio" disabled={forceGenerateMissingThumbnails == null  || readOnly} value={0}>OFF</ToggleButton>
                                                <ToggleButton type="radio" size="sm" id="force-generate-missing-thumbnails-on" variant="outline-info" name="radio" disabled={forceGenerateMissingThumbnails == null || readOnly} value={1}>ON</ToggleButton>
                                            </ToggleButtonGroup>
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Fill missing thumbnail slots when media is processed. Default: OFF. This does not replace existing previews after changing their size or crop.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="force-detect-missing-subtitles align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Force Detect Missing Subtitles</b></Col>
                                        <Col xs="auto">
                                            <ToggleButtonGroup name="force-detect-missing-subtitles" value={forceDetectMissingSubtitles ? 1 : 0} onChange={(value) => onChange('ForceDetectMissingSubtitles', value > 0)}>
                                                <ToggleButton type="radio" size="sm" id="force-detect-missing-subtitles-off" variant="outline-secondary" name="radio" disabled={forceDetectMissingSubtitles == null  || readOnly} value={0}>OFF</ToggleButton>
                                                <ToggleButton type="radio" size="sm" id="force-detect-missing-subtitles-on" variant="outline-info" name="radio" disabled={forceDetectMissingSubtitles == null || readOnly} value={1}>ON</ToggleButton>
                                            </ToggleButtonGroup>
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Check older indexed videos for embedded text subtitles during scan or update. Default: OFF. Already checked videos are skipped; image-based subtitles are unsupported.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="force-generate-missing-fingerprints align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Force Generate Missing Fingerprints</b></Col>
                                        <Col xs="auto">
                                            <ToggleButtonGroup name="force-generate-missing-fingerprints" value={forceGenerateMissingFingerprints ? 1 : 0} onChange={(value) => onChange('ForceGenerateMissingFingerprints', value > 0)}>
                                                <ToggleButton type="radio" size="sm" id="force-generate-missing-fingerprints-off" variant="outline-secondary" name="radio" disabled={forceGenerateMissingFingerprints == null  || readOnly} value={0}>OFF</ToggleButton>
                                                <ToggleButton type="radio" size="sm" id="force-generate-missing-fingerprints-on" variant="outline-info" name="radio" disabled={forceGenerateMissingFingerprints == null || readOnly} value={1}>ON</ToggleButton>
                                            </ToggleButtonGroup>
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Give older indexed photos and videos a fingerprint during scan or update to find the ones that look alike, and measure how sharp the photos are to tell the blurred ones. Default: OFF. The photos are read for it and the videos go by their thumbnails. Those that have them are skipped; new and changed files are always given them.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="force-read-missing-locations align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Force Read Missing Locations</b></Col>
                                        <Col xs="auto">
                                            <ToggleButtonGroup name="force-read-missing-locations" value={forceReadMissingLocations ? 1 : 0} onChange={(value) => onChange('ForceReadMissingLocations', value > 0)}>
                                                <ToggleButton type="radio" size="sm" id="force-read-missing-locations-off" variant="outline-secondary" name="radio" disabled={forceReadMissingLocations == null  || readOnly} value={0}>OFF</ToggleButton>
                                                <ToggleButton type="radio" size="sm" id="force-read-missing-locations-on" variant="outline-info" name="radio" disabled={forceReadMissingLocations == null || readOnly} value={1}>ON</ToggleButton>
                                            </ToggleButtonGroup>
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Read where older indexed photos and videos were taken during scan or update, and name the city, the region and the country to find them by. Default: OFF. Those that have been read for it are skipped; new and changed files are always read.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="periodic-scan-interval align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Periodic Scan Interval</b></Col>
                                        <Col className="d-flex" xs="auto">
                                            <Badge bg={periodicScanIntervalMilliseconds > 0 ? "info" : "secondary"}>
                                                {
                                                    periodicScanIntervalMilliseconds > 0 ?
                                                        <>
                                                            <span className="periodic-scan-interval-value">{periodicScanIntervalMilliseconds != null ? Math.floor(periodicScanIntervalMilliseconds / (1000 * 60 * 60)) : 0}</span>
                                                            <span className="periodic-scan-interval-unit ms-1">{periodicScanIntervalMilliseconds > 60 * 60 * 1000 ? "HOURS" : "HOUR"}</span>
                                                        </> :
                                                        <span className="periodic-scan-interval-value">OFF</span>
                                                }
                                            </Badge>
                                        </Col>
                                        <Col className="d-flex mt-3 mt-sm-0" xs={12} sm="auto">
                                            <Form.Range min={0} max={168} step={1}
                                                name="periodic-scan-interval"
                                                disabled={periodicScanIntervalMilliseconds == null || readOnly}
                                                value={periodicScanIntervalMilliseconds != null ? Math.floor(periodicScanIntervalMilliseconds / (1000 * 60 * 60)) : 0}
                                                onChange={(event) => setPeriodicScanIntervalMilliseconds(event.target.value * 60 * 60 * 1000)}
                                                onMouseUp={(event) => onChange('PeriodicScanIntervalMilliseconds', event.target.value)}
                                                onTouchEnd={(event) => onChange('PeriodicScanIntervalMilliseconds', event.target.value)}
                                                onKeyUp={(event) => onChange('PeriodicScanIntervalMilliseconds', event.target.value)} />
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Hours between automatic scans. Default: 1 hour. OFF disables periodic scanning; startup and manual scans remain available.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                        <Row className="parallel-scanner-tasks align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Parallel Scanner Tasks</b></Col>
                                        <Col className="d-flex" xs="auto">
                                            <Badge bg="info">
                                                <span className="parallel-scanner-tasks-value" title="Parallel Tasks / CPU Cores">{parallelScannerTasks ?? 0} / {settings?.System?.ProcessorCount}</span>
                                            </Badge>
                                        </Col>
                                        <Col className="d-flex mt-3 mt-sm-0" xs={12} sm="auto">
                                            <Form.Range min={1} max={settings?.System?.ProcessorCount} step={1}
                                                name="parallel-scanner-tasks"
                                                disabled={parallelScannerTasks == null || readOnly}
                                                value={parallelScannerTasks ?? 0}
                                                onChange={(event) => setParallelScannerTasks(event.target.value)}
                                                onMouseUp={(event) => onChange('ParallelScannerTasks', event.target.value)}
                                                onTouchEnd={(event) => onChange('ParallelScannerTasks', event.target.value)}
                                                onKeyUp={(event) => onChange('ParallelScannerTasks', event.target.value)} />
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Files processed concurrently during scanning and updating. Default: 4. More tasks use more CPU, memory and disk bandwidth.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>

                    </Container>
                </Col>
            </Row>
        </Container>
    );
};
