// Fabrique site/logo-512.png (aperçu des liens de rapport sur Discord : Discord n'affiche pas les SVG) à partir de site/logo.svg.
// Sans dépendance : le logo n'est fait que de rectangles arrondis (<rect>, remplis ou contournés), dessinés dans l'ordre avec un
// lissage 4×4, fond transparent. Utilisation : node scripts/logo-png.mjs [taille, 512 par défaut]
import { readFileSync, writeFileSync } from "node:fs";
import { deflateSync } from "node:zlib";

const size = Number(process.argv[2] ?? 512);
const svg = readFileSync(new URL("../site/logo.svg", import.meta.url), "utf8");
const view = /viewBox="0 0 ([\d.]+) ([\d.]+)"/.exec(svg);
if (!view || view[1] !== view[2]) throw new Error("viewBox carré attendu");
const scale = size / Number(view[1]);

const rects = [...svg.matchAll(/<rect\b([^>]*)\/>/g)].map(([, attrs]) => {
  const a = Object.fromEntries([...attrs.matchAll(/([\w-]+)="([^"]*)"/g)].map(([, k, v]) => [k, v]));
  const n = (k, d = 0) => (a[k] === undefined ? d : Number(a[k]));
  const color = (hex) => (hex && hex !== "none" ? [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16)) : null);
  return { x: n("x"), y: n("y"), w: n("width"), h: n("height"), r: n("rx"), fill: color(a.fill), stroke: color(a.stroke),
    strokeWidth: n("stroke-width", 1), strokeOpacity: n("stroke-opacity", 1), fillOpacity: n("fill-opacity", 1) };
});
if (rects.length === 0 || /<(path|circle|ellipse|polygon|line|g)\b/.test(svg)) throw new Error("logo.svg : seuls les <rect> sont gérés");

/** Le point (px, py) est-il dans le rectangle arrondi (x, y, w, h, rayon r) ? */
function inside(px, py, x, y, w, h, r) {
  if (w <= 0 || h <= 0) return false;
  r = Math.max(0, Math.min(r, w / 2, h / 2));
  const dx = Math.max(x + r - px, 0, px - (x + w - r));
  const dy = Math.max(y + r - py, 0, py - (y + h - r));
  if (px < x || px > x + w || py < y || py > y + h) return false;
  return dx * dx + dy * dy <= r * r;
}

const SS = 4;
const pixels = Buffer.alloc(size * size * 4);
for (let j = 0; j < size; j++) {
  for (let i = 0; i < size; i++) {
    let sr = 0, sg = 0, sb = 0, sa = 0; // somme des sous-pixels, couleurs prémultipliées
    for (let sj = 0; sj < SS; sj++) {
      for (let si = 0; si < SS; si++) {
        const px = (i + (si + 0.5) / SS) / scale;
        const py = (j + (sj + 0.5) / SS) / scale;
        let r = 0, g = 0, b = 0, al = 0;
        const over = (c, o) => { r = c[0] * o + r * (1 - o); g = c[1] * o + g * (1 - o); b = c[2] * o + b * (1 - o); al = o + al * (1 - o); };
        for (const q of rects) {
          if (q.fill && inside(px, py, q.x, q.y, q.w, q.h, q.r)) over(q.fill, q.fillOpacity);
          if (q.stroke) {
            const s = q.strokeWidth / 2;
            if (inside(px, py, q.x - s, q.y - s, q.w + 2 * s, q.h + 2 * s, q.r + s) && !inside(px, py, q.x + s, q.y + s, q.w - 2 * s, q.h - 2 * s, q.r - s))
              over(q.stroke, q.strokeOpacity);
          }
        }
        sr += r; sg += g; sb += b; sa += al;
      }
    }
    const k = (j * size + i) * 4, n = SS * SS, a = sa / n;
    pixels[k] = a ? Math.round(sr / n / a) : 0;
    pixels[k + 1] = a ? Math.round(sg / n / a) : 0;
    pixels[k + 2] = a ? Math.round(sb / n / a) : 0;
    pixels[k + 3] = Math.round(a * 255);
  }
}

// PNG RGBA 8 bits.
const crcTable = Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
const crc = (buf) => { let c = 0xffffffff; for (const byte of buf) c = crcTable[(c ^ byte) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
const chunk = (type, data) => {
  const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
  const body = Buffer.concat([Buffer.from(type, "ascii"), data]);
  const sum = Buffer.alloc(4); sum.writeUInt32BE(crc(body));
  return Buffer.concat([len, body, sum]);
};
const header = Buffer.alloc(13);
header.writeUInt32BE(size, 0); header.writeUInt32BE(size, 4); header[8] = 8; header[9] = 6; // RGBA
const raw = Buffer.alloc(size * (size * 4 + 1));
for (let j = 0; j < size; j++) pixels.copy(raw, j * (size * 4 + 1) + 1, j * size * 4, (j + 1) * size * 4);
const png = Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk("IHDR", header), chunk("IDAT", deflateSync(raw, { level: 9 })), chunk("IEND", Buffer.alloc(0))]);
const out = new URL(`../site/logo-${size}.png`, import.meta.url);
writeFileSync(out, png);
console.log(`✓ site/logo-${size}.png (${size}×${size}, ${png.length} octets)`);
