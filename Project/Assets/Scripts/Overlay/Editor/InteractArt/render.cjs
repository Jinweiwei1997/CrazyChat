// Sprites use coordinates from -1 to 1, with +y up and the light above-left.
const clamp = value => Math.max(0, Math.min(1, value));
const mix = (a, b, t) => a + (b - a) * t;
const smooth = t => t * t * (3 - 2 * t);

function hash(x, y, seed) {
  let n = Math.imul(x, 374761393) ^ Math.imul(y, 668265263) ^ seed;
  n = Math.imul(n ^ (n >>> 16), 0x21f0aaad);
  n = Math.imul(n ^ (n >>> 15), 0x735a2d97);
  return ((n ^ (n >>> 15)) >>> 0) / 0xffffffff;
}

function noise(x, y, seed) {
  const ix = Math.floor(x);
  const iy = Math.floor(y);
  const tx = smooth(x - ix);
  const ty = smooth(y - iy);
  const top = mix(hash(ix, iy, seed), hash(ix + 1, iy, seed), tx);
  const bottom = mix(hash(ix, iy + 1, seed), hash(ix + 1, iy + 1, seed), tx);
  return mix(top, bottom, ty);
}

function sphere(x, y, sprite, surface) {
  const rim = sprite.radius + sprite.roughness * surface.clumps;
  const distance = Math.hypot(x, y);
  const nx = x / rim;
  const ny = y / rim;
  const nz = Math.sqrt(Math.max(0, 1 - nx * nx - ny * ny));
  return { edge: rim - distance, light: 0.34 + 0.65 * (-0.43 * nx + 0.52 * ny + 0.74 * nz) };
}

function splat(x, y, sprite, surface) {
  const angle = Math.atan2(y, x) + surface.phase;
  const lobes = 0.28 * Math.sin(3 * angle + 2.6) + 0.30 * Math.cos(5 * angle)
    + 0.17 * Math.sin(8 * angle + 0.4) + 0.12 * Math.sin(11 * angle + 1.8);
  const rim = sprite.radius + sprite.roughness * (lobes + 0.72 * surface.clumps);
  const edge = rim - Math.hypot(x, y);
  const rimLight = clamp(edge / 0.13);
  const light = 0.50 + 0.29 * rimLight + 0.12 * y - 0.06 * x;
  // Snow is packed at the point of contact and breaks into grains at the rim.
  const powder = (1 - rimLight) * sprite.roughness * (0.9 * surface.grit + 0.3 * surface.crystals);
  return { edge: edge + powder, light };
}

function shard(x, y, sprite, surface) {
  const angle = Math.atan2(y, x) + surface.phase;
  const facets = 0.46 * Math.sin(3 * angle) + 0.25 * Math.sin(5 * angle + 1.2);
  const rim = sprite.radius + sprite.roughness * (facets + surface.clumps);
  const edge = rim - Math.hypot(x + 0.14 * y, y * 1.15);
  return { edge, light: 0.49 + 0.27 * clamp(edge / 0.22) + 0.21 * y - 0.13 * x };
}

// These shapes have translucent light outside their cores. Their opacity
// profile is separate from antialiasing around a solid silhouette.
function glow(x, y, sprite) {
  const distance = Math.hypot(x, y) / sprite.radius;
  const halo = smooth(clamp(1 - distance));
  const core = smooth(clamp((sprite.core - distance) / 0.18 + 0.5));
  return {
    edge: sprite.radius * (1 - distance),
    opacity: mix(halo * 0.87, 1, core),
    light: 0.08 + 0.46 * halo + 0.46 * core,
  };
}

function flash(x, y, sprite, surface) {
  const distance = Math.hypot(x, y) / sprite.radius;
  const angle = Math.atan2(y, x) - surface.phase;
  const rays = Math.pow(Math.abs(Math.cos(angle * 3)), 9);
  const length = 0.30 + (0.48 + 0.21 * Math.cos(angle + 0.4)) * rays;
  const ray = clamp(1 - distance / length);
  const halo = smooth(clamp(1 - distance / 0.70));
  return {
    edge: sprite.radius * (1 - distance),
    opacity: clamp(1.95 * ray * ray + 0.31 * halo),
    light: clamp(0.18 + 1.02 * ray + 0.21 * halo),
  };
}

function spark(x, y, sprite) {
  // Point the short bright head toward +X; stretch the dimmer tail toward -X.
  const headX = x / sprite.radius - 0.21;
  const distance = Math.hypot(headX / (headX > 0 ? 0.70 : 1.19), y / (sprite.radius * 0.46));
  const light = smooth(clamp(1 - distance));
  return {
    edge: sprite.radius * (1 - distance),
    opacity: clamp(2.1 * light),
    light: 0.34 + 0.66 * light,
  };
}

function tomato(x, y, sprite, surface) {
  const r = sprite.radius;
  const nx = x / r;
  const ny = (y / r + 0.10) / 0.83;
  const angle = Math.atan2(ny, nx);
  const rim = 0.99 - 0.023 * Math.cos(4 * angle) + sprite.roughness * surface.clumps;
  const body = r * (rim - Math.hypot(nx, ny));
  const nz = Math.sqrt(clamp(1 - nx * nx - ny * ny));
  const highlight = clamp(1 - Math.hypot((nx + 0.44) / 0.19, (ny - 0.36) / 0.12));
  const light = 0.25 + 0.42 * nz + 0.22 * ny - 0.21 * nx + 0.36 * smooth(highlight);

  // Flatten the calyx onto the tomato's shoulders and lift one leaf into a short stalk.
  const leafX = nx + 0.04;
  const leafY = (y / r - 0.56) * 1.65;
  const leafAngle = Math.atan2(leafY, leafX) + 0.14;
  const tips = Math.pow((1 + Math.cos(5 * leafAngle)) * 0.5, 1.7);
  const leaf = (0.16 + 0.45 * tips - Math.hypot(leafX, leafY)) * r;
  const stalk = (1 - Math.hypot((leafX - 0.17 * leafY) / 0.064, (leafY - 0.24) / 0.40)) * r * 0.064;
  const green = Math.max(leaf, stalk);
  const accent = clamp(0.5 + green * sprite.size / 2);
  return {
    edge: Math.max(body, green),
    light: mix(light, 0.52 + 0.25 * Math.cos(leafAngle + 1.9), accent),
    accent,
  };
}

function pulp(x, y, sprite, surface) {
  const r = sprite.radius;
  const nx = x / r;
  const ny = y / r;
  const angle = Math.atan2(ny, nx) + surface.phase;
  const lobes = 0.65 + 0.08 * Math.sin(3 * angle) + 0.06 * Math.sin(5 * angle + 0.9);
  const fingers = Math.pow((1 + Math.cos(7 * angle + 0.75 * Math.sin(3 * angle))) * 0.5, 3.4);
  const edge = r * (lobes + 0.24 * fingers + sprite.roughness * surface.clumps - Math.hypot(nx, ny * 1.11));
  const wetRim = clamp(edge / (r * 0.10));
  const fold = Math.sin(nx * 12 + ny * 5 + 4 * surface.clumps);
  const light = 0.22 + 0.29 * wetRim - 0.08 * nx + 0.12 * ny + 0.12 * fold;
  const seedA = Math.hypot((nx + 0.22 + ny * 0.28) / 0.054, (ny - 0.10) / 0.098);
  const seedB = Math.hypot((nx - 0.10 - ny * 0.46) / 0.060, (ny + 0.16) / 0.088);
  const seedC = Math.hypot((nx - 0.25 + ny * 0.28) / 0.048, (ny - 0.22) / 0.075);
  const seed = Math.min(seedA, seedB, seedC);
  const accent = clamp(0.5 + (1 - seed) * r * 0.05 * sprite.size / 2);
  return { edge, light: mix(light, 0.48 + 0.48 * clamp(1 - seed), accent), accent };
}

function droplet(x, y, sprite) {
  const nx = x / sprite.radius;
  const ny = y / sprite.radius;
  const width = mix(0.10, 0.60, clamp((nx + 1) * 0.5));
  const distance = Math.hypot(nx, ny / width);
  const shine = clamp(1 - Math.hypot((nx - 0.09) / 0.35, (ny - 0.12) / 0.10));
  const light = 0.20 + 0.46 * Math.sqrt(clamp(1 - distance * distance)) + 0.29 * shine + 0.20 * ny;
  const edgeScale = distance > 0 ? distance / Math.hypot(nx, ny / (width * width)) : 1;
  return { edge: sprite.radius * edgeScale * (1 - distance), light };
}

function heartField(u, v) {
  // Reference silhouette: puffy lobes + elongated tip. Negative inside.
  const a = u * u + v * v - 1;
  return a * a * a - u * u * v * v * v;
}

function heartSignedDistance(x, y, radius) {
  const scale = 1.22;
  const px = (x / radius) * scale;
  const py = (y / radius) * scale + 0.10;
  const value = heartField(px, py);
  const e = 0.0025;
  const gx = heartField(px + e, py) - heartField(px - e, py);
  const gy = heartField(px, py + e) - heartField(px, py - e);
  const grad = Math.hypot(gx, gy) + 1e-5;
  return { dist: value / grad, px, py, scale };
}

function heart(x, y, sprite, surface) {
  const r = sprite.radius;
  const { dist, px, py, scale } = heartSignedDistance(x, y, r);
  const edge = -dist * (r / scale) + sprite.roughness * surface.clumps * 0.008 * r;
  // Soft plastic highlight like the reference hearts.
  const shine = clamp(1 - Math.hypot((px + 0.08) / 0.26, (py - 0.12) / 0.16));
  const light = 0.54 + 0.06 * py + 0.24 * smooth(shine);
  return { edge, light };
}

function heartRing(x, y, sprite) {
  // Nested heart outline pulse — same silhouette as the solid heart, not a circle.
  const r = sprite.radius;
  const { dist, scale } = heartSignedDistance(x, y, r);
  const sd = dist * (r / scale);
  const half = Math.max(0.014, (1 - sprite.core) * r * 0.55);
  const band = Math.abs(sd) / half;
  const opacity = clamp(1 - band);
  const opacitySoft = opacity * opacity * (3 - 2 * opacity);
  return {
    edge: half * (1 - band),
    opacity: opacitySoft * 0.9,
    light: 0.58 + 0.42 * opacitySoft,
  };
}

function ring(x, y, sprite) {
  // Thin circular stroke kept for other effects.
  const distance = Math.hypot(x, y) / sprite.radius;
  const inner = sprite.core;
  const mid = (1 + inner) * 0.5;
  const half = Math.max(0.018, (1 - inner) * 0.5);
  const band = Math.abs(distance - mid) / half;
  const opacity = clamp(1 - band);
  const opacitySoft = opacity * opacity * (3 - 2 * opacity);
  return {
    edge: sprite.radius * (1 - Math.abs(distance - mid)),
    opacity: opacitySoft * 0.88,
    light: 0.62 + 0.38 * opacitySoft,
  };
}

const shapes = { sphere, splat, shard, glow, flash, spark, tomato, pulp, droplet, heart, heartRing, ring };

function parseColor(palette, key) {
  const code = palette?.[key];
  if (typeof code !== 'string' || !/^#[0-9a-f]{6}$/i.test(code)) {
    throw new Error('palette.' + key + ' must be a six-digit hex color.');
  }
  return [1, 3, 5].map(start => parseInt(code.slice(start, start + 2), 16));
}

function renderSprite(sprite, recipe) {
  if (!Object.hasOwn(shapes, sprite.shape)) throw new Error('Unknown shape: ' + sprite.shape);
  if (!Number.isInteger(recipe.seed) || recipe.seed < 0 || recipe.seed > 0xffffffff) {
    throw new Error('seed must be an unsigned 32-bit integer.');
  }
  for (const [key, lower, upper] of [['radius', 0.1, 0.95], ['roughness', 0, 0.4], ['grain', 0, 1]]) {
    if (!Number.isFinite(sprite[key]) || sprite[key] < lower || sprite[key] > upper) {
      throw new Error(sprite.name + ': ' + key + ' must be between ' + lower + ' and ' + upper + '.');
    }
  }
  if ((sprite.shape === 'glow' || sprite.shape === 'ring' || sprite.shape === 'heartRing') &&
      (!Number.isFinite(sprite.core) || sprite.core < 0 || sprite.core > 0.9)) {
    throw new Error(sprite.name + ': ' + sprite.shape + ' core must be between 0 and 0.9.');
  }
  const palette = { ...recipe.palette, ...sprite.palette };
  const tones = ['shadow', 'middle', 'light'].map(key => parseColor(palette, key));
  const accentTones = sprite.accentPalette
    ? ['shadow', 'middle', 'light'].map(key => parseColor(sprite.accentPalette, key)) : tones;
  let seed = recipe.seed;
  for (const letter of sprite.name) seed = Math.imul(seed ^ letter.charCodeAt(0), 16777619);
  const phase = hash(7, 3, seed) * 2 * Math.PI;
  const shape = shapes[sprite.shape];
  const { size, grain } = sprite;
  const pixels = Buffer.alloc(size * size * 4);
  for (let row = 0; row < size; row++) {
    const y = 1 - (2 * row + 1) / size;
    for (let col = 0; col < size; col++) {
      const x = (2 * col + 1) / size - 1;
      const clumps = noise(x * 4, y * 4, seed) - 0.5;
      const grit = noise(x * 27, y * 27, seed + 1) - 0.5;
      const crystals = hash(col, row, seed + 2) - 0.5;
      const { edge, light, opacity = 1, accent = 0 } = shape(x, y, sprite, { clumps, phase, grit, crystals });
      const alpha = opacity * clamp(0.5 + (edge + sprite.roughness * 0.21 * grit) * size / 2);
      if (alpha === 0) continue;
      const shade = clamp(light + grain * (1.2 * clumps + 0.95 * grit + 0.62 * crystals));
      const band = shade < 0.5 ? 0 : 1;
      const fraction = 2 * shade - band;
      const i = (row * size + col) * 4;
      for (let c = 0; c < 3; c++) {
        const base = mix(tones[band][c], tones[band + 1][c], fraction);
        const detail = mix(accentTones[band][c], accentTones[band + 1][c], fraction);
        pixels[i + c] = Math.round(mix(base, detail, accent));
      }
      pixels[i + 3] = Math.round(alpha * 255);
    }
  }
  return pixels;
}

module.exports = { renderSprite };
