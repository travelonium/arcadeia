/** @jsxImportSource react */

import '../styles/base.css';
import '../styles/audio/theme.css';
import '../styles/video/captions.css';
import '../styles/video/theme.css';
import '../styles/sliders.css';
import { VolumeSlider as VolumeSliderPrimitive } from '@videojs/react';

import { SliderFill, SliderThumb, SliderTrack } from './slider';
import { cn, resolveClassName } from '../lib/resolve-class-name';

export function VolumeSlider({ className, ...props } = {}) {
    return (<VolumeSliderPrimitive.Root className={(state) => cn('media-slider', 'media-volume-slider', resolveClassName(className, state))} thumbAlignment="edge" {...props}>
      <VolumeSliderPrimitive.Track render={<SliderTrack />}>
        <VolumeSliderPrimitive.Fill render={<SliderFill />}/>
      </VolumeSliderPrimitive.Track>
      <VolumeSliderPrimitive.Thumb render={<SliderThumb />} className={'media-volume-slider-thumb'}/>
    </VolumeSliderPrimitive.Root>);
}
