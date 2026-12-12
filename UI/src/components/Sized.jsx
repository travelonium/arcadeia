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

import cx from 'classnames';
import { useLayoutEffect, useRef, useState } from 'react';

/**
 * Takes all the room there is for it and renders what the function it's given returns for the width
 * and the height of that room, in whole pixels. Nothing is rendered until the room has been measured,
 * nor ever where it can't be.
 */
export default function Sized({ className, children }) {
    const element = useRef(null);
    const [size, setSize] = useState(null);
    useLayoutEffect(() => {
        if (typeof ResizeObserver === 'undefined') return;
        const observer = new ResizeObserver(([entry]) => {
            const width = Math.floor(entry.contentRect.width);
            const height = Math.floor(entry.contentRect.height);
            setSize((size) => ((size?.width === width) && (size?.height === height)) ? size : { width, height });
        });
        observer.observe(element.current);
        return () => observer.disconnect();
    }, []);
    return (
        <div ref={element} className={cx("sized", className)}>
            {size ? children(size) : null}
        </div>
    );
}
