# Yeetle

[![Build](https://github.com/Zilounay/Yeetle/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/Zilounay/Yeetle/actions/workflows/build.yml)

**Keep it or yeet it.** Yeetle is a free, open-source Windows app that helps streamers and video creators get through the pile of clips left after a stream: watch each clip, tag it, keep or yeet it, then find it again later and drag it straight into Premiere Pro, DaVinci Resolve or any other app.

## Download

**[Download Yeetle for Windows](https://github.com/Zilounay/Yeetle/releases/latest/download/YeetleApp-win-Setup.exe)** (Windows 10 or 11, 64-bit). Free, no account, no ads.

Run the installer and Yeetle opens. It updates itself in one click when a new version is out. All versions and their notes are on the [Releases page](https://github.com/Zilounay/Yeetle/releases). To uninstall, use Windows Settings › Apps › Installed apps › Yeetle.

## What it does

- **Review fast.** One clip at a time, keyboard first: Enter keeps, Del yeets, Shift+→ skips. Play at up to 4x, switch audio tracks, and jump back to any clip of the session.
- **Tag properly.** Games, maps, heroes, weapons, friends, moments: your own vocabulary in boxes with rules like "one map per clip". Starter tags for 20 popular games are included, and you only get the games you play.
- **Tags that carry over.** The previous clip's tags are applied to the next one, so a run of clips from the same game needs no re-tagging.
- **The game, already tagged.** Yeetle notes which game was running when a clip was recorded (from the program itself, OBS or your capture app's folders) and tags it before you open the clip. Nothing about your other programs is kept.
- **Knows when your stream ends.** It can wait in the notification area, pick up new clips as they arrive, stay out of the way while you're live, and ask "Review them now?" once the stream is over.
- **Mark moments.** Drop a marker on the kill or the joke while the clip plays, and find every marker later.
- **Find anything.** A library organized by tags instead of folders: "CS2 + Dust2 + M4" finds those clips in a second. Browse by clip, or by session to see what you decided each night.
- **Drag out real files.** Select clips and drag them into Premiere Pro, DaVinci Resolve, a folder or a browser upload, just like from Windows Explorer.
- **Clean up safely.** After a session, send the yeeted clips to the Recycle Bin and rename the kept ones by their tags, only when you confirm, and with the original names kept to restore.
- **Never lose your work.** Yeetle never touches a video file unless you ask, survives crashes mid-session, and backs up its own database automatically.
- **Your look, your language.** Three colour themes, a reduce-motion option, English and French.

## Tech

C# on .NET 10, Avalonia 12, SQLite and a VLC-based player. Windows first.

The full product and technical specification is in [`docs/SPEC.md`](docs/SPEC.md). Work is tracked in [GitHub Issues](https://github.com/Zilounay/Yeetle/issues), grouped by milestone.

## For developers: a throwaway library

Yeetle keeps its database, `settings.json`, backups and logs in `%LOCALAPPDATA%\Yeetle`. To try something without touching that, point it at another folder first:

```powershell
$env:YEETLE_DATA_FOLDER = "$env:TEMP\YeetleTest"
dotnet run --project src/Yeetle.Desktop
```

That copy uses only the given folder and can run beside the real one. It still reads and changes the clip files of the source folders you add to it, so add a folder of copies.

## Privacy

Yeetle needs no account, and your videos, file names and folders never leave your PC. What it does send (the update check, the usage statistics you can turn off, and the Report form when you press Send) is described in [`docs/PRIVACY.md`](docs/PRIVACY.md).

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org). Who builds, reviews and approves what gets signed: [`docs/CODE_SIGNING.md`](docs/CODE_SIGNING.md).

## Support

Found a bug or have an idea? Use **Settings › Report** in the app, or open an [issue](https://github.com/Zilounay/Yeetle/issues). Yeetle is 100% free; if it saves you time, you can [buy me a coffee on PayPal](https://www.paypal.com/donate/?business=sixonetube%40gmail.com&item_name=Yeetle&currency_code=EUR).

## License

Yeetle is licensed under the [GNU General Public License v3.0](LICENSE). You can use, study, modify and share it; modified versions you distribute must stay open source under the same license.
