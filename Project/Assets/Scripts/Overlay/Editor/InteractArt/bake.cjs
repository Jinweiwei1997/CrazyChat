// node bake.cjs <action-id> [--check] or node bake.cjs --check-all
const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const zlib = require('node:zlib');
const { renderSprite } = require('./render.cjs');

const resources = path.resolve(__dirname, '../../Resources/Overlay/Interact');
const throwRoles = new Set(['flight', 'impact', 'fleck', 'trail']);

function validName(name) {
  return typeof name === 'string' && /^[a-z][a-z0-9_-]*$/i.test(name) &&
    !/^(con|prn|aux|nul|com[1-9]|lpt[1-9])$/i.test(name);
}

function validateRecipe(recipe) {
  if (!Array.isArray(recipe?.sprites) || recipe.sprites.length === 0) {
    throw new Error('The recipe needs at least one sprite.');
  }
  if (recipe.kind !== undefined && recipe.kind !== 'throw') throw new Error('Unknown recipe kind: ' + recipe.kind);
  const names = new Set();
  for (const sprite of recipe.sprites) {
    if (!validName(sprite?.name)) throw new Error('Invalid sprite name: ' + sprite?.name);
    if (recipe.kind === 'throw' && !throwRoles.has(sprite.name)) {
      throw new Error('Unknown throw sprite "' + sprite.name + '". Expected flight, impact, fleck or trail.');
    }
    const key = sprite.name.toLowerCase();
    if (names.has(key)) throw new Error('Duplicate sprite name: ' + sprite.name);
    names.add(key);
    if (!Number.isInteger(sprite.size) || sprite.size < 1 || sprite.size > 2048) {
      throw new Error(sprite.name + ': size must be an integer between 1 and 2048.');
    }
  }
  if (recipe.kind === 'throw' && !names.has('flight')) throw new Error('Throw recipes need a flight sprite.');
}

// PNG chunks include a CRC of the type and payload. Use the standard polynomial
// so this also runs on Node versions without zlib.crc32.
const crcTable = Uint32Array.from({ length: 256 }, (_, value) => {
  for (let i = 0; i < 8; i++) value = value & 1 ? 0xedb88320 ^ (value >>> 1) : value >>> 1;
  return value >>> 0;
});

function pngChunk(type, payload) {
  const chunk = Buffer.alloc(12 + payload.length);
  chunk.writeUInt32BE(payload.length);
  chunk.write(type, 4, 4, 'ascii');
  payload.copy(chunk, 8);
  let crc = 0xffffffff;
  for (const byte of chunk.subarray(4, chunk.length - 4)) crc = crcTable[(crc ^ byte) & 255] ^ (crc >>> 8);
  chunk.writeUInt32BE((crc ^ 0xffffffff) >>> 0, chunk.length - 4);
  return chunk;
}

function encodePng(size, pixels) {
  const stride = size * 4;
  if (!Buffer.isBuffer(pixels) || pixels.length !== size * stride) {
    throw new Error('Renderer must return a top-down RGBA8 Buffer of the requested size.');
  }
  const header = Buffer.alloc(13);
  header.writeUInt32BE(size, 0);
  header.writeUInt32BE(size, 4);
  header[8] = 8;
  header[9] = 6; // RGBA
  const rows = Buffer.alloc((stride + 1) * size);
  for (let y = 0; y < size; y++) {
    pixels.copy(rows, y * (stride + 1) + 1, y * stride, (y + 1) * stride);
  }
  return Buffer.concat([
    Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), pngChunk('IHDR', header),
    pngChunk('IDAT', zlib.deflateSync(rows, { level: 9 })), pngChunk('IEND', Buffer.alloc(0)),
  ]);
}

// Unity 2022 TextureImporter settings shared by all baked interaction sprites.
const sprite = { textureType: 8, spriteMode: 1, spriteMeshType: 0, alphaUsage: 1, alphaIsTransparency: 1, isReadable: 0 };
const mipmaps = { sRGBTexture: 1, enableMipMap: 1, mipMapsPreserveCoverage: 1 };
const sampler = { filterMode: 2, wrapU: 1, wrapV: 1, wrapW: 1 };
const spriteSettings = { ...sprite, ...mipmaps, ...sampler };

function scalar(key) {
  return new RegExp('^([ \\t]*' + key + ':[ \\t]*)([^\\r\\n]*)', 'm');
}

function spriteMetaIsValid(meta) {
  if (!/^guid: [0-9a-f]{32}\s*$/im.test(meta) || !/^TextureImporter:\s*$/m.test(meta)) return false;
  const defaults = meta.split(/^  - /m).find(block => /^    buildTarget: DefaultTexturePlatform\s*$/m.test(block));
  return defaults && scalar('textureCompression').exec(defaults)?.[2].trim() === '0' &&
    Object.entries(spriteSettings).every(([key, value]) => scalar(key).exec(meta)?.[2].trim() === String(value));
}

function makeSpriteMeta(oldMeta, resourceName) {
  const existing = /^guid: ([0-9a-f]{32})\s*$/im.exec(oldMeta);
  const guid = existing ? existing[1] : crypto.createHash('sha256').update(resourceName).digest('hex').slice(0, 32);
  const fields = (settings, indent) => Object.entries(settings).map(([key, value]) => indent + key + ': ' + value);
  return [
    'fileFormatVersion: 2', 'guid: ' + guid, 'TextureImporter:',
    '  internalIDToNameTable: []', '  externalObjects: {}', '  serializedVersion: 13',
    ...fields(sprite, '  '), '  textureShape: 1', '  nPOTScale: 0', '  maxTextureSize: 2048',
    '  spritePixelsToUnits: 100', '  alignment: 0', '  spritePivot: {x: 0.5, y: 0.5}',
    '  mipmaps:', ...fields(mipmaps, '    '), '    alphaTestReferenceValue: 0.5',
    '  textureSettings:', '    serializedVersion: 2', ...fields(sampler, '    '),
    '  platformSettings:', '  - serializedVersion: 3', '    buildTarget: DefaultTexturePlatform',
    '    maxTextureSize: 2048', '    textureFormat: -1', '    textureCompression: 0', '    overridden: 0',
    '  spriteSheet:', '    serializedVersion: 2', '    sprites: []',
    '    spriteID: 5e97eb03825dee720800000000000000', '',
  ].join('\n');
}

function writeFile(file, data) {
  // A trailing tilde keeps Unity from importing the unfinished file.
  const temporary = file + '.' + process.pid + '~';
  try {
    fs.writeFileSync(temporary, data);
    fs.renameSync(temporary, file);
  } finally {
    fs.rmSync(temporary, { force: true });
  }
}

function bake(id, checkOnly) {
  const recipe = JSON.parse(fs.readFileSync(path.join(__dirname, id + '.json'), 'utf8'));
  validateRecipe(recipe);
  const outputs = recipe.sprites.map(sprite => ({
    name: sprite.name, png: encodePng(sprite.size, renderSprite(sprite, recipe)),
  }));
  const directory = path.join(resources, id);
  if (!checkOnly) fs.mkdirSync(directory, { recursive: true });
  const stale = [];
  for (const { name, png } of outputs) {
    const file = path.join(directory, name + '.png');
    const metaFile = file + '.meta';
    const meta = fs.existsSync(metaFile) ? fs.readFileSync(metaFile, 'utf8') : '';
    if (!spriteMetaIsValid(meta)) {
      if (checkOnly) stale.push(metaFile);
      else writeFile(metaFile, makeSpriteMeta(meta, 'CrazyChat/Overlay/Interact/' + id + '/' + name + '.png'));
    }
    if (!fs.existsSync(file) || !fs.readFileSync(file).equals(png)) {
      if (checkOnly) stale.push(file);
      else writeFile(file, png);
    }
  }
  if (stale.length) throw new Error('Missing or out of date:\n' + stale.join('\n'));
  console.log((checkOnly ? 'Checked ' : 'Baked ') + outputs.length + ' sprites in ' + directory);
}

function main(args) {
  const [id, option] = args;
  if (args.length === 1 && id === '--check-all') {
    const recipes = fs.readdirSync(__dirname).filter(name => name.endsWith('.json')).sort();
    for (const file of recipes) bake(path.basename(file, '.json'), true);
    return;
  }
  if (!validName(id) || args.length > 2 || (option !== undefined && option !== '--check')) {
    throw new Error('Usage: node bake.cjs <action-id> [--check] or node bake.cjs --check-all');
  }
  bake(id, option === '--check');
}

try {
  main(process.argv.slice(2));
} catch (error) {
  console.error(error.message);
  process.exitCode = 1;
}
