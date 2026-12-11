/** @jsxImportSource react */

import '../styles/base.css';
import '../styles/menus.css';
import { ChevronIcon as ChevronIconPrimitive } from '@videojs/react/icons';

import { cn } from '../lib/resolve-class-name';

export function MenuChevron({ back = false, className } = {}) {
    return (<ChevronIconPrimitive className={cn(back ? 'media-menu-back-chevron' : 'media-menu-forward-chevron', className)}/>);
}
