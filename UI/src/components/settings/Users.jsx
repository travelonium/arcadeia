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

import Avatar from '../Avatar';
import SettingsHelp from './SettingsHelp';
import { nameOf } from '../../features/auth/slice';
import { toast } from 'react-toastify';
import { useSelector } from 'react-redux';
import { useCallback, useEffect, useState } from 'react';
import { Badge, Button, Card, Col, Container, Form, Modal, Row, Spinner } from 'react-bootstrap';

async function request(url, method = "GET", body = undefined) {
    const response = await fetch(url, {
        method,
        headers: {
            accept: "application/json",
            ...((body !== undefined) && { "Content-Type": "application/json" }),
        },
        ...((body !== undefined) && { body: JSON.stringify(body) }),
    });
    if (!response.ok) {
        let error = null;
        try { error = await response.json(); } catch { /* an answer with nothing in it */ }
        const failure = new Error(error?.message ?? error?.detail ?? error?.title ?? response.statusText ?? "The request failed.");
        failure.code = error?.code;
        failure.status = response.status;
        throw failure;
    }
    const text = await response.text();
    return text ? JSON.parse(text) : null;
}

// the folders of a user as they're typed, one on each line
const lines = (text) => text.split("\n").map((line) => line.trim()).filter((line) => line.length > 0);

// a folder as it's told from another, however it's written at its end
const plain = (folder) => (folder ?? "").replace(/\/+$/, "");

/**
 * The dialog a user is created or changed in. A user that's created is given a name, a password
 * and a role, and one that's there already a role, the folders they're assigned and whether
 * they're disabled.
 */
function UserDialog({ user, show, onHide, onSaved }) {
    const creating = !user;
    // as the user is when the dialog is opened: it's made anew for each of them, see below
    const [username, setUsername] = useState("");
    const [password, setPassword] = useState("");
    const [nickname, setNickname] = useState(user?.nickname ?? "");
    const [role, setRole] = useState(user?.role ?? "User");
    // the folders of the network mounts are ticked, and the rest of those of the user are typed
    const mounts = useSelector((state) => state.settings.current?.Mounts) ?? [];
    const mounted = mounts.map((mount) => plain(mount.Folder)).filter((folder) => folder.length > 0);
    const [ticked, setTicked] = useState((user?.folders ?? []).map(plain).filter((folder) => mounted.includes(folder)));
    const [folders, setFolders] = useState((user?.folders ?? []).filter((folder) => !mounted.includes(plain(folder))).join("\n"));
    const tick = (folder, value) => setTicked((ticked) => value ? [...ticked.filter((item) => item !== folder), folder] : ticked.filter((item) => item !== folder));
    const [disabled, setDisabled] = useState(user?.disabled ?? false);
    const [error, setError] = useState(null);
    const [busy, setBusy] = useState(false);
    // a home folder of that name already holds files; the admin confirms reusing it before it's handed over
    const [confirmReuseHome, setConfirmReuseHome] = useState(false);

    const incomplete = creating && (!username.trim() || password.length < 8);

    // the picture of a user is theirs to set, and an admin's to take away
    const onRemovePicture = async () => {
        setBusy(true);
        setError(null);
        try {
            const saved = await request(`/api/users/${user.id}/picture`, "DELETE");
            onSaved?.(saved, false);
            onHide?.();
        } catch (error) {
            setError(error.message);
            setBusy(false);
        }
    };

    const onSubmit = async (event, reuseExistingHome = false) => {
        event?.preventDefault();
        if (incomplete || busy) return;
        setBusy(true);
        setError(null);
        setConfirmReuseHome(false);
        try {
            const saved = creating
                ? await request("/api/users", "POST", { username: username.trim(), password, role, nickname: nickname.trim(), reuseExistingHome })
                : await request(`/api/users/${user.id}`, "PATCH", { role, disabled, folders: [...mounted.filter((folder) => ticked.includes(folder)), ...lines(folders)], nickname: nickname.trim() });
            onSaved?.(saved, creating);
            onHide?.();
        } catch (error) {
            // A home folder of that name already has files in it; let the admin confirm reusing it.
            if (creating && error.code === "home-folder-exists") setConfirmReuseHome(true);
            setError(error.message);
            setBusy(false);
        }
    };

    return (
        <Modal show={show} onHide={onHide} centered>
            <Form onSubmit={onSubmit} noValidate>
                <Modal.Header closeButton>
                    <Modal.Title>{creating ? "Add User" : `Edit ${nameOf(user)}`}</Modal.Title>
                </Modal.Header>
                <Modal.Body>
                    {creating ? <>
                        <Form.Group className="mb-3" controlId="user-username">
                            <Form.Label>Username</Form.Label>
                            <Form.Control autoComplete="off" autoFocus value={username} onChange={(event) => { setUsername(event.target.value); setConfirmReuseHome(false); }} disabled={busy} />
                            <Form.Text>Lowercase letters, digits, dots, dashes and underscores. It names the home folder of the user.</Form.Text>
                        </Form.Group>
                        <Form.Group className="mb-3" controlId="user-password">
                            <Form.Label>Password</Form.Label>
                            <Form.Control type="password" autoComplete="new-password" value={password} onChange={(event) => setPassword(event.target.value)} disabled={busy} />
                            <Form.Text>At least 8 characters.</Form.Text>
                        </Form.Group>
                    </> : <></>}
                    <Form.Group className="mb-3" controlId="user-nickname">
                        <Form.Label>Nickname</Form.Label>
                        <Form.Control autoComplete="off" maxLength={64} placeholder="Optional" value={nickname} onChange={(event) => setNickname(event.target.value)} disabled={busy} />
                        <Form.Text>What the user is called here instead of their username, which they still sign in with. They can change it themselves.</Form.Text>
                    </Form.Group>
                    <Form.Group className="mb-3" controlId="user-role">
                        <Form.Label>Role</Form.Label>
                        <Form.Select value={role} onChange={(event) => setRole(event.target.value)} disabled={busy}>
                            <option value="User">User</option>
                            <option value="Admin">Admin</option>
                        </Form.Select>
                        <Form.Text>An admin changes the settings, manages the users and may change anything in their library. A user changes only what&apos;s in their home folder.</Form.Text>
                    </Form.Group>
                    {!creating ? <>
                        {(mounts.length > 0) ? <Form.Group className="mb-3">
                            <Form.Label>Network mounts</Form.Label>
                            {mounts.map((mount) => {
                                const folder = plain(mount.Folder);
                                return (
                                    <Form.Check key={folder} type="checkbox" id={"user-mount-" + folder} checked={ticked.includes(folder)} onChange={(event) => tick(folder, event.target.checked)} disabled={busy}
                                        label={<>
                                            <span className="text-break">{folder}</span>
                                            <span className="text-muted ms-2 text-break">{mount.Device}</span>
                                            {(mount.Available === false) ? <span className="text-warning ms-2">unavailable</span> : <></>}
                                        </>} />
                                );
                            })}
                            <Form.Text>The mounts that are ticked appear in the library of the user{(role === "Admin") ? "" : " and are read-only to them"}.</Form.Text>
                        </Form.Group> : <></>}
                        <Form.Group className="mb-3" controlId="user-folders">
                            <Form.Label>{(mounts.length > 0) ? "Other folders" : "Additional folders"}</Form.Label>
                            <Form.Control as="textarea" rows={3} spellCheck={false} placeholder={(mounts.length > 0) ? "/Network/Shared/Films" : "/Network/Shared"} value={folders} onChange={(event) => setFolders(event.target.value)} disabled={busy} />
                            <Form.Text>The full path of each folder on its own line, such as one inside a mount. They appear in the library of the user alongside their home folder{(role === "Admin") ? "" : " and are read-only to them"}. A folder that&apos;s removed is taken out of their library and left on the disk.</Form.Text>
                        </Form.Group>
                        <Form.Check type="switch" id="user-disabled" label="Disabled" checked={disabled} onChange={(event) => setDisabled(event.target.checked)} disabled={busy || user.self} />
                        <Form.Text>A disabled user is signed out and can&apos;t sign in. Their library is kept.</Form.Text>
                        {user.picture ? <div className="d-flex align-items-center mt-3">
                            <Avatar user={user} size="2.5rem" className="me-3" />
                            <Button variant="outline-danger" size="sm" disabled={busy} onClick={onRemovePicture}>Remove Profile Picture</Button>
                        </div> : <></>}
                    </> : <></>}
                    {error ? <div className="alert alert-danger py-2 mt-3 mb-0" role="alert">{error}</div> : <></>}
                </Modal.Body>
                <Modal.Footer>
                    <Button variant="outline-secondary" onClick={onHide} disabled={busy}>Cancel</Button>
                    {confirmReuseHome
                        ? <Button variant="warning" disabled={busy} onClick={() => onSubmit(null, true)}>Reuse Existing Folder</Button>
                        : <Button variant="primary" type="submit" disabled={incomplete || busy}>{creating ? "Add User" : "Save"}</Button>}
                </Modal.Footer>
            </Form>
        </Modal>
    );
}

/** The dialog the password of another user is set in, which signs them out everywhere. */
function ResetDialog({ user, show, onHide }) {
    const [password, setPassword] = useState("");
    const [error, setError] = useState(null);
    const [busy, setBusy] = useState(false);

    const onSubmit = async (event) => {
        event.preventDefault();
        if (password.length < 8 || busy) return;
        setBusy(true);
        setError(null);
        try {
            await request(`/api/users/${user.id}/password`, "POST", { password });
            toast.success(`The password of ${nameOf(user)} has been reset.`);
            onHide?.();
        } catch (error) {
            setError(error.message);
            setBusy(false);
        }
    };

    return (
        <Modal show={show} onHide={onHide} centered>
            <Form onSubmit={onSubmit} noValidate>
                <Modal.Header closeButton>
                    <Modal.Title>Reset Password{user ? ` of ${nameOf(user)}` : ""}</Modal.Title>
                </Modal.Header>
                <Modal.Body>
                    <Form.Group controlId="reset-password">
                        <Form.Label>New password</Form.Label>
                        <Form.Control type="password" autoComplete="new-password" autoFocus value={password} onChange={(event) => setPassword(event.target.value)} disabled={busy} />
                        <Form.Text>At least 8 characters. The user is signed out everywhere.</Form.Text>
                    </Form.Group>
                    {error ? <div className="alert alert-danger py-2 mt-3 mb-0" role="alert">{error}</div> : <></>}
                </Modal.Body>
                <Modal.Footer>
                    <Button variant="outline-secondary" onClick={onHide} disabled={busy}>Cancel</Button>
                    <Button variant="primary" type="submit" disabled={password.length < 8 || busy}>Reset Password</Button>
                </Modal.Footer>
            </Form>
        </Modal>
    );
}

export default function Users() {
    const [users, setUsers] = useState(null);
    const [editing, setEditing] = useState(null);   // a user, or true for a new one
    const [resetting, setResetting] = useState(null);
    const [deleting, setDeleting] = useState(null);
    const [busy, setBusy] = useState(false);

    const load = useCallback(async () => {
        try {
            setUsers(await request("/api/users"));
        } catch (error) {
            toast.error(error.message);
            setUsers((users) => users ?? []);
        }
    }, []);

    useEffect(() => { load(); }, [load]);

    const onSaved = (saved, created) => {
        toast.success(created ? `${nameOf(saved)} has been added.` : `${nameOf(saved)} has been updated.`);
        load();
    };

    const onDelete = async () => {
        if (!deleting || busy) return;
        setBusy(true);
        try {
            await request(`/api/users/${deleting.id}`, "DELETE");
            toast.success(`${nameOf(deleting)} has been deleted.`);
            setDeleting(null);
            await load();
        } catch (error) {
            toast.error(error.message);
        } finally {
            setBusy(false);
        }
    };

    return (
        <Container className="users">
            <Row className="align-items-center mb-2">
                <Col className="my-1">
                    <h2>Users</h2>
                </Col>
                <Col xs="auto">
                    <Button variant="outline-info" size="sm" className="shadow-none" onClick={() => setEditing(true)}>
                        <i className="bi bi-person-plus me-2"></i>Add User
                    </Button>
                </Col>
            </Row>
            <SettingsHelp section="users" />
            <Row>
                <Col>
                    <Container>
                        {(users === null) ? <div className="text-center py-4"><Spinner animation="border" size="sm" role="status" /></div> : <></>}
                        {(users ?? []).map((user) => (
                            <Row key={user.id} className="align-items-center mb-3">
                                <Card className="px-0">
                                    <Card.Header className="pe-2">
                                        <Row className="align-items-center">
                                            <Col className="text-truncate">
                                                <Avatar user={user} size="1.75rem" className="me-2 text-secondary" />
                                                <b>{nameOf(user)}</b>
                                                {user.nickname ? <span className="text-muted ms-2">{user.username}</span> : <></>}
                                                {user.self ? <span className="text-muted ms-2">(you)</span> : <></>}
                                                <Badge bg={(user.role === "Admin") ? "info" : "secondary"} className="ms-2">{user.role}</Badge>
                                                {user.disabled ? <Badge bg="warning" text="dark" className="ms-2">Disabled</Badge> : <></>}
                                                {!user.available ? <Badge bg="danger" className="ms-2">Library unavailable</Badge> : <></>}
                                            </Col>
                                            <Col xs="auto">
                                                <Button className="shadow-none me-2" variant="outline-secondary" size="sm" onClick={() => setEditing(user)}>Edit</Button>
                                                <Button className="shadow-none me-2" variant="outline-secondary" size="sm" disabled={user.self} onClick={() => setResetting(user)}>Reset Password</Button>
                                                <Button className="shadow-none" variant="outline-danger" size="sm" disabled={user.self || user.default} onClick={() => setDeleting(user)}>Delete</Button>
                                            </Col>
                                        </Row>
                                    </Card.Header>
                                    <Card.Body>
                                        <Card.Text className="mb-1"><i className="bi bi-house text-info pe-2"></i><span className="text-break">{user.home}</span></Card.Text>
                                        {user.default ? <Card.Text className="mb-1 text-muted"><i className="bi bi-collection text-info pe-2"></i>Has the original library and the folders of the Media Scanner.</Card.Text> : <></>}
                                        {(user.folders ?? []).map((folder) => (
                                            <Card.Text key={folder} className="mb-1"><i className="bi bi-folder text-info pe-2"></i><span className="text-break">{folder}</span></Card.Text>
                                        ))}
                                    </Card.Body>
                                </Card>
                            </Row>
                        ))}
                    </Container>
                </Col>
            </Row>
            {/* each is made anew for whoever it's opened for, so nothing is left in it of the one before */}
            <UserDialog key={(editing === true) ? "new" : (editing?.id ?? "none")} user={(editing === true) ? null : editing} show={editing !== null} onHide={() => setEditing(null)} onSaved={onSaved} />
            <ResetDialog key={resetting?.id ?? "none"} user={resetting} show={resetting !== null} onHide={() => setResetting(null)} />
            <Modal className="confirm-delete" show={deleting !== null} onHide={() => setDeleting(null)} size="sm" aria-labelledby="confirm-delete-user-title" centered>
                <Modal.Body className="p-4">
                    <h5 id="confirm-delete-user-title" className="mb-2">Delete {nameOf(deleting)}?</h5>
                    <p className="details mb-4">
                        Their account and their library are removed, along with their favorites and history. The files in their home folder are left on the disk. This can&apos;t be undone.
                    </p>
                    <div className="d-flex justify-content-end gap-2">
                        <Button variant="outline-secondary" onClick={() => setDeleting(null)} disabled={busy}>Cancel</Button>
                        <Button variant="danger" autoFocus onClick={onDelete} disabled={busy}>Delete</Button>
                    </div>
                </Modal.Body>
            </Modal>
        </Container>
    );
}
