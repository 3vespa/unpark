// Tests des rapports en ligne (node --test worker/*.test.mjs) : vraie base SQLite en mémoire (module node:sqlite) derrière une fausse D1,
// faux R2 en mémoire, fausse limite d'envois.
import assert from "node:assert/strict";
import { test } from "node:test";
import { DatabaseSync } from "node:sqlite";
import worker from "./index.js";
import { normalizeReport, publicView, statsRow, scrub, esc, renderReport, purge, Invalid, MAX_BODY, EXPORT_PAGE, GLOBAL_LIMIT, parseReportLink, previewMeta, isPreviewBot } from "./reports.js";

function fakeD1() {
  const db = new DatabaseSync(":memory:");
  const statement = (sql, args = []) => ({
    bind: (...a) => statement(sql, a),
    first: async () => db.prepare(sql).get(...args) ?? null,
    all: async () => ({ results: db.prepare(sql).all(...args) }),
    run: async () => { db.prepare(sql).run(...args); return { success: true }; },
    _run: () => db.prepare(sql).run(...args),
  });
  return {
    sqlite: db,
    prepare: (sql) => statement(sql),
    batch: async (list) => {
      db.exec("BEGIN");
      try { for (const s of list) s._run(); db.exec("COMMIT"); } catch (e) { db.exec("ROLLBACK"); throw e; }
      return list.map(() => ({ success: true }));
    },
  };
}

function fakeR2() {
  const store = new Map();
  return {
    store,
    put: async (k, v) => { store.set(k, String(v)); },
    get: async (k) => (store.has(k) ? { text: async () => store.get(k) } : null),
    delete: async (k) => { store.delete(k); },
  };
}

function env(extra = {}) {
  let allowed = Infinity;
  return {
    DB: fakeD1(),
    REPORTS: fakeR2(),
    SHARE_LIMIT: { limit: async () => ({ success: allowed-- > 0 }) },
    ADMIN_TOKEN: "admin-secret-pour-les-tests",
    BACKUP_TOKEN: "sauvegarde-secret-pour-les-tests",
    ASSETS: { fetch: async () => new Response("asset") },
    setAllowed(n) { allowed = n; },
    ...extra,
  };
}

const ctx = { waitUntil: () => {} };

function report(overrides = {}) {
  return {
    schema: 1, app: "1.4.0", diagnosedAt: "2026-12-06T15:00:00Z",
    config: {
      cpu: "AMD Ryzen 5 5500", cpuCores: 6, cpuThreads: 12,
      gpus: [{ name: "NVIDIA GeForce GTX 1660 SUPER", driver: "32.0.15.6094" }],
      ram: { totalGb: 16, modules: 2, type: "DDR4", ratedMts: 3600, configuredMts: 3600, dualChannel: true, xmp: "Active" },
      disks: [{ model: "CT500P310SSD8", type: "SSD NVMe", sizeGb: 500, health: "Healthy" }],
      displays: [{ name: "LG 27GL850", width: 2560, height: 1440, hz: 144, maxHz: 144 }],
      windows: "Windows 11 Famille 24H2", board: "MSI B550-A PRO",
      network: { adapter: "Realtek PCIe GbE Family Controller", kind: "Ethernet", linkMbps: 1000 },
    },
    quick: [{ title: "Démarrage", checks: [{ title: "Programmes au démarrage", status: "orange", value: "Discord, Steam, OneDrive", explanation: "Désactive ceux qui ne servent pas." }] }],
    advanced: {
      startedAt: "2026-12-06T15:05:00Z", durationSeconds: 330, completed: true,
      results: [
        { component: "processor", title: "Processeur sous charge", status: "green", value: "16 228 pts · 71 °C", explanation: "Aucune erreur.", score: 16228, method: 2 },
        { component: "storage", title: "Vitesse du SSD", status: "orange", value: "2 893 Mo/s", explanation: "SSD chaud (MsMpEng).", score: 2893, method: 2, disturbed: true },
      ],
    },
    ...overrides,
  };
}

async function call(e, method, path, { body, headers = {} } = {}) {
  const init = { method, headers: { ...headers } };
  if (body !== undefined) {
    init.body = typeof body === "string" ? body : JSON.stringify(body);
    init.headers["Content-Type"] ??= "application/json";
  }
  return worker.fetch(new Request(`https://unpark.fr${path}`, init), e, ctx);
}

const send = (e, flags, r = report()) => call(e, "POST", "/api/reports", { body: { flags, report: r } });

test("envoi complet : lien privé, version publique séparée, statistiques, code de suppression", async () => {
  const e = env();
  const res = await send(e, { store: true, stats: true, public: true });
  assert.equal(res.status, 201);
  const out = await res.json();
  assert.match(out.id, /^[A-Za-z0-9_-]{22}$/);
  assert.match(out.deleteCode, /^[A-Za-z0-9_-]{22}$/);
  assert.equal(out.url, `https://unpark.fr/r/${out.id}`);
  const publicId = out.publicUrl.split("/p/")[1];
  assert.notEqual(publicId, out.id); // le lien public ne donne jamais le lien privé
  assert.ok(e.REPORTS.store.has(`reports/${out.id}.json`));
  // Le code de suppression n'est jamais gardé en clair.
  const sub = e.DB.sqlite.prepare("SELECT delete_hash FROM submissions WHERE id = ?").get(out.id);
  assert.equal(sub.delete_hash.length, 64);
  assert.ok(!JSON.stringify(e.DB.sqlite.prepare("SELECT * FROM submissions").all()).includes(out.deleteCode));
  // Statistiques : score faussé du SSD exclu.
  const stats = e.DB.sqlite.prepare("SELECT cpu, cpu_score, cpu_method, ssd_score, dual, xmp FROM stats WHERE id = ?").get(out.id);
  assert.deepEqual({ ...stats }, { cpu: "AMD Ryzen 5 5500", cpu_score: 16228, cpu_method: 2, ssd_score: null, dual: 1, xmp: "Active" });

  const page = await call(e, "GET", `/r/${out.id}`);
  assert.equal(page.status, 200);
  assert.match(page.headers.get("X-Robots-Tag"), /noindex/);
  assert.match(page.headers.get("Content-Security-Policy"), /default-src 'none'/);
  assert.doesNotMatch(page.headers.get("Content-Security-Policy"), /script-src/); // aucun script autorisé
  const html = await page.text();
  assert.match(html, /AMD Ryzen 5 5500/);
  assert.match(html, /Discord, Steam, OneDrive/); // le lien privé (support) garde les noms de programmes
  assert.match(html, /Realtek PCIe GbE/);

  const pubPage = await (await call(e, "GET", `/p/${publicId}`)).text();
  const pub = pubPage.slice(pubPage.indexOf("<main"), pubPage.indexOf("</main>")); // le pied de page cite le Discord d'Unpark
  assert.match(pub, /AMD Ryzen 5 5500/);
  for (const hidden of ["Discord", "Steam", "OneDrive", "Realtek", "MsMpEng", "32.0.15.6094"]) assert.ok(!pub.includes(hidden), hidden);

  const list = await (await call(e, "GET", "/rapports")).text();
  assert.match(list, new RegExp(`/p/${publicId}`));
  assert.ok(!list.includes(out.id));
});

test("statistiques seules : rien d'enregistré en ligne, mais supprimables avec le code", async () => {
  const e = env();
  const out = await (await send(e, { store: false, stats: true, public: false })).json();
  assert.equal(out.url, null);
  assert.equal(e.REPORTS.store.size, 0);
  assert.equal(e.DB.sqlite.prepare("SELECT COUNT(*) AS n FROM stats").get().n, 1);
  assert.equal((await call(e, "DELETE", `/api/reports/${out.id}`, { headers: { "X-Delete-Code": out.deleteCode } })).status, 204);
  assert.equal(e.DB.sqlite.prepare("SELECT COUNT(*) AS n FROM stats").get().n, 0);
});

test("suppression : mauvais code refusé, bon code efface rapport, version publique et statistiques", async () => {
  const e = env();
  const out = await (await send(e, { store: true, stats: true, public: true })).json();
  assert.equal((await call(e, "DELETE", `/api/reports/${out.id}`, { headers: { "X-Delete-Code": "A".repeat(22) } })).status, 403);
  assert.equal((await call(e, "DELETE", `/api/reports/${out.id}`)).status, 403);
  assert.equal((await call(e, "DELETE", `/api/reports/${out.id}`, { headers: { "X-Delete-Code": out.deleteCode } })).status, 204);
  assert.equal(e.REPORTS.store.size, 0);
  for (const table of ["submissions", "reports", "stats"]) assert.equal(e.DB.sqlite.prepare(`SELECT COUNT(*) AS n FROM ${table}`).get().n, 0, table);
  assert.equal((await call(e, "GET", `/r/${out.id}`)).status, 404);
  assert.equal((await call(e, "GET", out.publicUrl.replace("https://unpark.fr", ""))).status, 404);
});

test("administrateur : suppression par l'identifiant public, jamais sans le bon jeton", async () => {
  const e = env();
  const out = await (await send(e, { store: true, stats: false, public: true })).json();
  const publicId = out.publicUrl.split("/p/")[1];
  assert.equal((await call(e, "DELETE", `/api/admin/reports/${publicId}`)).status, 401);
  assert.equal((await call(e, "DELETE", `/api/admin/reports/${publicId}`, { headers: { Authorization: "Bearer faux" } })).status, 401);
  assert.equal((await call(e, "DELETE", `/api/admin/reports/${publicId}`, { headers: { Authorization: `Bearer ${e.ADMIN_TOKEN}` } })).status, 204);
  assert.equal(e.REPORTS.store.size, 0);
  const noToken = env({ ADMIN_TOKEN: undefined });
  assert.equal((await call(noToken, "DELETE", `/api/admin/reports/${publicId}`, { headers: { Authorization: "Bearer undefined" } })).status, 401);
});

test("envois refusés : aucune case, public sans enregistrement, champ inconnu, trop gros, pas du JSON, trop d'envois", async () => {
  const e = env();
  const refused = await send(e, { store: false, stats: false, public: false });
  assert.equal(refused.status, 400);
  assert.equal(refused.headers.get("X-Unpark-Limit"), "on");
  assert.equal((await send(env({ SHARE_LIMIT: undefined }), { store: false, stats: false, public: false })).headers.get("X-Unpark-Limit"), "off");
  assert.equal((await send(e, { store: false, stats: true, public: true })).status, 400);
  const extra = report();
  extra.config.ssid = "MaBox-1234";
  const res = await send(e, { store: true, stats: false, public: false }, extra);
  assert.equal(res.status, 400);
  assert.match((await res.json()).error, /champ inconnu/);
  assert.equal((await call(e, "POST", "/api/reports", { body: "x".repeat(MAX_BODY + 1) })).status, 413);
  assert.equal((await call(e, "POST", "/api/reports", { body: "{", headers: { "Content-Type": "application/json" } })).status, 400);
  assert.equal((await call(e, "POST", "/api/reports", { body: "{}", headers: { "Content-Type": "text/plain" } })).status, 415);
  e.setAllowed(1);
  assert.equal((await send(e, { store: true, stats: false, public: false })).status, 201);
  assert.equal((await send(e, { store: true, stats: false, public: false })).status, 429);
  assert.equal(e.REPORTS.store.size, 1);
});

test("affichage sûr : aucun HTML venant d'un rapport, et filtre de secours sur les chemins et IP", async () => {
  const e = env();
  const evil = report();
  evil.config.cpu = `<script>alert(1)</script><img src=x onerror=alert(2)>`;
  evil.quick[0].checks[0].value = `Dossier C:\\Users\\Jean\\Jeux, box 192.168.1.1`;
  const out = await (await send(e, { store: true, stats: false, public: true }, evil)).json();
  const html = await (await call(e, "GET", `/r/${out.id}`)).text();
  assert.ok(!html.includes("<script>alert"));
  assert.ok(!html.includes("<img src=x"));
  assert.match(html, /&lt;script&gt;alert\(1\)&lt;\/script&gt;/);
  assert.match(html, /Dossier \[masqué\], box \[masqué\]/);
  assert.equal(esc(`"'<>&`), "&quot;&#39;&lt;&gt;&amp;");
  assert.equal(scrub("joe@mail.fr 3C:7C:3F:12:AB:CD"), "[masqué] [masqué]");
  assert.equal(scrub("Ping (1.1.1.1), box 192.168.1.1"), "Ping (1.1.1.1), box [masqué]");
  // Numéros de version de vrais pilotes AMD, NVIDIA, Intel : gardés (bug « pilote [IP] du 06/10/2019 »).
  for (const v of [
    "AMD Radeon RX 580 (pilote 27.20.1034.6 du 06/10/2019)",
    "AMD Radeon RX 7800 XT (pilote 31.0.21921.1000)",
    "NVIDIA GeForce RTX 4070 (pilote 31.0.15.4601)",
    "Intel(R) UHD Graphics 630 (pilote 26.20.100.7262)",
    "Intel(R) Arc(TM) A770 (pilote 31.0.101.5186)",
    "Pilote chipset AMD : Installé (version 8.11.26.148)",
    "Wi-Fi Intel AX201, pilote : 22.200.0.6 du 12/04/2023",
    "Wi-Fi Intel AX201 version 22.250.1.2",
    "Realtek Audio v6.0.9235.1",
    // Cas réel (rapport 1.6.4, Radeon RX 470, pilote AMD d'octobre 2019).
    "Pilote graphique : AMD Radeon RX 470 Series — pilote 19.30.25.10 du 06/10/2019",
    "Pilote graphique : AMD Radeon RX 470 Series — pilote 26.20.13025.10004 du 06/10/2019",
    "Pilote réseau : Intel(R) Wireless-AC 9560 160MHz — pilote 21.40.5.1 du 06/10/2019",
    "Composant 1.2.3.4.5 installé",
  ]) assert.equal(scrub(v), v);
  // Champ « pilote » de la config : un numéro seul n'est jamais une IP (RX 470, 19.30.25.10 : masqué en 1.6.5) ; un autre texte reste filtré.
  const gpu = (driver) => normalizeReport(report({ config: { ...report().config, gpus: [{ name: "AMD Radeon RX 470 Series", driver }] } })).config.gpus[0].driver;
  assert.equal(gpu("19.30.25.10"), "19.30.25.10");
  assert.equal(gpu("26.20.13025.10004"), "26.20.13025.10004");
  assert.equal(gpu("pilote de C:\\Users\\Jean"), "pilote de [masqué]");
  assert.equal(gpu("box 192.168.1.1"), "box [masqué]");
  // Une vraie IP reste masquée, même à côté d'une version.
  assert.equal(scrub("Box 192.168.1.254 (pilote 31.0.15.4601)"), "Box [masqué] (pilote 31.0.15.4601)");
  assert.equal(scrub("IP publique 86.245.12.7, pilote 22.200.0.6"), "IP publique [masqué], pilote 22.200.0.6");
  assert.equal(scrub("Passerelle 10.0.0.138."), "Passerelle [masqué].");
  assert.equal(scrub("SID S-1-5-21-3623811015-3361044348-30300820-1013, clé VK7JG-NPHTM-C97JM-9MPGT-3V66T"), "SID [masqué], clé [masqué]");
});

test("le rapport est reconstruit champ par champ et la version publique ne garde que config et résultats", () => {
  const r = normalizeReport(report());
  assert.deepEqual(Object.keys(r), ["schema", "app", "diagnosedAt", "config", "quick", "advanced"]);
  assert.throws(() => normalizeReport({ ...report(), schema: 2 }), Invalid);
  assert.throws(() => normalizeReport({ ...report(), app: "x".repeat(21) }), Invalid);
  assert.throws(() => normalizeReport({ ...report(), quick: [{ title: "a", checks: [{ title: "b", status: "violet", value: "c" }] }] }), Invalid);
  const p = publicView(r);
  assert.equal(p.config.network.adapter, undefined);
  assert.equal(p.config.gpus[0].driver, undefined);
  assert.deepEqual(p.quick[0].checks[0], { title: "Programmes au démarrage", status: "orange" });
  assert.equal(p.advanced.results[1].explanation, undefined);
  assert.equal(statsRow(r).ssd_score, null); // faussé
  assert.ok(renderReport(p, { isPublic: true }).includes("Diagnostic avancé"));
});

test("lecture : la date de consultation est mise à jour au plus une fois par jour, et la purge efface après 1 an sans consultation", async () => {
  const e = env();
  const out = await (await send(e, { store: true, stats: true, public: false })).json();
  const day = 86_400_000;
  e.DB.sqlite.prepare("UPDATE reports SET last_viewed = ? WHERE id = ?").run(Date.now() - 2 * day, out.id);
  assert.equal((await call(e, "GET", `/api/reports/${out.id}`)).status, 200);
  const viewed = e.DB.sqlite.prepare("SELECT last_viewed FROM reports WHERE id = ?").get(out.id).last_viewed;
  assert.ok(Date.now() - viewed < 60_000);

  assert.equal(await purge(e, Date.now() + 364 * day), 0);
  assert.equal(await purge(e, Date.now() + 366 * day), 1);
  assert.equal(e.REPORTS.store.size, 0);
  assert.equal(e.DB.sqlite.prepare("SELECT COUNT(*) AS n FROM stats").get().n, 1);      // statistiques gardées 2 ans
  assert.equal(e.DB.sqlite.prepare("SELECT COUNT(*) AS n FROM submissions").get().n, 1); // code toujours valable pour elles
  await purge(e, Date.now() + 731 * day);
  for (const table of ["submissions", "reports", "stats"]) assert.equal(e.DB.sqlite.prepare(`SELECT COUNT(*) AS n FROM ${table}`).get().n, 0, table);
});

test("adresses inconnues ou identifiants invalides : 404, et le reste du site n'est pas touché", async () => {
  const e = env();
  assert.equal((await call(e, "GET", "/r/court")).status, 404);
  assert.equal((await call(e, "GET", `/r/${"A".repeat(22)}`)).status, 404);
  assert.equal((await call(e, "GET", "/api/reports/x/y")).status, 404);
  assert.equal((await call(e, "PUT", `/api/reports/${"A".repeat(22)}`)).status, 405);
  assert.equal(await (await call(e, "GET", "/styles.css")).text(), "asset");
  const empty = await (await call(e, "GET", "/rapports")).text();
  assert.match(empty, /Aucun rapport public/);
});

test("liste publique : 24 par page, du plus récent au plus ancien, rapports masqués exclus", async () => {
  const e = env();
  for (let i = 0; i < 26; i++) await send(e, { store: true, stats: false, public: true }, report({ app: `1.4.${i}` }));
  e.DB.sqlite.exec("UPDATE reports SET created = rowid * 1000");
  e.DB.sqlite.exec("UPDATE reports SET hidden = 1 WHERE app = '1.4.25'");
  const first = await (await call(e, "GET", "/rapports")).text();
  assert.equal((first.match(/<li class="card">/g) ?? []).length, 24);
  const next = /avant=(\d+)/.exec(first)[1];
  const second = await (await call(e, "GET", `/rapports?avant=${next}`)).text();
  assert.equal((second.match(/<li class="card">/g) ?? []).length, 1);
});

test("sauvegarde : tout exporté avec le jeton de sauvegarde seulement (le jeton administrateur ne suffit pas)", async () => {
  const e = env();
  const out = await (await send(e, { store: true, stats: true, public: true })).json();
  assert.equal((await call(e, "GET", "/api/admin/export")).status, 401);
  assert.equal((await call(e, "GET", "/api/admin/export", { headers: { Authorization: `Bearer ${e.ADMIN_TOKEN}` } })).status, 401);
  const res = await call(e, "GET", "/api/admin/export", { headers: { Authorization: `Bearer ${e.BACKUP_TOKEN}` } });
  assert.equal(res.status, 200);
  const lines = (await res.text()).trim().split("\n").map((l) => JSON.parse(l));
  assert.equal(lines[0].format, 1);
  assert.deepEqual(lines.slice(1).map((l) => l.table), ["submissions", "reports", "stats"]);
  assert.ok(lines.slice(1).every((l) => l.row.id === out.id));
  assert.ok(!JSON.stringify(lines).includes(out.deleteCode));
  assert.equal((await call(env({ BACKUP_TOKEN: undefined }), "GET", "/api/admin/export", { headers: { Authorization: "Bearer undefined" } })).status, 401);
});

test("plafond global : au plus GLOBAL_LIMIT envois par 10 minutes sur tout le site", async () => {
  const e = env();
  const now = Date.now();
  await send(e, { store: false, stats: true, public: false }); // crée les tables
  const insert = e.DB.sqlite.prepare("INSERT INTO submissions (id, delete_hash, created) VALUES (?, 'x', ?)");
  for (let i = 1; i < GLOBAL_LIMIT; i++) insert.run(`old${i}`, now);
  const res = await send(e, { store: true, stats: false, public: false });
  assert.equal(res.status, 429);
  assert.equal(e.REPORTS.store.size, 0);
  e.DB.sqlite.exec(`UPDATE submissions SET created = ${now - 11 * 60_000}`);
  assert.equal((await send(e, { store: true, stats: false, public: false })).status, 201);
});

test("sauvegarde des rapports R2 : par pages, avec le jeton de sauvegarde seulement", async () => {
  const e = env();
  const ids = [];
  for (let i = 0; i < EXPORT_PAGE + 3; i++) {
    ids.push((await (await send(e, { store: true, stats: false, public: false }, report({ app: `1.4.${i}` }))).json()).id);
    e.DB.sqlite.exec("UPDATE submissions SET created = 1"); // hors du plafond global de 10 minutes
  }
  await send(e, { store: false, stats: true, public: false }); // statistiques seules : pas de rapport R2
  assert.equal((await call(e, "GET", "/api/admin/export/reports", { headers: { Authorization: `Bearer ${e.ADMIN_TOKEN}` } })).status, 401);
  const auth = { Authorization: `Bearer ${e.BACKUP_TOKEN}` };
  const got = [];
  let after = "";
  for (let pages = 0; pages < 5; pages++) {
    const res = await call(e, "GET", `/api/admin/export/reports${after ? `?after=${after}` : ""}`, { headers: auth });
    assert.equal(res.status, 200);
    const [head, ...lines] = (await res.text()).trim().split("\n").map((l) => JSON.parse(l));
    assert.ok(lines.length <= EXPORT_PAGE);
    for (const l of lines) { assert.equal(l.report.schema, 1); got.push(l.id); }
    if (!head.next) break;
    after = head.next;
  }
  assert.deepEqual(got, [...ids].sort());
  assert.equal((await call(e, "GET", "/api/admin/export/reports?after=../x", { headers: auth })).status, 400);
});

test("/rapports : encadré « Tes rapports », champ « Ouvrir un rapport » et menu", async () => {
  const e = env();
  const html = await (await call(e, "GET", "/rapports")).text();
  assert.match(html, /Mes rapports en ligne/);
  assert.match(html, /action="\/rapports\/ouvrir"/);
  assert.match(html, /class="nav-reports" href="\/rapports" aria-current="page">Rapports/);
  const res = await call(e, "GET", "/rapports");
  assert.match(res.headers.get("Content-Security-Policy"), /form-action 'self'/);
  const id = "A".repeat(22);
  for (const lien of [`https://unpark.fr/r/${id}`, `unpark.fr/r/${id}`, ` https://www.unpark.fr/r/${id}/ `, id]) {
    const r = await call(e, "GET", `/rapports/ouvrir?lien=${encodeURIComponent(lien)}`);
    assert.equal(r.status, 303, lien);
    assert.equal(r.headers.get("Location"), `/r/${id}`);
  }
  assert.equal((await call(e, "GET", `/rapports/ouvrir?lien=${encodeURIComponent(`unpark.fr/p/${id}`)}`)).headers.get("Location"), `/p/${id}`);
  for (const lien of [`https://evil.example/r/${id}`, `https://unpark.fr.evil.example/r/${id}`, "//evil.example", `https://unpark.fr/r/${id}/../../x`, "<script>", ""]) {
    const r = await call(e, "GET", `/rapports/ouvrir?lien=${encodeURIComponent(lien)}`);
    assert.equal(r.status, 400, lien);
    const body = await r.text();
    assert.match(body, /Ce n&#39;est pas un lien de rapport Unpark/); // texte échappé
    assert.ok(!body.includes("<script>"));
  }
  assert.equal(parseReportLink("javascript:alert(1)"), null);
});

// ---------- Aperçu des liens (Open Graph, pour Discord) ----------

const DISCORD_UA = "Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)";
const meta = (html, prop) => {
  const m = new RegExp(`<meta (?:property|name)="${prop}" content="([^"]*)">`).exec(html);
  return m ? m[1] : null;
};

test("aperçu Discord : balises Open Graph sur /r/ et /p/, tirées de la version publique seulement", async () => {
  const e = env();
  const out = await (await send(e, { store: true, stats: false, public: true })).json();
  const publicId = out.publicUrl.split("/p/")[1];
  for (const [path, url] of [[`/r/${out.id}`, out.url], [`/p/${publicId}`, out.publicUrl]]) {
    const res = await call(e, "GET", path, { headers: { "User-Agent": DISCORD_UA } });
    assert.equal(res.status, 200, path);
    assert.match(res.headers.get("X-Robots-Tag"), /noindex/);
    const html = await res.text();
    assert.match(html, /<meta name="robots" content="noindex, nofollow">/);
    assert.equal(meta(html, "og:site_name"), "Unpark · Diagnostic avancé");
    assert.equal(meta(html, "og:title"), "MSI B550-A PRO");
    assert.equal(meta(html, "og:description"),
      "AMD Ryzen 5 5500 · NVIDIA GeForce GTX 1660 SUPER · 16 Go de RAM DDR4 à 3600 MT/s · 2 points à vérifier");
    assert.equal(meta(html, "og:url"), url);
    assert.equal(meta(html, "og:image"), "https://unpark.fr/logo-512.png");
    assert.equal(meta(html, "og:image:width"), "512");
    assert.equal(meta(html, "theme-color"), "#f0b44a"); // orange : points à vérifier, aucun rouge
    // Rien qui ne soit dans la version publique : ni valeurs, ni explications, ni pilote, ni carte réseau, ni disque, ni Windows.
    const head = html.slice(0, html.indexOf("</head>"));
    for (const secret of ["Discord, Steam", "Désactive", "32.0.15", "Realtek", "CT500P310", "Windows 11", "MsMpEng", "LG 27GL850"]) assert.ok(!head.includes(secret), `${path} : ${secret}`);
  }
});

test("aperçu : diagnostic rapide, carte mère absente, résultat vert ou rouge, texte échappé", () => {
  const r = normalizeReport(report({ advanced: null, quick: [{ title: "Écran", checks: [{ title: "Fréquence", status: "green", value: "144 Hz" }] }] }));
  r.config.board = null;
  r.config.cpu = `Ryzen "5" <script>alert(1)</script> & co`;
  const m = previewMeta(publicView(r), "https://unpark.fr/p/x");
  assert.equal(m.siteName, "Unpark · Diagnostic rapide");
  assert.equal(m.title, r.config.cpu); // processeur si la carte mère manque
  assert.ok(m.description.endsWith("Aucun problème"));
  assert.equal(m.theme, "#3ddc97");
  const html = renderReport(publicView(r), { isPublic: true, url: "https://unpark.fr/p/x" });
  assert.ok(!html.includes("<script>"));
  assert.match(html, /<meta property="og:title" content="Ryzen &quot;5&quot; &lt;script&gt;alert\(1\)&lt;\/script&gt; &amp; co">/);
  r.quick[0].checks.push({ title: "Erreurs WHEA", status: "red", value: "3" });
  const red = previewMeta(publicView(r), "u");
  assert.equal(red.theme, "#f06a6a");
  assert.ok(red.description.endsWith("1 point à vérifier"));
  // Pages sans adresse (liste, introuvable) : pas d'aperçu, couleur du site.
  assert.ok(!renderReport(publicView(r), { isPublic: true }).includes("og:title"));
});

test("aperçu : la visite d'un robot (Discord…) ou un HEAD ne compte pas comme une consultation, et la limite d'envois ne bloque pas la lecture", async () => {
  const e = env();
  const out = await (await send(e, { store: true, stats: false, public: false })).json();
  const old = Date.now() - 2 * 86_400_000;
  const viewed = () => e.DB.sqlite.prepare("SELECT last_viewed FROM reports WHERE id = ?").get(out.id).last_viewed;
  e.DB.sqlite.prepare("UPDATE reports SET last_viewed = ? WHERE id = ?").run(old, out.id);
  e.setAllowed(0); // limite d'envois épuisée : seuls les envois sont refusés
  for (let i = 0; i < 20; i++) assert.equal((await call(e, "GET", `/r/${out.id}`, { headers: { "User-Agent": DISCORD_UA } })).status, 200);
  assert.equal((await call(e, "HEAD", `/r/${out.id}`)).status, 200);
  assert.equal(viewed(), old);
  assert.equal((await send(e, { store: true, stats: false, public: false })).status, 429);
  await call(e, "GET", `/r/${out.id}`, { headers: { "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36" } });
  assert.ok(Date.now() - viewed() < 60_000); // une vraie personne : consultation comptée
  for (const ua of [DISCORD_UA, "Twitterbot/1.0", "facebookexternalhit/1.1", "Slackbot-LinkExpanding 1.0", "TelegramBot (like TwitterBot)", "WhatsApp/2.23"]) assert.ok(isPreviewBot(ua), ua);
  assert.ok(!isPreviewBot("Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0"));
});

// ---------- Modération (scripts/admin-rapport.sh) ----------

test("modération : masquer / réafficher par lien privé ou public, lister avec les masqués, jamais sans le bon jeton", async () => {
  const e = env();
  const auth = { Authorization: `Bearer ${e.ADMIN_TOKEN}` };
  const out = await (await send(e, { store: true, stats: true, public: true })).json();
  const publicId = out.publicUrl.split("/p/")[1];
  const privateOnly = await (await send(e, { store: true, stats: false, public: false })).json();

  for (const headers of [{}, { Authorization: "Bearer faux" }]) {
    assert.equal((await call(e, "POST", `/api/admin/reports/${publicId}/hide`, { headers })).status, 401);
    assert.equal((await call(e, "GET", "/api/admin/reports", { headers })).status, 401);
  }
  assert.equal((await call(env({ ADMIN_TOKEN: undefined }), "GET", "/api/admin/reports", { headers: { Authorization: "Bearer undefined" } })).status, 401);

  const hide = await call(e, "POST", `/api/admin/reports/${out.id}/hide`, { headers: auth }); // lien privé accepté
  assert.equal(hide.status, 200);
  assert.deepEqual(await hide.json(), { publicId, publicUrl: out.publicUrl, hidden: true });
  assert.ok(!(await (await call(e, "GET", "/rapports")).text()).includes(publicId));
  assert.equal((await call(e, "GET", `/p/${publicId}`)).status, 404);
  assert.equal((await call(e, "GET", `/r/${out.id}`)).status, 200); // rien de supprimé
  assert.equal(e.DB.sqlite.prepare("SELECT COUNT(*) AS n FROM stats").get().n, 1);

  const list = await (await call(e, "GET", "/api/admin/reports?limit=5", { headers: auth })).json();
  assert.equal(list.reports.length, 1); // le rapport sans version publique n'est pas listé
  assert.equal(list.reports[0].publicId, publicId);
  assert.equal(list.reports[0].hidden, true);
  assert.equal(list.reports[0].board, "MSI B550-A PRO");
  assert.equal(list.reports[0].toCheck, 2);
  assert.match(list.reports[0].created, /^\d{4}-\d{2}-\d{2}T/);
  assert.ok(!JSON.stringify(list).includes(out.id)); // jamais le lien privé dans la liste

  assert.equal((await call(e, "POST", `/api/admin/reports/${publicId}/unhide`, { headers: auth })).status, 200);
  assert.equal((await call(e, "GET", `/p/${publicId}`)).status, 200);
  assert.equal((await call(e, "POST", `/api/admin/reports/${privateOnly.id}/hide`, { headers: auth })).status, 409);
  assert.equal((await call(e, "POST", `/api/admin/reports/${"x".repeat(22)}/hide`, { headers: auth })).status, 404);
  assert.equal((await call(e, "POST", "/api/admin/reports/../hide", { headers: auth })).status, 404);
});
