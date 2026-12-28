// Rapports en ligne d'Unpark (envoyés seulement quand l'utilisateur clique sur « Envoyer » dans l'appli).
//
// - POST   /api/reports            : { flags: { store, stats, public }, report } → { id, url?, publicUrl?, deleteCode }
// - GET    /api/reports/{id}       : le rapport (JSON normalisé)
// - DELETE /api/reports/{id}       : avec le code de suppression (en-tête X-Delete-Code) → rapport, version publique et statistiques effacés
// - GET    /r/{id}                 : page du rapport (lien privé à donner au support), jamais indexée
// - GET    /p/{publicId}           : version publique (config et résultats seulement), identifiant DIFFÉRENT du lien privé
// - GET    /rapports               : derniers rapports publics
// - DELETE /api/admin/reports/{id ou publicId} : suppression par l'administrateur (en-tête Authorization: Bearer ADMIN_TOKEN)
// - POST   /api/admin/reports/{id ou publicId}/hide | /unhide : retire de /rapports (et de /p/…) ou y remet, même jeton
// - GET    /api/admin/reports?limit=N : derniers rapports publics, masqués compris (modération), même jeton
// - GET    /api/admin/export       : sauvegarde de la base D1 (lecture seule, en-tête Authorization: Bearer BACKUP_TOKEN), tirée chaque nuit par le serveur maison
// - GET    /api/admin/export/reports?after=… : sauvegarde des rapports complets (R2), par pages de 100, même jeton
// - tâche planifiée quotidienne : rapports non consultés depuis 1 an et statistiques de plus de 2 ans effacés
//
// Sécurité : seuls les champs connus sont gardés (tout le reste est refusé), longueurs bornées, textes affichés comme du texte
// (échappés, jamais de HTML venant d'un rapport), politique de sécurité sans aucun script. Aucune adresse IP n'est enregistrée :
// la limite d'envois s'en sert à la volée. Identifiants et codes de suppression : 128 bits aléatoires ; seule l'empreinte du code est gardée.

export const MAX_BODY = 256 * 1024;
export const REPORT_DAYS = 365;      // suppression après 1 an sans consultation
export const STATS_DAYS = 2 * 365;   // statistiques gardées 2 ans
export const GLOBAL_LIMIT = 100;     // envois au plus sur tout le site par fenêtre de 10 minutes (la limite par IP de Cloudflare est approximative)
const GLOBAL_WINDOW = 10 * 60_000;
const DAY = 86_400_000;
const VIEW_UPDATE = DAY;            // date de consultation mise à jour au plus une fois par jour
const SITE = "https://unpark.fr";
const ID = /^[A-Za-z0-9_-]{22}$/;
const PAGE_SIZE = 24;

// ---------- Validation (mêmes limites que ShareReportBuilder.cs) ----------

const L = { name: 120, value: 300, explanation: 1500, sections: 20, checks: 60, gpus: 4, disks: 12, displays: 6, results: 8 };
const STATUSES = new Set(["green", "orange", "red", "info"]);
const COMPONENTS = new Set(["processor", "memory", "graphics", "storage", "hardwareErrors"]);

export class Invalid extends Error {}

function obj(v, where) {
  if (v === null || typeof v !== "object" || Array.isArray(v)) throw new Invalid(`${where} : objet attendu`);
  return v;
}
function only(o, keys, where) {
  for (const k of Object.keys(o)) if (!keys.includes(k)) throw new Invalid(`${where} : champ inconnu « ${String(k).slice(0, 40)} »`);
}
function str(v, max, where, optional = false) {
  if (v === undefined || v === null) {
    if (optional) return null;
    throw new Invalid(`${where} : texte attendu`);
  }
  if (typeof v !== "string") throw new Invalid(`${where} : texte attendu`);
  if (v.length > max) throw new Invalid(`${where} : trop long`);
  // Caractères de contrôle retirés (sauf retour à la ligne), puis filtre de secours (chemins, IP, e-mails).
  return scrub(v.replace(/[\u0000-\u0009\u000B-\u001F\u007F]/g, ""));
}
/** Champ « pilote » de la config : un numéro de version seul (« 19.30.25.10 ») est gardé tel quel, sinon filtre normal. */
function driverVersion(v) {
  const s = str(v, 40, "pilote", true);
  return s !== null && /^\d+(?:\.\d+){0,5}$/.test(v.trim()) ? v.trim() : s;
}
function num(v, min, max, where, optional = false, integer = false) {
  if (v === undefined || v === null) {
    if (optional) return null;
    throw new Invalid(`${where} : nombre attendu`);
  }
  if (typeof v !== "number" || !Number.isFinite(v) || v < min || v > max || (integer && !Number.isInteger(v))) throw new Invalid(`${where} : nombre invalide`);
  return v;
}
function bool(v, where, optional = false) {
  if ((v === undefined || v === null) && optional) return null;
  if (typeof v !== "boolean") throw new Invalid(`${where} : oui/non attendu`);
  return v;
}
function list(v, max, where) {
  if (v === undefined || v === null) return [];
  if (!Array.isArray(v)) throw new Invalid(`${where} : liste attendue`);
  if (v.length > max) throw new Invalid(`${where} : trop d'éléments`);
  return v;
}
function date(v, where) {
  if (typeof v !== "string" || v.length > 40 || Number.isNaN(Date.parse(v))) throw new Invalid(`${where} : date attendue`);
  return new Date(Date.parse(v)).toISOString();
}
function oneOf(v, set, where) {
  if (typeof v !== "string" || !set.has(v)) throw new Invalid(`${where} : valeur inconnue`);
  return v;
}

/** Filtre de secours, en plus de celui de l'appli : chemins, adresses IP (v4) et MAC, e-mails, SID, clés de produit → « [masqué] ». */
export const MASKED = "[masqué]";
/** Serveurs publics mesurés par l'appli (Cloudflare, Google, Quad9) : gardés, comme dans l'appli. */
const PUBLIC_SERVERS = new Set(["1.1.1.1", "1.0.0.1", "8.8.8.8", "8.8.4.4", "9.9.9.9"]);
export function scrub(s) {
  return s
    .replace(/\b[\w.+-]+@[\w-]+(?:\.[\w-]+)+\b/g, MASKED)
    .replace(/\\\\[^\s\\"«»<>|;,()]+\\(?:(?! — )[^\r\n"«»<>|;,():])*/g, MASKED)
    .replace(/\b[A-Za-z]:\\(?:(?! — )[^\r\n"«»<>|;,():])*/g, MASKED)
    .replace(/\bS-1-\d{1,2}(?:-\d+){1,14}\b/g, MASKED)
    .replace(/\b[A-Za-z0-9]{5}(?:-[A-Za-z0-9]{5}){4}\b/g, MASKED)
    .replace(/\b[0-9A-Fa-f]{2}(?:[:-][0-9A-Fa-f]{2}){5}\b/g, MASKED)
    .replace(IPV4, maskIpv4);
}

// Même règle que l'appli (ShareScrubber) : exactement 4 nombres ; gardé si une partie dépasse 255 ou après « pilote », « version », « v »
// (numéros de version des pilotes AMD 27.20.1034.6, NVIDIA 31.0.15.4601, Intel Wi-Fi 22.200.0.6).
const IPV4 = /(?<!\d|\d\.)\d+(?:\.\d+){3}(?!\.?\d)/g;
const VERSION_WORD = /(?:^|[^\p{L}\p{N}])(?:pilotes?|version|v)\s*:?\s*$/iu;
function maskIpv4(ip, offset, whole) {
  if (PUBLIC_SERVERS.has(ip)) return ip;
  if (ip.split(".").some((part) => part.length > 3 || Number(part) > 255)) return ip;
  return VERSION_WORD.test(whole.slice(Math.max(0, offset - 24), offset)) ? ip : MASKED;
}

/** Rapport reconstruit champ par champ (jamais l'objet reçu tel quel). Lève Invalid si un champ est inconnu ou incorrect. */
export function normalizeReport(input) {
  const r = obj(input, "rapport");
  only(r, ["schema", "app", "diagnosedAt", "config", "quick", "advanced"], "rapport");
  if (r.schema !== 1) throw new Invalid("rapport : version de format inconnue");
  const c = obj(r.config, "config");
  only(c, ["cpu", "cpuCores", "cpuThreads", "gpus", "ram", "disks", "displays", "windows", "board", "network"], "config");
  const config = {
    cpu: str(c.cpu, L.name, "processeur", true),
    cpuCores: num(c.cpuCores, 1, 1024, "cœurs", true, true),
    cpuThreads: num(c.cpuThreads, 1, 4096, "fils", true, true),
    gpus: list(c.gpus, L.gpus, "cartes graphiques").map((g, i) => {
      obj(g, `carte graphique ${i}`);
      only(g, ["name", "driver"], "carte graphique");
      return { name: str(g.name, L.name, "carte graphique"), driver: driverVersion(g.driver) };
    }),
    ram: null,
    disks: list(c.disks, L.disks, "disques").map((d) => {
      obj(d, "disque");
      only(d, ["model", "type", "sizeGb", "health"], "disque");
      return { model: str(d.model, L.name, "disque"), type: str(d.type, 40, "type de disque"), sizeGb: num(d.sizeGb, 0, 1e6, "taille", true),
        health: str(d.health, 20, "santé") };
    }),
    displays: list(c.displays, L.displays, "écrans").map((d) => {
      obj(d, "écran");
      only(d, ["name", "width", "height", "hz", "maxHz"], "écran");
      return { name: str(d.name, L.name, "écran"), width: num(d.width, 0, 20000, "largeur", false, true), height: num(d.height, 0, 20000, "hauteur", false, true),
        hz: num(d.hz, 0, 1000, "fréquence", false, true), maxHz: num(d.maxHz, 0, 1000, "fréquence max", false, true) };
    }),
    windows: str(c.windows, L.name, "Windows", true),
    board: str(c.board, L.name, "carte mère", true),
    network: null,
  };
  if (c.ram !== undefined && c.ram !== null) {
    const m = obj(c.ram, "RAM");
    only(m, ["totalGb", "modules", "type", "ratedMts", "configuredMts", "dualChannel", "xmp"], "RAM");
    config.ram = { totalGb: num(m.totalGb, 0, 65536, "RAM"), modules: num(m.modules, 0, 64, "barrettes", false, true),
      type: m.type == null ? null : oneOf(m.type, new Set(["DDR4", "DDR5"]), "type de RAM"),
      ratedMts: num(m.ratedMts, 0, 20000, "vitesse prévue", true, true), configuredMts: num(m.configuredMts, 0, 20000, "vitesse", true, true),
      dualChannel: bool(m.dualChannel, "double canal", true), xmp: m.xmp == null ? null : oneOf(m.xmp, new Set(["Active", "Inactive"]), "XMP") };
  }
  if (c.network !== undefined && c.network !== null) {
    const n = obj(c.network, "réseau");
    only(n, ["adapter", "kind", "linkMbps", "wifiBand"], "réseau");
    config.network = { adapter: str(n.adapter, L.name, "carte réseau", true), kind: oneOf(n.kind, new Set(["Ethernet", "Wi-Fi", "Autre"]), "réseau"),
      linkMbps: num(n.linkMbps, 0, 1e6, "débit du lien", true, true), wifiBand: n.wifiBand == null ? null : oneOf(n.wifiBand, new Set(["2,4 GHz", "5 GHz", "6 GHz"]), "bande Wi-Fi") };
  }
  const quick = list(r.quick, L.sections, "diagnostic").map((s) => {
    obj(s, "section");
    only(s, ["title", "checks"], "section");
    return { title: str(s.title, L.name, "section"), checks: list(s.checks, L.checks, "lignes").map((k) => {
      obj(k, "ligne");
      only(k, ["title", "status", "value", "explanation"], "ligne");
      return { title: str(k.title, L.name, "ligne"), status: oneOf(k.status, STATUSES, "couleur"), value: str(k.value, L.value, "valeur"),
        explanation: str(k.explanation, L.explanation, "explication", true) };
    }) };
  });
  let advanced = null;
  if (r.advanced !== undefined && r.advanced !== null) {
    const a = obj(r.advanced, "diagnostic avancé");
    only(a, ["startedAt", "durationSeconds", "completed", "stopReason", "results"], "diagnostic avancé");
    advanced = { startedAt: date(a.startedAt, "début"), durationSeconds: num(a.durationSeconds, 0, 86400, "durée", false, true),
      completed: bool(a.completed, "terminé"), stopReason: str(a.stopReason, L.value, "arrêt", true),
      results: list(a.results, L.results, "résultats").map((x) => {
        obj(x, "résultat");
        only(x, ["component", "title", "status", "value", "explanation", "score", "method", "disturbed"], "résultat");
        return { component: oneOf(x.component, COMPONENTS, "composant"), title: str(x.title, L.name, "titre"), status: oneOf(x.status, STATUSES, "couleur"),
          value: str(x.value, L.value, "valeur"), explanation: str(x.explanation, L.explanation, "explication", true),
          score: num(x.score, -1e6, 1e9, "score", true), method: num(x.method, 1, 100, "méthode", true, true), disturbed: bool(x.disturbed, "faussé", true) };
      }) };
  }
  return { schema: 1, app: str(r.app, 20, "version"), diagnosedAt: date(r.diagnosedAt, "date"), config, quick, advanced };
}

export function normalizeFlags(input) {
  const f = obj(input, "cases");
  only(f, ["store", "stats", "public"], "cases");
  const flags = { store: bool(f.store, "enregistrer"), stats: bool(f.stats, "statistiques"), public: bool(f.public, "public") };
  if (!flags.store && !flags.stats) throw new Invalid("aucune case cochée");
  if (flags.public && !flags.store) throw new Invalid("rapport public sans enregistrement");
  return flags;
}

/** Version publique : config sans carte réseau ni pilotes, couleurs du diagnostic rapide sans valeurs, résultats avancés sans explications. */
export function publicView(report) {
  const c = report.config;
  return {
    app: report.app,
    diagnosedAt: report.diagnosedAt,
    config: {
      cpu: c.cpu, cpuCores: c.cpuCores, cpuThreads: c.cpuThreads,
      gpus: c.gpus.map((g) => ({ name: g.name })),
      ram: c.ram,
      disks: c.disks.map((d) => ({ model: d.model, type: d.type, sizeGb: d.sizeGb })),
      displays: c.displays.map((d) => ({ name: d.name, width: d.width, height: d.height, hz: d.hz, maxHz: d.maxHz })),
      windows: c.windows, board: c.board,
      network: c.network ? { kind: c.network.kind, linkMbps: c.network.linkMbps } : null,
    },
    quick: report.quick.map((s) => ({ title: s.title, checks: s.checks.map((k) => ({ title: k.title, status: k.status })) })),
    advanced: report.advanced
      ? { completed: report.advanced.completed, results: report.advanced.results.map((x) => ({ component: x.component, title: x.title, status: x.status, value: x.value })) }
      : null,
  };
}

/** Ligne de statistiques (scores faussés exclus), ou null si rien d'utile. */
export function statsRow(report) {
  const c = report.config;
  const score = (component) => {
    const x = report.advanced?.results.find((r) => r.component === component && r.status !== "info" && !r.disturbed);
    return x && typeof x.score === "number" ? { score: x.score, method: x.method ?? 1 } : { score: null, method: null };
  };
  const cpu = score("processor"), ram = score("memory"), gpu = score("graphics"), ssd = score("storage");
  return {
    cpu: c.cpu, cpu_threads: c.cpuThreads, gpu: c.gpus[0]?.name ?? null, ram_gb: c.ram?.totalGb ?? null, ram_type: c.ram?.type ?? null,
    ram_mts: c.ram?.configuredMts ?? null, dual: c.ram?.dualChannel == null ? null : c.ram.dualChannel ? 1 : 0, xmp: c.ram?.xmp ?? null,
    windows: c.windows, cpu_score: cpu.score, cpu_method: cpu.method, ram_score: ram.score, gpu_score: gpu.score, gpu_method: gpu.method,
    ssd_score: ssd.score, ssd_method: ssd.method,
  };
}

// ---------- Stockage ----------

const SCHEMA = [
  `CREATE TABLE IF NOT EXISTS submissions (id TEXT PRIMARY KEY, delete_hash TEXT NOT NULL, created INTEGER NOT NULL)`,
  `CREATE TABLE IF NOT EXISTS reports (id TEXT PRIMARY KEY, public_id TEXT UNIQUE, created INTEGER NOT NULL, last_viewed INTEGER NOT NULL,
     app TEXT, size INTEGER NOT NULL, public_json TEXT, hidden INTEGER NOT NULL DEFAULT 0)`,
  `CREATE INDEX IF NOT EXISTS reports_viewed ON reports(last_viewed)`,
  `CREATE INDEX IF NOT EXISTS submissions_created ON submissions(created)`,
  `CREATE INDEX IF NOT EXISTS reports_public_created ON reports(created) WHERE public_id IS NOT NULL`,
  `CREATE TABLE IF NOT EXISTS stats (id TEXT PRIMARY KEY, created INTEGER NOT NULL, app TEXT, cpu TEXT, cpu_threads INTEGER, gpu TEXT,
     ram_gb REAL, ram_type TEXT, ram_mts INTEGER, dual INTEGER, xmp TEXT, windows TEXT, cpu_score REAL, cpu_method INTEGER, ram_score REAL,
     gpu_score REAL, gpu_method INTEGER, ssd_score REAL, ssd_method INTEGER)`,
  `CREATE INDEX IF NOT EXISTS stats_created ON stats(created)`,
];
const ready = new WeakMap();
/** Tables créées au premier appel (rien à lancer à la main dans Cloudflare). */
export function ensureSchema(db) {
  if (!ready.has(db)) ready.set(db, db.batch(SCHEMA.map((sql) => db.prepare(sql))).catch((e) => { ready.delete(db); throw e; }));
  return ready.get(db);
}

export function randomId() {
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  return btoa(String.fromCharCode(...bytes)).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

export async function sha256(text) {
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text));
  return [...new Uint8Array(digest)].map((b) => b.toString(16).padStart(2, "0")).join("");
}

function timingSafeEqual(a, b) {
  if (typeof a !== "string" || typeof b !== "string" || a.length !== b.length) return false;
  let diff = 0;
  for (let i = 0; i < a.length; i++) diff |= a.charCodeAt(i) ^ b.charCodeAt(i);
  return diff === 0;
}

const r2Key = (id) => `reports/${id}.json`;

async function deleteSubmission(env, id) {
  await env.REPORTS.delete(r2Key(id));
  await env.DB.batch([
    env.DB.prepare("DELETE FROM reports WHERE id = ?").bind(id),
    env.DB.prepare("DELETE FROM stats WHERE id = ?").bind(id),
    env.DB.prepare("DELETE FROM submissions WHERE id = ?").bind(id),
  ]);
}

/** Tâche quotidienne : rapports non consultés depuis 1 an, statistiques de plus de 2 ans, envois devenus vides. */
export async function purge(env, now = Date.now()) {
  await ensureSchema(env.DB);
  const old = await env.DB.prepare("SELECT id FROM reports WHERE last_viewed < ? LIMIT 500").bind(now - REPORT_DAYS * DAY).all();
  for (const { id } of old.results ?? []) {
    await env.REPORTS.delete(r2Key(id));
    await env.DB.prepare("DELETE FROM reports WHERE id = ?").bind(id).run();
  }
  await env.DB.prepare("DELETE FROM stats WHERE created < ?").bind(now - STATS_DAYS * DAY).run();
  await env.DB.prepare("DELETE FROM submissions WHERE id NOT IN (SELECT id FROM reports) AND id NOT IN (SELECT id FROM stats)").run();
  return (old.results ?? []).length;
}

// ---------- Réponses ----------

const PAGE_HEADERS = {
  "Content-Type": "text/html; charset=utf-8",
  "Content-Security-Policy": "default-src 'none'; style-src 'self'; img-src 'self'; font-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'",
  "X-Robots-Tag": "noindex, nofollow, noarchive",
  "Referrer-Policy": "no-referrer",
  "X-Content-Type-Options": "nosniff",
  "Cache-Control": "no-store",
};
const JSON_HEADERS = { "Content-Type": "application/json; charset=utf-8", "X-Robots-Tag": "noindex", "Cache-Control": "no-store", "X-Content-Type-Options": "nosniff" };

const json = (body, status = 200) => new Response(JSON.stringify(body), { status, headers: JSON_HEADERS });
const error = (status, message) => json({ error: message }, status);
const page = (html, status = 200) => new Response(html, { status, headers: PAGE_HEADERS });

// ---------- Pages (tout texte venant d'un rapport passe par esc) ----------

export function esc(v) {
  return String(v ?? "").replace(/[&<>"']/g, (ch) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[ch]);
}

const STATUS_LABEL = { green: "OK", orange: "À vérifier", red: "Problème", info: "Info" };
const dateFr = (iso) => new Date(iso).toLocaleString("fr-FR", { timeZone: "Europe/Paris", day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit" });
const fr = (n, digits = 0) => Number(n).toLocaleString("fr-FR", { maximumFractionDigits: digits });

// ---------- Aperçu des liens (Discord, etc.) ----------

const SITE_IMAGE = `${SITE}/logo-512.png`; // PNG : Discord n'affiche pas les SVG
const THEME = { green: "#3ddc97", orange: "#f0b44a", red: "#f06a6a" };
// Robots qui fabriquent l'aperçu d'un lien collé (Discord, réseaux sociaux, messageries) ou qui indexent : leur visite n'est pas une consultation.
const PREVIEW_BOTS = /discordbot|twitterbot|facebookexternalhit|facebot|slackbot|telegrambot|whatsapp|linkedinbot|skypeuripreview|redditbot|embedly|iframely|mastodon|pinterest|vkshare|googlebot|bingbot|applebot|duckduckbot|yandex|baiduspider|bot\b|crawler|spider/i;

/** Visite d'un robot d'aperçu ou d'indexation (en-tête User-Agent). */
export function isPreviewBot(userAgent) {
  return PREVIEW_BOTS.test(userAgent || "");
}

/**
 * Balises de l'aperçu, fabriquées UNIQUEMENT à partir de la version publique du rapport (publicView) : carte mère, processeur,
 * cartes graphiques, RAM et couleurs des résultats. Jamais de valeur ni d'explication du diagnostic, ni carte réseau, ni pilote.
 */
export function previewMeta(view, url) {
  const all = view.quick.flatMap((s) => s.checks).concat(view.advanced?.results ?? []);
  const red = all.filter((x) => x.status === "red").length;
  const orange = all.filter((x) => x.status === "orange").length;
  const toCheck = red + orange;
  const c = view.config;
  const ram = c.ram && c.ram.totalGb ? `${fr(c.ram.totalGb, 1)} Go de RAM${c.ram.type ? ` ${c.ram.type}` : ""}${c.ram.configuredMts ? ` à ${c.ram.configuredMts} MT/s` : ""}` : null;
  const gpus = c.gpus.map((g) => g.name).filter(Boolean).join(" + ") || null;
  const result = toCheck === 0 ? "Aucun problème" : `${toCheck} point${toCheck > 1 ? "s" : ""} à vérifier`;
  return {
    siteName: `Unpark · Diagnostic${view.advanced ? " avancé" : ""}`,
    title: c.board || c.cpu || "Rapport Unpark",
    description: [c.cpu, gpus, ram, result].filter(Boolean).join(" · "),
    url,
    theme: THEME[red ? "red" : orange ? "orange" : "green"],
  };
}

function metaTags(m) {
  if (!m) return `  <meta name="theme-color" content="#0F1115">`;
  return [
    `  <meta name="theme-color" content="${esc(m.theme)}">`,
    `  <meta property="og:type" content="website">`,
    `  <meta property="og:locale" content="fr_FR">`,
    `  <meta property="og:site_name" content="${esc(m.siteName)}">`,
    `  <meta property="og:title" content="${esc(m.title)}">`,
    `  <meta property="og:description" content="${esc(m.description)}">`,
    `  <meta property="og:url" content="${esc(m.url)}">`,
    `  <meta property="og:image" content="${esc(SITE_IMAGE)}">`,
    `  <meta property="og:image:type" content="image/png">`,
    `  <meta property="og:image:width" content="512">`,
    `  <meta property="og:image:height" content="512">`,
    `  <meta property="og:image:alt" content="Logo Unpark">`,
    `  <meta name="twitter:card" content="summary">`,
  ].join("\n");
}

function layout(title, body, { current = null, meta = null } = {}) {
  return `<!doctype html>
<html lang="fr">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <meta name="robots" content="noindex, nofollow">
  <title>${esc(title)} — Unpark</title>
${metaTags(meta)}
  <link rel="icon" href="/favicon.svg" type="image/svg+xml">
  <link rel="stylesheet" href="/styles.css">
</head>
<body>
  <header class="nav">
    <div class="wrap nav-inner">
      <a class="brand" href="/" aria-label="Unpark, accueil"><img src="/logo.svg" alt="" width="32" height="32"><span>Unpark</span></a>
      <nav aria-label="Navigation">
        <a href="/">Accueil</a>
        <a class="nav-guides" href="/guides">Guides</a>
        <a class="nav-reports" href="/rapports"${current === "list" ? ' aria-current="page"' : ""}>Rapports</a>
        <a class="nav-help" href="/aide">Aide</a>
        <a class="nav-cta" href="/#telechargement"><svg class="nav-cta-icon" aria-hidden="true" width="16" height="16" viewBox="0 0 16 16"><path d="M8 2v8M4 6.5 8 10.5l4-4M3 14h10" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></svg>Télécharger</a>
      </nav>
    </div>
  </header>
  <main class="section report">
    <div class="wrap">
${body}
    </div>
  </main>
  <footer class="footer"><div class="wrap footer-inner"><span>Rapport envoyé par son auteur depuis Unpark.</span><span class="muted"><a href="/guides">Guides</a> · <a href="/confidentialite">Confidentialité</a> · <a href="/mentions-legales">Mentions légales</a> · <a href="https://discord.unpark.fr">Discord</a></span></div></footer>
</body>
</html>`;
}

function configRows(c, isPublic) {
  const rows = [];
  if (c.cpu) rows.push(["Processeur", `${c.cpu}${c.cpuCores ? ` (${c.cpuCores} cœurs, ${c.cpuThreads ?? "?"} fils)` : ""}`]);
  for (const g of c.gpus) rows.push(["Carte graphique", g.driver && !isPublic ? `${g.name} (pilote ${g.driver})` : g.name]);
  if (c.ram) {
    const r = c.ram;
    rows.push(["RAM", `${fr(r.totalGb, 1)} Go, ${r.modules} barrette${r.modules > 1 ? "s" : ""}${r.type ? ` ${r.type}` : ""}${r.configuredMts ? ` à ${r.configuredMts} MT/s` : ""}` +
      `${r.dualChannel === true ? ", double canal" : r.dualChannel === false ? ", simple canal" : ""}${r.xmp ? `, XMP ${r.xmp === "Active" ? "actif" : "inactif"}` : ""}`]);
  }
  for (const d of c.disks) rows.push(["Disque", `${d.model} (${d.type}${d.sizeGb ? `, ${fr(d.sizeGb)} Go` : ""}${d.health && !isPublic ? `, santé ${d.health}` : ""})`]);
  for (const d of c.displays) rows.push(["Écran", `${d.name} ${d.width}×${d.height} à ${d.hz} Hz (max ${d.maxHz} Hz)`]);
  if (c.windows) rows.push(["Windows", c.windows]);
  if (c.board) rows.push(["Carte mère / PC", c.board]);
  if (c.network) {
    const n = c.network;
    rows.push(["Réseau", [n.kind, isPublic ? null : n.adapter, n.linkMbps ? `${fr(n.linkMbps)} Mb/s` : null, isPublic ? null : n.wifiBand].filter(Boolean).join(", ")]);
  }
  return `<dl class="report-config">${rows.map(([k, v]) => `<dt>${esc(k)}</dt><dd>${esc(v)}</dd>`).join("")}</dl>`;
}

const dot = (status) => `<span class="dot dot-${STATUS_LABEL[status] ? status : "info"}" title="${esc(STATUS_LABEL[status] ?? "Info")}"></span><span class="sr-only">${esc(STATUS_LABEL[status] ?? "Info")}</span>`;

function counts(report) {
  const all = report.quick.flatMap((s) => s.checks).concat(report.advanced?.results ?? []);
  const n = (s) => all.filter((x) => x.status === s).length;
  return `<p class="report-counts">${dot("red")} ${n("red")} problème${n("red") > 1 ? "s" : ""} · ${dot("orange")} ${n("orange")} à vérifier · ${dot("green")} ${n("green")} OK</p>`;
}

/** url : adresse de la page, pour l'aperçu des liens (null : pas d'aperçu). */
export function renderReport(report, { isPublic = false, url = null } = {}) {
  const parts = [];
  parts.push(`<h1>Rapport Unpark</h1>`);
  parts.push(`<p class="lead">Diagnostic du ${esc(dateFr(report.diagnosedAt))} · Unpark ${esc(report.app)} · rapport anonymisé</p>`);
  parts.push(counts(report));
  parts.push(`<h2>Configuration</h2>${configRows(report.config, isPublic)}`);
  if (report.advanced) {
    const a = report.advanced;
    parts.push(`<h2>Diagnostic avancé</h2>`);
    if (!isPublic) parts.push(`<p class="dim">Test du ${esc(dateFr(a.startedAt))}, ${esc(Math.round(a.durationSeconds / 60))} min${a.completed ? "" : ` · ${esc(a.stopReason ?? "arrêté")}`}</p>`);
    parts.push(`<ul class="checks">${a.results.map((x) => `<li>${dot(x.status)}<div><strong>${esc(x.title)}</strong> : ${esc(x.value)}` +
      `${!isPublic && x.explanation ? `<p>${esc(x.explanation)}</p>` : ""}</div></li>`).join("")}</ul>`);
  }
  if (report.quick.length > 0) parts.push(`<h2>Diagnostic</h2>`);
  for (const s of report.quick) {
    parts.push(`<h3>${esc(s.title)}</h3><ul class="checks">${s.checks.map((k) => `<li>${dot(k.status)}<div><strong>${esc(k.title)}</strong>` +
      `${isPublic ? "" : ` : ${esc(k.value)}${k.explanation ? `<p>${esc(k.explanation)}</p>` : ""}`}</div></li>`).join("")}</ul>`);
  }
  const meta = url ? previewMeta(isPublic ? report : publicView(report), url) : null;
  return layout("Rapport", parts.join("\n"), { meta });
}

/** Identifiant d'un lien collé : « https://unpark.fr/r/… », « unpark.fr/p/… » ou l'identifiant seul. Jamais une adresse d'un autre site. */
const SITE_HOSTS = new Set(["unpark.fr", "www.unpark.fr", "unpark.vespa.workers.dev"]);
export function parseReportLink(input) {
  const text = String(input ?? "").trim().slice(0, 300);
  if (ID.test(text)) return { kind: "r", id: text };
  let u;
  try {
    u = new URL(/^https?:\/\//i.test(text) ? text : `https://${text}`);
  } catch {
    return null;
  }
  if (!SITE_HOSTS.has(u.hostname.toLowerCase())) return null;
  const m = /^\/(r|p)\/([A-Za-z0-9_-]{22})\/?$/.exec(u.pathname);
  return m ? { kind: m[1], id: m[2] } : null;
}

function reportTools(openError, openValue) {
  return `<div class="report-tools">
  <div class="card"><h2>Tes rapports</h2><p>Ouvre Unpark → Diagnostic → <strong>Mes rapports en ligne</strong> : tes liens, et le bouton Supprimer.</p></div>
  <div class="card"><h2><label for="lien">Ouvrir un rapport</label></h2>
    <form class="open-form" method="get" action="/rapports/ouvrir">
      <input id="lien" name="lien" type="text" inputmode="url" autocomplete="off" spellcheck="false" placeholder="unpark.fr/r/…" value="${esc(openValue ?? "")}" required>
      <button type="submit">Ouvrir</button>
    </form>${openError ? `<p class="open-error" role="alert">${esc(openError)}</p>` : ""}
  </div>
</div>`;
}

export function renderList(items, next, { openError = null, openValue = null } = {}) {
  const cards = items.map(({ publicId, view }) => {
    const c = view.config;
    const scores = (view.advanced?.results ?? []).filter((x) => x.component !== "hardwareErrors").map((x) => `${dot(x.status)} ${esc(x.title)}`).join(" · ");
    return `<li class="card"><a href="/p/${esc(publicId)}"><strong>${esc(c.cpu ?? "Processeur inconnu")}</strong><br>${esc(c.gpus[0]?.name ?? "")}` +
      `${c.ram ? `<br>${esc(fr(c.ram.totalGb, 1))} Go ${esc(c.ram.type ?? "")}${c.ram.configuredMts ? ` ${esc(c.ram.configuredMts)} MT/s` : ""}` : ""}</a>` +
      `${counts(view)}${scores ? `<p class="dim">${scores}</p>` : ""}<p class="dim">${esc(dateFr(view.diagnosedAt))}</p></li>`;
  }).join("");
  const more = next ? `<p><a class="btn" href="/rapports?avant=${esc(next)}">Rapports plus anciens</a></p>` : "";
  return layout("Derniers rapports", `<h1>Derniers rapports</h1>
${reportTools(openError, openValue)}
<p class="lead">Rapports que leurs auteurs ont choisi de rendre publics depuis Unpark : configuration et résultats seulement.</p>
${items.length ? `<ul class="report-list">${cards}</ul>` : "<p>Aucun rapport public pour l'instant.</p>"}${more}`, { current: "list" });
}

const notFound = () => page(layout("Rapport introuvable", `<h1>Rapport introuvable</h1><p>Ce rapport n'existe pas ou a été supprimé par son auteur.</p>`), 404);

// ---------- Routes ----------

/** Réponse pour les adresses des rapports, ou null si l'adresse n'en est pas une. */
export async function handleReports(request, env, ctx) {
  const url = new URL(request.url);
  const path = url.pathname;
  const method = request.method;
  const m = (re) => re.exec(path);
  let match;

  if (path === "/api/reports" && method === "POST") {
    const res = await submit(request, env);
    // Indique si la limite d'envois est branchée (sans elle, le Worker accepte tout : à repérer tout de suite).
    res.headers.set("X-Unpark-Limit", env.SHARE_LIMIT ? "on" : "off");
    if (!env.SHARE_LIMIT) console.warn("Limite d'envois absente (binding SHARE_LIMIT)");
    return res;
  }
  if ((match = m(/^\/api\/reports\/([^/]+)$/))) {
    if (method === "GET") return getJson(env, ctx, match[1]);
    if (method === "DELETE") return remove(request, env, match[1]);
    return error(405, "méthode non autorisée");
  }
  if ((match = m(/^\/api\/admin\/reports\/([^/]+)$/)) && method === "DELETE") return adminRemove(request, env, match[1]);
  if ((match = m(/^\/api\/admin\/reports\/([^/]+)\/(hide|unhide)$/)) && method === "POST") return adminHide(request, env, match[1], match[2] === "hide");
  if (path === "/api/admin/reports" && method === "GET") return adminList(request, env, url);
  if (path === "/api/admin/export" && method === "GET") return exportDb(request, env);
  if (path === "/api/admin/export/reports" && method === "GET") return exportReports(request, env, url);
  if (path.startsWith("/api/reports") || path.startsWith("/api/admin")) return error(404, "adresse inconnue");
  if ((match = m(/^\/r\/([^/]+)$/)) && (method === "GET" || method === "HEAD")) return privatePage(request, env, ctx, match[1]);
  if ((match = m(/^\/p\/([^/]+)$/)) && (method === "GET" || method === "HEAD")) return publicPage(env, match[1]);
  if ((path === "/rapports" || path === "/rapports/") && (method === "GET" || method === "HEAD")) return listPage(env, url);
  if (path === "/rapports/ouvrir" && (method === "GET" || method === "HEAD")) {
    const lien = url.searchParams.get("lien") ?? "";
    const target = parseReportLink(lien);
    // Redirection relative seulement (/r/… ou /p/… de ce site) : jamais vers une autre adresse.
    if (target) return new Response(null, { status: 303, headers: { Location: `/${target.kind}/${target.id}`, "Cache-Control": "no-store", "Referrer-Policy": "no-referrer" } });
    return listPage(env, url, { openError: "Ce n'est pas un lien de rapport Unpark. Colle un lien de la forme unpark.fr/r/…", openValue: lien.slice(0, 300) }, 400);
  }
  return null;
}

async function submit(request, env) {
  if (!(request.headers.get("Content-Type") || "").startsWith("application/json")) return error(415, "JSON attendu");
  const length = Number(request.headers.get("Content-Length") || 0);
  if (length > MAX_BODY) return error(413, "rapport trop gros");
  if (env.SHARE_LIMIT) {
    // Adresse IP utilisée seulement ici, pour la limite d'envois : jamais enregistrée.
    const { success } = await env.SHARE_LIMIT.limit({ key: request.headers.get("CF-Connecting-IP") || "?" });
    if (!success) return error(429, "trop d'envois : réessaie dans une minute");
  }
  const text = await request.text();
  if (text.length > MAX_BODY) return error(413, "rapport trop gros");
  let flags, report;
  try {
    const body = obj(JSON.parse(text), "envoi");
    only(body, ["flags", "report"], "envoi");
    flags = normalizeFlags(body.flags);
    report = normalizeReport(body.report);
  } catch (e) {
    if (e instanceof Invalid || e instanceof SyntaxError) return error(400, e instanceof SyntaxError ? "JSON illisible" : e.message);
    throw e;
  }

  await ensureSchema(env.DB);
  const now = Date.now();
  const recent = await env.DB.prepare("SELECT COUNT(*) AS n FROM submissions WHERE created > ?").bind(now - GLOBAL_WINDOW).first();
  if ((recent?.n ?? 0) >= GLOBAL_LIMIT) return error(429, "trop d'envois en ce moment : réessaie dans quelques minutes");
  const id = randomId();
  const deleteCode = randomId();
  const statements = [env.DB.prepare("INSERT INTO submissions (id, delete_hash, created) VALUES (?, ?, ?)").bind(id, await sha256(deleteCode), now)];
  let publicId = null;
  if (flags.store) {
    const stored = JSON.stringify(report);
    await env.REPORTS.put(r2Key(id), stored, { httpMetadata: { contentType: "application/json" } });
    publicId = flags.public ? randomId() : null;
    statements.push(env.DB.prepare("INSERT INTO reports (id, public_id, created, last_viewed, app, size, public_json) VALUES (?, ?, ?, ?, ?, ?, ?)")
      .bind(id, publicId, now, now, report.app, stored.length, publicId ? JSON.stringify(publicView(report)) : null));
  }
  if (flags.stats) {
    const s = statsRow(report);
    statements.push(env.DB.prepare(`INSERT INTO stats (id, created, app, cpu, cpu_threads, gpu, ram_gb, ram_type, ram_mts, dual, xmp, windows,
        cpu_score, cpu_method, ram_score, gpu_score, gpu_method, ssd_score, ssd_method) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)`)
      .bind(id, now, report.app, s.cpu, s.cpu_threads, s.gpu, s.ram_gb, s.ram_type, s.ram_mts, s.dual, s.xmp, s.windows,
        s.cpu_score, s.cpu_method, s.ram_score, s.gpu_score, s.gpu_method, s.ssd_score, s.ssd_method));
  }
  try {
    await env.DB.batch(statements);
  } catch (e) {
    if (flags.store) await env.REPORTS.delete(r2Key(id)); // pas de rapport orphelin
    throw e;
  }
  return json({
    id, deleteCode,
    url: flags.store ? `${SITE}/r/${id}` : null,
    publicUrl: publicId ? `${SITE}/p/${publicId}` : null,
    stored: flags.store, stats: flags.stats, public: flags.public,
  }, 201);
}

/** countView false : visite qui ne repousse pas la suppression automatique (robot d'aperçu, requête HEAD). */
async function loadReport(env, ctx, id, { countView = true } = {}) {
  if (!ID.test(id)) return null;
  await ensureSchema(env.DB);
  const row = await env.DB.prepare("SELECT last_viewed FROM reports WHERE id = ?").bind(id).first();
  if (!row) return null;
  const object = await env.REPORTS.get(r2Key(id));
  if (!object) return null;
  const now = Date.now();
  if (countView && now - row.last_viewed > VIEW_UPDATE) {
    const update = env.DB.prepare("UPDATE reports SET last_viewed = ? WHERE id = ?").bind(now, id).run();
    if (ctx?.waitUntil) ctx.waitUntil(update); else await update;
  }
  return JSON.parse(await object.text());
}

async function getJson(env, ctx, id) {
  const report = await loadReport(env, ctx, id);
  return report ? json(report) : error(404, "rapport introuvable");
}

async function privatePage(request, env, ctx, id) {
  // Robot d'aperçu (Discord…) ou HEAD : page servie normalement, mais ce n'est pas une consultation par une personne.
  const countView = request.method === "GET" && !isPreviewBot(request.headers.get("User-Agent"));
  const report = await loadReport(env, ctx, id, { countView });
  return report ? page(renderReport(report, { url: `${SITE}/r/${id}` })) : notFound();
}

async function publicPage(env, publicId) {
  if (!ID.test(publicId)) return notFound();
  await ensureSchema(env.DB);
  const row = await env.DB.prepare("SELECT public_json FROM reports WHERE public_id = ? AND hidden = 0").bind(publicId).first();
  return row?.public_json ? page(renderReport(JSON.parse(row.public_json), { isPublic: true, url: `${SITE}/p/${publicId}` })) : notFound();
}

async function listPage(env, url, open = {}, status = 200) {
  await ensureSchema(env.DB);
  const before = Number(url.searchParams.get("avant"));
  const cursor = Number.isSafeInteger(before) && before > 0 ? before : Number.MAX_SAFE_INTEGER;
  const rows = await env.DB.prepare("SELECT public_id, created, public_json FROM reports WHERE public_id IS NOT NULL AND hidden = 0 AND created < ? ORDER BY created DESC LIMIT ?")
    .bind(cursor, PAGE_SIZE + 1).all();
  const list = rows.results ?? [];
  const items = list.slice(0, PAGE_SIZE).map((r) => ({ publicId: r.public_id, view: JSON.parse(r.public_json) }));
  const next = list.length > PAGE_SIZE ? list[PAGE_SIZE - 1].created : null;
  return page(renderList(items, next, open), status);
}

async function remove(request, env, id) {
  if (!ID.test(id)) return error(404, "envoi introuvable");
  const code = request.headers.get("X-Delete-Code") || "";
  await ensureSchema(env.DB);
  const row = await env.DB.prepare("SELECT delete_hash FROM submissions WHERE id = ?").bind(id).first();
  if (!row) return error(404, "envoi introuvable");
  if (!ID.test(code) || !timingSafeEqual(await sha256(code), row.delete_hash)) return error(403, "code de suppression incorrect");
  await deleteSubmission(env, id);
  return new Response(null, { status: 204, headers: { "Cache-Control": "no-store" } });
}

/** Sauvegarde : une ligne JSON par enregistrement ({"table": …, "row": {…}}), lecture seule, jeton distinct de celui de l'administrateur. */
const backupAllowed = (request, env) => !!env.BACKUP_TOKEN && timingSafeEqual(request.headers.get("Authorization") || "", `Bearer ${env.BACKUP_TOKEN}`);

async function exportDb(request, env) {
  if (!backupAllowed(request, env)) return error(401, "non autorisé");
  await ensureSchema(env.DB);
  const lines = [JSON.stringify({ format: 1, exportedAt: new Date().toISOString() })];
  for (const table of ["submissions", "reports", "stats"]) {
    let after = "";
    for (;;) {
      const rows = (await env.DB.prepare(`SELECT * FROM ${table} WHERE id > ? ORDER BY id LIMIT 1000`).bind(after).all()).results ?? [];
      for (const row of rows) lines.push(JSON.stringify({ table, row }));
      if (rows.length < 1000) break;
      after = rows[rows.length - 1].id;
    }
  }
  return new Response(lines.join("\n") + "\n", { headers: { "Content-Type": "application/x-ndjson; charset=utf-8", "Cache-Control": "no-store", "X-Robots-Tag": "noindex" } });
}

export const EXPORT_PAGE = 100;
/**
 * Sauvegarde des rapports R2 : première ligne {"format":1,"next":id|null}, puis {"id","created","report"} par rapport (ordre des identifiants).
 * 100 rapports au plus par page (256 Ko chacun au plus) ; la page suivante se demande avec ?after=<next>.
 */
async function exportReports(request, env, url) {
  if (!backupAllowed(request, env)) return error(401, "non autorisé");
  const after = url.searchParams.get("after") || "";
  if (after && !ID.test(after)) return error(400, "curseur invalide");
  await ensureSchema(env.DB);
  const rows = (await env.DB.prepare("SELECT id, created FROM reports WHERE id > ? ORDER BY id LIMIT ?").bind(after, EXPORT_PAGE + 1).all()).results ?? [];
  const page = rows.slice(0, EXPORT_PAGE);
  const next = rows.length > EXPORT_PAGE ? page[page.length - 1].id : null;
  const lines = [JSON.stringify({ format: 1, next })];
  for (const { id, created } of page) {
    const object = await env.REPORTS.get(r2Key(id));
    if (object) lines.push(`{"id":${JSON.stringify(id)},"created":${created},"report":${await object.text()}}`);
  }
  return new Response(lines.join("\n") + "\n", { headers: { "Content-Type": "application/x-ndjson; charset=utf-8", "Cache-Control": "no-store", "X-Robots-Tag": "noindex" } });
}

const adminAllowed = (request, env) => !!env.ADMIN_TOKEN && timingSafeEqual(request.headers.get("Authorization") || "", `Bearer ${env.ADMIN_TOKEN}`);

async function adminRemove(request, env, idOrPublic) {
  if (!adminAllowed(request, env)) return error(401, "non autorisé");
  if (!ID.test(idOrPublic)) return error(404, "envoi introuvable");
  await ensureSchema(env.DB);
  const row = await env.DB.prepare("SELECT id FROM submissions WHERE id = ? UNION SELECT id FROM reports WHERE public_id = ?").bind(idOrPublic, idOrPublic).first();
  if (!row) return error(404, "envoi introuvable");
  await deleteSubmission(env, row.id);
  return new Response(null, { status: 204 });
}

/**
 * Masque (ou réaffiche) la version publique d'un rapport : absente de /rapports et de /p/…, sans rien supprimer
 * (lien privé /r/…, statistiques et code de suppression de l'auteur inchangés). Lien privé ou public accepté.
 */
async function adminHide(request, env, idOrPublic, hide) {
  if (!adminAllowed(request, env)) return error(401, "non autorisé");
  if (!ID.test(idOrPublic)) return error(404, "rapport introuvable");
  await ensureSchema(env.DB);
  const row = await env.DB.prepare("SELECT id, public_id FROM reports WHERE id = ? OR public_id = ?").bind(idOrPublic, idOrPublic).first();
  if (!row) return error(404, "rapport introuvable");
  if (!row.public_id) return error(409, "ce rapport n'a pas de version publique");
  await env.DB.prepare("UPDATE reports SET hidden = ? WHERE id = ?").bind(hide ? 1 : 0, row.id).run();
  return json({ publicId: row.public_id, publicUrl: `${SITE}/p/${row.public_id}`, hidden: hide });
}

/** Derniers rapports publics (masqués compris), du plus récent au plus ancien : identifiant public, date, config résumée, résultat. */
async function adminList(request, env, url) {
  if (!adminAllowed(request, env)) return error(401, "non autorisé");
  const asked = Number(url.searchParams.get("limit") || 30);
  const limit = Number.isSafeInteger(asked) && asked > 0 ? Math.min(asked, 200) : 30;
  await ensureSchema(env.DB);
  const rows = (await env.DB.prepare("SELECT public_id, created, hidden, app, public_json FROM reports WHERE public_id IS NOT NULL ORDER BY created DESC LIMIT ?")
    .bind(limit).all()).results ?? [];
  return json({
    reports: rows.map((r) => {
      const view = JSON.parse(r.public_json);
      const all = view.quick.flatMap((s) => s.checks).concat(view.advanced?.results ?? []);
      return {
        publicId: r.public_id, publicUrl: `${SITE}/p/${r.public_id}`, created: new Date(r.created).toISOString(), hidden: r.hidden === 1, app: r.app,
        board: view.config.board ?? null, cpu: view.config.cpu ?? null, gpu: view.config.gpus[0]?.name ?? null,
        toCheck: all.filter((x) => x.status === "red" || x.status === "orange").length, advanced: !!view.advanced,
      };
    }),
  });
}
