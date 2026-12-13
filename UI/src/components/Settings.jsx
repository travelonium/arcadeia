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

import { toast } from 'react-toastify';
import About from './settings/About';
import Users from './settings/Users';
import Permissions from './settings/Permissions';
import Account from './settings/Account';
import Mounts from './settings/Mounts';
import Logging from './settings/Logging';
import Scanner from './settings/Scanner';
import Interface from './settings/Interface';
import { Nav, Tab } from 'react-bootstrap';
import Transcoding from './settings/Transcoding';
import Transcription from './settings/Transcription';
import { Container, Row, Col } from 'react-bootstrap';
import { useDispatch, useSelector } from 'react-redux';
import { useLocation, useNavigate } from 'react-router';
import { readSettings } from '../features/settings/slice';
import { selectIsAdmin, selectUser } from '../features/auth/slice';
import React, { useState, useEffect, useCallback } from 'react';

export default function Settings() {
    const location = useLocation();
    const navigate = useNavigate();
    const dispatch = useDispatch();

    const getActiveKey = useCallback(() => location.pathname.match(/^\/settings\/(\w+)$/)?.[1], [location.pathname]);

    const { error } = useSelector((state) => state.settings);
    const settings = useSelector((state) => state.settings.current);

    // the settings of the server are an admin's alone, which everyone is on a public instance.
    // The rest are left with what's kept in the browser, their account and what the instance is
    const admin = useSelector(selectIsAdmin);
    const user = useSelector(selectUser);
    const tabs = [
        admin && ["scanner", "bi-binoculars", "Media Scanner", Scanner],
        admin && ["mounts", "bi-hdd-network", "Network Mounts", Mounts],
        admin && ["transcoding", "bi-arrow-repeat", "Transcoding", Transcoding],
        admin && ["transcription", "bi-mic", "Transcription", Transcription],
        ["interface", "bi-window", "Interface", Interface],
        admin && ["logging", "bi-file-earmark-text", "Logging", Logging],
        admin && user && ["users", "bi-people", "Users", Users],
        admin && user && ["permissions", "bi-shield-lock", "Permissions", Permissions],
        user && ["account", "bi-person-circle", "Account", Account],
        ["about", "bi-info-circle", "About", About],
    ].filter(Boolean);
    const first = tabs[0][0];
    const known = tabs.some(([key]) => key === getActiveKey());

    const [activeKey, setActiveKey] = useState(getActiveKey);

    // handle redirection on mount
    useEffect(() => {
        // to the first of the tabs there are for whoever it is, as is one who asks for a tab that isn't theirs
        if ((location.pathname === '/settings') || !known) {
            navigate(encodeURI(`/settings/${first}` + location.search), {replace: true});
        }
    }, [location.pathname, location.search, navigate, first, known]);

    // update the active key when the route changes
    useEffect(() => {
        const newActiveKey = getActiveKey();
        if (newActiveKey !== activeKey) {
            setActiveKey(newActiveKey);
        }
    }, [getActiveKey, activeKey]);

    // read the settings once on mount
    useEffect(() => {
        dispatch(readSettings());
    }, [dispatch]);

    useEffect(() => {
        if (!error) return;
        console.error(error);
        toast.error(error);
    }, [error]);

    // handle tab selection
    function onSelect(key) {
        setActiveKey(key);
        const url = encodeURI(`/settings/${key}` + location.search);
        navigate(url);
    };

    return (

        <Container className="settings d-flex flex-grow-1 overflow-auto" fluid>
            <Container className="wrapper d-flex flex-grow-1">
                <Tab.Container activeKey={activeKey} onSelect={onSelect}>
                    <Row className="flex-md-grow-1">
                        <Col className="sidebar mb-3" sm={3}>
                            <Container className="title mb-4" fluid>
                                <h1>Settings</h1>
                            </Container>
                            <Nav variant="pills" className="flex-column">
                                {tabs.map(([key, icon, title]) => (
                                    <Nav.Item key={key}>
                                        <Nav.Link eventKey={key}><i className={`bi ${icon} me-3`}></i>{title}</Nav.Link>
                                    </Nav.Item>
                                ))}
                            </Nav>
                        </Col>
                        <Col className="content" sm={9}>
                            <Tab.Content>
                                {tabs.map(([key, , , Pane]) => (
                                    <Tab.Pane key={key} eventKey={key}>
                                        {activeKey === key && <Pane />}
                                    </Tab.Pane>
                                ))}
                            </Tab.Content>
                        </Col>
                    </Row>
                </Tab.Container>
            </Container>
        </Container>
    );
};
