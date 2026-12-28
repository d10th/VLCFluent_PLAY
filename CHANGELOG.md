# Changelog

all notable changes to PLAY are documented here.

changes since `v0.1.0.0`.

## `v0.3.4.0`

### Fixes

- **About section full width:** the About content now stretches across the Settings content column like every other category.
- **Episode metadata for year-tagged file names:** files named with a release year before the episode marker (e.g. `Show.2023.S01E01.…`) now resolve to the real show/episode titles — the year previously poisoned the TVMaze name query, which returned no matches.
- **Digital Wellbeing survives updates:** wellbeing settings and history now live in their own data file (migrated automatically from the old location) instead of the settings store that remove/reinstall cycles wipe — it no longer turns itself off and loses history.

## `v0.3.3.0`

### New

- **About section:** version, source link, and readable credits with licenses for the frameworks, playback engines, icon set, and online services PLAY is built on (MIT/LGPL/CC terms linked or shown in full where applicable).

### Fixes

- **System window menu:** right-clicking the title bar (or Alt+Space) now shows an in-app Fluent menu (Restore/Move/Size/Minimize/Maximize/Always on top/Close) instead of the legacy Win32 menu.
- **Settings categories scroll independently:** category list stays put while the content (with its header) scrolls.
- **Crash guard:** fixed a rare crash when the window closed while playback chrome was updating.

## `v0.3.2.0`

### New

- **Interface settings are now available** (previously marked "Not available"): system tray icon with transport context menu (close hides to the tray; "Start minimized to the tray" honoured), track-change popup (Always / When minimized / Never, with duration), playlist-as-tree in the queue dialog, window opacity, show-cover-art toggle, in-app file browser for Open Files, app icon that changes to the current track's cover, and fullscreen controls opacity + sensitivity.
- **Settings page:** the header now scrolls away with the content (no pinned shadow), while the category list keeps its own independent scroll.

### Fixes

- **Taskbar/media-key skipping:** Next/Previous from the system media controls (and in-app buttons) now consistently use the queue first, then the current list order — previously Next could be enabled in the media overlay yet do nothing after single-song playback. The queue dialog still shows only what you queued.
- **Crash guard:** fixed a rare crash when the window closed while playback chrome was updating (title-bar access on a closed window).

## `v0.3.1.0`

### Fixes

- **Compact-mode icons:** entering compact mode now uses the official Fluent Picture In Picture icon, returning from compact uses Window New, and Open Disc uses the Fluent CD icon. All are outline-weight matching their neighbours and render identically on Windows 10 and 11 (the compact button previously showed a broadcast glyph through font fallback, and fullscreen/return icons mixed two different glyph styles).

## `v0.3.0.0`

### New

- **Digital Wellbeing:** a new section below Playlists with opt-in, on-device listening/viewing summaries (daily totals, sessions, longest stretch, last 7 days), break and bedtime reminders, a high-volume nudge (PLAY's slider only — device sound pressure is not measured), and clear-history. An activity graph shows listening vs viewing over 7 or 30 days (daily bars) or 90 days (weekly bars).
- **Wellbeing in the immersive/fullscreen player:** the pulse icon next to the status icons (battery/network/clock) opens a quick-actions menu — today's totals, sleep timer (15/30/60/off), pause for a break, and jump to the full Wellbeing page — without leaving playback.
- **Post-update What's new popup:** after an update PLAY lands straight on Home and shows a short "What's new" dialog with the new entries, instead of routing to the welcome screen. First launch still shows the welcome/onboarding flow.
- **Library list view:** a grid/list toggle in the library header (persisted) switches media between tiles and compact rows (thumbnail, title, metadata, duration). Works on category pages, search results, and Home (one flat list instead of the category shelves).
- **Recents tabs:** the Recently played/added underline is now one pill that slides to the selected tab.

### Changes

- **Defaults:** fresh installs now start with the Acrylic window material, System theme, and System accent colour. Existing saved choices are unchanged.
- **Header shadow:** the drop shadow and fade strip under the sticky header are now almost invisible.

### Fixes

- **Setup screen mojibake:** the corrupted seek-arrow characters on the keyboard-shortcuts onboarding step (and a separator in Settings) render correctly again.
- **Album playback order:** playing an album (tile, hover Play, or Add to Queue) now queues tracks in disc/track release order instead of library order.
- **No automatic queues:** playing a single song no longer builds a queue from the current view — it plays just that song. Queues come from explicit collection plays or your own Add to Queue actions.
- **Transport icons:** fullscreen now uses one consistent corner-bracket icon everywhere (it previously switched glyphs after the first toggle), and the compact-mode button is a proper picture-in-picture icon (it previously showed a broadcast/cast glyph), sized to match the other transport icons.
- **Immersive readability:** the audio deck always sits on the cover gradient (with a dark fallback wash when sampling fails) so white text/controls stay readable in Light theme; header/status/deck foregrounds follow the surface, the header title is window-centered, and the cover no longer crowds the header.

## `v0.2.1.0`

### Fixes

- **Windows 10 icons:** every icon now renders on Windows 10. Font icons fall back from Segoe Fluent Icons (Windows 11-only) to Segoe MDL2 Assets, and all transport glyphs are native vector paths instead of SVG images, which Windows 10's renderer could not paint. The app icon images moved from SVG to PNG.
- **Tile play buttons:** the remaining folder/media tile templates now use the same filled play glyph as every other tile, so hover play buttons look identical everywhere (translucent surface, solid glyph, inverted when pressed).
- **Keyboard shortcuts:** Ctrl+O and playback shortcuts are handled without showing stray key badges ("F", "Ctrl+O") on focused buttons, and the Escape-to-exit path no longer crashes.
- **Light mode:** tile text on light surfaces is dark and readable again (white-on-white titles fixed).


### New

- **Compact / Miniplayer mode:** added an adaptive, Spotify-style compact player with three layouts depending on window size:
  - **Artwork:** ambient cover art, hover controls, waveform with timestamps, and a black title bar.
  - **Standard:** the regular miniplayer layout.
  - **Strip:** inline or bottom-row playback controls.
- **Lyrics overlay:** displays the current and next lyric lines over the artwork in Artwork mode.
- **Waveform seeking:** added waveform-based seeking to the compact player.
- **Compact window controls:** added a drag grip and full-width drag strip for repositioning the window.
- **Immersive player:** added Compact buttons to both immersive music decks.
- **Recents modes:** added Recently played and Recently added tabs. The selected mode is saved between sessions. Recently added uses file-added dates and is independent of playback history and library sorting.
- **Editable queues:** audio and video queues now support removing selected items and clearing the queue. The currently playing item is protected from removal.
- **Keyboard shortcut:** `Ctrl + O` now opens the file picker.
- **Filled Fluent icons:** updated the lyrics and like buttons with filled icon states. The lyrics button uses a text-quote glyph, while the like button switches between outline and filled states.
- **Accent-aware active states:** active icon states now use the live Windows system accent colour.
- **Tile hover controls:** play buttons now use a translucent background with a solid white glyph, which inverts when pressed.
- **Audio Now Playing card:** rebuilt the card to match the updated design.
- **Header shadow:** softened the header shadow to make it less visually prominent.
- **One-click publisher trust:** when an update is available and PLAY's signing certificate isn't trusted yet, the update dialog now offers "Trust publisher & install" — it downloads the published certificate, verifies its thumbprint, imports it to Trusted People (one UAC prompt), then opens the installer, instead of failing with `0x800B010A`.

### Fixes

- **Playback freeze and memory usage:** removed the per-tick brush refresh and self-requeueing preview loop responsible for playback freezes and memory usage reaching approximately 1 GB.
- **Play/pause button flicker:** fixed the button blinking across playback surfaces, including the video player.
- **Playback position tracking:** fixed an issue where outgoing tracks were not always stamped with the correct position and playback positions could leak between tracks.
- **Skip and resume behaviour:** Next, Previous, and playback completion now clear the outgoing track's position correctly.
- **Direct playback resume:** direct playback now resumes only the most recently active record.
- **Video titles:** immersive and fullscreen playback now display resolved episode titles instead of filenames.
- **Library video preview:** fixed video previews floating over the library header by moving them into the correct host container.
- **Light-mode text visibility:** fixed white-on-white elements by making tile and lyric brushes follow the page's resolved theme instead of the stale `PlayGlass.CurrentTheme` value.
- **Keyboard shortcut badges:** playback shortcuts are now gated to the player and handled through root `KeyDown`, without displaying shortcut badges.
- **Escape key crash:** fixed a null-reference crash when using Escape to exit playback through the keyboard shortcut handling path.
- **Tooltips:** replaced transparent tooltip surfaces with opaque card surfaces to prevent inconsistent acrylic compositing.
- **Compact artwork controls:** removed the duplicate lyrics button from Artwork mode.
- **Back-to-top button:** anchored the button to the bottom of the viewport so it no longer overlaps the Open file(s) control.
