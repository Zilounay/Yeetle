# Starter tags

The tags Yeetle offers before the user makes their own (spec §6, #104).

- `general.json`: the boxes everyone gets (Moment, Context, People).
- One file per game, named by the game's id (`arc-raiders.json`). It holds the game's tag under the
  `Game` box, with the game's own boxes (Map, Weapon...). The id is saved in the user's settings,
  so never rename a file once shipped.
- `tags-file-header.txt`: the notes on the format, written at the top of the user's `tags.json`.

Only the games the user chose are imported. To add a game, add its file here: it is picked up by
its name, with nothing else to change. Every `.json` here is embedded (see the `.csproj`).

**Recognizing the game (#127).** A game's tag may say how Yeetle recognizes it for pre-tagging:
`"detect": { "programs": ["cs2.exe"], "names": ["CS2"] }`. `programs` are the game's own program
files (the running process, what OBS captures); `names` are other names it goes by in capture-app
folders, file names and OBS scenes. Look them up (the game's install folder, official sources);
never guess. A short name (under 4 letters) only matches a whole folder or scene name. Checked
2026-12-02: Battlefield 6 `bf6.exe`, Arc Raiders `PioneerGame.exe`, Rob Run `ROB RUN.exe` (forum
and guide sources); Wardogs is not out yet, so it has names only. Checked 2026-12-04 (#105): the new games take their programs from `known-games.json` (Discord's detectable list), confirmed for Rust, Rocket League, War Thunder, Siege and Path of Exile on forums; GTA VI (consoles only) and Teamfight Tactics (League's program) have names only.
