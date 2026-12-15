# Music build-out reference (Spotify Home)

User-supplied screenshot (attached in chat 2026-12-15; drop the image at
`docs/references/spotify-home.png` alongside this note). Keep for the full
music feature build-out. Elements to carry over, adapted to PLAY:

## Layout

- **Top bar**: back/forward, search field ("What do you want to play?"),
  home button, right-side actions (notifications, friends, profile).
  PLAY equivalent: existing title-bar search + status cluster; keep the
  centred search pill.
- **Filter chips** under the top bar: All / Music / Podcasts / Audiobooks.
  PLAY equivalent: Home section chips or Music-section filters
  (All / Music / Playlists …) once those exist.
- **Left library rail**: narrow icon rail with pinned playlists/albums
  (thumbnail + tiny label), "+" to add. PLAY equivalent: the hamburger
  drawer stays primary; consider a pinned-items rail inside Music only
  (favorite albums/playlists) rather than a global rail.
- **Center rows**: titled horizontal rows with "Show all" on the right —
  "Afro Moods and Moments", "Episodes you might like",
  "Black Music Around the World". Each row: compact square cards
  (cover, 1–2 line title, 2-line subtitle, ellipsis). This is the model
  for PLAY's categorized Home rows.
- **Right Now Playing panel**: large artwork, track title + artists,
  close/add buttons, **Lyrics preview** card (red-tinted, lyric lines),
  **Related music videos** horizontal cards (16:9 thumbs, title + artists),
  "About the artist" section. PLAY equivalents: a details pane for the
  playing track (artwork, artist/album, lyrics preview from synced/
  embedded lyrics, related videos from the library by same artist).
- **Bottom player bar**: current track (title/artist) bottom-left with
  progress scrubber, transport controls centered with
  current/total time, right-side icons (lyrics, queue, connect, volume,
  miniplayer, fullscreen). PLAY equivalent: existing transport styled as
  a persistent bottom bar in the Music section.

## Card style notes

- Square covers, modest size (not oversized), title semi-bold directly
  under cover, subtitle smaller grey, both ellipsized.
- Section titles ~16px semibold with small "Show all" text button.
- Dark theme throughout; artwork provides the color.
- Featured/movie/show cards (separate reference): full-bleed artwork with
  bottom gradient and white title/meta overlaid — already implemented for
  Movies/Shows in PLAY.

## PLAY mapping (future music build-out)

1. Home/Music rows: Recently played, Albums, Artists, Genres, Playlists,
   Favorites — compact music cards with artist subtitle.
2. Now Playing side panel: artwork, title/artist/album, lyrics preview,
   related library videos by same artist.
3. Persistent bottom transport in Music context.
4. Left pinned rail inside Music: favorite albums/playlists.
