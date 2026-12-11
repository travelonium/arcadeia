import '../styles/base.css';
import '../styles/audio/theme.css';
import '../styles/video/captions.css';
import '../styles/video/theme.css';
import '../styles/buttons.css';

import { cn } from '../lib/resolve-class-name';

export function Button({ className, ...props }) {
    return <button className={cn('media-button', className)} {...props}/>;
}
