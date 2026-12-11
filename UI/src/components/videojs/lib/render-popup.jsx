import { version } from 'react';

// React takes inert as any other attribute until its version 19, where it's one that is or isn't
const LEGACY = Number.parseInt(version, 10) < 19;

/**
 * Renders a popup of the skin, which is inert while it's closed. A React before 19 leaves the
 * attribute out unless it's given as a text, and says so every time the popup is rendered.
 */
export function renderPopup({ inert, ...props }) {
    return <div {...props} inert={inert ? (LEGACY ? '' : true) : undefined}/>;
}
