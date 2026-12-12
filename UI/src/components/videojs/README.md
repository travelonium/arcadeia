# Video.js 10 skin

The player UI that `VideoPlayer` renders. Video.js 10 has no plugin system and no
bundled skin to configure: the skin is source that lives in the project and is
edited in place. This folder holds that source and Arcadeia's additions to it.

## Where the files come from

`styles/`, `ui/` and `video/` are the default video skin of `@videojs/react`
**10.9.0**, taken from the registry at `https://shadcn.videojs.org/r/react/css/`
(items `video` and `video-css`). The registry ships TypeScript; the files here
are the same source with the types stripped, JSX kept and imports made relative.
`lib/resolve-class-name.js` is written by hand so that the skin needs no extra
class name package.

Arcadeia's own:

| Path | What it is |
| --- | --- |
| `ab-loop/` | A–B loop and the Loop button |
| `quality/` | The quality playing beside the cog, and switching to a picked quality at once |
| `lib/render-popup.jsx` | Renders a menu popup so that `inert` works on a React before 19 too |
| `lib/testing.js` | `standIn()`, what jsdom lacks for the player to mount in tests |
| `video/layout/controls.css` | Which controls are dropped when the player is narrow or touch only |

## Edits to the registry files

Keep these when bringing in a newer version of the skin:

- `ui/time-slider.jsx`: renders its `children` inside the slider (for the A–B
  marks), and renders the thumbnail with `fetchPriority` named as the React in
  use knows it, which one before 19 warns about.
- `ui/settings-menu.jsx`: takes a `hint` shown beside the cog; popup rendered
  with `renderPopup`.
- `ui/context-menu.jsx`: popup rendered with `renderPopup`.
- `ui/quality-menu.jsx`: labels its options with `formatRendition`.
- `video/menus/settings-menu.jsx`: passes `<QualityPlaying />` as the `hint`.
- `video/layout/controls.jsx`: seeks by 30 seconds instead of 10, wraps the time
  slider in `ABLoopSlider` with `ABLoopMarks`, adds the A–B and Loop buttons, and
  imports `controls.css`.
- `video/behaviors/playback-hotkeys.jsx`: has no shortcuts for the arrow keys,
  which are the library's (see Keys below).
- `video/skin.jsx`: wraps the controls in `ABLoopProvider`, and adds
  `ABLoopStatus` and `QualityAtOnce`.
- `styles/menus.css`: the height a menu may reach is
  `var(--media-menu-max-height, …)` in place of a fixed one. `stylesheet.scss`
  sets it so that a menu may use the room above the controls.

The skin's CSS is in cascade layers, which unlayered Bootstrap rules would win
over. `stylesheet.scss` undoes that inside `.video-player .media-container`.

## Keys

The library listens for keys on the document and asks the player for what they
do through methods of `VideoPlayer`: space and K play or pause, M mutes, F goes
full screen, and the left and right arrows seek, further with shift or command.
The up and down arrows go to the previous and the next item.

The skin has shortcuts of its own, which work while the focus is inside the
player. Those for the arrow keys are taken out, as they would seek by another
step and change the volume. `VideoPlayer` keeps a key the player has acted on,
such as space on a focused button or an arrow on the progress bar, from reaching
the library, which would act on it a second time.

## A–B loop

1. Press **A–B** in the control bar.
2. Click or tap the progress bar to mark A, then B. Points picked in reverse are
   put in order; they must be at least 0.1 seconds apart.
3. Playback repeats the highlighted range. If paused, press Play to begin.
4. Press **A–B** again to clear the range or cancel picking.

The **Loop** button beside it repeats the whole video and turns yellow while on.
Turning it on clears an A–B range; starting an A–B range turns it off. It stays
on across source changes until turned off.

Keyboard: press A–B, seek with the progress bar's arrow keys, and press Enter or
Space to mark each point. Escape on the progress bar clears the loop. Seeking
outside an active loop returns to A.

The loop resets when a source loads and is unavailable while the duration is
unknown, infinite or zero. It goes by media seeks, the `timeupdate` and `seeked`
events and a 30 ms check during playback, so it's neither sample accurate nor
gapless.

## Tests

From `UI`: `npm test -- src/components/videojs`. They mount the actual player and
skin in jsdom with `standIn()`.
