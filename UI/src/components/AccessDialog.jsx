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

import Avatar from './Avatar';
import { nameOf } from '../features/auth/slice';
import { readRestrictions, plain } from '../features/restrictions/slice';
import { toast } from 'react-toastify';
import { useDispatch } from 'react-redux';
import { useEffect, useState } from 'react';
import { Button, Form, Modal, Spinner } from 'react-bootstrap';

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
        throw new Error(error?.message ?? error?.detail ?? error?.title ?? response.statusText ?? "The request failed.");
    }
    const text = await response.text();
    return text ? JSON.parse(text) : null;
}

/**
 * The dialog an admin chooses in whom a file or a folder is hidden from: all the users, or some
 * of them. What a folder it's in hides it from already is shown, and is changed on that folder.
 * @param {object} item What's hidden, of which the name and the full path are used.
 */
export default function AccessDialog({ item, show, onHide, onSaved }) {
    const dispatch = useDispatch();
    const path = plain(item?.fullPath);

    const [users, setUsers] = useState(null);
    const [everyone, setEveryone] = useState(false);
    const [ticked, setTicked] = useState([]);
    const [inherited, setInherited] = useState([]);
    const [error, setError] = useState(null);
    const [busy, setBusy] = useState(false);

    useEffect(() => {
        if (!show || !path) return;
        let abandoned = false;
        (async () => {
            try {
                const [people, rule] = await Promise.all([
                    request("/api/users"),
                    request("/api/restrictions/item?path=" + encodeURIComponent(path)),
                ]);
                if (abandoned) return;
                setEveryone((rule.roles ?? []).includes("User"));
                setTicked(rule.users ?? []);
                setInherited(rule.inherited ?? []);
                // nothing is hidden from the admins, nor from the one who has the original library
                setUsers(people.filter((user) => (user.role !== "Admin") && !user.default));
            } catch (error) {
                if (abandoned) return;
                setError(error.message);
                setUsers([]);
            }
        })();
        return () => { abandoned = true; };
    }, [show, path]);

    // the folder above that hides it from a user already, if there's any
    const above = (user) => inherited.find((rule) => (rule.roles ?? []).includes("User") || (rule.users ?? []).includes(user.id));
    const aboveAll = inherited.find((rule) => (rule.roles ?? []).includes("User"));

    const tick = (id, checked) => setTicked((ticked) => checked ? [...ticked.filter((one) => one !== id), id] : ticked.filter((one) => one !== id));

    const onSubmit = async (event) => {
        event.preventDefault();
        if (busy || (users === null)) return;
        setBusy(true);
        setError(null);
        try {
            // one who is no longer a user is left out of it
            const known = ticked.filter((id) => users.some((user) => user.id === id));
            const saved = await request("/api/restrictions/item?path=" + encodeURIComponent(path), "PUT", {
                users: everyone ? [] : known,
                roles: everyone ? ["User"] : [],
            });
            const hidden = (saved.roles?.length > 0) || (saved.users?.length > 0);
            toast.success(hidden ? `${item.name} has been hidden.` : `${item.name} is hidden from nobody.`);
            dispatch(readRestrictions());
            onSaved?.(saved);
            onHide();
        } catch (error) {
            setError(error.message);
            setBusy(false);
        }
    };

    return (
        <Modal className="access-dialog" show={show} onHide={onHide} centered>
            <Form onSubmit={onSubmit} noValidate>
                <Modal.Header closeButton>
                    <Modal.Title>Hide {item?.name}</Modal.Title>
                </Modal.Header>
                <Modal.Body>
                    <p className="text-muted text-break mb-3">{path}</p>
                    {(users === null) ? <div className="text-center py-3"><Spinner animation="border" size="sm" role="status" /></div> :
                    <Form.Group>
                        <Form.Label>Hidden from</Form.Label>
                        <Form.Check type="checkbox" id="access-everyone" className="mb-2" checked={everyone || !!aboveAll} disabled={busy || !!aboveAll} onChange={(event) => setEveryone(event.target.checked)}
                            label={<><b>All users</b><span className="text-muted ms-2">{aboveAll ? `by ${aboveAll.path}` : "those there are and those added later"}</span></>} />
                        {users.map((user) => {
                            const by = above(user);
                            return (
                                <Form.Check key={user.id} type="checkbox" id={"access-user-" + user.id} className="mb-1" checked={everyone || !!by || ticked.includes(user.id)} disabled={busy || everyone || !!by} onChange={(event) => tick(user.id, event.target.checked)}
                                    label={<><Avatar user={user} size="1.25rem" className="me-2 text-secondary" /><span>{nameOf(user)}</span>{user.nickname ? <span className="text-muted ms-2">{user.username}</span> : <></>}{by ? <span className="text-muted ms-2 text-break">by {by.path}</span> : <></>}</>} />
                            );
                        })}
                        {(users.length === 0) ? <p className="text-muted mb-0">There are no users but the admins, from whom nothing is hidden.</p> : <></>}
                        <Form.Text className="d-block mt-3">
                            It&apos;s left out of the libraries of those ticked, with all there is in it, and stays on the disk. Admins always see it. Shown to someone again, it&apos;s scanned back into their library, without the favorites and the views they had of it.
                        </Form.Text>
                    </Form.Group>}
                    {error ? <div className="alert alert-danger py-2 mt-3 mb-0" role="alert">{error}</div> : <></>}
                </Modal.Body>
                <Modal.Footer>
                    <Button variant="outline-secondary" onClick={onHide} disabled={busy}>Cancel</Button>
                    <Button variant="primary" type="submit" disabled={busy || (users === null)}>Save</Button>
                </Modal.Footer>
            </Form>
        </Modal>
    );
}
