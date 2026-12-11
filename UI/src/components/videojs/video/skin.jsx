/** @jsxImportSource react */

import '../styles/video/base.css';
import './skin.css';

import { BufferingIndicator } from '../ui/buffering-indicator';
import { Container } from '../ui/container';
import { ContextMenu } from '../ui/context-menu';
import { ErrorDialog } from '../ui/error-dialog';
import { Poster } from '../ui/poster';
import { Title } from '../ui/title';
import { cn } from '../lib/resolve-class-name';
import { ABLoopProvider, ABLoopStatus } from '../ab-loop';
import { QualityAtOnce } from '../quality';

import { VideoGestures } from './behaviors/gestures';
import { VideoHotkeys } from './behaviors/hotkeys';
import { VideoStatusIndicators } from './display/status-indicators';
import { DefaultVideoControls } from './layout/controls';

export function VideoSkin({ children, className, renderPoster, renderThumbnail, ...props } = {}) {
    return (<Container className={cn('video-skin', className)} data-theme="default" data-preset="video" {...props}>
      {children}
      <Poster renderImage={renderPoster}/>
      <BufferingIndicator />
      <ErrorDialog />
      <Title />

      <ABLoopProvider>
        <DefaultVideoControls renderThumbnail={renderThumbnail}/>
        <ABLoopStatus />
      </ABLoopProvider>

      <QualityAtOnce />
      <VideoHotkeys />
      <VideoGestures />
      <VideoStatusIndicators />
      <ContextMenu />
    </Container>);
}
