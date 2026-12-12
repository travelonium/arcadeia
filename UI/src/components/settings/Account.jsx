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
import Avatar from '../Avatar';
import { useRef, useState } from 'react';
import Form from 'react-bootstrap/Form';
import { toast } from 'react-toastify';
import { useDispatch, useSelector } from 'react-redux';
import { Button, Card, Col, Container, Row } from 'react-bootstrap';
import { PasswordDialog } from '../toolbar/UserDropdown';
import { nameOf, selectUser, setNickname, setPicture, signOut } from '../../features/auth/slice';

export default function Account() {
    const dispatch = useDispatch();
    const user = useSelector(selectUser);
    const library = useSelector((state) => state.settings.current?.Library);
    const scanning = useSelector((state) => state.settings.current?.Scanner?.Scanning);
    const readOnly = useSelector((state) => state.settings.current?.Security?.Library?.ReadOnly);
    const [changing, setChanging] = useState(false);
    const [starting, setStarting] = useState(false);
    const [picturing, setPicturing] = useState(false);
    const file = useRef(null);
    // the nickname as it's being typed, which is that of the user until it's changed
    const [typed, setTyped] = useState(null);
    const [naming, setNaming] = useState(false);
    const nickname = typed ?? user?.nickname ?? "";
    const renamed = nickname.trim() !== (user?.nickname ?? "");

    if (!user) return <></>;

    const folders = (library?.Folders ?? []).filter((folder) => folder !== library?.Home);

    const onSignOut = async () => {
        const result = await dispatch(signOut());
        if (result.error) toast.error(result.payload ?? "Signing out failed.");
    };

    const onNickname = async (event) => {
        event.preventDefault();
        if (!renamed || naming) return;
        setNaming(true);
        const result = await dispatch(setNickname(nickname.trim()));
        if (result.error) toast.error(result.payload ?? "The request failed.");
        else {
            toast.success(nickname.trim() ? "Nickname updated." : "Nickname removed.");
            setTyped(null);
        }
        setNaming(false);
    };

    // the picture is made of the image chosen, or removed when none is given
    const onPicture = async (image) => {
        setPicturing(true);
        const result = await dispatch(setPicture(image));
        if (result.error) toast.error(result.payload ?? "The request failed.");
        else toast.success(image ? "Profile picture updated." : "Profile picture removed.");
        setPicturing(false);
    };

    const onChoose = (event) => {
        const image = event.target.files?.[0];
        // for the same image to be chosen again
        event.target.value = "";
        if (!image) return;
        if (image.size > 8 * 1024 * 1024) {
            toast.error("The image is too large. A picture is an image of up to 8 MB.");
            return;
        }
        onPicture(image);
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
                                        <Col><b>{nameOf(user)}</b>{user.nickname ? <span className="text-muted ms-2">{user.username}</span> : <></>}<span className="text-muted ms-2">{user.role}</span></Col>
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
                                <Form onSubmit={onNickname} noValidate>
                                    <Card.Header className="pe-2">
                                        <Row className="align-items-center">
                                            <Col><b>Nickname</b></Col>
                                            <Col xs="auto" className="d-flex">
                                                <Form.Control size="sm" className="me-2" style={{ width: "16rem", maxWidth: "50vw" }} maxLength={64} placeholder={user.username} aria-label="Nickname" value={nickname} onChange={(event) => setTyped(event.target.value)} disabled={naming} />
                                                <Button className="shadow-none" variant="outline-info" size="sm" type="submit" disabled={!renamed || naming}>Save</Button>
                                            </Col>
                                        </Row>
                                    </Card.Header>
                                </Form>
                                <Card.Body>
                                    <Card.Text className="d-flex align-items-center">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        Optional. What you&apos;re called here instead of your username, which you still sign in with. Leave it empty to go by your username.
                                    </Card.Text>
                                </Card.Body>
                            </Card>
                        </Row>
                        <Row className="align-items-center mb-3">
                            <Card className="px-0">
                                <Card.Header className="pe-2">
                                    <Row className="align-items-center">
                                        <Col><b>Profile Picture</b></Col>
                                        <Col xs="auto">
                                            <Button className="shadow-none" variant="outline-info" size="sm" disabled={picturing} onClick={() => file.current?.click()}>
                                                {picturing ? 'Uploading…' : (user.picture ? 'Change' : 'Upload')}
                                            </Button>
                                            {user.picture ? <Button className="shadow-none ms-2" variant="outline-danger" size="sm" disabled={picturing} onClick={() => onPicture(null)}>Remove</Button> : <></>}
                                            <input ref={file} type="file" className="d-none" accept="image/jpeg,image/png,image/webp,image/gif" aria-label="Profile picture" onChange={onChoose} />
                                        </Col>
                                    </Row>
                                </Card.Header>
                                <Card.Body className="d-flex align-items-center">
                                    <Avatar user={user} own size="4.5rem" className="flex-shrink-0 me-3 text-secondary" />
                                    <Card.Text className="d-flex align-items-center mb-0">
                                        <i className="bi bi-question-circle text-info pe-2"></i>
                                        A JPEG, PNG, WebP or GIF image of up to 8 MB. It&apos;s cropped to a square and shown to you and to the admins.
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
