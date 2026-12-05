# Yeetle — Product & Technical Specification v0.2

> Snapshot of the living spec as of 2026-10-27. Product owner: ZiL. Decisions recorded here were confirmed on 2026-10-10.
> When the spec changes, update this file in the same pull request as the code that depends on it.

## 1. Overview

Yeetle is a free, open-source Windows desktop app that lets content creators review a pile of new clips one at a time, decide Keep / Yeet / Skip, tag them, and find them again later in a virtual library they can drag straight into their editor. The name comes from yeet: watch a clip, decide, and yeet what you don't keep (working name: Yeeter).

This document supersedes the ChatGPT spec v0.1. Anything not yet decided is listed in section 17.

**Target user.** Streamers and video creators who end a stream or recording session with tens to a few hundred clips in a folder (usually from OBS) and later edit in Premiere Pro, DaVinci Resolve or similar. Libraries grow over time, but a single review session is expected to be in the tens to low hundreds of clips, not thousands.

**The product promise.** Finish a stream with a pile of clips and, with almost no waiting, turn it into a clean, searchable personal library — without Yeetle ever touching your files unless you explicitly ask it to.

**Invariants** (protected above everything else):

1. Scanning, playing, tagging, filtering and browsing never modify a file.
2. Delete and rename only happen after an explicit, honest confirmation, and every result (success or failure) is recorded.
3. User metadata (tags, markers, decisions) is never silently lost: no automatic DB resets, backups before risky operations, crash-safe sessions.
4. Yeet means hidden in Yeetle, not deleted. Skip means not decided yet.
5. The library is virtual: Yeetle's organization comes from tags, never from folders.
6. Dragging clips out hands other apps the real files, as a copy.
7. The review loop must feel instant (target: next clip playing in under 150 ms).
8. The whole UI responds at once (#78): a click shows its page or window first, slow work follows in the background, and what is still loading shows as pulsing placeholders or a thin progress bar.

## 2. Scope

The work runs in four stages: a technical POC, an MVP for ZiL and beta testers, a public v1.0, then later releases. Nothing is publicly released before v1.0.

| Stage | Purpose | Contents |
| --- | --- | --- |
| POC | Prove the risky tech before building UI | Video playback in Avalonia (clip switch under 150 ms, 4x speed, audio-track switching, overlay test), thumbnail extraction (tried, then postponed: see `docs/THUMBNAILS.md`), drag-out of real files into Premiere and Explorer |
| MVP | Full core loop, tested by ZiL and beta testers | Source folders + scanning, review sessions (Keep/Yeet/Skip, tags, markers, sticky tags, undo, progress counter, carousel badges, crash recovery), boxes-and-tags model with a Tag Manager, type-to-tag, hotkeys, Explorer (filters, multi-select, edit, wipe data, drag-out, Windows context menu, marker window), session summary with delete + rename prompts, Recycle Bin delete, rename + restore, migrations + backups, settings, EN/FR, in-app one-click updates (usage statistics and donation prompts moved to v1.0, #21) |
| v1.0 public | Ready for strangers | Code signing, polished visual design, final Tag Manager UX, privacy notice (on GitHub, no website: #30), performance tuning from beta feedback |
| Later | Nice to have | Clip thumbnails (needs FFmpeg shipped with the app, see `docs/THUMBNAILS.md`), move/rename detection (file fingerprint), relocate a source folder, Premiere/Resolve marker export, folder-to-tag rules, tag merge, file watcher, macOS |

**Explicit non-goals.** Cloud storage, accounts, collaboration, an integrated video editor or trimmer, AI auto-tagging, re-review *sessions* over old clips (old clips are edited one by one in Explorer instead), separate libraries per game, full-screen playback (theatre mode only), and any import of markers into editing software.

## 3. Core concepts and clip states

A clip carries two independent states that are never merged into one: where the file stands on disk, and what the user decided about it.

| Concept | Meaning |
| --- | --- |
| Source folder | A folder the user points Yeetle at, with an "include subfolders" option. Any number of them, merged into one library. |
| Clip | One video file known to the database: source folder + path inside it, size, last-modified date, recording date, duration, original filename, tags, markers, states. |
| Session | A review run over undecided clips, oldest first. Held in memory, journaled to the DB, committed or discarded at the end. |
| Tag / Box | The tagging vocabulary (section 6). |
| Marker | A labelled timestamp inside one clip. |

**File state** (from scanning, never from the user):

| State | Meaning |
| --- | --- |
| Present | File found where expected. |
| Missing | Its source folder is reachable but the file is not there. Metadata is kept. |
| Offline | Its whole source folder is unreachable (unplugged drive, network down). Clips are left untouched, not marked Missing. |
| Deleted | Yeetle deleted it at the user's request. The record and its metadata stay. |
| Needs attention | The record or file could not be read properly. Shown with all readable data; the user wipes or rescans it manually. |

**Decision** (from the user):

| Decision | Meaning |
| --- | --- |
| New | Never decided. Appears in sessions. Skipping keeps a clip New. |
| Kept | Wanted. Default view of the Explorer. |
| Yeeted | Unwanted. Shown in the Explorer by default like every decision (#134), and hidden by unticking it in the Decision filter; file untouched unless the user deletes it. Can be set back to Kept from the Explorer. |

A removed source folder is a third, separate thing: its clips are hidden (folder marked Hidden), keeping their decisions, tags and markers in case the folder is added again (#135). That is a property of the folder, never a clip decision.

## 4. Library and scanning

Yeetle reads the user's folders and records what it finds; it never writes to them during a scan.

**Source folders.** Any number. Each scans its root only by default, with an "include subfolders" checkbox that treats the whole tree as one folder. Users may pre-organize folders however they like (by game, date, stream); Yeetle does not care. Each clip's path is stored relative to its source folder, so a drive-letter change later only means updating one folder path.

**Supported files.** An editable extension list in Settings, defaulting to mp4, mkv, mov, flv, ts, webm, avi. Not "anything VLC can open", which would include music and images.

**When scans run.** At app start, when a session starts, when the window regains focus (at most once per minute), and from a Rescan button. A scan of a few thousand files on a local drive takes well under a second, so it runs in the background without a loading screen.

**Identity in the MVP.** A clip is its path inside its source folder. Moving or renaming a file outside Yeetle makes the old record Missing and the file at its new place New, even if it is the same video. Renames done by Yeetle update the path directly. If a file at a known path has a different size or date, it stays the same clip, its details are refreshed, and it is listed in the scan summary. Move/rename detection with a file fingerprint is a later feature.

**Recording date.** The file's last-modified date. Never parsed from the filename, since users rename files. This date drives session order, Explorer order and renamed filenames. Reading the recording time stored inside the video would need FFmpeg, which is postponed with thumbnails (#5, `docs/THUMBNAILS.md`); in the POC, the time ShadowPlay stores there was the save time anyway, which is when the file was last modified.

**Duration.** Read with LibVLC, which already ships for playback, in the background after the scan so the scan itself stays fast.

**Files still being written.** A file modified less than 10 seconds ago is not imported in that scan; Yeetle shows a notice ("1 file looks like it is still recording") and picks it up on a later scan. OBS may stay open.

**While live (#141).** While the user is live streaming, scanning pauses, so the stream never shares the disk with Yeetle. Live is read every 5 seconds from OBS's own log of the run (`%APPDATA%\obs-studio\logs`, the newest file: a "==== Streaming Start" line after the last "==== Streaming Stop"); local and read-only, no network. A red Live badge in the top bar glows and pulses slowly (held still with Reduce motion) and says "Scanning disabled while live"; when the stream ends, a scan runs. Settings › Library › "Scan while live" (off by default) lets scanning go on during the stream, so the clips are ready when it ends; the badge then says "Scanning while live". Pre-tagging during the stream is planned on top of it (docs/IDEAS.md).
**In the background (#125, #126; decided 2026-12-02).** Settings › General › "Keep Yeetle running in the background" (on by default since 2026-12-02: it also notes which games run, for pre-tagging; the first-start setup will ask): closing the window then leaves an icon in the notification area (Open, Quit); a running session pauses as on close. "Start with Windows" (off by default, in Windows' Run key for the user) starts Yeetle straight to that icon. While running, Yeetle watches the source folders (FileSystemWatcher) and scans once no new video has appeared for 15 seconds; scans on start and focus stay as a safety net. OBS is not connected to: its own log tells when it streams, records or holds a replay buffer. When all of that stops and New clips are waiting, a small notification at the bottom right of the screen says "12 new clips from tonight. Your stream is over. Review them now?" (Review now opens the home page; Later, or a minute without an answer, closes it), unless Yeetle's window is in front already.

**Missing and offline.** If a source folder itself is unreachable, it is marked Offline and its clips are left as they are. Only files missing from a reachable folder become Missing. Yeetle never tries to find them; the user can wipe the record or restore the file.

**First scan with an existing backlog.** When the first scan of a folder finds clips, Yeetle asks: review all of them, mark them all Kept (straight to the library), or review only clips recorded after a chosen date (the rest become Kept).

**Removing a source folder (simplified in #135).** The Source folders window lists each folder with its path, Include subfolders and Remove folder; Rescan is in Settings > Library, not in the window. Remove folder acts at once, without a question: the folder leaves the list and its clips leave the library. A folder without clips is deleted; one with clips is only hidden, so adding the same folder again brings its clips back with their decisions, tags and markers, without the first-scan question. Files are never touched.

## 5. Review sessions

A session runs through every New clip, oldest recording first, one clip at a time; it can be stopped at any moment and resumed another day.

**First start (#107, flow from ZiL on 2026-12-03).** Paused since 2026-12-04 (ZiL): hidden behind `OnboardingSwitch.Setup`, code kept; until it is back a new library gets every starter game. At the very first start (no source folder yet), a slideshow takes the place of the main screen, with progress dots, Back, and "Skip the intro". Four screens: (1) "What language do you speak?": a click on English or Français switches the language and moves on. (2) "What games do you take clips on?": one square per shipped game, click to pick or drop; the games the capture apps' subfolders are named after (Videos\NVIDIA\World Of Warcraft) are picked already, by exact name only, so "Desktop" and other folders are ignored, and a known game without starter tags found this way gets a square of its own and, if left picked, its tag in the Game box. (3) Pre-tagging, explained, with the promise that video files are never touched: Enable turns on pre-tagging, the tray and Start with Windows; No thanks turns all three off. (4) "Where are your clips?": the recording folders, looked for since the first screen (see Finding recording folders), pre-ticked, plus "Add another folder"; none is fine, since the home page then asks for one (#131). The main screen follows, with the scan and its usual first-scan question (section 4). Every answer is saved when given, so Back, or closing the app midway, finds it again, and all of it can be changed in Settings or the Tag Manager. The games' tags are imported when the slideshow ends. A library that had folders before the setup existed never sees it. *The intro tips and "Replay the intro" stay off (`OnboardingSwitch.Tips`).*

**Finding recording folders (#106).** Read-only, off the UI thread, each source within a time limit. OBS Studio: every profile's basic.ini (Simple output: FilePath; Advanced: RecFilePath; unset: the Videos folder). Defaults for the others: Streamlabs (Documents\Streamlabs\Recordings), NVIDIA ShadowPlay (the folder set in its app, read from the registry, and Videos\NVIDIA, with subfolders), AMD ReLive (Videos\Radeon ReLive, with subfolders), Medal (Videos\Medal and C:\Medal, with subfolders), Xbox Game Bar (Videos\Captures), Outplayed / Overwolf (Videos\Overwolf), XSplit (Videos\XSplit), Bandicam (Documents\Bandicam), SteelSeries Moments (Videos\SteelSeries Moments) and Discord (Videos\Discord Clips), both with subfolders. Videos and Documents are Windows' real folders, wherever they were moved. A folder is suggested only if it holds at least one video the scanner takes; the same folder from several apps is one suggestion naming them all, and a folder inside one scanned with its subfolders joins it.

**Starting.** The home screen is a page of its own (never a black video area): how many New clips are waiting, a Start button, and the outcome of the last session or scan. It becomes a dashboard (decided in #63, built in #96) with five cards: Ready to review (New clip count, folders, oldest recording, estimated time at the default speed, Start); Last session (date, Kept / Yeeted / Skipped bar and counts, files deleted and renamed after it; click opens it in the Explorer's Sessions mode); Recently kept (the last 5, click opens the clip, with an Open Explorer link); Clips reviewed per week (last 8 weeks from Monday, this week last, from the session history); and Most used tags (the 8 tags on the most kept clips, click opens the Explorer filtered on that tag). The cards under Ready to review load on their own, with placeholders, so the count of New clips never waits for them. Cards without data yet say so in one line instead of showing zeros. Nothing is written under the Start button (#69 review). While a session is paused (see Leaving), the home page says so ("A session is paused: 5 of 23 clips decided") and the button reads Resume session: it picks the session up at the clip where it was left, with its decisions, tags and markers; clips recorded since wait for the next session. A skipped clip stays New and is the first one shown next time, until it is decided. With no source folder yet, the home page says "Add source clips to start" and its button reads Add source(s)…: a shortcut to the Source folders window in Settings (#131); once a folder exists it goes back to Start session (greyed out while no clip is New). The Explorer is unavailable while a session runs (it is available while one is paused); Settings and the Tag Manager stay reachable.

**Intro tips (#108, #109).** The first session teaches the loop while the user does it, one tip at a time: the window darkens (about 70% black) except a hole around the tip's target, with a one-line bubble beside it. Over the video, the controls window shows only the bubble and a ring, so the picture stays undimmed, and the controls stay visible during a tip about them. A tip moves on when the user does the thing; tips with nothing to do have "Got it". In order: Keep (with the user's own key), Yeet, the Tags panel (done when a tag is added), the carried-over tags on the next clip ("Got it"; passed when sticky tags are off), the session timeline, Stop session, Commit on the summary, the home page ("Your kept clips are in the Explorer"), then the first time the Explorer opens, the filter column and the Clips | Sessions switch. Doing a later thing first counts the earlier tips of that screen as done; a session of one clip passes the tips that need a second; a tip waits for the screen it belongs to. "Skip intro" (top right, on every tip) asks "Skip the intro? You can replay it from Settings." and ends the tips for good; Settings › General › "Replay the intro" starts them again (not the setup). What was seen and whether the intro was skipped are saved in settings.json, so a restart resumes at the same tip.

**The screen.** The current clip plays automatically from 0:00 and loops. A progress counter shows the position, e.g. 17 / 43, next to a bar with one green (kept), one red (yeeted) and one grey (skipped) segment, each as long as its share of the session's clips, updated after every decision. Under the top bar, a session timeline (#68) has one cell per clip: green (kept), red (yeeted), grey (skipped), blue for the clip playing, dark for the clips not reached yet, so history and what is left show at a glance. Hovering a cell shows its number, file name and state; clicking a clip already reached goes back (or forward again) to it, like Back or Skip pressed several times. Clips not reached yet cannot be clicked, so sticky tags keep carrying over in order. Cells get thinner rather than scroll in long sessions. Tags and markers sit in a compact side area. A clip strip under the video (2 previous clips, the current one, 2 next ones, each with a decision badge) is built but hidden since #62: it added little.

**Layout (decided in #9).** Dark theme throughout; Keep is green, Yeet red, Skip grey.

- Top bar: the Yeetle name, the Session / Explorer tabs (Explorer greyed out during a session), then right beside them Pause session (grey) and Stop session (red, Esc) while a session runs, or Back to library for a clip opened from the Explorer (#69 review), then the counter with its decision bar, then Rescan, Tag Manager, Folders and Settings; the session timeline runs under it, across the full width. The Tag Manager opens as its own window beside the main one, so it stays reachable during a session.
- Left, taking most of the width: the video at 16:9. Over it, in the transparent overlay window (section 13): the position and filename with the recording date at top left, and at the bottom the Yeet / Skip / Keep buttons (Yeet and Keep with large bold words, all three with a dark shadow so they stand out from any picture, #69 review), then three small tinted blocks rather than one large one (#62): on the left the sound (mute icon, volume slider, audio-track and output pickers), in the middle, under Skip, the playback icons (undo, previous clip, play / pause, next clip, add marker), on the right the speed and the theatre-mode button. The seek bar with its marker ticks sits below them in its own block. The sound block shows only the volume icon and opens while the pointer is on it (#93). On the right, the speed is a small round dot with the speed in use ("1x"), which opens to the speed buttons on hover, next to theatre mode as a plain button of its own (#94). An opened block fades in, stays open as long as the pointer is within its open edges plus a small margin (dragging the volume slider past its end keeps it open) or one of its lists is open, and fades out 1 s after the pointer left it, so coming back in time keeps it open (#69 review). A click anywhere else on the picture plays or pauses. The clip info and every control fade out after 2.5 s without mouse movement over the video, with the cursor, and come back when the mouse moves; never while the pointer is on a control, a list is open or the seek bar is dragged (#93). Icons come from Windows' icon font; each has a tooltip with its key.
- Right column: a Tags panel (the Search button, the clip's decision when it is Kept or Yeeted as a first chip in green or red, then one group per visible box with its rules, e.g. "Counter-Strike 2 › Map · exclusive · required", and its chips with their hotkeys) and a Markers panel (time and label, with inline editing). Carried-over tags have a dashed outline, a carried-over icon and a remove cross. An empty required box that blocked Keep is outlined red with "Press Keep again to keep anyway."

**Deciding.** Enter keeps, Del yeets, Shift+Right moves on without deciding (a skip), Shift+Left goes back. Keep and Yeet move to the next clip. Any decision can be changed until the session ends. Ctrl+Z undoes the last actions (decisions, tags, markers) step by step.

**Sticky tags.** When the next clip has no tags yet, the tags of the previous clip are applied to it automatically and shown as carried over, so a run of Dota clips needs no re-tagging. Removing one is a single click. A clip Yeetle pre-tagged with its game (see Pre-tagging, section 6) and nothing else still gets the previous clip's tags when that clip has the same game; from another game nothing carries over. Pre-applied tags look like carried-over ones, with their own hint ("Yeetle pre-tagged the game it found"); Keep confirms them.


**Required boxes (soft).** If a visible required box is empty when the user presses Keep, the box flashes red and the clip is not kept; pressing Keep again keeps it anyway.

**Tag changes mid-session.** Editing tags in the Tag Manager applies immediately and permanently: clips only hold tag IDs, so a renamed tag simply shows its new name. Creating a tag adds it to no clip and makes it a chip at once. Deleting a tag retires it (section 6): it leaves the session's clips, but committed clips keep it.

**Crash safety.** Every action is written immediately to a session journal in the database. Nothing becomes final until Commit; after a crash the session is simply paused, and the home page offers to resume it.

**Leaving (decided in the #69 review).** Pause session leaves the session as it is and goes to the library; it is picked up later from the home page, also after a restart. Closing the app (or restarting into an update) mid-session pauses it without asking. Only Stop session (Esc) or passing the last clip ends a session, through the summary below, and then goes to the library. A clip edited in the Explorer while its session is paused gets the session's decision and tags if that session is committed.

**Ending.** The user first sees a read-only summary, then chooses Commit or Discard. After a commit, two separate opt-in prompts follow: "X files were yeeted. Delete them from the filesystem as well?" with the Recycle Bin warning (section 9), then "Rename all kept files by their tags? (N files affected)" with a preview. Only kept clips are ever renamed.

```
Session ends (Stop, or last clip reached)
  -> Read-only summary (counts + kept / yeeted / skipped lists)
  -> Commit? --discard--> nothing saved; clips stay New -> the library
       | commit
  -> Saved to the database (journal cleared, backup taken)
  -> "Delete the yeeted files?"  (yes: Recycle Bin where possible, honest warning)
  -> "Rename the kept files by their tags?"  (yes: preview old -> new; originals stored)
  -> the library (Explorer)
```

Discarding drops every decision, tag and marker made in the session; the clips stay New.

**Summary and prompt layouts (decided in #9).** The summary and the prompts are dialog windows over the session screen, since the video is a native window and would cover a page drawn in the main window. The summary shows four count cards (Reviewed, Kept, Yeeted, Skipped), then for each non-empty category a bold title and its files, one name per line in smaller text, with the tags and marker count on hover (simplified in #62), then Discard session and Commit N decisions. The delete prompt states the file count and total size, the Recycle Bin warning and the file list, with "Keep the files" as the safe choice next to "Delete N files". The rename prompt shows a current name → new name table with notes for shortened or numbered names, warns that editing projects will show renamed files as offline, and offers "Keep current names" or "Rename N files". The rename results then offer Show in folder (Windows Explorer on a renamed file) and Restore original names. While any of these dialogs is open, the controls over the video step aside so they can never cover it. After the last prompt, the library shows.

## 6. Tagging model

The vocabulary has two kinds of things: tags, which are put on clips, and boxes, which hold tags and carry the rules. This replaces v0.1's tags + top-level groups, which could not express "a clip is on one map".

```
[Game]  exclusive · required
   Counter-Strike 2
      [Map]  exclusive · required
         Dust2   Mirage   Ancient
      [Weapon]  pick many
         M4   AWP
   Dota 2
      [Hero]  pick many
         Huskar   Pudge   Crystal Maiden
[People]  pick many
   ZiL   Friend A
[Moments]  pick many        <- loose tags live in a box too
   Funny   Educational   Clutch   Fail
```

Boxes (in brackets) are never put on a clip or in a filename; everything else is a tag.

**Rules**

- A box is Exclusive (a clip gets at most one of its tags) or Pick many: an Exclusive checkbox, unticked meaning pick many, with an optional Required flag.
- A box sits at the top level or under a tag. A box under a tag only appears when that tag is selected, so Dota's Hero box never shows on a CS clip.
- A tag can also hold tags directly, without a named box (Funny → Unexpected): that is an invisible pick-many box.
- Selecting a tag also selects its parent tags, and both are stored on the clip. Removing a tag removes the tags below it.
- In a pick-one box, choosing a tag swaps out the one already chosen (Dust2 then Mirage leaves Mirage), along with anything below it.
- Required is soft: it only applies when the box is visible, and only warns (section 5).
- Several top-level tags on one clip are allowed (two games, or games plus people); only box rules limit choices.
- Clips store tag IDs only. Renaming a tag changes its name everywhere; a new tag starts on no clip and always gets a new ID. Moving tags is not supported.
- Deleting a tag or box retires it and everything below it (decided in #62); a box, or a tag with tags below it, asks first with the clip count, a tag alone goes at once (#69 review), and Ctrl+Z in the Tag Manager brings either back: it leaves the Tag Manager, its hotkey is freed and it can no longer be picked or filtered on, but clips that already carry it keep it and show it under its old name, after their other tags. A running session drops it from its clips; editing an old clip in the Explorer leaves it on. Retired tags are left out of new filenames. The rows stay in the database, so an ID is never reused.

**Searching.** Tags from the same box combine with OR, tags from different boxes with AND. "CS2 + Dust2 + Mirage + M4" finds CS2 clips on Dust2 or Mirage that have an M4.

**Picking tags during review.**

- Visible chips (decided in #62): every tag of every visible box (top-level boxes, and the boxes under any selected tag), so any tag is one click away. The boxes under a selected tag come right after the box holding it, in Tag Manager order, so they open under the click rather than at the end (#32). Within a box, tags used on the most recently recorded clips come first, then the most used ones, then the newest. Carried-over tags from the previous clip are selected.
- T or the Search button opens the search box. Typing shows matching existing tags with their path (Dota 2 › Hero › Crystal Maiden); Enter applies the highlighted one (the first match unless the arrows moved it) and a click applies the one clicked. Enter with no match opens the Tag Manager with the typed text ready as a new tag. Tags cannot be created from the box itself.

**Tag Manager.** Reachable from Settings and from the main screens, even during a session. It shows the whole vocabulary visually as nested boxes and chips, with fast creation, rename, delete, colour, hotkey, Exclusive or pick many and Required. Its order is the order used in renamed filenames.

**Tag Manager layout (decided in #9, revised in the #69 review).** On the left, the vocabulary as nested cards: each box card has its name, Exclusive and Required checkboxes, then its tag chips (colour dot and hotkey) ended by a "+" chip that adds a tag, where the next tag will sit. Hovering a chip shows a small red badge with a white cross that deletes it. A tag with boxes under it shows ▸. Clicking a tag selects it and opens its boxes below the card, indented, the way down to the selection staying open; clicking the selected tag (or box) again unselects it and closes them (#81). Only the boxes on the way to the selection are open, so a vocabulary with hundreds of champions stays easy to scan; something added under a tag is selected, which opens it, and nothing else on screen folds or moves: the new box or tag scrolls into view with the cursor in its name. A "+ New top-level box" button ends the list. Above the cards, "Open tags file", "Add tags..." and "Reset tags..." (see below). On the right, a search box over tag names, searched at each key from the first letter: it keeps the tags whose name contains the text with everything below them, and the tags and boxes above them, so two tags of the same name in two games are told apart ("Ward" shows Wardogs and all its tags; "Lakota" shows only Lakota under Wardogs › Vehicles › Helicopter). Below it, a panel for the selected tag or box: its path, name (saved as it is typed), colour, hotkey (press a key to change), a "Find clips with this tag" button that opens the library filtered on it, minimizing the Tag Manager (not during a session), "Rename files to:" (the tag's part of renamed filenames, its name by default, e.g. WD for Wardogs), Move up / Move down (the order used in filenames), and Delete. A newly created box or tag is selected with the cursor in its name field, ready to type. Ctrl+Z takes back the last 10 changes, newest first (a run of keystrokes in one field is one change); adding or resetting from a file cannot be undone and forgets what came before.

**Starter tags and the tags file (decided in #65).** Yeetle ships a starter vocabulary: games (League of Legends, Dota 2, Counter-Strike 2, Valorant, Escape from Tarkov, Arc Raiders, Wardogs, Rob Run, Battlefield 6, World of Warcraft, and since #105 Grand Theft Auto VI, Minecraft, Deadlock, Path of Exile, Call of Duty, Rainbow Six Siege, Teamfight Tactics, Rocket League, Rust and War Thunder) with their champions, heroes, maps, weapon types and weapons, game-specific moments, and general Moment, Context and People boxes. Maps are required only for Counter-Strike 2, Valorant and Escape from Tarkov. World of Warcraft has Content (Raid and Mythic+ with the current season's raids and dungeons, Delves, PvP, Open world), Class, Role and WoW moments (#105); its raids and dungeons are updated each season. Each game is its own file in `src/Yeetle.Infrastructure/Tagging/Starter/` (one per game, plus `general.json` for the general boxes, #104), JSON files with notes (`//`) whose format is described at its top, next to a pointer to a free online viewer (JSON Crack) for reading it (#82), and is embedded in the app. Only the games the user chose are imported (`settings.json`, #104): the first-start setup (#107) will ask; until then a new library gets every game, and a library made before the choice has it inferred once from the games it still has. "Add a game..." in the Tag Manager lists the shipped games not chosen and imports the one picked, adding it to the choice; a game added again after being deleted comes back with its shipped boxes and tags (their hotkeys stay free). Deleting a game's tag in the Tag Manager takes it out of the choice at the next start, so it is not imported again; renaming it keeps it.

- At first start Yeetle writes a copy, `tags.json`, beside the database. People may edit it with any text editor. At every start it also writes `default-tags.json` there: the general boxes and the chosen games of this Yeetle, so both are side by side (#69 review).
- At every start, Yeetle adds to the vocabulary what the default file and then `tags.json` have and the vocabulary does not. "Add tags..." in the Tag Manager does the same for a file picked in that folder and says how many tags were added, or what is wrong in the file (line number, or the entry's place, e.g. "Game › Counter-Strike 2: unknown key …"). A file that cannot be read changes nothing and never stops the app.
- An import only adds. It never removes, renames, reorders or changes the rules of anything; those are done in the Tag Manager. A newer Yeetle with a longer default file therefore only brings new tags.
- "Reset tags..." (#69 review) is the one exception, asked for by the user: after a warning and a backup, the vocabulary becomes exactly the picked file (`default-tags.json` for the shipped tags). Boxes and tags the file does not have are deleted (retired, so clips keep them), deleted ones it has come back, and names, order and rules follow the file. A node is found again by its remembered path, then by name under the same parent, so clips keep their tags and tags keep their hotkeys and colours.
- Every box and tag a file brings is remembered by its path (its names from the top). A path seen before is never created again, so a tag renamed or deleted in the Tag Manager stays renamed or deleted. A path seen for the first time reuses a box or tag of the same name (ignoring case) under the same parent, so tags made by hand are not doubled; a deleted one of that name counts as deleted.
- `tags.json` is not rewritten by Yeetle once it exists, so it does not follow Tag Manager changes. Exporting the vocabulary to a file is a later idea (`docs/IDEAS.md`).

**Pre-tagging (#127, #130; decided 2026-12-02).** New clips get their game's tag before the user sees them, logic only (AI auto-tagging stays a non-goal). Settings › Library › "Enable pre-tagging of clips", on by default, with an ⓘ that says how it works. While Yeetle runs (also in the background, see section 4) it looks at the running programs every 30 seconds and notes when each known game ran (`GameActivity`: game name and times only, kept a month); a game is recognized by its program file or by the name Task Manager shows for it (its description, e.g. "ARC Raiders" for PioneerGame.exe), or by the folder it is installed in (a folder of its path that is exactly the game's name, 5 letters or more: "steamappsmmonArc Raiders", "Riot Gameseague of legends"; a publisher's folder never matches), never by window titles. After each scan (not while live), every New clip with no tags, not looked at yet, is looked at once. **Programs are trusted over names** (ZiL: a game can be played on the wrong OBS scene, never in the wrong program), so the sources go: the games running when the clip was recorded (and, for a clip under 2 minutes old, what runs now); the programs OBS was capturing then (from its logs, `%APPDATA%\obs-studio\logs`: capture sources' executables and hooked processes, with their times); the capture app's folder and file names (ShadowPlay, Medal, AMD sort by game); and last the OBS scene name at that time, since most scenes are not named after the game. The first source naming any game decides; if it names several, the next ones narrow them down; never a guess. Known games are the starter games (`"detect": { "programs": [...], "names": [...] }` in their files) plus `known-games.json`: the 100 most watched games on Twitch and the 100 most played on Steam with their Windows program files (from Discord's list of detectable games, 2026-12-02; games without a known program are left out, and programs shared by many games are removed). The user's tags file can add its own. The tag is the game's tag in the top Game box, added there when the library does not have it yet (never brought back when the user deleted it), applied as automatic (`ClipTags.Auto`) and never to a clip already decided or already tagged; committing a session confirms it. Nothing about the user's other programs is stored.


**Names and filenames.** Tag names can use any characters and alphabets, Cyrillic included. Only when renaming files does Yeetle build a filename-safe version: it removes the characters Windows forbids (`\ / : * ? " < > |`), control characters and trailing dots or spaces, avoids reserved names such as CON or NUL, and keeps letters as they are. Box names never appear in filenames. Case-insensitive search is done in C#, since SQLite only folds A–Z.

## 7. Player and markers

The same player is used in sessions and when a clip is opened from the Explorer; it must switch clips in under 150 ms and never show a loading state in normal use.

**Player.**

- Play/pause (also a click on the picture), seek bar, volume slider, mute, theatre mode (no full screen). In theatre mode the side panels step aside, but the clip's decision and tags stay listed at the top right of the video as small chips (a click removes a tag), and a faint, flat chevron at the right edge points left to where the full Tags panel is: moving the pointer to the right tenth of the video, above the bottom controls, slides it in over the picture, on an opaque background, while the small chips slide away; it slides away a moment after the pointer leaves it, and the chips come back (#95, #69 review).
- Speeds 1x, 1.25x, 1.5x, 2x, 3x, 4x, stepped with numpad + and − or picked with the speed buttons.
- Every clip starts at 0:00 and loops at the end; there is no auto-advance.
- Audio: the first track in the file plays by default. Switching is one key (B cycles tracks, as in VLC) or a small always-visible picker (dropdown or scroll wheel), never a right-click menu. Typical OBS setup: game mix, mic, Discord on separate tracks.
- Frame stepping exists as a hotkey but is not a focus.
- Performance: the current clip loads first; the next and previous clips are prepared in the background.

**Markers.**

- K creates a marker 1 second before the key press, named "Marker N" (N = next number for that clip). Playback continues; the label can be typed inline right away or later, and hotkeys are paused while typing.
- Precision is not a goal: markers are guides for finding moments later while editing, and a few seconds off is acceptable. They behave like Premiere Pro markers.
- Markers show as ticks on the seek bar (hover shows the label) and as a list under the tags, where they can be renamed, moved or deleted. They can overlap and be added while paused.

**Marker window.** From the Explorer selection (button and shortcut), Yeetle opens a small read-only text window listing each selected clip with its tags and markers, for the user to copy while editing:

```
### 2026-10-11 22-15-36.mp4 ###
Tags: Counter-Strike 2, Dust2, M4, Funny
Markers:
1:27  Smoke kill
3:17  Triple kill
```

No file is written and nothing is exported to editing software.

## 8. Explorer (the library)

The Explorer is the second half of Yeetle: a virtual library of every clip in the database, built to feel like Windows Explorer but organized by tags instead of folders.

**Why custom.** Windows can embed a real Explorer view, but only for real folders; showing Yeetle's filtered results inside it would need a native shell extension, which is fragile and can crash Explorer itself. So the view is built in Avalonia and reuses the real Windows pieces where possible. Estimated effort: 1–2 weeks.

**View.** A list, newest recording first. Each row shows the shortened name, its decision as a coloured pill (Kept green, Yeeted red, New purple; in a past session Skipped grey) and file-state badge (Missing yellow), recording date, duration and tags (#69 review). Sorting by date, duration or name. The list is virtualized. A thumbnail grid is a later feature (section 2).

**Layout (decided in #9).** The top bar holds the tabs (Session shows how many clips are New), a search box over filenames and marker labels, Rescan and Settings. A filter column on the left lists the tag boxes as a folding tree of checkboxes, like folders in Windows Explorer: what is under a tag is folded into it until opened; the whole tree starts folded, and a ticked tag opens what holds it (#134). Each tag shows how many clips of the library carry it, smaller and greyer than its name (#83); then Decision, File state and Incomplete. The main area has a selection toolbar (count, Show in folder, Set Kept, Set Yeeted, Markers, Rename by tags, Restore names, Wipe data, Delete), the Name / Recording date / Duration / Tags table (Missing or Offline clips dimmed with a state badge), and a footer with the match count and a drag-out hint. The marker window is a small window with the text block and a Copy all button.

**Filters.** Tag filters (same box = OR, different boxes = AND, a parent tag matches clips tagged with its children). A decision filter: Kept by default, plus New, Yeeted. A file-state filter: Missing, Offline, Deleted, Needs attention. A text search over filenames and marker labels. An "incomplete" filter lists clips with an empty required box.

**Selection and actions.** Explorer-standard behavior: click, Ctrl/Shift multi-select, Ctrl+A and arrow keys; Enter opens and Del deletes (the Keep and Yeet keys). Right-click shows the genuine Windows context menu for the files (Open with, Send to, etc.) with Yeetle's own entries on top, only those that apply to the selection. Actions:

- Open: the clip opens in Yeetle's player/editor, without carousel, Skip or decision buttons; Back to library sits in the top bar. Tags, markers and the Keep/Yeet decision are editable and saved immediately, with undo: the decision is the first chip of the Tags panel, in green or red, and a click (or Enter / Del) switches it (#69 review). A clip whose file is not on disk (Missing, Offline, Deleted) opens with its name, why it cannot play and Back to library only: no playback, decision or tagging (#79).
- Show in folder, for one clip, in the toolbar and the right-click menu. The toolbar has no Open or Windows player button: Enter, a double-click or the menu open a clip, and Windows' own menu offers Open with (#80).
- Set Kept / Yeeted (un-yeeting is just setting Kept).
- Delete from disk (section 9).
- Rename by tags and Restore original name (section 9).
- Show markers (the marker window, section 7).
- Wipe data: removes tags, markers and decision so the clips become New and return in the next session. This is the only way to re-review a clip. It asks for confirmation with the clip count and takes a backup first.

**Drag out.** Dragging a selection hands the real files to the target (Windows Explorer, Premiere Pro, DaVinci Resolve, a browser upload, another folder) as a copy, never a move. Missing, Offline and Deleted clips are left out of the drag with a short notice.

**Sessions history (decided in #72).** A "Clips | Sessions" switch at the top of the filter column shows the same library from the sessions' side. In Sessions mode the column lists every committed session, most recent first, with its date and time, duration and Kept / Yeeted / Skipped counts; picking one lists the clips it handled in the same table, in review order: a Reviewed column (time of the decision, with the day when it differs from the session's) instead of the recording date, and the decision taken then as the badge (Kept, Yeeted, Skipped). The tags shown are the current ones, with a small sign when they changed since; a clip decided otherwise since shows the badge of then struck through, an arrow and the decision of now ("~~Skipped~~ → Yeeted", #69 review). The tag tree then counts the clips of the session picked and hides every tag none of them carries, and boxes left empty (#69 review). Search, tag filters, a decision filter (Kept / Yeeted / Skipped then), sorting and every action work as in Clips mode. A clip wiped and reviewed again appears in both sessions. Only committed sessions are recorded; discarded ones never appear, nor sessions committed before this was built.

## 9. File operations and safety

Delete and rename are the only two things Yeetle ever does to a file, and both run one file at a time with every result recorded.

**Order of operations.** The database is saved first, then each file operation runs, then each outcome (done, or failed with its reason) is written to the database. Planned operations are journaled before they start, so after a crash Yeetle re-checks each file and records what actually happened.

**Delete.**

- Offered after a commit (yeeted clips of that session) and from the Explorer (any selection).
- Files go to the Recycle Bin wherever Windows allows it. The prompt says so honestly, roughly: "Files go to the Recycle Bin when possible. Network drives, USB drives and very large files skip the Recycle Bin and are deleted permanently. Only continue if you are ready to lose these files." It shows the exact file count and a collapsible list, in destructive styling with a warning icon.
- The record stays with file state Deleted, keeping its tags and markers.

**Rename.**

- Offered after a commit (kept clips of that session, opt-in each time) and from the Explorer.
- New name = the clip's tags in Tag Manager order, then the recording date and time, then the original extension: `CounterStrike2_Dust2_M4_Funny_2026-10-11_22-15-36.mp4`. Each tag writes its "Rename files to" text when it has one (WD for Wardogs), else its name (#69 review). Within a tag, spaces and hyphens are dropped so the underscore stays the only separator.
- Each tag is capped at 15 characters in a filename. If the full path would exceed the Windows limit of 260 characters, tags are shortened, last in order first, until it fits.
- Name collisions get a numeric suffix (`_2`, `_3`).
- A preview lists old → new names, flags any shortened ones and warns that editing projects that use the old names (e.g. in Premiere) will show the media as offline.
- The original filename is stored, so "Restore original name" is available in the Explorer and the summary.

**Errors.** Every file operation assumes the file may be gone, locked by another app, read-only, on a disconnected drive, or blocked by permissions. Failures are listed per file in plain language. A partial failure is never reported as success, and the database only records what really happened.

## 10. Data, backups and recovery

The database holds the user's work, so it is backed up automatically, upgraded carefully, and never reset to get the app open.

**Where things live** (all under `%LOCALAPPDATA%\Yeetle\`):

| Item | Format | Notes |
| --- | --- | --- |
| Library database | SQLite (`yeetle.db`) | Clips, folders, tags and boxes, markers, session journal, sessions history, file-operation log |
| App settings | JSON file (`settings.json`, beside the database) | Kept outside the database so a broken database does not also lose the source folders. For testing, the `YEETLE_DATA_FOLDER` environment variable moves everything in this table to another folder |
| Tags file | JSON file (`tags.json`, beside the database) | Written from the starter vocabulary at first start; editable by hand; only ever adds tags (section 6) |
| Default tags file | JSON file (`default-tags.json`, beside the database) | The starter vocabulary of this Yeetle, written at every start, for "Reset tags..." (section 6) |
| Statistics | Separate SQLite file (`statistics.db`) | So restoring a backup does not roll it back, and a problem with it never blocks the app |
| Backups | SQLite copies | See below |
| Logs | Text files | Keep full file paths locally; paths are removed only if logs are ever sent |

**Main tables (first draft).** Clips, SourceFolders, Nodes (tags and boxes in one tree: kind, parent, name, order, colour, hotkey, exclusive or pick many, required, retired, filename text), ClipTags, ImportedPaths (each box and tag path a tags file brought, and its node), Markers, SessionJournal, SessionClips and SessionClipTags (what each committed session handled: position, decision then, review time, tags then; #72), FileOperations. The schema version is stored in the database.

**Migrations.** Numbered SQL scripts run in order at startup, before anything else touches the data. A backup is taken before every migration. A migration never drops user data. An older Yeetle that finds a newer schema refuses to open it with a clear message instead of damaging it.

**Backups.** Made with SQLite's own backup mechanism (safe while the app runs), into separate pools so one kind cannot push out another:

- after each session commit: last 5 kept
- daily: last 7 kept
- before a migration, a tag delete, a wipe or a batch file operation: last 5 kept

Counts are adjustable in Settings. Only the database is backed up, never video files.

**Corruption.** If the database fails its integrity check, Yeetle does not recreate it. It opens a recovery screen listing the available backups to restore, then rescans. The user can also send the damaged file to the developer: in the MVP Yeetle opens its folder and explains how, with a clear note that it contains file paths and tags. Unreadable single records go to the Needs attention list (section 3).

**One instance.** Only one copy of Yeetle can run at a time; a second launch brings the first window forward.

## 11. Settings

Settings are reachable at any time, including during a session; anything configurable elsewhere in this document lives here.

**Window and saving (decided in #20).** Settings is its own window, like the Tag Manager, opened from the top bar or Ctrl+, (sections on the left). Every change applies at once and is saved to `settings.json`; there is no OK or Cancel, and invalid input (a key already used) is refused on the spot. The language switches live, without a restart.

| Area | Settings |
| --- | --- |
| Library | Source folders (a window: add, remove, include subfolders), supported extensions, Rescan, pre-tagging of clips (on by default, #130), scan while live (off by default, #141) |
| Hotkeys | Every action's keys (add with "+ Key" then the key, remove with ×), tag hotkeys listed (set in the Tag Manager), rejects duplicates (one key = one action), restore defaults |
| Player | Default speed, default volume, seek steps (default 5 s, and 30 s with Ctrl), volume step (default 5), theatre mode, background preparation of neighbouring clips (on/off, for low-memory PCs) |
| Review | Sticky tags on/off, marker offset (default 1 s before the key press) |
| Library view | Default decision and file-state filters of the Explorer (every decision ticked by default, #134); once filters are changed in the Explorer, the last ones used are remembered instead, and changing the defaults (or Clear filters) brings them back |
| Data | Backup counts per pool, open the data folder, restore a backup: a safety backup of the current database is taken, then Yeetle restarts and puts the chosen one in place before opening it (the replaced files are kept); not during a session |
| Your stats | Share usage statistics on/off (on by default), with a short, reassuring line (anonymous, how the app is used, never videos, file names or folders; tags are not mentioned) rather than a list; then the user's own numbers as a plain list: time in each state, clips, sessions, top games and tags (#21) |
| Appearance | Colour theme (Suki blue by default, Neon violet, Ember; Keep stays green, Yeet red and Skip grey in every theme), animated background (on by default), reduce motion (no drifting background, press motion or decision flash); all apply at once (#69) |
| General | Language (English, French; Windows' language until one is picked), check for updates now (with its result) and at startup (on by default), keep running in the background (on by default) and start with Windows (off by default, #125) |
| Report / Feedback | Second to last: a small form (bug, idea or something else; a title; a description) that becomes a public issue on GitHub (#119), and Copy diagnostics: Yeetle's and Windows' versions, where the log is and its last 50 lines, copied to paste anywhere (never sent) |
| Contact | Always last: "Come say hi!", then email, Twitter, GitHub, issue tracker, releases and PayPal, and a line asking for support with a rough estimate of the hours Yeetle took (`YeetleLinks.HoursSpent`), then Support Yeetle and Share the app (copies the GitHub page and says so in a toast). Texts speak as ZiL, in the first person ("Tell me", never "Tell ZiL") |

## 12. Telemetry, donations, updates and license

Yeetle is free, open source under GPL-3.0, funded by PayPal donations, and updates itself in one click.

**When.** Built on 2026-12-03 at ZiL's request, for the betas too (until then planned for v1.0 only). The server has run since 2026-12-03; #21, #23 and #24 keep the `release blocker` label until ZiL has seen the dashboard and closes them.

**Usage statistics.**

- On by default. The last screen of the first start asks in one short line, with a switch: "Do you want to track your own stats (usage, time spent, etc.)?", and while that setup is paused (or for an existing user) a small window asks it at the first start, which is the first screen after installing (#164): the same line, the switch (on), "Exactly what is sent (privacy notice)" opening `docs/PRIVACY.md`, and Continue. Both places show that link, as SignPath's terms require the privacy notice during installation and Velopack's installer has no screens. Nothing is sent before it is answered. Neither answer stops the user: switched off, or the window closed, nothing is ever sent, the app goes on and the question does not come back (Settings › Your stats can still turn it on). One switch in Settings › Your stats turns it off. What is counted while it is off is never sent: turned on again, sharing starts with the next day.
- Collected, per day: seconds in an active session, in Yeetle outside sessions, open behind another app, and in the tray; app starts; sessions started, committed and discarded; clips kept, yeeted and skipped; tags applied, markers, files deleted and renamed; clips per game and per tag, by name; the user's own games and tags are grouped under "(custom)" with their name, a tag after the shipped tags and boxes above it, e.g. "game:(custom) › My game", "tag:Valorant › Agent › (custom) › My agent" (ZiL, #153); and the answers to the support question, and Share the app clicks. Per committed session: when it ended, its active time, and its clip, tag and marker counts. Plus the app version, Windows version, language, and a random install ID.
- Never collected: filenames, paths, marker labels, or anything from the videos. The privacy line in Settings does not mention tags either way (ZiL, 2026-12-04).
- Recorded locally first and sent in the background at startup, then every 6 hours while Yeetle runs. A day is sent again whole when it grows, so nothing counts twice.
- Sent to Yeetle's own server (`server/`, a Cloudflare Worker with a D1 database), which stores no IP address and shows ZiL a dashboard behind a password. The database stays in the EU and the worker's request logs are off. Without an address in `YeetleServer.cs`, nothing is sent.
- Because the install ID makes the data pseudonymous under GDPR, there is a privacy notice: `docs/PRIVACY.md` on GitHub (#30; no website, decided 2026-12-05), linked from Settings › Your stats and the README. It lists everything sent, custom game and tag names included, and changes whenever what is sent changes.

**Support question (ZiL, 2026-12-03).** Every 30 days or every 100 clips decided, whichever comes first, with more than 5 days between two questions; at app start or after a session, never mid-session and never from the tray. Short and casual: "Yeetle is 100% free. No ads…", with three answers: "I'll tell a friend" (shows the download link with a Copy button, and nothing else), "I'd rather throw you some cash" (opens PayPal's donation page in the browser), and "Nope". The answers are counted.

**Report form (ZiL, 2026-12-03, #119).** Sent only when the user presses Send. Yeetle's server makes the GitHub issue, with the Yeetle and Windows versions and nothing else added; the GitHub token is only on the server. Without a server, or when it fails, the browser opens GitHub's own form filled in, which needs a GitHub account. The form says the issue is public.

**Updates (MVP).** Velopack with GitHub Releases. Yeetle checks in the background at startup and never updates during a session. A version found is asked about once no session is running (and after any first-scan question): "Update from 0.0.1 to 0.0.2 was found. Would you like to update now?" with Yes (download and restart), Skip this version (not offered again at startup; Settings' Check now still finds it) and Later. Outside sessions the top bar also shows "Update to X.Y.Z" until the next startup; one click downloads and restarts, and a session started during the download is paused first, as when closing. A failed check is only logged. Installation is per-user and needs no administrator rights. The app installs to `%LOCALAPPDATA%\YeetleApp\`, apart from the user's data in `%LOCALAPPDATA%\Yeetle\` (section 10), so updates and uninstalling never touch the data.

**Versions (decided in #22).** Plain X.Y.Z, no `-beta`: the first release is 0.0.1, then minor and major numbers climb; every 0.x release is a beta and 1.0.0 is the public release. Builds between releases carry the CI run number in their file version (`0.0.1.<build>`). A pushed `vX.Y.Z` tag publishes the release (`docs/RELEASING.md`); tags of 1.0.0 and later are refused while a `release blocker` issue is open.

**Signing.** MVP builds are unsigned, so testers will see a Windows SmartScreen warning (More info → Run anyway). Before v1.0, builds are signed for free through the SignPath Foundation program for open-source projects (eligibility to confirm). Azure Artifact Signing is not available to individuals in the EU.

**License.** Yeetle is GPL-3.0: anyone can read, fork and modify it, and forks must stay open source. All planned dependencies are compatible:

| Dependency | License |
| --- | --- |
| Avalonia, CommunityToolkit.Mvvm, Microsoft.Data.Sqlite, Velopack | MIT |
| Dapper | Apache 2.0 |
| LibVLC / LibVLCSharp | LGPL 2.1+ |
| FFmpeg (later, for thumbnails) | LGPL or GPL build, both fine |
| libmpv (if the POC picks it) | GPL, fine |

License notices for all of them ship with the app.

## 13. Tech stack and architecture

C# on .NET 10 with Avalonia 12 is confirmed after review, and the POC settled the video player (option A, decided 2026-10-28, #8).

| Part | Choice | Why |
| --- | --- | --- |
| Language and runtime | C# on .NET 10 LTS | Supported until November 2028 |
| UI | Avalonia 12, MVVM with CommunityToolkit.Mvvm | Free and open source, good Rider support, easy custom styling, supports dragging files out to other apps. WPF would gain nothing: same video limits, weaker Rider designer. |
| Database | SQLite via Microsoft.Data.Sqlite + Dapper | Local file, no server. Numbered SQL migration scripts, WAL mode, foreign-key checks turned on (off by default in SQLite). |
| Playback | LibVLCSharp drawing into native child windows (option A) | Lowest CPU use (about 0.5% against 8% for option B at 1080p60); controls sit over the video in a transparent overlay window |
| Clip metadata | Recording date from the file's last-modified date, duration from LibVLC | Nothing extra to ship. Thumbnails with FFmpeg processes are postponed (#5, `docs/THUMBNAILS.md`) |
| Installer and updates | Velopack + GitHub Releases | One-click updates, no admin rights |
| Code, tickets, CI | Public GitHub repo, GitHub Issues, GitHub Actions | One place; commits close tickets |
| Tests | xUnit | Standard for .NET |
| IDE | JetBrains Rider 2026 | Already set up |

**Player options for the POC.**

| Option | Buttons over video | Effort | Main risk |
| --- | --- | --- | --- |
| A. LibVLCSharp native view | No (a native window covers the area) | Low | No overlays at all |
| B. VLC frames drawn by Avalonia | Yes | Medium | Higher CPU use at 1080p60 and 4x |
| C. libmpv drawn through OpenGL inside Avalonia | Yes | Medium to high | C# wrapper is an early beta; we may write a small one |

Outside C#, only Qt 6 (C++ or Python) would be a serious alternative. Electron/Tauri (no audio-track switching in browser video) and WinUI 3 (HEVC needs a paid codec on many PCs) are ruled out. If neither B nor C feels right, Yeetle uses A with buttons in a bottom bar and side area, which is acceptable.

**Decision (2026-10-28, #8).** Option A. Option B worked but cost about 15 times the CPU; option C was dropped. Buttons still sit over the video: they live in a separate transparent window kept over the video area, the same approach as LibVLCSharp's WPF player. Clip switches stay under 150 ms by preloading the next clip in a second native window behind the current one.

**Solution structure.**

```
Yeetle.Desktop         the executable: composes every layer below (dependency injection), starts the app
   | uses
Yeetle.App             Avalonia: session screen, Explorer, Tag Manager, Settings, view models
   | uses
Yeetle.Application     scanner, session service, file operations, library queries,
   |                   and the interfaces it needs (storage, files, media)
   | uses                         ^ implements                 ^ implements
Yeetle.Domain          Yeetle.Infrastructure            Yeetle.Media
clip, tag and box      SQLite via Dapper, files,        player interface,
rules, session state,  Recycle Bin, shell menu,         VLC or mpv (from the POC)
filters, rename        Velopack, telemetry
builder; no deps
```

The domain project holds every rule (tags and boxes, session state, filters, filename building) with no dependencies, so it is tested first and without a UI. The UI talks only to the application layer, which reaches SQLite, the file system and the player through interfaces. Only `Yeetle.Desktop` knows the implementations: it registers them and hands the app its view models.

## 14. Default hotkeys

Playback keys follow VLC where they do not clash with review actions; every key is reassignable, one key can only do one thing, and hotkeys pause while a text field has focus.

| Action | Key | Note |
| --- | --- | --- |
| Keep and go to next clip | Enter | |
| Yeet and go to next clip | Del | Reversible until the session ends |
| Next clip without deciding (skip) | Shift+Right | VLC uses this for a 3 s jump |
| Previous clip | Shift+Left | |
| Undo | Ctrl+Z | Repeatable; in the Tag Manager, its last 10 changes |
| Play / pause | Space | VLC |
| Seek back / forward | Left / Right | VLC keys; 5 s by default |
| Long seek back / forward | Ctrl+Left / Ctrl+Right | VLC keys; 30 s by default |
| Volume up / down | Up / Down, mouse wheel | |
| Mute | M | VLC |
| Next audio track | B | VLC |
| Slower / faster speed | Numpad − / Numpad + | One step through the speed list; no key sets a speed directly (decided in #9) |
| Next frame | E | VLC |
| Theatre mode | F | Replaces VLC full screen |
| Add marker | K | M is taken by Mute |
| Type-to-tag box | T | |
| Tag shortcuts | 1–9 and 0 (number row), F1–F12 | Assigned per tag in the Tag Manager; number keys matched by key position, so the same keys on AZERTY |
| Stop session | Esc | Opens the session summary (Commit / Discard); also Back to library for a clip opened from the Explorer |
| Rescan | Ctrl+R | F5 is a tag shortcut |
| Marker window (Explorer) | Ctrl+M | |
| Settings | Ctrl+, | |

Letters with Ctrl (Ctrl+Z, Ctrl+R, Ctrl+M) follow the letter printed on the key, so they work on AZERTY too; number-row keys match with or without Shift, since AZERTY types digits with Shift.

Later additions (not MVP): Tab to move focus across tag chips and Backspace to remove the focused tag; drag-select (rubber band) and F2 in the Explorer.

## 15. Build plan

The POC comes first because the player decides the screen layout; then the MVP is built in slices that each leave a working, testable app. Each step is tracked as GitHub issues under a milestone.

**Setup**

1. Set up the public repo github.com/Zilounay/Yeetle (GPL-3.0, README, .gitignore).
2. Create the solution structure (section 13) on Avalonia 12 and .NET 10, with a GitHub Actions build on every push.
3. Create the milestones and labels, then file this plan as issues.

**POC (about a week, throwaway code)**

1. Player option A: open a clip, switch clips in under 150 ms, play at 4x, switch audio tracks.
2. Options C, then B: put a button over playing video.
3. FFmpeg: time to extract one thumbnail, and read OBS's recording time from the file. Done (#5); thumbnails postponed because FFmpeg is too heavy to ship as is (`docs/THUMBNAILS.md`).
4. Drag 10 files out to Windows Explorer, Premiere Pro and DaVinci Resolve.
5. Test with ZiL's real clips: OBS mp4 and mkv, multiple audio tracks, H.264, HEVC and AV1, 1080p60 and higher.

Gate: choose the player, and with it whether buttons can sit over the video.

**Design (together)**

1. Mockups of the session screen, Explorer and Tag Manager, based on what the POC allows.

**MVP slices**

1. Domain rules + tests: tags and boxes, session state, filters, filename builder.
2. Database: schema, migrations, backups, settings file, single instance, logging.
3. Source folders and scanning: first-scan choice, Missing/Offline, files still recording.
4. Player.
5. Session screen: navigation, decisions, clip strip with badges, counter, undo, journal and crash recovery.
6. Tagging in sessions: chips, sticky tags, hotkeys, type-to-tag, required boxes.
7. Tag Manager.
8. Markers.
9. Session end: summary, commit/discard, delete and rename prompts, restore names.
10. Explorer: list, filters, search, editing, wipe data, Windows context menu, drag out, marker window.
11. Settings and EN/FR translations.
12. Usage statistics and support question (#21): built on 2026-12-03.
13. Installer and one-click updates; first beta build to testers.

**v1.0**

1. Fixes and tuning from beta feedback.
2. Visual design pass (#69): SukiUI with the Suki blue colour theme and a theme picker in Settings (direction decided on #28). Until then the MVP stays plain and functional. Issues labelled `release blocker` (#21, #23, #24, #67, #69) must be closed before the public release; only ZiL can waive one.
3. Usage statistics and donation prompts (#21, with the decisions #23 and #24), code signing, privacy notice, landing page.
4. Public release on GitHub Releases.

## 16. Testing

Rules are tested automatically from the first slice; file safety is tested against real failure cases; the feel is tested by ZiL and beta testers on real streamer clips.

**Automated (xUnit).**

- Domain: parent tags auto-added, children removed with their parent, pick-one swaps, required warnings, filter logic (OR within a box, AND across), session decisions and undo, filename building (order, 15-character cap, 260-character path limit, collisions, forbidden characters, Cyrillic).
- Database: every migration from every earlier version, backup pools and restore, journal replay after a simulated crash.
- Scanning: new, missing, offline folder, changed file at the same path, files still recording, subfolders on and off, same filename in two folders.
- Duration: read from sample files, including a corrupt file (clean error, no hang).

**Manual scenarios.**

- First launch with 0 clips and with 1,000 clips (all three first-scan choices).
- App killed or closed mid-session, then Resume from the home page, and Stop with Commit and with Discard.
- Delete to a local disk, a USB drive and a network drive; a file locked by Premiere; a read-only folder.
- Rename with very long tag lists and deep folders.
- Unplugged drive at startup.
- Drag-out to Explorer, Premiere, Resolve and a browser upload.
- Hotkeys while typing a marker label or in the type-to-tag box.

**Performance targets (confirmed in #27).**

- App ready: **under 2 seconds, a hard limit; aim for 1 second.** Measured from launch to a usable home screen, with a large library.
- Next clip playing in under 150 ms.
- No click freezes the window: page switches and tag clicks redraw in the next frame (#78).
- Scanning: no hard target, since a scan of thousands of new clips at once is rare (mostly the first scan). Scans run in the background (section 4), so they never delay the app being ready, and a big first scan shows its progress.

## 17. Still open

No product question blocks the start; these are decided at the step noted (each is a GitHub issue labelled `type: decision`).

- [x] Screen layouts for the session screen, Explorer and Tag Manager — decided in #9 (sections 5, 6, 8); tags own the number row and F-keys, speed moved to numpad + / − (section 14).
- [x] Which chips show by default during review — decided in #62: every tag of each visible box, last used first, then most used (section 6).
- [x] Player choice (A, B or C) — POC gate. Option A, see section 13.
- [ ] Service that receives usage statistics: a small own server (`server/`), deployed on 2026-12-03 (#23).
- [ ] PayPal donation link: built from ZiL's PayPal address (`YeetleLinks.Donate`), to be checked with a real click (#24).
- [ ] SignPath Foundation eligibility for free signing — before v1.0.
- [ ] Check that "Yeetle" is free as a trademark and Microsoft Store name — before any logo work.
- [x] Hotkey changes versus the earlier chat — confirmed by ZiL on 2026-11-27 (#26): marker on K (M stays Mute, as in VLC) and audio track on B (as in VLC), as in section 14.
- [x] Performance targets beyond the 150 ms clip switch — confirmed by ZiL on 2026-11-27 (#27): app ready under 2 s (aim 1 s), no hard target for scanning (section 16).
