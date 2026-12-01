# Ideas and side tasks

A dump for ideas and small side tasks that are not part of any issue yet. Nothing here is decided or scheduled. When one is picked up, it becomes a GitHub issue and leaves this list.

Add new entries at the end of their section, one line each, with the date and where the idea came from.

## Player

- **Auto-hide the controls over the video.** Hide the overlay blocks after a few seconds without mouse movement, and show them again on movement. Low priority. (2026-10-28, ZiL, while building the overlay)

## Explorer

- **Drag-select (rubber band) and F2.** Windows Explorer has both; F2 clashes with the F1–F12 tag keys, so it would need its own idea of what F2 does here. (2026-10-31, left out of #19)
- **Open the next clip of the list from the editor.** Shift+Right / Shift+Left could move through the filtered list without going back to it. (2026-10-31, while building #19)

## Review


## Tags

- **Export the vocabulary to a tags file.** `tags.json` is written once and never follows Tag Manager changes; an export button would write the current vocabulary in the same format, to share or back up. (2026-11-26, while building #65)
- **Colours and hotkeys in the tags file.** The format only has names, pick one/many and required for now. (2026-11-26, while building #65)

## Release

- **Smaller installer.** The first package is about 110 MB (self-contained .NET, Avalonia, and every LibVLC plugin). Leaving out LibVLC plugins Yeetle never uses (streaming, visualisations, subtitles renderers…) and trimming could cut it a lot. (2026-11-27, while building #22)

## Scanning

- **OBS open blocks every import.** Spec §4 skips any file found while OBS is running, so a streamer who keeps OBS open between streams never gets new clips in, and the first-start setup finds nothing to review. Only the newest file (or files modified in the last minutes) is likely still recording; the rest could be imported. To decide with ZiL. (2026-12-01, while testing #107)
