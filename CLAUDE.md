# Yeetle — instructions for Claude

Yeetle is a Windows desktop app (C#, .NET 10, Avalonia 12) for reviewing, tagging and finding video clips after a stream. The product owner is ZiL (GitHub: Zilounay). **`docs/SPEC.md` is the source of truth**: read the relevant section before implementing a feature, and never invent behavior for something it lists as open (section 17); ask instead.

## Invariants (never break these)

1. Scanning, playing, tagging, filtering and browsing never modify a user's video file.
2. Only the file-operations service may delete or rename files, only after explicit user confirmation, one file at a time, recording every outcome. Deletes go to the Recycle Bin when Windows allows it.
3. Never reset, recreate or "repair" the database by dropping data. Schema changes go through a new numbered migration, with a backup taken first.
4. A clip's file state (Present / Missing / Offline / Deleted / Needs attention) and its decision (New / Kept / Yeeted) are separate fields. Never merge them.
5. No cloud services, accounts or network calls other than the update check, the opt-out usage statistics, and the Report form when the user presses Send, as described in the spec (§12).
6. No long-running work on the UI thread: scanning, FFmpeg, database and file I/O are async or on background work.
7. The UI is always instant (#78). A click switches the page or opens the window first; the slow work follows in the background. What is still loading shows as placeholders (`Border.skeleton`, light grey bars that pulse) or the thin `ProgressBar.busy`. Lists that did not change are not rebuilt (update items in place), and long lists are virtualized. When a lag is reported, measure it first, then fix the cause.

## Solution layout

| Project | Contains | May reference |
| --- | --- | --- |
| `Yeetle.Domain` | Clip, tag and box rules, session state, filters, filename builder | nothing |
| `Yeetle.Application` | Scanner, session service, file operations, library queries, interfaces | Domain |
| `Yeetle.Infrastructure` | SQLite (Dapper), file system, Recycle Bin, Windows shell, FFmpeg, Velopack, telemetry | Application, Domain |
| `Yeetle.Media` | Player interface and implementation | Application |
| `Yeetle.App` | Avalonia views and view models | Application, Domain |
| `Yeetle.Desktop` | The executable: dependency injection setup (`Composition.cs`) and startup, no logic | everything |
| `*.Tests` | xUnit tests, one test project per source project (none for Desktop) | its project |

The player's interface is `IClipPlayer` in `Yeetle.Application/Playback`; `Yeetle.Media` implements it with LibVLC drawing into native child windows that `Yeetle.App` hosts (`VideoScreenHost`). Native windows cover anything drawn over them, so no control may sit on top of the video.

## Conventions

- Nullable reference types on, warnings as errors in Domain and Application.
- MVVM with CommunityToolkit.Mvvm source generators (`[ObservableProperty]`, `[RelayCommand]`). No logic in code-behind beyond view wiring.
- SQL is written by hand with Dapper. Migrations live in `Yeetle.Infrastructure/Migrations/NNNN_description.sql`, numbered and never edited once merged. Enable `PRAGMA foreign_keys = ON` and WAL mode on every connection.
- All user-facing text goes in resource files (`.resx`), English and French. No hard-coded UI strings. In views write `{res:Tr Key}`, never `{x:Static res:Strings.Key}`: the language switches live (#20), and a view model that builds text from `Strings` makes it again in its `Relocalize()`.
- Settings change through `SettingsService.ChangeAsync`, which applies them at once and saves `settings.json` (#20); there is no OK or Cancel.
- Code, comments, commit messages and issues are in English.
- No magic numbers or strings. A literal whose meaning is not obvious goes in a well-named constant (or a resource in XAML), or gets a comment saying why it has that value. Strings that may change (option names, file names, separators) are constants.
- Write `string.Empty`, not `""`. The only exception is attribute arguments, which must be compile-time constants.
- User settings live in `settings.json` (`%LOCALAPPDATA%\Yeetle`), read through `ISettingsStore`. New settings get a default in `AppSettings`, so older files keep working.
- Ideas and side tasks that are not issues yet go in `docs/IDEAS.md`.
- Paths to clips are stored relative to their source folder.

## Workflow

- **What's next.** When ZiL asks what's on the plate, what to do today or what's next, start with the open issues labelled `next up`, those also labelled `priority: high` first: an epic first, then its sub-issues in the epic's build order, saying which are blocked by which. Then mention anything else open that he named recently. Remove the label from an issue when it closes.
- Every change belongs to a GitHub issue. Branch name: `issue-<number>-short-description`. Reference the issue in commits; use `Fixes #<number>` in the pull request that completes it.
- Before committing: `dotnet build` with no warnings, `dotnet test` green. New domain rules come with tests.
- **Hours.** Every pull request raises `YeetleLinks.HoursSpent` (shown in Settings › Contact) by a rough, rounded-up estimate of the hours it took, with ZiL's testing, thinking and prompt writing included. Never lower it.
- Keep pull requests to one issue. If the spec has to change, update `docs/SPEC.md` in the same pull request and say so in its description.
- **Release gate.** The app stays barebones and functional until the visual design pass (#69, SukiUI, decided on #28) at the end. Never tag, publish or prepare a public v1.0 release while an open issue has the `release blocker` label, unless ZiL explicitly says to ship without it in that conversation. Every 0.x release is a beta (versions in `docs/RELEASING.md`): before tagging one, remind ZiL that #69 is still open. The release workflow refuses tags of 1.0.0 and later while a blocker is open. Don't start the restyle before ZiL asks for it.
- POC code (milestone "1 · POC") lives under `poc/` and is never referenced by the main solution. A tryout is deleted once its question is answered (see `poc/README.md`), except `poc/ClipStrip`: it is kept for postponed thumbnails (`docs/THUMBNAILS.md`) and is only removed after asking ZiL.
