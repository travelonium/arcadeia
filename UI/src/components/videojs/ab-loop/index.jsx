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
import { createContext, useContext, useEffect, useRef, useState, useSyncExternalStore } from 'react';
import { LoopButton as LoopButtonPrimitive, useMedia } from '@videojs/react';
import { LoopIcon } from '@videojs/react/icons';
import { usePlayer } from '@videojs/react/video';
import { Button } from '../ui/button';
import { ButtonTooltip } from '../ui/button-tooltip';
import { cn, resolveClassName } from '../lib/resolve-class-name';
import { ABLoop } from './ab-loop';

/**
 * The loop of the player its buttons, its progress bar and its status are of.
 */
export const ABLoopContext = createContext(null);

/**
 * The loop of the player around, and what it is now.
 */
export function useABLoop() {
    const loop = useContext(ABLoopContext);
    const state = useSyncExternalStore(loop.subscribe, loop.getSnapshot);
    return [loop, state];
}

/**
 * Gives the player within a loop of its media, which starts over with every video it plays.
 */
export function ABLoopProvider({ children }) {
    const store = usePlayer();
    const media = useMedia();
    const looping = usePlayer((state) => state.loop);
    const [loop] = useState(() => new ABLoop());
    const selecting = useSyncExternalStore(loop.subscribe, () => loop.getSnapshot().selecting);

    useEffect(() => {
        // through the player, for its own buttons to hear that the whole video is repeated no more
        loop.setLoop = (value) => store.setLoop(value);
        loop.attach(media);
        return () => loop.detach();
    }, [loop, media, store]);

    useEffect(() => loop.looping(looping), [loop, looping]);

    // the controls stay up for as long as a point is yet to be picked on the progress bar
    useEffect(() => selecting ? store.requestControlsLock() : undefined, [store, selecting]);

    return <ABLoopContext.Provider value={loop}>{children}</ABLoopContext.Provider>;
}

/**
 * The icon of the loop: A and B over an arrow from the one back to the other, drawn as the icon
 * of the Loop button beside it is, in lines as thick and as round.
 */
function ABLoopIcon(props) {
    return (
        <svg xmlns="http://www.w3.org/2000/svg" width={18} height={18} viewBox="0 0 18 18" fill="none" stroke="currentColor" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true" {...props}>
            <path strokeWidth={1.75} d="M2.25 7.75 5 1.75l2.75 6M3.4 5.75h3.2M10.75 1.75v6M10.75 1.75h2.4a1.5 1.5 0 0 1 0 3h-2.4M10.75 4.75h2.9a1.5 1.5 0 0 1 0 3h-2.9" />
            <path strokeWidth={2} d="M15.5 10.5a3 3 0 0 1-3 3h-9M5.75 16.25 3 13.5l2.75-2.75" />
        </svg>
    );
}

/**
 * What the button of the loop does when it's pressed, which is what it's called.
 */
function label(phase) {
    return (phase === 'off') ? 'Select A–B loop on progress bar' : 'Clear A–B loop';
}

/**
 * The button that starts the picking of the two points of the loop, and clears them again.
 */
export function ABLoopButton({ className, onClick, ...props }) {
    const [loop, state] = useABLoop();
    const enabled = state.phase !== 'off';
    return (
        <button
            type="button"
            aria-label={label(state.phase)}
            {...props}
            className={cn('media-button', 'media-ab-loop-button', className)}
            aria-pressed={enabled}
            aria-disabled={!state.available}
            data-enabled={enabled ? '' : undefined}
            onClick={(event) => {
                onClick?.(event);
                if (!state.available) return;
                loop.toggle();
                // the points are picked with the keyboard from the progress bar
                if (loop.isSelecting()) event.currentTarget.closest('.media-container')?.querySelector('.media-ab-loop-slider [role="slider"]')?.focus();
            }}
        >
            <ABLoopIcon className="media-button-icon-base" />
        </button>
    );
}

/**
 * The button of the loop in the controls, telling what it does when pointed at.
 */
export function ABLoopControl(props) {
    const [, state] = useABLoop();
    return (
        <ButtonTooltip side="top" label={label(state.phase)}>
            <ABLoopButton {...props} />
        </ButtonTooltip>
    );
}

/**
 * The button that has the whole video repeated, yellow while it is, as the one of the loop.
 */
export function VideoLoopControl({ className, ...props }) {
    const [, state] = useABLoop();
    return (
        <ButtonTooltip side="top">
            <LoopButtonPrimitive
                render={<Button />}
                className={(button) => cn('media-video-loop-button', resolveClassName(className, button))}
                disabled={!state.available}
                {...props}
            >
                <LoopIcon className="media-button-icon-base" />
            </LoopButtonPrimitive>
        </ButtonTooltip>
    );
}

/**
 * The progress bar the points of the loop are picked on: while they are, a press on it marks
 * a point rather than seeks there. The marks themselves go inside the bar, as an ABLoopMarks.
 */
export function ABLoopSlider({ children }) {
    const [loop, state] = useABLoop();
    // whether the press under way is the picking of a point, from when it's made until it's let go
    const gesture = useRef(false);

    const stop = (event) => {
        event.preventDefault();
        event.stopPropagation();
    };

    const onPointerDownCapture = (event) => {
        gesture.current = loop.isSelecting();
        if (!gesture.current) {
            // the bar is dragged about freely, and the loop is back in force once it's let go
            loop.scrubbing = true;
            return;
        }
        if ((event.button !== undefined) && (event.button !== 0)) return;
        stop(event);
        const rect = event.currentTarget.querySelector('.media-ab-loop-marks')?.getBoundingClientRect();
        if (rect?.width) loop.select((event.clientX - rect.left) / rect.width * loop.media.duration);
    };

    const onPointerEndCapture = (event) => {
        if (gesture.current) stop(event);
        if (event.type !== 'pointerup') gesture.current = false;
        if (loop.scrubbing) {
            loop.scrubbing = false;
            loop.enforce();
        }
    };

    const onKeyDownCapture = (event) => {
        if ((event.key === 'Escape') && (loop.phase !== 'off')) {
            stop(event);
            loop.clear();
        } else if (loop.isSelecting() && ((event.key === 'Enter') || (event.key === ' '))) {
            stop(event);
            loop.select(loop.media.currentTime);
        }
    };

    return (
        <div
            className="media-ab-loop-slider"
            data-selecting={state.selecting ? '' : undefined}
            onPointerDownCapture={onPointerDownCapture}
            onPointerUpCapture={onPointerEndCapture}
            onPointerCancelCapture={onPointerEndCapture}
            onClickCapture={onPointerEndCapture}
            onKeyDownCapture={onKeyDownCapture}
        >
            {children}
        </div>
    );
}

/**
 * The marks of the loop on the progress bar it's inside: A, B and the part between them.
 */
export function ABLoopMarks() {
    const [, state] = useABLoop();
    const at = (percent) => (percent === null) ? undefined : `${percent}%`;
    return (
        <div className="media-ab-loop-marks" aria-hidden="true">
            {state.active && <div className="media-ab-loop-range" style={{ left: at(state.from), width: at(state.to - state.from) }} />}
            {(state.from !== null) && <span className="media-ab-loop-marker media-ab-loop-a" style={{ left: at(state.from) }}>A</span>}
            {state.active && <span className="media-ab-loop-marker media-ab-loop-b" style={{ left: at(state.to) }}>B</span>}
        </div>
    );
}

/**
 * What's said of the loop over the controls: what to pick next, and what's repeated.
 */
export function ABLoopStatus() {
    const [, state] = useABLoop();
    const visible = usePlayer((player) => player.controlsVisible);
    return (
        <div className="media-ab-loop-status" role="status" data-visible={(visible || state.selecting) ? '' : undefined}>
            {state.status}
        </div>
    );
}
