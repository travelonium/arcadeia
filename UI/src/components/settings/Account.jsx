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
import { useState } from 'react';
import { toast } from 'react-toastify';
import { useDispatch, useSelector } from 'react-redux';
import { Button, Card, Col, Container, Row } from 'react-bootstrap';
import { PasswordDialog } from '../toolbar/UserDropdown';
import { selectUser, signOut } from '../../features/auth/slice';

export default function Account() {
    const dispatch = useDispatch();
    const user = useSelector(selectUser);
    const library = useSelector((state) => state.settings.current?.Library);
    const scanning = useSelector((state) => state.settings.current?.Scanner?.Scanning);
    const readOnly = useSelector((state) => state.settings.current?.Security?.Library?.ReadOnly);
    const [changing, setChanging] = useState(false);
    const [starting, setStarting] = useState(false);

    if (!user) return <></>;

    const folders = (library?.Folders ?? []).filter((folder) => folder !== library?.Home);

    const onSignOut = async () => {
        const result = await dispatch(signOut());
        if (result.error) toast.error(result.payload ?? "Signing out failed.");
    };

    const onScan = async () => {
        setStarting(true);
        try {
            const response = await fetch("/api/settings/scanner/scan", { method: "POST", headers: { accept: "application/json" } });
            if (!response.ok) {
                let error = null;
                try { error = await response.json(); } catch { /* an answer with nothing in it */ }
                throw new Error(error?.message ?? error?.detail ?? error?.title ?? response.statusText);
            }
            toast.info("Scan queued.");
        } catch (error) {
            toast.error(error.message);
        } finally {
            setStarting(false);
        }
    };

    return (
        <Container className="account">
            <Row className="align-items-center mb-2">
                <Col className="my-1">
                    <h2>Account</h2>
                </Col>
            </Row>
            <SettingsHelp section="account" />
            <Row>
                <Col>
                    <Container>
                        <Row className="align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>{user.username}</b><span className="text-muted ms-2">{user.role}</span></Col>
                                        <Col xs="auto">
                                            <Button className="shadow-none me-2" variant="outline-info" size="sm" onClick={() => setChanging(true)}>Change Password</Button>
                                            <Button className="shadow-none" variant="outline-secondary" size="sm" onClick={onSignOut}>Sign Out</Button>
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Changing your password signs you out everywhere else.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>
                        <Row className="align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Your Library</b></Col>
                                        <Col xs="auto">
                                            <Button className="shadow-none" variant="outline-info" size="sm" disabled={starting || scanning || readOnly} onClick={onScan}>
                                                {starting ? 'Starting…' : 'Scan Now'}
                                            </Button>
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body>
                                    {library?.Home ? <Card.Text className="mb-1"><i className="bi bi-house text-info pe-2"></i><span className="text-break">{library.Home}</span></Card.Text> : <></>}
                                    {folders.map((folder) => (
                                        <Card.Text key={folder} className="mb-1"><i className="bi bi-folder text-info pe-2"></i><span className="text-break">{folder}</span></Card.Text>
                                    ))}
                                    <Card.Text className="d-flex align-items-center mt-3">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        {library?.Restricted
                                            ? "Your library is yours alone. You can upload to, rename and delete what's in your home folder; the other folders are assigned by an admin and are read-only to you."
                                            : "Your library is yours alone: your favorites, views and history aren't shared with the other users."}
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>
                    </Container>
                </Col>
            </Row>
            <PasswordDialog show={changing} onHide={() => setChanging(false)} />
        </Container>
    );
}
