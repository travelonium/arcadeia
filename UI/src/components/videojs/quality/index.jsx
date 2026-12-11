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

import './styles.css';
import { useEffect } from 'react';
import { useMedia } from '@videojs/react';
import { usePlayer } from '@videojs/react/video';
import { cn } from '../lib/resolve-class-name';
import { picked, playAtOnce, playing, quality } from './quality';

export { picked, playAtOnce, playing, quality };

/**
 * What a quality is called in the menu of them, as it is beside the cog.
 */
export function formatRendition(rendition) {
    return quality(false, rendition.width, rendition.height) || rendition.id;
}

/**
 * The quality playing, shown beside the cog, which its menu doesn't tell of the automatic choice
 * until it's opened. It's that of the picture on screen rather than the one the player is loading.
 */
export function QualityPlaying({ className, ...props }) {
    const renditions = usePlayer((state) => state.videoRenditionList);
    const active = usePlayer((state) => state.activeVideoRendition);
    const text = playing(renditions, active);
    if (!text) return null;
    return <span {...props} className={cn('media-quality-playing', className)}>{text}</span>;
}

/**
 * Has a quality picked in the cog played at once, of a video that has qualities to pick from.
 */
export function QualityAtOnce() {
    const media = useMedia();

    useEffect(() => {
        if (!media) return undefined;
        let renditions = null;
        const change = () => playAtOnce(media.engine, picked(renditions));
        // the qualities are those of the source, and so others with every one loaded
        const bind = () => {
            const next = media.videoRenditions ?? null;
            if (next === renditions) return;
            renditions?.removeEventListener('change', change);
            renditions = next;
            renditions?.addEventListener('change', change);
        };
        bind();
        media.addEventListener('loadstart', bind);
        return () => {
            media.removeEventListener('loadstart', bind);
            renditions?.removeEventListener('change', change);
        };
    }, [media]);

    return null;
}
