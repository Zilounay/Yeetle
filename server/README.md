# Yeetle's server

One small Cloudflare Worker (`worker.js`) with one D1 database, on Cloudflare's free plan. It receives the usage statistics (spec §12), turns the Report form into GitHub issues, and shows ZiL's dashboard. It stores counts per random install ID, never an IP address. It has run since 2026-12-03 at the address in `src/Yeetle.Infrastructure/Online/YeetleServer.cs`. A change to `worker.js` is pasted and deployed by hand (step 3). Without an address there, Yeetle sends nothing, and the Report form opens a filled-in GitHub issue in the browser.

The GitHub token expires on 2027-12-03: make a new one before then (step 5) and replace the secret. After that, reports fall back to the browser.

## Deploying it (about 10 minutes, all in the browser)

1. Make a free account on <https://dash.cloudflare.com>.
2. **Storage & databases › D1 › Create database**, named `yeetle`, with **Specify jurisdiction: The European Union** (it cannot be changed later). The tables are created on first use.
3. **Compute (Workers) › Create › Worker**, named `yeetle`. Deploy the sample, then **Edit code**, replace everything with `worker.js`, and **Deploy**.
4. The worker's **Bindings › Add › D1 database**: variable name `DB`, database `yeetle`. In the same settings, turn **Observability › Logs** off: they can keep visitors' IP addresses.
5. On GitHub, **Settings › Developer settings › Fine-grained tokens**: only the `Zilounay/Yeetle` repository, permission **Issues: Read and write**, nothing else.
6. The worker's **Settings › Variables and secrets**, both of type **Secret**: `GITHUB_TOKEN` (the token) and `DASHBOARD_PASSWORD` (a long one; any user name works with it).
7. Put the worker's address (`https://yeetle.<you>.workers.dev`, no slash at the end) in `Address` in `YeetleServer.cs`. Open that address in a browser: the dashboard asks for the password.

The menus may have moved since this was written. Never put the token or the password in the repository: it is public.
