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
import { useState, useEffect } from 'react';
import Badge from 'react-bootstrap/Badge';
import { MAPS, MAP, mapProvider } from '../../maps';
import { SENSITIVITIES, SENSITIVITY } from '../../similar';
import { Container, Row, Col } from 'react-bootstrap';
import { useDispatch, useSelector } from 'react-redux';
import uiInitialState from '../../features/ui/initialState';
import { ToggleButton, ToggleButtonGroup } from 'react-bootstrap';
import { selectReupload, selectConflict, selectSimilarSensitivity, selectMap } from '../../features/ui/selectors';
import { setTheme, resetView, setSimilarSensitivity, setMap, setSimultaneousUploads, setReupload, setConflict, setHistoryItems } from '../../features/ui/slice';

/**
 * A setting of its own, with what it does below it.
 */
function Setting({ name, title, children, help }) {
    return (
        <Row className={name + " align-items-center mb-3"}>
            <Card className="px-0">
                <Card.Header className="pe-2">
                    <Row className="align-items-center">
                        <Col><b>{title}</b></Col>
                        <Col xs="auto">{children}</Col>
                    </Row>
                </Card.Header>
                <Card.Body>
                    <Card.Text className="d-flex align-items-center">
                        <i className="bi bi-question-circle text-info pe-2"></i>
                        {help}
                    </Card.Text>
                </Card.Body>
            </Card>
        </Row>
    );
}

/**
 * A whole number between two, kept as it's typed and saved once it's one of them.
 */
function NumberSetting({ label, value, min, max, onChange }) {
    const [text, setText] = useState(String(value));

    useEffect(() => setText(String(value)), [value]);

    function onInput(event) {
        setText(event.target.value);
        const number = Number(event.target.value);
        if (Number.isInteger(number) && (number >= min) && (number <= max)) onChange(number);
    }

    return (
        <Form.Control type="number" size="sm" style={{width: "6rem"}} min={min} max={max} step={1} aria-label={label} value={text}
            onChange={onInput} onBlur={() => setText(String(value))} />
    );
}

/**
 * The settings of the interface, which are kept in this browser rather than on the server, so
 * they're neither shared with other browsers nor locked by a read-only instance.
 */
export default function Interface() {
    const dispatch = useDispatch();

    const theme = useSelector((state) => state.ui.theme) ?? uiInitialState.theme;
    const view = useSelector((state) => state.ui.view?.default) ?? uiInitialState.view.default;
    const sensitivity = useSelector(selectSimilarSensitivity);
    const map = useSelector(selectMap);
    const history = useSelector((state) => state.ui.history?.items) ?? uiInitialState.history.items;
    const simultaneous = useSelector((state) => state.ui.uploads.simultaneous) ?? uiInitialState.uploads.simultaneous;
    const reupload = useSelector(selectReupload);
    const conflict = useSelector(selectConflict);

    return (
        <Container className="interface">
            <Row className="align-items-center mb-2">
                <Col className="my-1">
                    <h2>Interface</h2>
                </Col>
            </Row>
            <SettingsHelp section="interface" />
            <Row>
                <Col>
                    <Container>

                        <Setting name="theme" title="Theme" help="The colors of the interface. Default: Light. The button in the navigation bar switches it too.">
                            <ToggleButtonGroup name="interface-theme" value={theme} onChange={(value) => dispatch(setTheme(value))}>
                                <ToggleButton type="radio" size="sm" id="interface-theme-light" variant="outline-secondary" value="light">LIGHT</ToggleButton>
                                <ToggleButton type="radio" size="sm" id="interface-theme-dark" variant="outline-info" value="dark">DARK</ToggleButton>
                            </ToggleButtonGroup>
                        </Setting>

                        <Setting name="view" title="Default View" help="How the folders are shown unless one is set for a folder of its own from the toolbar. Default: Cards.">
                            <Form.Select size="sm" style={{width: "12rem"}} aria-label="Default View" value={view} onChange={(event) => dispatch(resetView({ value: event.target.value }))}>
                                <option value="card">Cards</option>
                                <option value="thumbnail">Thumbnails</option>
                            </Form.Select>
                        </Setting>

                        <Setting name="similar" title="Similarity" help={`How alike the photos and the videos have to look to be listed as similar, from 1, the strictest, to ${SENSITIVITIES.length}, the loosest. Default: ${SENSITIVITY}. A stricter level lists fewer, a looser one lists more.`}>
                            <div className="d-flex align-items-center">
                                <Badge bg="info" className="me-3">{sensitivity}</Badge>
                                <Form.Range style={{width: "12rem"}} min={1} max={SENSITIVITIES.length} step={1} aria-label="Similarity"
                                    value={sensitivity} onChange={(event) => dispatch(setSimilarSensitivity(Number(event.target.value)))} />
                            </div>
                        </Setting>

                        <Setting name="map" title="Map" help={`The map the location of a photo or a video is opened on from its details. Default: ${mapProvider(MAP).name}.`}>
                            <Form.Select size="sm" style={{width: "12rem"}} aria-label="Map" value={map} onChange={(event) => dispatch(setMap(event.target.value))}>
                                {MAPS.map(({ value, name }) => <option key={value} value={value}>{name}</option>)}
                            </Form.Select>
                        </Setting>

                        <Setting name="history" title="Search History" help={`How many of the past searches are kept to pick from. Default: ${uiInitialState.history.items}. None are kept at 0.`}>
                            <NumberSetting label="Search History" value={history} min={0} max={1000} onChange={(value) => dispatch(setHistoryItems(value))} />
                        </Setting>

                        <Setting name="simultaneous" title="Simultaneous Uploads" help={`How many files and URLs are uploaded at once. Default: ${uiInitialState.uploads.simultaneous}.`}>
                            <NumberSetting label="Simultaneous Uploads" value={simultaneous} min={1} max={16} onChange={(value) => dispatch(setSimultaneousUploads(value))} />
                        </Setting>

                        <Setting name="reupload" title="Reupload" help="Upload the files whose content is in the library already, and the URLs of pages a file was downloaded from already, rather than leave them out. Default: OFF. Upload Anyway in the Uploads dialog uploads a single one that was left out.">
                            <ToggleButtonGroup name="interface-reupload" value={reupload ? 1 : 0} onChange={(value) => dispatch(setReupload(value > 0))}>
                                <ToggleButton type="radio" size="sm" id="interface-reupload-off" variant="outline-secondary" value={0}>OFF</ToggleButton>
                                <ToggleButton type="radio" size="sm" id="interface-reupload-on" variant="outline-info" value={1}>ON</ToggleButton>
                            </ToggleButtonGroup>
                        </Setting>

                        <Setting name="conflict" title="Conflict" help="What's done with an upload of the name of a file already in its folder: saved to the name with a number added, such as name (1).mp4, or saved over the file there. Default: Rename.">
                            <Form.Select size="sm" style={{width: "12rem"}} aria-label="Conflict" value={conflict} onChange={(event) => dispatch(setConflict(event.target.value))}>
                                <option value="rename">Rename</option>
                                <option value="overwrite">Overwrite</option>
                            </Form.Select>
                        </Setting>

                    </Container>
                </Col>
            </Row>
        </Container>
    );
}
