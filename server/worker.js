// Yeetle's server: one Cloudflare Worker with one D1 database (README.md in this folder).
//   POST /usage      an install's counts; sending the same day or session again replaces it
//   POST /feedback   the Report form: becomes a GitHub issue
//   GET  /           ZiL's dashboard, behind a password
// Bindings: DB (D1). Secrets: DASHBOARD_PASSWORD, GITHUB_TOKEN (issues only, this repository only).
// No IP address is stored.

const REPOSITORY = "Zilounay/Yeetle";
const MAX_BODY = 512 * 1024;
const MAX_COUNTERS = 5000;
const MAX_SESSIONS = 1000;
const MAX_NAME = 120;
const MAX_TITLE = 120;
const MAX_TEXT = 5000;
// All feedback together, so a script cannot flood the issues.
const MAX_FEEDBACK_PER_DAY = 40;
const FEEDBACK_KINDS = { bug: "Bug", idea: "Idea", other: "Feedback" };

const SCHEMA = [
  "CREATE TABLE IF NOT EXISTS installs (id TEXT PRIMARY KEY, version TEXT, windows TEXT, language TEXT, first_seen TEXT, last_seen TEXT)",
  "CREATE TABLE IF NOT EXISTS counters (install TEXT, day TEXT, name TEXT, value INTEGER, PRIMARY KEY (install, day, name))",
  "CREATE TABLE IF NOT EXISTS sessions (install TEXT, id INTEGER, ended TEXT, seconds INTEGER, clips INTEGER, kept INTEGER, yeeted INTEGER, skipped INTEGER, tags INTEGER, markers INTEGER, PRIMARY KEY (install, id))",
  "CREATE TABLE IF NOT EXISTS feedback_days (day TEXT PRIMARY KEY, count INTEGER)",
];
// D1 runs this many statements at once at most here.
const BATCH = 50;

let ready = false;
async function prepare(db) {
  if (ready) return;
  await db.batch(SCHEMA.map(s => db.prepare(s)));
  ready = true;
}

const text = (value, max) => String(value ?? "").slice(0, max);
const whole = value => Math.max(0, Math.min(Number.MAX_SAFE_INTEGER, Math.trunc(Number(value) || 0)));
const reply = (status, message) => new Response(message, { status });

async function body(request) {
  const raw = await request.text();
  if (raw.length > MAX_BODY) throw new Error("too large");
  return JSON.parse(raw);
}

async function usage(request, db) {
  let u;
  try { u = await body(request); } catch { return reply(400, "bad request"); }
  const install = text(u.installId, 40);
  if (!/^[0-9a-f-]{36}$/i.test(install) || !Array.isArray(u.counters) || !Array.isArray(u.sessions)) return reply(400, "bad request");
  if (u.counters.length > MAX_COUNTERS || u.sessions.length > MAX_SESSIONS) return reply(413, "too much");
  const now = new Date().toISOString();
  const statements = [
    db.prepare("INSERT INTO installs VALUES (?1, ?2, ?3, ?4, ?5, ?5) ON CONFLICT (id) DO UPDATE SET version = ?2, windows = ?3, language = ?4, last_seen = ?5")
      .bind(install, text(u.appVersion, 20), text(u.windowsVersion, 30), text(u.language, 5), now),
    ...u.counters.filter(c => /^\d{4}-\d\d-\d\d$/.test(c.day)).map(c =>
      db.prepare("INSERT OR REPLACE INTO counters VALUES (?, ?, ?, ?)").bind(install, c.day, text(c.name, MAX_NAME), whole(c.value))),
    ...u.sessions.map(({ id, usage: s }) =>
      db.prepare("INSERT OR REPLACE INTO sessions VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)")
        .bind(install, whole(id), text(s?.endedAt, 30), whole(s?.activeSeconds), whole(s?.clips), whole(s?.kept), whole(s?.yeeted),
          whole(s?.skipped), whole(s?.tags), whole(s?.markers))),
  ];
  for (let i = 0; i < statements.length; i += BATCH) await db.batch(statements.slice(i, i + BATCH));
  return reply(200, "ok");
}

async function feedback(request, env) {
  let f;
  try { f = await body(request); } catch { return reply(400, "bad request"); }
  const kind = FEEDBACK_KINDS[f.kind];
  const title = text(f.title, MAX_TITLE).replace(/\s+/g, " ").trim();
  const message = text(f.message, MAX_TEXT).trim();
  if (!kind || !title || !message) return reply(400, "bad request");
  const day = new Date().toISOString().slice(0, 10);
  const row = await env.DB.prepare("INSERT INTO feedback_days VALUES (?, 1) ON CONFLICT (day) DO UPDATE SET count = count + 1 RETURNING count")
    .bind(day).first();
  if (row.count > MAX_FEEDBACK_PER_DAY) return reply(429, "too many today");
  // A bare @name would notify someone on GitHub.
  const quiet = s => s.replace(/@(?=\w)/g, "@\u200b");
  const response = await fetch(`https://api.github.com/repos/${REPOSITORY}/issues`, {
    method: "POST",
    headers: {
      Authorization: `Bearer ${env.GITHUB_TOKEN}`, Accept: "application/vnd.github+json",
      "Content-Type": "application/json", "User-Agent": "yeetle-feedback",
    },
    body: JSON.stringify({
      title: quiet(`[${kind}] ${title}`),
      body: quiet(`${message}\n\n---\nSent from Yeetle ${text(f.appVersion, 20)} on Windows ${text(f.windowsVersion, 30)}.`),
    }),
  });
  if (!response.ok) return reply(502, "GitHub refused");
  const issue = await response.json();
  return Response.json({ url: issue.html_url });
}

// Compares without telling by its duration how much was right.
async function samePassword(given, expected) {
  const hash = async s => new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(s)));
  const [a, b] = [await hash(given), await hash(expected)];
  return a.reduce((difference, x, i) => difference | (x ^ b[i]), 0) === 0;
}

async function allowed(request, env) {
  const header = request.headers.get("Authorization") ?? "";
  if (!env.DASHBOARD_PASSWORD || !header.startsWith("Basic ")) return false;
  try {
    const pair = atob(header.slice("Basic ".length));
    return await samePassword(pair.slice(pair.indexOf(":") + 1), env.DASHBOARD_PASSWORD);
  } catch { return false; }
}

const escape = s => String(s ?? "").replace(/[&<>"']/g, c => `&#${c.charCodeAt(0)};`);
const number = n => Number(n ?? 0).toLocaleString("en");
const minutes = s => number(Math.round((s ?? 0) / 60));

function table(title, head, rows) {
  const cells = (tag, row) => `<tr>${row.map(c => `<${tag}>${escape(c)}</${tag}>`).join("")}</tr>`;
  return `<section><h2>${escape(title)}</h2><table>${cells("th", head)}${rows.map(r => cells("td", r)).join("")}</table>${rows.length ? "" : "<p>Nothing yet.</p>"}</section>`;
}

export async function dashboard(db) {
  const all = async (sql, ...values) => (await db.prepare(sql).bind(...values).all()).results;
  const since = new Date(Date.now() - 30 * 864e5).toISOString().slice(0, 10);
  const week = new Date(Date.now() - 7 * 864e5).toISOString().slice(0, 10);
  const [[users], [sessions], totals, days, games, tags, versions, languages, hours, installs] = await Promise.all([
    all("SELECT COUNT(*) AS total, COALESCE(SUM(last_seen >= ?1), 0) AS week, COALESCE(SUM(last_seen >= ?2), 0) AS month, COALESCE(SUM(first_seen >= ?1), 0) AS fresh FROM installs", week, since),
    all("SELECT COUNT(*) AS n, AVG(clips) AS clips, MAX(clips) AS largest, AVG(seconds) AS seconds, MAX(seconds) AS longest, SUM(seconds) * 1.0 / NULLIF(SUM(clips), 0) AS per_clip, AVG(tags) AS tags, AVG(markers) AS markers FROM sessions"),
    all("SELECT name, SUM(value) AS total, SUM(CASE WHEN day >= ?1 THEN value ELSE 0 END) AS month, COUNT(DISTINCT install) AS installs FROM counters WHERE name NOT LIKE 'game:%' AND name NOT LIKE 'tag:%' GROUP BY name ORDER BY name", since),
    all("SELECT day, COUNT(DISTINCT install) AS users, SUM(CASE WHEN name = 'seconds.session' THEN value ELSE 0 END) AS s, SUM(CASE WHEN name = 'seconds.focus' THEN value ELSE 0 END) AS f, SUM(CASE WHEN name = 'seconds.open' THEN value ELSE 0 END) AS o, SUM(CASE WHEN name = 'seconds.tray' THEN value ELSE 0 END) AS t, SUM(CASE WHEN name = 'clips.kept' THEN value ELSE 0 END) AS kept, SUM(CASE WHEN name = 'clips.yeeted' THEN value ELSE 0 END) AS yeeted, SUM(CASE WHEN name = 'sessions.committed' THEN value ELSE 0 END) AS sessions FROM counters WHERE day >= ?1 GROUP BY day ORDER BY day DESC", since),
    all("SELECT substr(name, 6) AS name, SUM(value) AS clips, COUNT(DISTINCT install) AS users FROM counters WHERE name LIKE 'game:%' GROUP BY name ORDER BY clips DESC LIMIT 25"),
    all("SELECT substr(name, 5) AS name, SUM(value) AS clips, COUNT(DISTINCT install) AS users FROM counters WHERE name LIKE 'tag:%' GROUP BY name ORDER BY clips DESC LIMIT 40"),
    all("SELECT version || ' / Windows ' || windows AS name, COUNT(*) AS n FROM installs GROUP BY 1 ORDER BY n DESC"),
    all("SELECT CASE language WHEN '' THEN '(from Windows)' ELSE language END AS name, COUNT(*) AS n FROM installs GROUP BY 1 ORDER BY n DESC"),
    all("SELECT substr(ended, 12, 2) AS hour, COUNT(*) AS n, SUM(clips) AS clips FROM sessions GROUP BY 1 ORDER BY 1"),
    all("SELECT i.id, i.version, substr(i.first_seen, 1, 10) AS first, substr(i.last_seen, 1, 10) AS last, (SELECT COUNT(*) FROM sessions s WHERE s.install = i.id) AS sessions, (SELECT SUM(clips) FROM sessions s WHERE s.install = i.id) AS clips, (SELECT SUM(value) FROM counters c WHERE c.install = i.id AND c.name IN ('seconds.session', 'seconds.focus')) AS seconds FROM installs i ORDER BY clips DESC LIMIT 50"),
  ]);
  const time = t => t.name.startsWith("seconds.");
  return `<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Yeetle stats</title>
<style>body{font:15px system-ui;background:#0d1017;color:#eceef4;max-width:1000px;margin:32px auto;padding:0 16px}section{background:#171a22;border-radius:14px;padding:16px 20px;margin:16px 0;overflow-x:auto}h2{font-size:17px;margin:0 0 8px}table{border-collapse:collapse;width:100%}th,td{text-align:left;padding:5px 12px 5px 0;border-bottom:1px solid #262a35;font-variant-numeric:tabular-nums}th{color:#a9aebb;font-weight:500}</style>
<h1>Yeetle stats</h1>
${table("Users", ["Installs", "Seen in 7 days", "Seen in 30 days", "New in 7 days"], [[users.total, users.week, users.month, users.fresh].map(number)])}
${table("Sessions", ["Finished", "Clips each", "Largest", "Minutes each", "Longest (min)", "Seconds per clip", "Tags each", "Markers each"],
    [[number(sessions.n), (sessions.clips ?? 0).toFixed(1), number(sessions.largest), minutes(sessions.seconds), minutes(sessions.longest), (sessions.per_clip ?? 0).toFixed(1), (sessions.tags ?? 0).toFixed(1), (sessions.markers ?? 0).toFixed(1)]])}
${table("Everything counted (times in minutes)", ["What", "Total", "Last 30 days", "Users"], totals.map(t => [t.name.replace("seconds.", "minutes."), time(t) ? minutes(t.total) : number(t.total), time(t) ? minutes(t.month) : number(t.month), number(t.installs)]))}
${table("Last 30 days (times in minutes)", ["Day", "Users", "In session", "In focus", "Open, ignored", "Tray", "Sessions", "Kept", "Yeeted"], days.map(d => [d.day, number(d.users), minutes(d.s), minutes(d.f), minutes(d.o), minutes(d.t), number(d.sessions), number(d.kept), number(d.yeeted)]))}
${table("Games", ["Game", "Clips", "Users"], games.map(g => [g.name, number(g.clips), number(g.users)]))}
${table("Tags", ["Tag", "Clips", "Users"], tags.map(g => [g.name, number(g.clips), number(g.users)]))}
${table("Sessions by hour they ended", ["Hour", "Sessions", "Clips"], hours.map(h => [h.hour, number(h.n), number(h.clips)]))}
${table("Versions", ["Version", "Installs"], versions.map(v => [v.name, number(v.n)]))}
${table("Languages", ["Language", "Installs"], languages.map(v => [v.name, number(v.n)]))}
${table("Busiest installs", ["Install", "Version", "First seen", "Last seen", "Sessions", "Clips", "Active minutes"], installs.map(i => [i.id.slice(0, 8), i.version, i.first, i.last, number(i.sessions), number(i.clips), minutes(i.seconds)]))}
</html>`;
}

export default {
  async fetch(request, env) {
    const { pathname } = new URL(request.url);
    await prepare(env.DB);
    if (request.method === "POST" && pathname === "/usage") return usage(request, env.DB);
    if (request.method === "POST" && pathname === "/feedback") return feedback(request, env);
    if (request.method === "GET" && pathname === "/") {
      if (!(await allowed(request, env))) return new Response("Password needed", { status: 401, headers: { "WWW-Authenticate": 'Basic realm="Yeetle"' } });
      return new Response(await dashboard(env.DB), {
        headers: { "Content-Type": "text/html; charset=utf-8", "Cache-Control": "no-store", "Content-Security-Policy": "default-src 'none'; style-src 'unsafe-inline'" },
      });
    }
    return reply(404, "not found");
  },
};
