/** @jsxImportSource react */

import '../styles/base.css';
import '../styles/audio/theme.css';
import '../styles/video/captions.css';
import '../styles/video/theme.css';
import '../styles/poster.css';
import { Poster as PosterPrimitive } from '@videojs/react';

import { cn, resolveClassName } from '../lib/resolve-class-name';

export function Poster({ children, className, renderImage, ...props } = {}) {
    return (<PosterPrimitive.Root className={(state) => cn('media-poster', resolveClassName(className, state))}>
      <PosterPrimitive.Image render={renderImage} className={'media-poster-image'} {...props}/>

      {children}
    </PosterPrimitive.Root>);
}
