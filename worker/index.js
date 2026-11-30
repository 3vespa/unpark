// Worker du site unpark.fr : sert les fichiers de site/ tels quels, sauf la page d'accueil, où il écrit
// le nombre de téléchargements de l'installateur sous le bouton (<p id="setup-downloads" hidden>).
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
const CACHE_KEY = "https://unpark.fr/__cache/setup-downloads-v2";

// Dernier chiffre connu dans cette instance du Worker, en plus du cache Cloudflare (absent sur workers.dev).
let memo = null; // { total, fetchedAt } : total lu sur GitHub à l'instant fetchedAt (ms)
let lastFailure = 0;

/** Total des téléchargements de l'installateur dans une page de releases, ou null si la réponse est inattendue. */
export function sumSetupDownloads(releases) {
  if (!Array.isArray(releases)) return null;
  let total = 0;
  for (const release of releases) {
    if (!release || !Array.isArray(release.assets)) return null;
    for (const a of release.assets) {
      if (!a || typeof a.name !== "string" || !SETUP.test(a.name)) continue;
      if (!Number.isSafeInteger(a.download_count) || a.download_count < 0) return null;
      total += a.download_count;
    }
  }
  return total;
}

export function label(n) {
  return `${n.toLocaleString("fr-FR")} ${n > 1 ? "téléchargements" : "téléchargement"}`;
}

/** Lit toutes les pages de releases sur GitHub. null en cas d'échec (le chiffre n'est jamais deviné). */
async function fetchFromGitHub(env) {
  const api = env.RELEASES_API || RELEASES_API; // RELEASES_API : seulement pour tester une panne en local
  const headers = {
    Accept: "application/vnd.github+json",
    "User-Agent": "unpark-site",
    "X-GitHub-Api-Version": "2022-11-28",
  };
  if (env.GITHUB_TOKEN) headers.Authorization = `Bearer ${env.GITHUB_TOKEN}`;
  let total = 0;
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
    if (releases.length < PER_PAGE) return total;
  }
  console.warn("Compteur : plus de pages de releases que prévu, chiffre incomplet");
  return null;
}

/** Total lu sur GitHub il y a moins d'une heure (ou moins de 24 h si GitHub ne répond pas), sinon null. */
export async function setupDownloads(env, ctx) {
  const now = Date.now();
  const age = (e) => (e ? (now - e.fetchedAt) / 1000 : Infinity);

  let known = memo;
  if (age(known) >= TTL_SECONDS) {
    const cached = await caches.default.match(CACHE_KEY).catch(() => undefined);
    const entry = cached ? await cached.json().catch(() => null) : null;
    if (entry && Number.isSafeInteger(entry.total) && Number.isFinite(entry.fetchedAt) && age(entry) < age(known)) known = entry;
    memo = known;
  }
  if (age(known) < TTL_SECONDS) return known.total;

  if ((now - lastFailure) / 1000 >= RETRY_SECONDS) {
    let total = null;
    try {
      total = await fetchFromGitHub(env);
    } catch (e) {
      console.warn(`Compteur : GitHub injoignable (${e && e.name})`);
    }
    if (total !== null) {
      memo = { total, fetchedAt: now };
      const body = new Response(JSON.stringify(memo), {
        headers: { "Content-Type": "application/json", "Cache-Control": `public, max-age=${STALE_SECONDS}` },
      });
      ctx.waitUntil(caches.default.put(CACHE_KEY, body).catch(() => {}));
      return total;
    }
    lastFailure = now;
  }
  return age(known) < STALE_SECONDS ? known.total : null;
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
    const url = new URL(request.url);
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
};
