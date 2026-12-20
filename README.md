# PLAY

PLAY is a media player for watching videos, listening to music and managing a media library. it brings these things together, but audio and video don't have to work in exactly the same way. each has its own controls, settings and player experience.

on Windows, PLAY uses Windows Media Foundation by default. libVLC is also available, either as the selected engine or as a fallback. in Automatic mode, PLAY tries the Windows engine first and uses libVLC when the source can't be opened. changing the selected engine requires a restart.

## playback

you can open individual files, folders, network streams, discs and capture devices. folders can be played recursively or with only their direct contents. files and folders can also be dragged into PLAY, opened with `Ctrl + O`, or launched through Windows' **Open with** option.

network playback supports HTTP, HTTPS, RTSP and adaptive streams.

playback includes:

- queue and playlists
- shuffle, repeat, repeat-one and stop-after-each
- playback speed and precise seeking
- seek-thumbnail previews
- sleep timer for audio
- timeshift folder and granularity settings
- pause when another application uses audio
- damaged AVI repair
- MKV audio preload

audio and video have separate feature sets and transports. the controls available while listening to music are not simply the video controls with a few things removed.

## video

video settings cover picture adjustments, playback behaviour and how the video fits into the player window.

picture adjustments include brightness, contrast, saturation, hue and gamma. you can also change the aspect ratio, set a custom ratio, crop the picture, use a custom crop or zoom in.

other video options include:

- deinterlacing and deinterlacing method
- hardware decoding and decoding threads
- start video in fullscreen
- scale video to the window
- resize the window to fit the video
- pause when minimised
- disable the screensaver during playback
- wallpaper mode
- preferred quality

snapshots have their own settings for the destination folder, filename, format, size and sequential numbering. there is also a snapshot preview.

PLAY supports chapters and bookmarks, default audio and subtitle tracks, menu language selection, and audio-track and subtitle delays.

## audio and music

the music player has a separate set of controls and a different way of presenting playback.

audio settings include output-device selection, speaker setup, passthrough, Dolby surround, resampling quality, loudness normalisation, night mode and ReplayGain. libVLC also provides the spatializer and pitch controls.

the equalizer has ten bands, presets and a preamp.

music seeking uses a BPM waveform. this isn't just a decorative waveform, PLAY analyses the energy of each track, uses that analysis for the waveform and caches the result. a beat pulse is also available. video keeps a regular seek slider.

cover art is used throughout the music player. its colours inform the immersive backdrop gradient in both Light and Dark themes, as well as the accent colour used for the playhead and slider heads. transport icons use flat, filled glyphs.

the player can be used in Immersive, Full Screen and Compact PiP modes. Compact View has a music panel for audio and a video slider for video. the player can also hide its controls automatically, and the video transport layout can be customised.

other playback elements include:

- Now Playing card
- persistent playback strip on other pages
- synced lyrics, with a line that can be tapped to seek to that point
- labelled unsynced lyrics
- Apple-style distance fading for lyrics

## library

the Home library is organised into Movies, Shows, Anime, Music, Other videos and Folders. Recents are separated by category, and each category has its own **Show more** option.

PLAY sorts television content into shows, seasons and episodes. it recognises naming patterns such as `SxxExx`, `1x02` and `Ep.`, as well as `Book` folders and absolute episode numbering. anime detection is included too. shows with the same name are kept separate using their TVMaze IDs, so one show doesn't get mixed up with another just because their names match.

music has its own organisation. albums are classified as Singles, EPs or Albums based on how many tracks are in the library. there are also Liked songs, Artists, Albums and Genres views. track and disc ordering are preserved.

folder browsing follows the way folders work in File Explorer, with subfolders first and a back stack for moving through locations. PLAY can keep track of selected folders and prune records that point to folders that are no longer available.

library options include:

- Library order, A–Z, Z–A, Recently played and Artist sorting
- Refresh, which always rescans the library
- online lookups during refresh when connected and enabled
- title-bar search, which collapses to an icon when the window gets narrow
- Smart Resume, separated by media type
- a video resume card on Home and an audio resume card in Music
- saved playback positions and history controls
- **Never remember** matching media

## online metadata

online metadata is off by default. enabling it requires both settings to be turned on:

- Privacy → **Fetch titles and cover art from the internet**
- Library → **Fetch titles and artwork: From the internet**

for songs, PLAY checks MusicBrainz, then scored iTunes results, then Deezer. TVMaze is used for shows and episodes, while movies use iTunes and Wikipedia.

items that haven't been resolved are tried again on every launch until they resolve. PLAY also cleans promotional junk out of tags, reads `Artist – Title` from filenames where possible, and shares album and cover information between tracks in the same group.

## subtitles

PLAY supports embedded subtitles, adjacent subtitle files that load automatically, and online subtitle search and download.

for adjacent files, PLAY uses filename matching and can also look in additional folders.

subtitle appearance and behaviour can be adjusted through:

- font, size and bold
- text and background colours
- opacity
- outline and shadow
- position and delay
- encoding and text direction

subtitles can be displayed through Windows captions or PLAY's own overlay.

## interface and settings

settings are split into thirteen categories:

1. General
2. Interface
3. Privacy
4. Controls
5. Playback
6. Video
7. Audio
8. Subtitles
9. Library
10. Network
11. Performance
12. Recording
13. About

the first-run experience includes a Welcome and What's New screen, followed by a three-step onboarding process. it covers folder selection, material, theme and accent choices, and keyboard shortcuts. the folder picker supports selecting multiple folders.

PLAY supports Mica, Mica Alt and Acrylic materials across the application, including dialogs and menus. themes include Light, Dark and System, with custom accent colours and custom skins.

other interface options include:

- always on top
- system tray icon
- start minimised or in Compact View
- remember window placement
- custom keyboard shortcuts and skip amounts
- mouse-wheel actions and click behaviours
- semantic settings search

network settings cover proxy configuration, certificate verification and buffering. there are also recording options, performance toggles, logging levels and formats, developer mode and crash logs.

PLAY integrates with Windows System Media Transport Controls (SMTC). it also supports Last.fm scrobbling, including an offline queue, and checks for updates through its GitHub `.appinstaller` feed.

## known limitations

there are a few things that depend on the playback engine or on external requirements:

- ASS-ignore isn't available with the libVLC engine.
- Blu-ray BD-J menus can't run because PLAY doesn't include a Java runtime.
- some libVLC DSP options only refresh when the player is rebuilt.

## installing PLAY

test builds are published on the [GitHub Releases page](https://github.com/d10th/VLCFluent_PLAY/releases).

each release includes a signed `.msixbundle` for x64 and ARM64, the `PLAY.appinstaller` file, the public test certificate and `PLAY-Installer.zip`. the individual x64 and ARM64 `.msix` packages are also uploaded separately for anyone who prefers a single-architecture download.

the simplest way to install PLAY is to download and extract `PLAY-Installer.zip`, then run `Install-PLAY.cmd`. the installer contains both supported architectures, so it can install the package that matches your PC without downloading anything else. it also trusts the test certificate, verifies the package and installs PLAY. you don't need to enable Developer Mode.

prefer a smaller download? `PLAY-Installer-Online.zip` is just the installer script and certificate (a few kilobytes). run `Install-PLAY.cmd` from it and PLAY detects your PC's architecture, downloads only that architecture's package (about 150 MB instead of the full bundle), verifies it, trusts the certificate and installs.

if you'd rather install it yourself, use `PLAY.appinstaller` instead of opening the `.msix` file directly. the App Installer file selects the right architecture and handles future updates.

before installing, trust `PLAY-Test-Signing.cer`. the [installation guide](docs/INSTALL.md) covers the steps and includes troubleshooting information.

> **a note about the certificate:** these are development-signed test builds, not Microsoft Store releases. never share or distribute the private signing key.

## building PLAY

you'll need the .NET 10 SDK and the Windows App SDK workloads installed.

build for x64:

```powershell
dotnet build VLCFluent.csproj -c Release -p:Platform=x64
```

build for ARM64:

```powershell
dotnet build VLCFluent.csproj -c Release -p:Platform=ARM64
```

PLAY includes LibVLC 3.0.24 runtimes for both x64 and ARM64 in the `VLC` directory. for version details, source information and third-party licence notices, see `VLC\README.txt`, `COPYING.txt` and `THANKS.txt` in the relevant runtime folders.

## publishing a release

releases are built and published through the Release GitHub Actions workflow. the workflow builds on a GitHub runner and uploads the release files from there, rather than relying on a local upload.

the repository needs these secrets configured:

- `PLAY_SIGNING_PFX_BASE64`
- `PLAY_SIGNING_PFX_PASSWORD`

to start a release, run:

```powershell
gh workflow run release.yml -f version=1.0.1.0
```

you can also build and publish from your local machine:

```powershell
.\build\Publish-Release.ps1 -Version 1.0.1.0
```

both methods build a self-contained MSIX package for each architecture, sign the packages, generate `PLAY.appinstaller` and publish the release. the App Installer feed is uploaded last.

make sure the version number increases with every release. Windows uses it to determine whether an installed app can be updated. the publishing script also updates `Identity/@Version` in `Package.appxmanifest` to match the version supplied.

## a final note

PLAY is still being developed. the releases are provided for testing, and things may change as the project moves forward.
