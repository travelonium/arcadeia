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
import AccessDialog from '../AccessDialog';
import { nameOf } from '../../features/auth/slice';
import { readRestrictions } from '../../features/restrictions/slice';
import { toast } from 'react-toastify';
import { useDispatch, useSelector } from 'react-redux';
import { useEffect, useState } from 'react';
import { Badge, Button, Card, Col, Container, Row, Spinner } from 'react-bootstrap';

// what a path is called: the last of its names
const named = (path) => path.split("/").filter(Boolean).pop() ?? path;

/**
 * The files and the folders that are hidden from users, each with whom it's hidden from, where
 * they're changed and shown to everyone again.
 */
export default function Permissions() {
    const dispatch = useDispatch();
    const { list, ready } = useSelector((state) => state.restrictions);

    const [users, setUsers] = useState([]);
    const [editing, setEditing] = useState(null);
    const [busy, setBusy] = useState(false);

    useEffect(() => {
        dispatch(readRestrictions());
        // who the ids are of
        fetch("/api/users", { headers: { accept: "application/json" } })
            .then((response) => response.ok ? response.json() : [])
            .then((users) => setUsers(Array.isArray(users) ? users : []))
            .catch(() => setUsers([]));
    }, [dispatch]);

    const onRemove = async (rule) => {
        if (busy) return;
        setBusy(true);
        try {
            const response = await fetch("/api/restrictions/item?path=" + encodeURIComponent(rule.path), { method: "DELETE" });
            if (!response.ok) throw new Error(response.statusText || "The request failed.");
            toast.success(`${named(rule.path)} is hidden from nobody.`);
        } catch (error) {
            toast.error(error.message);
        } finally {
            setBusy(false);
            dispatch(readRestrictions());
        }
    };

    return (
        <Container className="permissions">
            <Row className="align-items-center mb-2">
                <Col className="my-1">
                    <h2>Permissions</h2>
                </Col>
            </Row>
            <SettingsHelp section="permissions" />
            <Row>
                <Col>
                    <Container>
                        {!ready ? <div className="text-center py-4"><Spinner animation="border" size="sm" role="status" /></div> : <></>}
                        {(ready && (list.length === 0)) ? <p className="text-muted">Nothing is hidden from anyone. Use the shield on a file or a folder in the library to hide it from users.</p> : <></>}
                        {list.map((rule) => (
                            <Row key={rule.path} className="align-items-center mb-3">
                                <Card className="px-0">
                                    <Card.Header className="pe-2">
                                        <Row className="align-items-center">
                                            <Col className="text-truncate">
                                                <i className="bi bi-shield-lock text-info pe-2"></i>
                                                <span className="text-break">{rule.path}</span>
                                                {!rule.exists ? <Badge bg="warning" text="dark" className="ms-2">Missing on disk</Badge> : <></>}
                                            </Col>
                                            <Col xs="auto">
                                                <Button className="shadow-none me-2" variant="outline-secondary" size="sm" disabled={busy || !rule.exists} onClick={() => setEditing({ name: named(rule.path), fullPath: rule.path })}>Edit</Button>
                                                <Button className="shadow-none" variant="outline-danger" size="sm" disabled={busy} onClick={() => onRemove(rule)}>Remove</Button>
                                            </Col>
                                        </Row>
                                    </Card.Header>
                                    <Card.Body>
                                        <Card.Text className="mb-0">
                                            <span className="text-muted me-2">Hidden from</span>
                                            {(rule.roles ?? []).includes("User") ? <Badge bg="secondary" className="me-2">All users</Badge> : <></>}
                                            {(rule.users ?? []).map((id) => <Badge key={id} bg="secondary" className="me-2">{nameOf(users.find((user) => user.id === id)) || "A user"}</Badge>)}
                                        </Card.Text>
                                    </Card.Body>
                                </Card>
                            </Row>
                        ))}
                    </Container>
                </Col>
            </Row>
            {/* made anew for what it's opened for, so nothing is left in it of the one before */}
            <AccessDialog key={editing?.fullPath ?? "none"} item={editing} show={editing !== null} onHide={() => setEditing(null)} />
        </Container>
    );
}
