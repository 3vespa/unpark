// Compteur de téléchargements de l'installateur, affiché sous le bouton de l'accueil.
// Chiffre lu dans le navigateur via l'API publique GitHub : somme des téléchargements de tous les
// Unpark-Setup-vX.Y.Z.exe de toutes les releases (ni les .sig, ni les exe portables).
// Si l'API ne répond pas (hors ligne, limite de requêtes, réponse inattendue), rien n'est affiché.
(function () {
  "use strict";

  var API = "https://api.github.com/repos/3vespa/unpark/releases";
  var PER_PAGE = 100;
  var MAX_PAGES = 10;
  var TIMEOUT_MS = 8000;
  var SETUP = /^Unpark-Setup-v\d+(\.\d+)*\.exe$/;

  // Total des téléchargements de l'installateur dans une liste de releases, ou null si la réponse est inattendue.
  function sumSetupDownloads(releases) {
    if (!Array.isArray(releases)) return null;
    var total = 0;
    for (var i = 0; i < releases.length; i++) {
      var assets = releases[i] && releases[i].assets;
      if (!Array.isArray(assets)) return null;
      for (var j = 0; j < assets.length; j++) {
        var a = assets[j];
        if (a && typeof a.name === "string" && SETUP.test(a.name)) {
          if (typeof a.download_count !== "number" || !isFinite(a.download_count) || a.download_count < 0) return null;
          total += a.download_count;
        }
      }
    }
    return total;
  }

  function label(n) {
    return n.toLocaleString("fr-FR") + (n > 1 ? " téléchargements" : " téléchargement");
  }

  async function fetchTotal(fetchFn) {
    var total = 0;
    for (var page = 1; page <= MAX_PAGES; page++) {
      var controller = typeof AbortController === "function" ? new AbortController() : null;
      var timer = controller ? setTimeout(function () { controller.abort(); }, TIMEOUT_MS) : null;
      try {
        var res = await fetchFn(API + "?per_page=" + PER_PAGE + "&page=" + page, {
          headers: { Accept: "application/vnd.github+json" },
          signal: controller ? controller.signal : undefined
        });
        if (!res.ok) return null;
        var releases = await res.json();
        var sum = sumSetupDownloads(releases);
        if (sum === null) return null;
        total += sum;
        if (releases.length < PER_PAGE) return total;
      } finally {
        if (timer) clearTimeout(timer);
      }
    }
    return null; // plus de pages que prévu : chiffre incomplet, on n'affiche rien
  }

  async function show(el, fetchFn) {
    try {
      var total = await fetchTotal(fetchFn);
      if (typeof total === "number" && total > 0) {
        el.textContent = label(total);
        el.hidden = false;
      }
    } catch (e) {
      // API injoignable : rien à afficher.
    }
  }

  if (typeof module !== "undefined" && module.exports) {
    module.exports = { sumSetupDownloads: sumSetupDownloads, label: label, fetchTotal: fetchTotal, show: show };
  } else if (typeof document !== "undefined" && typeof fetch === "function") {
    var el = document.getElementById("setup-downloads");
    if (el) show(el, fetch.bind(window));
  }
})();
