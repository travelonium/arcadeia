/** @jsxImportSource react */

import '../styles/base.css';
import '../styles/audio/theme.css';
import '../styles/video/captions.css';
import '../styles/video/theme.css';
import '../styles/buttons.css';
import { CastButton as CastButtonPrimitive } from '@videojs/react';
import { CastEnterIcon as CastEnterIconPrimitive, CastExitIcon as CastExitIconPrimitive } from '@videojs/react/icons';

import { Button } from './button';
import { cn, resolveClassName } from '../lib/resolve-class-name';

export function CastButton({ className, ...props } = {}) {
    return (<CastButtonPrimitive render={<Button />} className={(state) => cn('media-cast-button', resolveClassName(className, state))} {...props}>
      <CastEnterIconPrimitive className={cn('media-button-icon', 'media-cast-button-enter-icon')}/>
      <CastExitIconPrimitive className={cn('media-button-icon', 'media-cast-button-exit-icon')}/>
    </CastButtonPrimitive>);
}
