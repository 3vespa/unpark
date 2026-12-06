// Tests du Worker (node --test worker/*.test.mjs) : faux GitHub, faux cache Cloudflare, faux HTMLRewriter.
// Chaque test charge une instance neuve du module (cache en mémoire vide).
import assert from "node:assert/strict";
import { test } from "node:test";

let n = 0;
async function load() {
  return import(`./index.js?t=${++n}`);
}

function release(tag, assets, extra = {}) {
  return { tag_name: tag, draft: false, prerelease: false, assets: assets.map(([name, count]) => ({ name, download_count: count })), ...extra };
}

const RELEASES = [
  release("v1.0.1", [["Unpark-Setup-v1.0.1.exe", 40], ["Unpark-Setup-v1.0.1.exe.sig", 3], ["Unpark-v1.0.1.exe", 90]]),
  release("v1.0.0", [["Unpark-Setup-v1.0.0.exe", 60], ["Unpark-v1.0.0.exe", 200]]),
  release("v0.14.0", [["Unpark-v0.14.0.exe", 500]]),
];

/** Installe les faux globaux. github : fonction (url) → Response | throw. Renvoie les compteurs d'appels. */
function fakes(github) {
  const calls = { github: 0 };
  const store = new Map();
  globalThis.caches = {
    default: {
      match: async (key) => (store.has(key) ? new Response(store.get(key)) : undefined),
      put: async (key, res) => store.set(key, await res.text()),
    },
  };
  globalThis.fetch = async (url) => {
    calls.github++;
    return github(String(url));
  };
  globalThis.HTMLRewriter = class {
    on(_sel, handler) { this.handler = handler; return this; }
    transform(res) { return new Response(`compteur:${this.handler.total}`, res); }
  };
  return calls;
}

const env = { ASSETS: { fetch: async () => new Response("<p id=\"setup-downloads\" hidden></p>", { headers: { "Content-Type": "text/html" } }) } };
const ctx = { waitUntil: (p) => p };
const json = (body, status = 200) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const get = (path, method = "GET") => new Request(`https://unpark.fr${path}`, { method });

test("Total de l'installateur seulement, et dernière version publiée (ni brouillon ni préversion)", async () => {
  const w = await load();
  assert.equal(w.sumSetupDownloads(RELEASES), 100);
  assert.equal(w.latestVersion(RELEASES), "1.0.1");
  assert.equal(w.latestVersion([release("v2.0.0", [], { prerelease: true }), release("v1.9.0", [], { draft: true }), ...RELEASES]), "1.0.1");
  assert.equal(w.latestVersion([]), null);
});

test("Pré-versions et brouillons exclus du total (page d'accueil, /api/stats, donc +stats et le compteur du bot)", async () => {
  const w = await load();
  const withTests = [
    release("v1.0.2", [["Unpark-Setup-v1.0.2.exe", 7], ["Unpark-v1.0.2.exe", 3]], { prerelease: true }),
    release("v1.0.1", [["Unpark-Setup-v1.0.1.exe", 2]], { draft: true }),
    ...RELEASES,
  ];
  assert.equal(w.sumSetupDownloads(withTests), 100);
  assert.equal(w.latestVersion(withTests), "1.0.1"); // ni la pré-version v1.0.2, ni le brouillon

  fakes(() => json(withTests));
  const fresh = await load();
  const body = await (await fresh.default.fetch(get("/api/stats"), env, ctx)).json();
  assert.equal(body.setupDownloads, 100);
  assert.equal(body.latestVersion, "1.0.1");
});

test("/api/stats : même chiffre que la page d'accueil, même cache (un seul appel à GitHub)", async () => {
  const calls = fakes(() => json(RELEASES));
  const w = await load();
  const res = await w.default.fetch(get("/api/stats"), env, ctx);
  assert.equal(res.status, 200);
  assert.match(res.headers.get("Content-Type"), /^application\/json/);
  const body = await res.json();
  assert.equal(body.setupDownloads, 100);
  assert.equal(body.latestVersion, "1.0.1");
  assert.ok(!Number.isNaN(Date.parse(body.updatedAt)));

  const home = await w.default.fetch(get("/"), env, ctx);
  assert.equal(await home.text(), "compteur:100");
  await w.default.fetch(get("/api/stats"), env, ctx);
  assert.equal(calls.github, 1);
});

test("/api/stats : GitHub en panne, le dernier chiffre lu est gardé ; sans chiffre, 503 sans rien inventer", async () => {
  let down = false;
  fakes(() => (down ? json({ message: "rate limited" }, 403) : json(RELEASES)));
  const w = await load();
  assert.equal((await (await w.default.fetch(get("/api/stats"), env, ctx)).json()).setupDownloads, 100);

  // Une heure plus tard, GitHub refuse : le chiffre d'il y a une heure reste servi.
  down = true;
  const realNow = Date.now;
  Date.now = () => realNow() + 3601 * 1000;
  try {
    const stale = await w.default.fetch(get("/api/stats"), env, ctx);
    assert.equal(stale.status, 200);
    assert.equal((await stale.json()).setupDownloads, 100);
  } finally {
    Date.now = realNow;
  }

  // Instance neuve, cache vide, GitHub en panne : 503, aucun chiffre.
  fakes(() => { throw new TypeError("network"); });
  const fresh = await load();
  const none = await fresh.default.fetch(get("/api/stats"), env, ctx);
  assert.equal(none.status, 503);
  assert.equal(none.headers.get("Cache-Control"), "no-store");
  const body = await none.json();
  assert.equal(body.setupDownloads, null);
  assert.equal(body.latestVersion, null);
});

test("/api/stats en lecture seule : POST refusé (405), HEAD sans corps", async () => {
  fakes(() => json(RELEASES));
  const w = await load();
  const post = await w.default.fetch(get("/api/stats", "POST"), env, ctx);
  assert.equal(post.status, 405);
  assert.equal(post.headers.get("Allow"), "GET, HEAD");
  const head = await w.default.fetch(get("/api/stats", "HEAD"), env, ctx);
  assert.equal(head.status, 200);
  assert.equal(await head.text(), "");
});

test("Les autres adresses sont servies telles quelles (le Worker n'y touche pas)", async () => {
  const calls = fakes(() => json(RELEASES));
  const w = await load();
  let served = null;
  const assets = { ASSETS: { fetch: async (r) => { served = new URL(r.url).pathname; return new Response("ok"); } } };
  await w.default.fetch(get("/styles.css"), assets, ctx);
  assert.equal(served, "/styles.css");
  assert.equal(calls.github, 0);
});
