# Yeetle privacy notice

*Last changed: 5 December 2026. Changes to this notice show in [this file's history](https://github.com/Zilounay/Yeetle/commits/main/docs/PRIVACY.md).*

Yeetle is a free Windows app made by one person, ZiL. It works on your PC, with no account. **Your videos, their file names and your folders never leave your PC.** Your library (clips, tags, decisions, markers), your settings and Yeetle's logs stay in `%LOCALAPPDATA%\Yeetle`.

Yeetle connects to the internet for three things only.

## 1. Checking for updates

When it starts, Yeetle asks GitHub whether a newer version is out, and downloads it if you choose to install it. Nothing about you or your library is in that request. GitHub sees it like any visit to its website ([GitHub's privacy statement](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement)).

## 2. Usage statistics (you can turn them off)

They tell me how Yeetle is used, so I know what to improve. You are asked about them the first time, and can change your mind at any time in **Settings › Your stats**. What was counted while they were off is never sent.

What is sent, when Yeetle starts and every few hours while it runs (only what was not sent yet):

- **A random install ID** that Yeetle makes up the first time. It is not linked to your name, your PC or any account. It is in your `settings.json`.
- **Yeetle's version, the Windows version and the language** Yeetle is set to.
- **Counts per day:** time spent in a session, in Yeetle or with Yeetle in the background; app starts; sessions started, committed and discarded; clips kept, yeeted and skipped; tags and markers added; files deleted and renamed through Yeetle; which buttons of the support and share messages were pressed; reports sent.
- **Per session:** when it ended, how long it took, and how many clips, kept, yeeted, skipped, tags and markers it had.
- **The games and tags used on the clips you reviewed, by name, with how often.** Games and tags that come with Yeetle are counted by their name. **Games and tags you made yourself are counted under "(custom)" with the name you gave them**, and the names of the boxes and tags above them that come with Yeetle (for example `Valorant › Agent › (custom) › My agent`). This is the only text you typed that the statistics can contain, so keep private things out of tag names if you share statistics.

They go to Yeetle's own small server (a Cloudflare Worker with its database in the European Union). It stores them per install ID and **never stores your IP address**; the server's request logs are turned off. Only I can read them, on a password-protected page. They are kept until I delete them. To have your install's data deleted, email me your install ID (see Contact).

## 3. The Report form

**Settings › Report** sends what you write only when you press **Send**: the kind (bug, idea, other), the title, the message, and Yeetle's and Windows' versions. It becomes a **public issue** on [Yeetle's GitHub page](https://github.com/Zilounay/Yeetle/issues), so do not write anything private in it. Yeetle's server only passes it on to GitHub and counts how many reports arrive each day. If the server can't be reached, your browser opens a filled-in GitHub form instead, and nothing is sent until you send it there.

**Copy diagnostics** in the same place only copies Yeetle's and Windows' versions and the end of the log to your clipboard. Nothing is sent. The log can show your folder names, so read it before you paste it somewhere public.

## Links

Links in Yeetle (GitHub, PayPal, X, email) open in your browser or mail app. What happens there is covered by those services' own policies.

## Contact

ZiL, sixonetube@gmail.com, or an issue on [GitHub](https://github.com/Zilounay/Yeetle/issues).
