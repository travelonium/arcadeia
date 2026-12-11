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

function ABLoopIcon(props) {
    return (
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16" fill="currentColor" aria-hidden="true" {...props}>
            <path d="M11,4 L11,5.466 C11,5.563 11.056,5.651 11.144,5.692 C11.232,5.733 11.335,5.72 11.41,5.658 L13.77,3.692 C13.827,3.645 13.86,3.574 13.86,3.5 C13.86,3.426 13.827,3.355 13.77,3.308 L11.41,1.342 C11.335,1.28 11.232,1.267 11.144,1.308 C11.056,1.349 11,1.437 11,1.534 L11,3 L5,3 C3.269,3 1.662,3.894 0.75,5.365 C-0.163,6.835 -0.249,8.673 0.52,10.223 C0.643,10.47 0.944,10.571 1.191,10.448 C1.438,10.325 1.539,10.024 1.416,9.777 C0.801,8.537 0.871,7.067 1.601,5.891 C2.33,4.715 3.616,4 5,4 z M15.48,5.777 C15.357,5.53 15.056,5.429 14.809,5.552 C14.562,5.675 14.461,5.976 14.584,6.223 C15.199,7.463 15.129,8.933 14.399,10.109 C13.67,11.285 12.384,12 11,12 L5.001,12 L5.001,10.534 C5.001,10.437 4.945,10.349 4.857,10.308 C4.769,10.267 4.666,10.28 4.591,10.342 L2.231,12.308 C2.174,12.355 2.141,12.426 2.141,12.5 C2.141,12.574 2.174,12.645 2.231,12.692 L4.591,14.658 C4.666,14.72 4.769,14.733 4.857,14.692 C4.945,14.651 5.001,14.563 5.001,14.466 L5.001,13 L11.001,13 C12.732,13 14.339,12.106 15.251,10.635 C16.164,9.165 16.25,7.327 15.481,5.777 z" />
            <path d="M5.949,9.438 C6.169,9.453 6.521,9.453 6.741,9.438 L5.589,6.706 C5.361,6.69 5.081,6.69 4.853,6.706 L3.701,9.438 C3.921,9.453 4.265,9.453 4.485,9.438 L4.661,8.982 L5.773,8.982 z M5.541,8.382 L4.889,8.382 L5.217,7.534 z" />
            <path d="M9.029,8.609 C9.049,8.434 9.049,8.266 9.029,8.09 L7.141,8.09 C7.121,8.266 7.121,8.434 7.141,8.609 z" />
            <path d="M12.165,8.609 C12.165,8.278 11.997,8.097 11.713,8.026 C11.949,7.95 12.085,7.79 12.085,7.514 L12.085,7.338 C12.085,6.886 11.713,6.706 11.133,6.706 L9.637,6.706 L9.637,9.438 L11.233,9.438 C11.797,9.438 12.165,9.25 12.165,8.786 z M11.401,8.634 C11.401,8.781 11.269,8.818 11.085,8.818 L10.401,8.818 L10.401,8.306 L11.081,8.306 C11.253,8.306 11.401,8.333 11.401,8.493 z M11.321,7.626 C11.321,7.766 11.193,7.782 10.997,7.782 L10.401,7.782 L10.401,7.314 L10.997,7.314 C11.197,7.314 11.321,7.342 11.321,7.478 z" />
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
