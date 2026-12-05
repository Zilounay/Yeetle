# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

*Status: applied for, not signed yet (#29). Until then the installer is unsigned and Windows SmartScreen may warn about it.*

## What is signed

Only what this repository builds: the Yeetle installer and the program files inside it, made by the GitHub Actions release workflow (`.github/workflows/release.yml`) from a tagged commit of this repository. Nothing is signed by hand or built on a personal PC. Libraries from other projects (Avalonia, SukiUI, LibVLC, SQLite, Dapper, Velopack, CommunityToolkit.Mvvm and the others in `Directory.Packages.props`) ship as their authors publish them and are not signed with Yeetle's certificate.

## Team and roles

| Role | Who | What it means |
| --- | --- | --- |
| Author (committer) | [ZiL (@Zilounay)](https://github.com/Zilounay) | May push to the repository. |
| Reviewer | [ZiL (@Zilounay)](https://github.com/Zilounay) | Reviews every change from anyone else (pull requests) before it is merged. |
| Approver | [ZiL (@Zilounay)](https://github.com/Zilounay) | Approves each signing request by hand, release by release. |

Every team member uses multi-factor authentication on GitHub and on SignPath.

## Privacy

This program sends no information to other networked systems unless the user asks for it, with one exception the user can turn off: anonymous usage statistics. Everything that leaves the PC (the update check, the usage statistics and the Report form) is described in the [privacy notice](PRIVACY.md). The installer has no screens of its own, so the first screen Yeetle shows after installing asks about the usage statistics, with an on/off switch and a link to the privacy notice, before anything is sent.

## How it is set up

The release workflow signs in two steps, each waiting for the approver in SignPath:

1. Yeetle's own program files (`Yeetle.exe`, `Yeetle*.dll`), before Velopack packs them. SignPath only accepts the files listed in [`.signpath/yeetle-files.xml`](../.signpath/yeetle-files.xml), and only with the product name "Yeetle".
2. The installer Velopack makes from them, `YeetleApp-win-Setup.exe` ([`.signpath/installer.xml`](../.signpath/installer.xml)).

In SignPath (names the workflow expects):

| What | Name (slug) |
| --- | --- |
| Project | `yeetle`, linked to this repository, with GitHub.com as its trusted build system |
| Artifact configurations | `yeetle-files` and `installer`, the two files in `.signpath/` pasted as they are |
| Signing policy | `release-signing`, approval by ZiL on every request |
| CI user | its API token is the repository secret `SIGNPATH_API_TOKEN` |

On GitHub, the repository variable `SIGNPATH_ORGANIZATION_ID` turns signing on. A variable named `SIGNPATH_PROJECT_SLUG`, `SIGNPATH_POLICY_SLUG`, `SIGNPATH_FILES_CONFIG` or `SIGNPATH_INSTALLER_CONFIG` replaces a name above if SignPath gave another one.

## Reporting a problem

If something signed with Yeetle's certificate looks wrong, open an [issue](https://github.com/Zilounay/Yeetle/issues) or email sixonetube@gmail.com.
