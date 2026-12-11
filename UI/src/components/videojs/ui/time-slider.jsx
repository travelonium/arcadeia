/** @jsxImportSource react */

import '../styles/base.css';
import '../styles/audio/theme.css';
import '../styles/video/captions.css';
import '../styles/video/theme.css';
import '../styles/popups.css';
import '../styles/sliders.css';
import { Slider as SliderPrimitive, TimeSlider as TimeSliderPrimitive } from '@videojs/react';
import { SpinnerIcon as SpinnerIconPrimitive } from '@videojs/react/icons';

import { SliderBuffer, SliderFill, SliderThumb, SliderTrack } from './slider';
import { cn, resolveClassName } from '../lib/resolve-class-name';

// React 18 knows nothing of the priority an image is fetched with, which the thumbnail is given
// whether it has one or not, and says so of every one it's shown
function renderImage({ fetchPriority, ...props }) {
    return <img {...props} {...(fetchPriority ? { fetchpriority: fetchPriority } : null)}/>;
}

export function TimeSlider({ children, className, previewOverflow = 'visible', renderThumbnail = renderImage, ...props } = {}) {
    return (<TimeSliderPrimitive.Root className={(state) => cn('media-slider', 'media-time-slider', resolveClassName(className, state))} {...props}>
      <TimeSliderPrimitive.Chapters className={'media-time-slider-chapters'} renderChapter={(props) => (<div className={'media-time-slider-chapter'} {...props}>
            <TimeSliderPrimitive.Track render={<SliderTrack />} className={'media-time-slider-chapter-track'}>
              <TimeSliderPrimitive.Buffer render={<SliderBuffer />} className={'media-time-slider-chapter-layer'}/>
              <TimeSliderPrimitive.Fill render={<SliderFill />} className={'media-time-slider-chapter-layer'}/>
            </TimeSliderPrimitive.Track>
          </div>)}></TimeSliderPrimitive.Chapters>
      <TimeSliderPrimitive.Thumb render={<SliderThumb />} className={'media-time-slider-thumb'}/>
      {children}
      <TimeSliderPrimitive.Preview className={'media-slider-preview'} overflow={previewOverflow}>
        <SliderPrimitive.Thumbnail.Root className={cn('media-slider-preview-content', 'media-popup-surface', 'media-slider-thumbnail')}>
          <SliderPrimitive.Thumbnail.Image render={renderThumbnail} className={'media-slider-thumbnail-image'}/>

          <SpinnerIconPrimitive className={'media-slider-thumbnail-spinner-icon'}/>
        </SliderPrimitive.Thumbnail.Root>
        <div className={cn('media-slider-preview-content', 'media-time-slider-preview-content')}>
          <TimeSliderPrimitive.ChapterTitle className={'media-time-slider-chapter-title'}/>
          <TimeSliderPrimitive.Value className={'media-time-slider-value'} type="pointer"/>
        </div>
      </TimeSliderPrimitive.Preview>
    </TimeSliderPrimitive.Root>);
}
