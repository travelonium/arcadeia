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

import React, { useEffect } from 'react';
import { useDispatch, useSelector } from 'react-redux';
import SignIn from './SignIn';
import { setTheme } from '../features/ui/slice';
import { readStatus } from '../features/auth/slice';

// how long until the server is asked again who's signed in when it couldn't be reached
const RETRY_MILLISECONDS = 3000;

/**
 * Shows what it holds once it's known that there's nothing to sign in to or who's signed in, and
 * where to sign in until then.
 */
export default function Gate({ children }) {
    const dispatch = useDispatch();
    const { ready, enabled, setup, user } = useSelector((state) => state.auth);

    useEffect(() => {
        if (ready) return;
        let timer = null;
        let cancelled = false;
        const ask = async () => {
            const result = await dispatch(readStatus());
            if (result.error && !cancelled) timer = setTimeout(ask, RETRY_MILLISECONDS);
        };
        ask();
        return () => {
            cancelled = true;
            clearTimeout(timer);
        };
    }, [dispatch, ready]);

    const locked = ready && enabled && (setup || !user);

    useEffect(() => {
        // the theme is otherwise set by what's shown once signed in
        if (locked) dispatch(setTheme(window.matchMedia?.('(prefers-color-scheme: dark)').matches ? 'dark' : 'light'));
    }, [dispatch, locked]);

    if (!ready) return <></>;
    if (locked) return <SignIn setup={setup} />;

    // mounted anew for another user, as nothing of the one before is to be left of it
    return <React.Fragment key={user?.id ?? "public"}>{children}</React.Fragment>;
}
