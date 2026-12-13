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

import './SignIn.css';
import { useState } from 'react';
import Form from 'react-bootstrap/Form';
import Button from 'react-bootstrap/Button';
import { useDispatch } from 'react-redux';
import { signIn, setUp } from '../features/auth/slice';

/**
 * Where a user signs in, or where the first admin is created while there's no user at all.
 */
export default function SignIn({ setup = false }) {
    const dispatch = useDispatch();
    const [username, setUsername] = useState("");
    const [password, setPassword] = useState("");
    const [confirmation, setConfirmation] = useState("");
    const [token, setToken] = useState("");
    const [remember, setRemember] = useState(true);
    const [error, setError] = useState(null);
    const [busy, setBusy] = useState(false);

    const mismatch = setup && confirmation.length > 0 && confirmation !== password;
    const incomplete = !username.trim() || !password || (setup && (password.length < 8 || confirmation !== password || !token.trim()));

    const onSubmit = async (event) => {
        event.preventDefault();
        if (incomplete || busy) return;
        setBusy(true);
        setError(null);
        const credentials = setup
            ? { username: username.trim(), password, remember, token: token.trim() }
            : { username: username.trim(), password, remember };
        const result = await dispatch(setup ? setUp(credentials) : signIn(credentials));
        if (result.error) {
            setError(result.payload ?? "The request failed.");
            setBusy(false);
        }
    };

    return (
        <main className="sign-in">
            <Form className="sign-in-form" onSubmit={onSubmit} noValidate>
                <svg width="48" height="48" className="logo-emblem" aria-hidden="true">
                    <use xmlnsXlink="http://www.w3.org/1999/xlink" xlinkHref="#logo-emblem"></use>
                </svg>
                <h1>{setup ? "Create the admin account" : "Sign in to Arcadeia"}</h1>
                {
                    setup ?
                    <p className="text-body-secondary">This account manages the settings and the other users. The library there already is becomes its library.</p>
                    : <></>
                }
                <Form.Group className="mb-3" controlId="sign-in-username">
                    <Form.Label>Username</Form.Label>
                    <Form.Control type="text" name="username" autoComplete="username" autoCapitalize="none" spellCheck={false} autoFocus value={username} onChange={(event) => setUsername(event.target.value)} disabled={busy} />
                </Form.Group>
                <Form.Group className="mb-3" controlId="sign-in-password">
                    <Form.Label>Password</Form.Label>
                    <Form.Control type="password" name="password" autoComplete={setup ? "new-password" : "current-password"} value={password} onChange={(event) => setPassword(event.target.value)} disabled={busy} />
                    {setup ? <Form.Text>At least 8 characters.</Form.Text> : <></>}
                </Form.Group>
                {
                    setup ?
                    <Form.Group className="mb-3" controlId="sign-in-confirmation">
                        <Form.Label>Confirm password</Form.Label>
                        <Form.Control type="password" name="confirmation" autoComplete="new-password" value={confirmation} isInvalid={mismatch} onChange={(event) => setConfirmation(event.target.value)} disabled={busy} />
                        <Form.Control.Feedback type="invalid">The passwords don&apos;t match.</Form.Control.Feedback>
                    </Form.Group>
                    : <></>
                }
                {
                    setup ?
                    <Form.Group className="mb-3" controlId="sign-in-token">
                        <Form.Label>Setup token</Form.Label>
                        <Form.Control type="text" name="token" autoComplete="off" autoCapitalize="none" spellCheck={false} value={token} onChange={(event) => setToken(event.target.value)} disabled={busy} />
                        <Form.Text>Printed in the application log at startup (docker compose logs app) and saved to the setup.token file in the data directory.</Form.Text>
                    </Form.Group>
                    : <></>
                }
                <Form.Check className="mb-3" type="checkbox" id="sign-in-remember" label="Keep me signed in" checked={remember} onChange={(event) => setRemember(event.target.checked)} disabled={busy} />
                {error ? <div className="alert alert-danger py-2" role="alert">{error}</div> : <></>}
                <Button className="w-100" type="submit" variant="primary" disabled={incomplete || busy}>
                    {setup ? "Create Account" : "Sign In"}
                </Button>
            </Form>
        </main>
    );
}
