# Starter tags

The tags Yeetle offers before the user makes their own (spec §6, #104).

- `general.json`: the boxes everyone gets (Moment, Context, People).
- One file per game, named by the game's id (`arc-raiders.json`). It holds the game's tag under the
  `Game` box, with the game's own boxes (Map, Weapon...). The id is saved in the user's settings,
  so never rename a file once shipped.
- `tags-file-header.txt`: the notes on the format, written at the top of the user's `tags.json`.

Only the games the user chose are imported. To add a game, add its file here: it is picked up by
its name, with nothing else to change. Every `.json` here is embedded (see the `.csproj`).
