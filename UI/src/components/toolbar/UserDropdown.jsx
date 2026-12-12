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

import { useState } from 'react';
import Form from 'react-bootstrap/Form';
import Modal from 'react-bootstrap/Modal';
import Button from 'react-bootstrap/Button';
import Tooltip from 'react-bootstrap/Tooltip';
import Dropdown from 'react-bootstrap/Dropdown';
import OverlayTrigger from 'react-bootstrap/OverlayTrigger';
import Avatar from '../Avatar';
import { toast } from 'react-toastify';
import { Link, useLocation } from 'react-router';
import { useDispatch, useSelector } from 'react-redux';
import { changePassword, nameOf, selectUser, signOut } from '../../features/auth/slice';

/**
 * The dialog a user changes their own password in.
 */
export function PasswordDialog({ show, onHide }) {
    const dispatch = useDispatch();
    const [current, setCurrent] = useState("");
    const [password, setPassword] = useState("");
    const [confirmation, setConfirmation] = useState("");
    const [error, setError] = useState(null);
    const [busy, setBusy] = useState(false);

    const mismatch = confirmation.length > 0 && confirmation !== password;
    const incomplete = !current || password.length < 8 || confirmation !== password;

    const close = () => {
        setCurrent("");
        setPassword("");
        setConfirmation("");
        setError(null);
        setBusy(false);
        onHide?.();
    };

    const onSubmit = async (event) => {
        event.preventDefault();
        if (incomplete || busy) return;
        setBusy(true);
        setError(null);
        const result = await dispatch(changePassword({ current, password }));
        if (result.error) {
            setError(result.payload ?? "The request failed.");
            setBusy(false);
            return;
        }
        toast.success("Password changed. You've been signed out everywhere else.");
        close();
    };

    return (
        <Modal show={show} onHide={close} centered>
            <Form onSubmit={onSubmit} noValidate>
                <Modal.Header closeButton>
                    <Modal.Title>Change Password</Modal.Title>
                </Modal.Header>
                <Modal.Body>
                    <Form.Group className="mb-3" controlId="password-current">
                        <Form.Label>Current password</Form.Label>
                        <Form.Control type="password" autoComplete="current-password" autoFocus value={current} onChange={(event) => setCurrent(event.target.value)} disabled={busy} />
                    </Form.Group>
                    <Form.Group className="mb-3" controlId="password-new">
                        <Form.Label>New password</Form.Label>
                        <Form.Control type="password" autoComplete="new-password" value={password} onChange={(event) => setPassword(event.target.value)} disabled={busy} />
                        <Form.Text>At least 8 characters.</Form.Text>
                    </Form.Group>
                    <Form.Group controlId="password-confirmation">
                        <Form.Label>Confirm new password</Form.Label>
                        <Form.Control type="password" autoComplete="new-password" value={confirmation} isInvalid={mismatch} onChange={(event) => setConfirmation(event.target.value)} disabled={busy} />
                        <Form.Control.Feedback type="invalid">The passwords don&apos;t match.</Form.Control.Feedback>
                    </Form.Group>
                    {error ? <div className="alert alert-danger py-2 mt-3 mb-0" role="alert">{error}</div> : <></>}
                </Modal.Body>
                <Modal.Footer>
                    <Button variant="outline-secondary" onClick={close} disabled={busy}>Cancel</Button>
                    <Button variant="primary" type="submit" disabled={incomplete || busy}>Change Password</Button>
                </Modal.Footer>
            </Form>
        </Modal>
    );
}

/**
 * Who's signed in, with what's theirs to do about it. There's none of it on a public instance.
 */
export default function UserDropdown() {
    const dispatch = useDispatch();
    const location = useLocation();
    const user = useSelector(selectUser);
    const [open, setOpen] = useState(false);
    const [changing, setChanging] = useState(false);

    if (!user) return <></>;

    // the account of the user in the settings, with what's searched for kept as the other links keep it
    const account = encodeURI("/settings/account" + location.search);

    const onSignOut = async () => {
        const result = await dispatch(signOut());
        if (result.error) toast.error(result.payload ?? "Signing out failed.");
    };

    return (
        <>
            <Dropdown className="user-dropdown d-inline" show={open} onToggle={(value) => setOpen(value)} align="end">
                <OverlayTrigger placement="bottom" show={(!open) ? undefined : false} overlay={<Tooltip id="tooltip-user">{nameOf(user)}</Tooltip>}>
                    <Dropdown.Toggle id="user-toggle" className="button border-0 shadow-none" variant="outline-secondary" aria-label="Account">
                        {user.picture ? <Avatar user={user} own size="1.25em" /> : <i className="icon bi bi-person-circle"></i>}
                    </Dropdown.Toggle>
                </OverlayTrigger>
                <Dropdown.Menu aria-label="Account">
                    <Dropdown.Header>
                        {nameOf(user)}{(user.role === "Admin") ? " · Admin" : ""}
                    </Dropdown.Header>
                    <Dropdown.Divider />
                    <Dropdown.Item as={Link} to={account}><i className="icon bi bi-person-gear me-2" aria-hidden="true"></i>Account</Dropdown.Item>
                    <Dropdown.Item as="button" onClick={() => setChanging(true)}><i className="icon bi bi-key me-2" aria-hidden="true"></i>Change Password…</Dropdown.Item>
                    <Dropdown.Divider />
                    <Dropdown.Item as="button" onClick={onSignOut}><i className="icon bi bi-box-arrow-right me-2" aria-hidden="true"></i>Sign Out</Dropdown.Item>
                </Dropdown.Menu>
            </Dropdown>
            <PasswordDialog show={changing} onHide={() => setChanging(false)} />
        </>
    );
}
