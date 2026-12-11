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
 * What a quality is called: the short side of its picture, in parentheses after "Auto" when the
 * player picked it on its own, as in "Auto (1080p)", and nothing of a picture of no size.
 */
export function quality(automatic, width, height, auto = 'Auto') {
    const pixels = Math.min(width, height);
    if (!(pixels > 0)) return '';
    return automatic ? `${auto} (${pixels}p)` : `${pixels}p`;
}

/**
 * What the quality playing is called of the qualities there are to pick from: nothing of a video
 * that has none, or while none of them is on screen yet. It's the player's own pick unless one
 * of them was picked by hand.
 */
export function playing(renditions, active, auto = 'Auto') {
    if (!renditions?.length || !active) return '';
    const automatic = !renditions.some((rendition) => rendition.selected);
    return quality(automatic, active.width, active.height, auto);
}

/**
 * Have a quality picked in the cog played at once, whether one by hand or the player's own pick
 * of them all, given as -1. The player switches to it itself only after the segment it has
 * buffered next, which is some twenty seconds of the one before, so what's buffered is dropped
 * and the quality picked loaded from where the video is playing. Nothing is dropped of a quality
 * that is the one on screen already, nor without the HLS engine of the player, which a browser
 * playing HLS of its own, as Safari does, has none of.
 */
export function playAtOnce(engine, level) {
    if (!engine || !Number.isInteger(level)) return;
    const picked = (level >= 0) ? level : engine.nextAutoLevel;
    if (picked === engine.currentLevel) return;
    engine.currentLevel = level;
}

/**
 * The quality picked of those of a media, as its HLS engine counts them, and -1 when it's left
 * to the player.
 */
export function picked(renditions) {
    const index = renditions?.selectedIndex ?? -1;
    const id = renditions?.[index]?.id;
    return id ? Number(id) : index;
}
