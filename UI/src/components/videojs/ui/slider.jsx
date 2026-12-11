import '../styles/base.css';
import '../styles/audio/theme.css';
import '../styles/video/captions.css';
import '../styles/video/theme.css';
import '../styles/sliders.css';

import { cn } from '../lib/resolve-class-name';

export function SliderTrack({ className, ...props }) {
    return <div className={cn('media-slider-track', className)} {...props}/>;
}

export function SliderFill({ className, ...props }) {
    return <div className={cn('media-slider-fill', className)} {...props}/>;
}

export function SliderBuffer({ className, ...props }) {
    return <div className={cn('media-slider-buffer', className)} {...props}/>;
}

export function SliderThumb({ className, ...props }) {
    return <div className={cn('media-slider-thumb', className)} {...props}/>;
}
