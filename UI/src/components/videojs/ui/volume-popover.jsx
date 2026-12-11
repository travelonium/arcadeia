/** @jsxImportSource react */

import '../styles/base.css';
import '../styles/audio/theme.css';
import '../styles/video/captions.css';
import '../styles/video/theme.css';
import '../styles/popups.css';
import { VolumePopover as VolumePopoverPrimitive } from '@videojs/react';

import { ButtonTooltip } from './button-tooltip';
import { MuteButton } from './mute-button';
import { VolumeSlider } from './volume-slider';
import { cn } from '../lib/resolve-class-name';

export function VolumePopover({ className, showTooltip = false, side = 'top', orientation = 'vertical', ...props } = {}) {
    return (<VolumePopoverPrimitive.Root openOnHover delay={200} closeDelay={100} side={side} {...props}>
      <ButtonTooltip delay={0} disabled={!showTooltip} sticky side="top">
        <VolumePopoverPrimitive.Trigger render={<MuteButton className={cn(className)}/>}/>
      </ButtonTooltip>
      <VolumePopoverPrimitive.Popup className={cn('media-popup', 'media-popup-safe-area', 'media-popup-transition', 'media-popup-surface', 'media-volume-popover')}>
        <VolumeSlider orientation={orientation}/>
      </VolumePopoverPrimitive.Popup>
    </VolumePopoverPrimitive.Root>);
}
