import { handleReports, purge } from "./reports.js";

// Worker du site unpark.fr : sert les fichiers de site/ tels quels, sauf :
// - la page d'accueil, où il écrit le nombre de téléchargements de l'installateur sous le bouton (<p id="setup-downloads" hidden>) ;
// - https://unpark.fr/api/stats (lecture seule) : le même chiffre, avec le même cache, et la dernière version publiée, en JSON.
// Le chiffre est lu par le Worker sur l'API publique GitHub, jamais par le navigateur des visiteurs,
// et gardé une heure en cache. Si GitHub ne répond pas, le dernier chiffre réellement lu (24 h au plus) est gardé ;
// sans chiffre récent, la ligne reste cachée : ni zéro, ni chiffre inventé.

const RELEASES_API = "https://api.github.com/repos/3vespa/unpark/releases";
const SETUP = /^Unpark-Setup-v\d+(\.\d+)*\.exe$/;
const PER_PAGE = 100;
const MAX_PAGES = 10;
const TTL_SECONDS = 3600;           // chiffre rafraîchi au plus une fois par heure
const STALE_SECONDS = 24 * 3600;    // si GitHub ne répond pas : dernier chiffre lu gardé 24 h au plus
const RETRY_SECONDS = 60;           // après un échec : pas de nouvel appel à GitHub avant une minute
const TIMEOUT_MS = 4000;
// Clé du cache Cloudflare (adresse fictive, jamais servie).
// v4 : pré-versions et brouillons exclus du total (v3 : dernière version publiée ajoutée).
const CACHE_KEY = "https://unpark.fr/__cache/setup-downloads-v4";
const STATS_PATH = "/api/stats";

// Dernier chiffre connu dans cette instance du Worker, en plus du cache Cloudflare (absent sur workers.dev).
let memo = null; // { total, latestVersion, fetchedAt } : lus sur GitHub à l'instant fetchedAt (ms)
let lastFailure = 0;

/**
 * Total des téléchargements de l'installateur dans une page de releases, ou null si la réponse est inattendue.
 * Seules les versions publiées comptent : pré-versions de test et brouillons sont exclus (page d'accueil, /api/stats,
 * et donc aussi +stats et le salon compteur du bot, qui lisent /api/stats).
 */
export function sumSetupDownloads(releases) {
  if (!Array.isArray(releases)) return null;
  let total = 0;
  for (const release of releases) {
    if (!release || !Array.isArray(release.assets)) return null;
    if (release.prerelease || release.draft) continue;
    for (const a of release.assets) {
      if (!a || typeof a.name !== "string" || !SETUP.test(a.name)) continue;
      if (!Number.isSafeInteger(a.download_count) || a.download_count < 0) return null;
      total += a.download_count;
    }
  }
  return total;
}

/**
 * Dernière version publiée : la plus récente des releases ni brouillon ni préversion (GitHub les liste de la plus
 * récente à la plus ancienne), sans le « v » du tag. null si aucune.
 */
export function latestVersion(releases) {
  if (!Array.isArray(releases)) return null;
  for (const r of releases) {
    if (!r || r.draft || r.prerelease || typeof r.tag_name !== "string") continue;
    const m = /^v?(\d+(?:\.\d+)*)$/.exec(r.tag_name);
    if (m) return m[1];
  }
  return null;
}

export function label(n) {
  return `${n.toLocaleString("fr-FR")} ${n > 1 ? "téléchargements" : "téléchargement"}`;
}

/** Lit toutes les pages de releases sur GitHub : { total, latestVersion }, ou null en cas d'échec (rien n'est deviné). */
async function fetchFromGitHub(env) {
  const api = env.RELEASES_API || RELEASES_API; // RELEASES_API : seulement pour tester une panne en local
  const headers = {
    Accept: "application/vnd.github+json",
    "User-Agent": "unpark-site",
    "X-GitHub-Api-Version": "2022-11-28",
  };
  if (env.GITHUB_TOKEN) headers.Authorization = `Bearer ${env.GITHUB_TOKEN}`;
  let total = 0;
  let latest = null;
  for (let page = 1; page <= MAX_PAGES; page++) {
    const res = await fetch(`${api}?per_page=${PER_PAGE}&page=${page}`, { headers, signal: AbortSignal.timeout(TIMEOUT_MS) });
    if (!res.ok) {
      console.warn(`Compteur : GitHub a répondu ${res.status} (reste ${res.headers.get("X-RateLimit-Remaining") ?? "?"} appels)`);
      return null;
    }
    const releases = await res.json();
    const sum = sumSetupDownloads(releases);
    if (sum === null) {
      console.warn("Compteur : réponse GitHub inattendue");
      return null;
    }
    total += sum;
    latest ??= latestVersion(releases);
    if (releases.length < PER_PAGE) return { total, latestVersion: latest };
  }
  console.warn("Compteur : plus de pages de releases que prévu, chiffre incomplet");
  return null;
}

/**
 * Statistiques lues sur GitHub il y a moins d'une heure (ou moins de 24 h si GitHub ne répond pas) :
 * { total, latestVersion, fetchedAt }, sinon null. Partagées par la page d'accueil et /api/stats (même cache).
 */
export async function stats(env, ctx) {
  const now = Date.now();
  const age = (e) => (e ? (now - e.fetchedAt) / 1000 : Infinity);

  let known = memo;
  if (age(known) >= TTL_SECONDS) {
    const cached = await caches.default.match(CACHE_KEY).catch(() => undefined);
    const entry = cached ? await cached.json().catch(() => null) : null;
    if (entry && Number.isSafeInteger(entry.total) && Number.isFinite(entry.fetchedAt) && age(entry) < age(known)) known = entry;
    memo = known;
  }
  if (age(known) < TTL_SECONDS) return known;

  if ((now - lastFailure) / 1000 >= RETRY_SECONDS) {
    let read = null;
    try {
      read = await fetchFromGitHub(env);
    } catch (e) {
      console.warn(`Compteur : GitHub injoignable (${e && e.name})`);
    }
    if (read !== null) {
      memo = { total: read.total, latestVersion: read.latestVersion, fetchedAt: now };
      const body = new Response(JSON.stringify(memo), {
        headers: { "Content-Type": "application/json", "Cache-Control": `public, max-age=${STALE_SECONDS}` },
      });
      ctx.waitUntil(caches.default.put(CACHE_KEY, body).catch(() => {}));
      return memo;
    }
    lastFailure = now;
  }
  return age(known) < STALE_SECONDS ? known : null;
}

/** Total des téléchargements de l'installateur (page d'accueil), ou null. */
export async function setupDownloads(env, ctx) {
  return (await stats(env, ctx))?.total ?? null;
}

/**
 * GET https://unpark.fr/api/stats (lecture seule) :
 *   200 { "setupDownloads": 1234, "latestVersion": "1.0.1", "updatedAt": "2026-11-30T18:00:00.000Z" }
 *   503 { "setupDownloads": null, "latestVersion": null, "updatedAt": null, "error": "…" } si aucun chiffre récent.
 * updatedAt : moment où GitHub a été lu (le chiffre peut avoir jusqu'à une heure, 24 h si GitHub est en panne).
 */
async function statsResponse(request, env, ctx) {
  const headers = {
    "Content-Type": "application/json; charset=utf-8",
    "Cache-Control": "public, max-age=300",
    "Access-Control-Allow-Origin": "*",
    "X-Content-Type-Options": "nosniff",
  };
  if (request.method !== "GET" && request.method !== "HEAD") {
    return new Response(JSON.stringify({ error: "Lecture seule : GET uniquement." }), { status: 405, headers: { ...headers, Allow: "GET, HEAD" } });
  }
  const s = await stats(env, ctx);
  const ok = s !== null && s.total > 0;
  const body = ok
    ? { setupDownloads: s.total, latestVersion: s.latestVersion ?? null, updatedAt: new Date(s.fetchedAt).toISOString() }
    : { setupDownloads: null, latestVersion: null, updatedAt: null, error: "Statistiques indisponibles pour l'instant (GitHub ne répond pas)." };
  if (!ok) headers["Cache-Control"] = "no-store";
  return new Response(request.method === "HEAD" ? null : JSON.stringify(body), { status: ok ? 200 : 503, headers });
}

class Counter {
  constructor(total) { this.total = total; }
  element(el) {
    el.removeAttribute("hidden");
    el.setInnerContent(label(this.total));
  }
}

export default {
  async fetch(request, env, ctx) {
    // Rapports en ligne (/api/reports, /r/…, /p/…, /rapports) : voir reports.js.
    const report = await handleReports(request, env, ctx);
    if (report) return report;
    const url = new URL(request.url);
    if (url.pathname === STATS_PATH) return statsResponse(request, env, ctx);
    const isHome = (request.method === "GET" || request.method === "HEAD") && (url.pathname === "/" || url.pathname === "/index.html");
    if (!isHome) return env.ASSETS.fetch(request);

    // Page modifiée à chaque heure : pas de réponse 304 sur l'ancienne version.
    const assetRequest = new Request(request);
    assetRequest.headers.delete("If-None-Match");
    assetRequest.headers.delete("If-Modified-Since");
    const [page, total] = await Promise.all([env.ASSETS.fetch(assetRequest), setupDownloads(env, ctx)]);

    const type = page.headers.get("Content-Type") || "";
    if (page.status !== 200 || !type.startsWith("text/html")) return page;

    const response = new Response(page.body, page);
    response.headers.delete("ETag");
    if (typeof total !== "number" || total <= 0) return response;
    return new HTMLRewriter().on("#setup-downloads", new Counter(total)).transform(response);
  },

  // Tâche quotidienne (wrangler.jsonc, « triggers ») : suppression des rapports non consultés depuis 1 an et des vieilles statistiques.
  async scheduled(_event, env, ctx) {
    ctx.waitUntil(purge(env));
  },
};
