
import { AudioTrackMenu } from '../../ui/audio-track-menu';
import { CaptionsSubmenu } from '../../ui/captions-submenu';
import { PlaybackRateSubmenu } from '../../ui/playback-rate-submenu';
import { QualityMenu } from '../../ui/quality-menu';
import { QualityPlaying } from '../../quality';
import { SettingsMenu } from '../../ui/settings-menu';

export function VideoSettingsMenu(props = {}) {
    return (<SettingsMenu hint={<QualityPlaying />} {...props}>
      <QualityMenu />
      <AudioTrackMenu />
      <PlaybackRateSubmenu />
      <CaptionsSubmenu />
    </SettingsMenu>);
}
