Bundled LibVLC runtimes

Version: 3.0.24
Windows x64 source: https://download.videolan.org/pub/videolan/vlc/3.0.24/win64/vlc-3.0.24-win64.zip
Windows ARM64 source: https://download.videolan.org/pub/videolan/vlc/3.0.24/winarm64/vlc-3.0.24-winarm64.zip
License information: COPYING.txt in each architecture folder

The app bundles LibVLC libraries and plugins for x64 and ARM64. The project
selects the matching VLC folder from its RuntimeIdentifier during the build.
Update both folders from the corresponding official VideoLAN release when
upgrading LibVLC.
