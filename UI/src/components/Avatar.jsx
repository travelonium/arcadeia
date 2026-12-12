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

/**
 * The picture of a user, or the figure of nobody in particular when they have none. That of
 * whoever is signed in is asked of their own account, and that of another by their id, which is
 * for an admin alone to ask.
 */
export default function Avatar({ user, own = false, size = "1.5rem", className = "" }) {
    if (!user?.picture) {
        return <i className={`avatar bi bi-person-circle ${className}`} style={{ fontSize: size, lineHeight: 1 }} aria-hidden="true"></i>;
    }
    // the picture is asked for anew when it's another, which its version tells
    const src = (own ? "/api/auth/picture" : `/api/users/${user.id}/picture`) + "?v=" + encodeURIComponent(user.picture);
    return (
        <img className={`avatar rounded-circle ${className}`} src={src} alt="" width="256" height="256"
            style={{ width: size, height: size, objectFit: "cover", verticalAlign: "middle" }} />
    );
}
