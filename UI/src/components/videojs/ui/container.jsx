/** @jsxImportSource react */

import '../styles/base.css';
import '../styles/audio/theme.css';
import '../styles/video/captions.css';
import '../styles/video/theme.css';
import '../styles/container.css';
import { Container as ContainerPrimitive } from '@videojs/react';

import { cn } from '../lib/resolve-class-name';

export function Container({ children, className, ...props }) {
    return (<ContainerPrimitive className={cn('media-skin', 'media-container', className)} {...props}>
      {children}
    </ContainerPrimitive>);
}
