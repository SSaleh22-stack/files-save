/* Files Save — UI design builder (Figma development plugin)
 * Builds colour variables, text and effect styles, local components,
 * six screens (five in English, Home again in Arabic RTL) and the
 * clickable prototype links between them.
 * Run it from Figma desktop: Plugins > Development > Files Save Design Builder.
 * Running it again rebuilds everything from scratch.
 */

const STATE = { stage: 'start' };
function stage(s) { STATE.stage = s; }

// ---------------------------------------------------------------- tokens

const BG = ['FRAME_FILL', 'SHAPE_FILL'];
const STK = ['STROKE_COLOR'];
const ANY = ['FRAME_FILL', 'SHAPE_FILL', 'TEXT_FILL', 'STROKE_COLOR'];

const TOKENS = {
  'Background/Mica': ['#F3F3F3', BG],
  'Background/Layer': ['#F9F9F9', BG],
  'Background/Card': ['#FFFFFF', BG],
  'Background/Subtle': ['#EAEAEA', BG],
  'Background/Hover': ['#F5F5F5', BG],
  'Background/Control alt': ['#E8E8E8', BG],
  'Stroke/Card': ['#E5E5E5', STK],
  'Stroke/Control': ['#D1D1D1', STK],
  'Stroke/Divider': ['#EBEBEB', STK],
  'Text/Primary': ['#1B1B1B', ANY],
  'Text/Secondary': ['#5F5F5F', ANY],
  'Text/Tertiary': ['#8A8A8A', ANY],
  'Text/On accent': ['#FFFFFF', ANY],
  'Accent/Default': ['#005FB8', ANY],
  'Accent/Subtle': ['#E8F1FA', BG],
  'Status/Success': ['#0F7B0F', ANY],
  'Status/Success bg': ['#DFF6DD', BG],
  'Status/Caution': ['#9D5D00', ANY],
  'Status/Caution bg': ['#FFF4CE', BG],
  'Status/Critical': ['#C42B1C', ANY],
  'Status/Critical bg': ['#FDE7E9', BG],
  'Status/Neutral bg': ['#EBEBEB', BG],
  'Chart/Apps': ['#005FB8', BG],
  'Chart/App data': ['#8764B8', BG],
  'Chart/User folders': ['#00A2AD', BG],
  'Chart/Other': ['#A3A3A3', BG],
  'Chart/Free': ['#E1E1E1', BG],
};

// Icons: Lucide icon set (ISC licence), 24x24 grid, stroke based.
const ICON_SVG = {
  home: '<path d="M3 9l9-7 9 7v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/><polyline points="9 22 9 12 15 12 15 22"/>',
  apps: '<rect width="7" height="7" x="3" y="3" rx="1"/><rect width="7" height="7" x="14" y="3" rx="1"/><rect width="7" height="7" x="14" y="14" rx="1"/><rect width="7" height="7" x="3" y="14" rx="1"/>',
  folder: '<path d="M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z"/>',
  'folder-open': '<path d="M6 14l1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2"/>',
  trash: '<path d="M3 6h18"/><path d="M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6"/><path d="M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2"/>',
  history: '<path d="M3 12a9 9 0 1 0 9-9 9.75 9.75 0 0 0-6.74 2.74L3 8"/><path d="M3 3v5h5"/><path d="M12 7v5l4 2"/>',
  settings: '<line x1="21" x2="14" y1="4" y2="4"/><line x1="10" x2="3" y1="4" y2="4"/><line x1="21" x2="12" y1="12" y2="12"/><line x1="8" x2="3" y1="12" y2="12"/><line x1="21" x2="16" y1="20" y2="20"/><line x1="12" x2="3" y1="20" y2="20"/><line x1="14" x2="14" y1="2" y2="6"/><line x1="8" x2="8" y1="10" y2="14"/><line x1="16" x2="16" y1="18" y2="22"/>',
  drive: '<line x1="22" x2="2" y1="12" y2="12"/><path d="M5.45 5.11L2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z"/><line x1="6" x2="6.01" y1="16" y2="16"/><line x1="10" x2="10.01" y1="16" y2="16"/>',
  search: '<circle cx="11" cy="11" r="8"/><path d="M21 21l-4.3-4.3"/>',
  'arrow-right': '<path d="M5 12h14"/><path d="M12 5l7 7-7 7"/>',
  'chevron-right': '<path d="M9 18l6-6-6-6"/>',
  'chevron-left': '<path d="M15 18l-6-6 6-6"/>',
  'chevron-down': '<path d="M6 9l6 6 6-6"/>',
  check: '<path d="M20 6L9 17l-5-5"/>',
  undo: '<path d="M9 14L4 9l5-5"/><path d="M4 9h10.5a5.5 5.5 0 0 1 5.5 5.5a5.5 5.5 0 0 1-5.5 5.5H11"/>',
  refresh: '<path d="M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8"/><path d="M21 3v5h-5"/><path d="M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16"/><path d="M8 16H3v5"/>',
  shield: '<path d="M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z"/><path d="M9 12l2 2 4-4"/>',
  alert: '<path d="M21.73 18l-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3"/><path d="M12 9v4"/><path d="M12 17h.01"/>',
  info: '<circle cx="12" cy="12" r="10"/><path d="M12 16v-4"/><path d="M12 8h.01"/>',
  'check-circle': '<circle cx="12" cy="12" r="10"/><path d="M9 12l2 2 4-4"/>',
  globe: '<circle cx="12" cy="12" r="10"/><path d="M12 2a14.5 14.5 0 0 0 0 20 14.5 14.5 0 0 0 0-20"/><path d="M2 12h20"/>',
  download: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" x2="12" y1="15" y2="3"/>',
  pause: '<rect x="14" y="4" width="4" height="16" rx="1"/><rect x="6" y="4" width="4" height="16" rx="1"/>',
  loader: '<path d="M21 12a9 9 0 1 1-6.22-8.56"/>',
  database: '<ellipse cx="12" cy="5" rx="9" ry="3"/><path d="M3 5v14a9 3 0 0 0 18 0V5"/><path d="M3 12a9 3 0 0 0 18 0"/>',
  layers: '<path d="M12.83 2.18a2 2 0 0 0-1.66 0L2.6 6.08a1 1 0 0 0 0 1.83l8.58 3.91a2 2 0 0 0 1.66 0l8.58-3.9a1 1 0 0 0 0-1.83Z"/><path d="M22 17.65l-9.17 4.16a2 2 0 0 1-1.66 0L2 17.65"/><path d="M22 12.65l-9.17 4.16a2 2 0 0 1-1.66 0L2 12.65"/>',
  minimize: '<path d="M5 12h14"/>',
  maximize: '<rect width="14" height="14" x="5" y="5" rx="1"/>',
  x: '<path d="M18 6L6 18"/><path d="M6 6l12 12"/>',
};

// ---------------------------------------------------------------- state

const F = {};      // UI font: regular / semibold
const AR = {};     // Arabic font: regular / semibold
const V = {};      // colour variables by token name
const TS = {};     // text styles (Latin)
const TS_AR = {};  // text styles (Arabic)
const ES = {};     // effect styles
const ICONS = {};  // icon components by name
const COMP = {};   // component sets / components
let compY = 0;

// ---------------------------------------------------------------- helpers

function hex(h) {
  const n = parseInt(h.slice(1), 16);
  return { r: ((n >> 16) & 255) / 255, g: ((n >> 8) & 255) / 255, b: (n & 255) / 255 };
}

function paint(token, opacity) {
  const v = V[token];
  if (!v) throw new Error('Unknown colour token: ' + token);
  const base = { type: 'SOLID', color: hex(TOKENS[token][0]) };
  if (opacity !== undefined) base.opacity = opacity;
  return figma.variables.setBoundVariableForPaint(base, 'color', v);
}

function rawFill(h) { return [{ type: 'SOLID', color: hex(h) }]; }

function styleAL(f, dir, o) {
  o = o || {};
  f.fills = [];
  if (dir) {
    f.layoutMode = dir;
    f.primaryAxisSizingMode = 'AUTO';
    f.counterAxisSizingMode = 'AUTO';
    f.itemSpacing = o.gap || 0;
    let p = o.pad === undefined ? 0 : o.pad;
    if (!Array.isArray(p)) p = [p, p, p, p];
    else if (p.length === 2) p = [p[0], p[1], p[0], p[1]];
    f.paddingTop = p[0]; f.paddingRight = p[1]; f.paddingBottom = p[2]; f.paddingLeft = p[3];
    f.primaryAxisAlignItems = o.main || 'MIN';
    f.counterAxisAlignItems = o.cross || 'MIN';
    if (o.wrap) { f.layoutWrap = 'WRAP'; f.counterAxisSpacing = o.wrapGap || 8; }
  }
  if (o.fill) f.fills = [paint(o.fill)];
  if (o.stroke) { f.strokes = [paint(o.stroke)]; f.strokeWeight = 1; f.strokeAlign = 'INSIDE'; }
  if (o.radius !== undefined) f.cornerRadius = o.radius;
  f.clipsContent = !!o.clip;
  return f;
}

function box(name, dir, o) { const f = figma.createFrame(); f.name = name; return styleAL(f, dir, o); }
function comp(name, dir, o) { const c = figma.createComponent(); c.name = name; return styleAL(c, dir, o); }

function fixSize(f, w, h) {
  f.resize(w, h);
  if (f.layoutMode && f.layoutMode !== 'NONE') { f.primaryAxisSizingMode = 'FIXED'; f.counterAxisSizingMode = 'FIXED'; }
}
function fixW(f, w) {
  f.resize(w, Math.max(1, f.height));
  if (f.layoutMode === 'HORIZONTAL') { f.primaryAxisSizingMode = 'FIXED'; f.counterAxisSizingMode = 'AUTO'; }
  else if (f.layoutMode === 'VERTICAL') { f.counterAxisSizingMode = 'FIXED'; f.primaryAxisSizingMode = 'AUTO'; }
}
function fixH(f, h) {
  f.resize(Math.max(1, f.width), h);
  if (f.layoutMode === 'HORIZONTAL') { f.counterAxisSizingMode = 'FIXED'; f.primaryAxisSizingMode = 'AUTO'; }
  else if (f.layoutMode === 'VERTICAL') { f.primaryAxisSizingMode = 'FIXED'; f.counterAxisSizingMode = 'AUTO'; }
}

function isAL(n) { return 'layoutMode' in n && n.layoutMode !== 'NONE'; }

// Append child to an auto-layout parent and size it. w/h: number | 'FILL' | 'HUG' | undefined
function add(parent, child, w, h) {
  parent.appendChild(child);
  const num = (v) => typeof v === 'number';
  if (num(w) || num(h)) {
    if (child.type === 'TEXT' && num(w)) child.textAutoResize = 'HEIGHT';
    child.resize(num(w) ? w : Math.max(1, child.width), num(h) ? h : Math.max(1, child.height));
    if (num(w)) child.layoutSizingHorizontal = 'FIXED';
    if (num(h)) child.layoutSizingVertical = 'FIXED';
    if (w === undefined && isAL(child)) child.layoutSizingHorizontal = 'HUG';
    if (h === undefined && isAL(child)) child.layoutSizingVertical = 'HUG';
  }
  if (w === 'FILL' || w === 'HUG') {
    if (child.type === 'TEXT' && w === 'FILL') child.textAutoResize = 'HEIGHT';
    child.layoutSizingHorizontal = w;
  }
  if (h === 'FILL' || h === 'HUG') child.layoutSizingVertical = h;
  return child;
}

function row(name, items, o) {
  o = o || {};
  const r = box(name, 'HORIZONTAL', o);
  const list = o.rtl ? items.slice().reverse() : items;
  for (const it of list) add(r, it[0], it[1], it[2]);
  return r;
}

function spacer() {
  const s = figma.createFrame();
  s.name = 'Spacer';
  s.fills = [];
  s.resize(1, 1);
  return s;
}

function topBorder(f, token) {
  f.strokes = [paint(token || 'Stroke/Divider')];
  f.strokeAlign = 'INSIDE';
  f.strokeTopWeight = 1; f.strokeBottomWeight = 0; f.strokeLeftWeight = 0; f.strokeRightWeight = 0;
}

async function T(chars, st, color, o) {
  st = st || 'Body'; color = color || 'Text/Primary'; o = o || {};
  const style = (o.ar ? TS_AR : TS)[st];
  if (!style) throw new Error('Unknown text style: ' + st);
  const t = figma.createText();
  t.fontName = style.fontName;
  t.characters = chars;
  await t.setTextStyleIdAsync(style.id);
  t.fills = [paint(color)];
  t.name = o.name || chars.slice(0, 40);
  if (o.align) t.textAlignHorizontal = o.align;
  else if (o.ar) t.textAlignHorizontal = 'RIGHT';
  return t;
}

function tint(node, token) {
  const targets = node.findAll((n) => 'strokes' in n && Array.isArray(n.strokes) && n.strokes.length > 0);
  for (const n of targets) n.strokes = [paint(token)];
  return node;
}

function ic(name, size, token) {
  const c = ICONS[name];
  if (!c) throw new Error('Unknown icon: ' + name);
  const i = c.createInstance();
  i.name = 'Icon';
  if (size && size !== 16) i.resize(size, size);
  if (token && token !== 'Text/Primary') tint(i, token);
  return i;
}

function setProps(inst, map) {
  const defs = inst.componentProperties;
  const out = {};
  for (const k of Object.keys(map)) {
    const key = Object.keys(defs).find((x) => x === k || x.split('#')[0] === k);
    if (!key) throw new Error('Property "' + k + '" not found on ' + inst.name);
    out[key] = map[k];
  }
  inst.setProperties(out);
  return inst;
}

function child(node, name, type) {
  const n = node.findOne((x) => x.name === name && (!type || x.type === type));
  if (!n) throw new Error('Layer "' + name + '" not found in ' + node.name);
  return n;
}

// A swapped icon instance takes the name of its new component (Icon/<name>), so find it by type and prefix.
function iconIn(node) {
  const n = node.findOne((x) => x.type === 'INSTANCE' && (x.name === 'Icon' || x.name.indexOf('Icon/') === 0));
  if (!n) throw new Error('Icon not found in ' + node.name);
  return n;
}

function place(node, gap) {
  node.x = 0;
  node.y = compY;
  compY += node.height + (gap === undefined ? 80 : gap);
}

function combine(name, variants, dir, description) {
  const set = figma.combineAsVariants(variants, figma.currentPage);
  set.name = name;
  set.layoutMode = dir || 'HORIZONTAL';
  set.primaryAxisSizingMode = 'AUTO';
  set.counterAxisSizingMode = 'AUTO';
  set.itemSpacing = 24;
  set.paddingTop = 24; set.paddingBottom = 24; set.paddingLeft = 24; set.paddingRight = 24;
  set.fills = [];
  set.strokes = [{ type: 'SOLID', color: hex('#9747FF') }];
  set.strokeWeight = 1;
  set.dashPattern = [8, 4];
  set.cornerRadius = 6;
  if (description) set.description = description;
  return set;
}

function variantsOf(set) { return set.children.filter((c) => c.type === 'COMPONENT'); }

// ---------------------------------------------------------------- foundations

async function setupFonts() {
  const avail = await figma.listAvailableFontsAsync();
  const fam = {};
  for (const f of avail) {
    if (!fam[f.fontName.family]) fam[f.fontName.family] = new Set();
    fam[f.fontName.family].add(f.fontName.style);
  }
  const pick = (family, list) => list.find((s) => fam[family] && fam[family].has(s));
  const REG = ['Regular', 'Text Regular', 'Normal', 'Book'];
  const SEMI = ['Semibold', 'Semi Bold', 'SemiBold', 'Text Semibold', 'Demibold', 'Medium', 'Bold'];
  const choose = (families) => {
    for (const fname of families) {
      const r = pick(fname, REG);
      const s = pick(fname, SEMI);
      if (r && s) return { regular: { family: fname, style: r }, semibold: { family: fname, style: s } };
    }
    return null;
  };
  const ui = choose(['Segoe UI Variable Text', 'Segoe UI Variable', 'Segoe UI', 'Inter', 'Roboto']);
  if (!ui) throw new Error('No usable UI font found');
  F.regular = ui.regular; F.semibold = ui.semibold;
  const ar = choose(['Segoe UI', 'Noto Sans Arabic', 'IBM Plex Sans Arabic', 'Cairo', 'Tajawal']) || ui;
  AR.regular = ar.regular; AR.semibold = ar.semibold;
  const loads = [F.regular, F.semibold, AR.regular, AR.semibold];
  if (fam['Inter'] && fam['Inter'].has('Regular')) loads.push({ family: 'Inter', style: 'Regular' });
  await Promise.all(loads.map((f) => figma.loadFontAsync(f)));
}

function setupVariables() {
  const col = figma.variables.createVariableCollection('Color tokens');
  const modeId = col.modes[0].modeId;
  col.renameMode(modeId, 'Light');
  for (const name of Object.keys(TOKENS)) {
    const [h, scopes] = TOKENS[name];
    const v = figma.variables.createVariable(name, col, 'COLOR');
    const c = hex(h);
    v.setValueForMode(modeId, { r: c.r, g: c.g, b: c.b, a: 1 });
    v.scopes = scopes;
    V[name] = v;
  }
}

function setupTextStyles() {
  const RAMP = [
    ['Caption', 12, 16, 'r'], ['Caption Strong', 12, 16, 's'],
    ['Body', 14, 20, 'r'], ['Body Strong', 14, 20, 's'], ['Body Large', 18, 24, 'r'],
    ['Subtitle', 20, 28, 's'], ['Title', 28, 36, 's'], ['Title Large', 40, 52, 's'],
  ];
  const mk = (name, font, size, lh) => {
    const s = figma.createTextStyle();
    s.name = name;
    s.fontName = font;
    s.fontSize = size;
    s.lineHeight = { unit: 'PIXELS', value: lh };
    return s;
  };
  for (const [n, size, lh, w] of RAMP) {
    TS[n] = mk('Type/' + n, w === 's' ? F.semibold : F.regular, size, lh);
    TS_AR[n] = mk('Type/Arabic/' + n, w === 's' ? AR.semibold : AR.regular, size, lh);
  }
}

function setupEffects() {
  const mk = (name, y, blur, a) => {
    const e = figma.createEffectStyle();
    e.name = name;
    e.effects = [{ type: 'DROP_SHADOW', color: { r: 0, g: 0, b: 0, a: a }, offset: { x: 0, y: y }, radius: blur, spread: 0, visible: true, blendMode: 'NORMAL' }];
    return e;
  };
  ES.card = mk('Elevation/Card', 2, 4, 0.04);
  ES.control = mk('Elevation/Control', 1, 2, 0.1);
  ES.window = mk('Elevation/Window', 16, 48, 0.18);
}

// ---------------------------------------------------------------- icons

function buildIcons() {
  const holder = box('Icons', 'HORIZONTAL', { gap: 16, pad: 24, wrap: true, wrapGap: 16, stroke: 'Stroke/Card', radius: 8, fill: 'Background/Card' });
  fixW(holder, 640);
  for (const name of Object.keys(ICON_SVG)) {
    const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="#1B1B1B" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">' + ICON_SVG[name] + '</svg>';
    const g = figma.createNodeFromSvg(svg);
    g.rescale(16 / 24);
    const c = figma.createComponent();
    c.name = 'Icon/' + name;
    c.fills = [];
    c.resize(16, 16);
    for (const ch of g.children.slice()) {
      c.appendChild(ch);
      if ('constraints' in ch) ch.constraints = { horizontal: 'SCALE', vertical: 'SCALE' };
    }
    g.remove();
    tint(c, 'Text/Primary');
    c.description = 'Lucide icon "' + name + '" on a 16 px grid. Resize the instance to scale it.';
    holder.appendChild(c);
    ICONS[name] = c;
  }
  place(holder);
}

// ---------------------------------------------------------------- components

async function buildComponents() {
  // Button
  {
    const vs = [];
    for (const style of ['Accent', 'Standard', 'Subtle']) {
      const onAccent = style === 'Accent';
      const c = comp('Style=' + style, 'HORIZONTAL', {
        gap: 8, cross: 'CENTER', main: 'CENTER', pad: [0, 12], radius: 4,
        fill: style === 'Accent' ? 'Accent/Default' : (style === 'Standard' ? 'Background/Card' : null),
        stroke: style === 'Standard' ? 'Stroke/Control' : null,
      });
      const icon = ic('refresh', 16, onAccent ? 'Text/On accent' : 'Text/Primary');
      const label = await T('Button', 'Body', onAccent ? 'Text/On accent' : 'Text/Primary', { name: 'Label' });
      add(c, icon); add(c, label);
      c.resize(96, 32);
      c.primaryAxisSizingMode = 'AUTO';
      c.counterAxisSizingMode = 'FIXED';
      vs.push(c);
    }
    const set = combine('Button', vs, 'HORIZONTAL', 'Fluent button. Accent for the one main action on a screen, Standard for the rest, Subtle for low-emphasis actions.');
    const kLabel = set.addComponentProperty('Label', 'TEXT', 'Button');
    const kIcon = set.addComponentProperty('Icon', 'INSTANCE_SWAP', ICONS.refresh.id);
    const kShow = set.addComponentProperty('Show icon', 'BOOLEAN', false);
    for (const v of variantsOf(set)) {
      child(v, 'Label', 'TEXT').componentPropertyReferences = { characters: kLabel };
      child(v, 'Icon', 'INSTANCE').componentPropertyReferences = { visible: kShow, mainComponent: kIcon };
    }
    COMP.button = set; place(set);
  }

  // Badge
  {
    const TONES = {
      Success: ['Status/Success bg', 'Status/Success'],
      Info: ['Accent/Subtle', 'Accent/Default'],
      Caution: ['Status/Caution bg', 'Status/Caution'],
      Critical: ['Status/Critical bg', 'Status/Critical'],
      Neutral: ['Status/Neutral bg', 'Text/Secondary'],
    };
    const vs = [];
    for (const tone of Object.keys(TONES)) {
      const c = comp('Tone=' + tone, 'HORIZONTAL', { pad: [2, 8], radius: 10, cross: 'CENTER', fill: TONES[tone][0] });
      add(c, await T('Safe to move', 'Caption Strong', TONES[tone][1], { name: 'Label' }));
      vs.push(c);
    }
    const set = combine('Badge', vs, 'HORIZONTAL', 'Status pill. Success = safe or completed, Info = confirmed or moved, Caution = needs care, Critical = blocked.');
    const k = set.addComponentProperty('Label', 'TEXT', 'Safe to move');
    for (const v of variantsOf(set)) child(v, 'Label', 'TEXT').componentPropertyReferences = { characters: k };
    COMP.badge = set; place(set);
  }

  // App tile
  {
    const vs = [];
    for (const size of ['Small', 'Large']) {
      const s = size === 'Small' ? 32 : 56;
      const c = comp('Size=' + size, 'HORIZONTAL', { main: 'CENTER', cross: 'CENTER', radius: size === 'Small' ? 6 : 12 });
      c.fills = rawFill('#3B4A5C');
      add(c, await T('Ps', size === 'Small' ? 'Caption Strong' : 'Subtitle', 'Text/On accent', { name: 'Initials' }));
      fixSize(c, s, s);
      vs.push(c);
    }
    const set = combine('App tile', vs, 'HORIZONTAL', 'Placeholder app icon: initials on the app colour. The real app icon replaces it at runtime.');
    const k = set.addComponentProperty('Initials', 'TEXT', 'Ps');
    for (const v of variantsOf(set)) child(v, 'Initials', 'TEXT').componentPropertyReferences = { characters: k };
    COMP.tile = set; place(set);
  }

  // Nav item
  {
    const vs = [];
    for (const state of ['Rest', 'Selected']) {
      for (const dir of ['LTR', 'RTL']) {
        const rtl = dir === 'RTL';
        const c = comp('State=' + state + ', Dir=' + dir, 'HORIZONTAL', {
          gap: 12, cross: 'CENTER', pad: [0, 12], radius: 4, fill: state === 'Selected' ? 'Background/Subtle' : null,
        });
        fixSize(c, 248, 36);
        const icon = ic('home', 16, 'Text/Primary');
        const label = await T(rtl ? 'الرئيسية' : 'Home', 'Body', 'Text/Primary', { name: 'Label', ar: rtl });
        if (rtl) { add(c, label, 'FILL'); add(c, icon); } else { add(c, icon); add(c, label, 'FILL'); }
        if (state === 'Selected') {
          const pill = figma.createRectangle();
          pill.name = 'Indicator';
          pill.fills = [paint('Accent/Default')];
          pill.cornerRadius = 1.5;
          c.appendChild(pill);
          pill.layoutPositioning = 'ABSOLUTE';
          pill.resize(3, 16);
          pill.x = rtl ? 245 : 0;
          pill.y = 10;
        }
        vs.push(c);
      }
    }
    const set = combine('Nav item', vs, 'VERTICAL', 'NavigationView item. Selected shows the accent indicator. Dir=RTL mirrors it for Arabic.');
    const kLabel = set.addComponentProperty('Label', 'TEXT', 'Home');
    const kIcon = set.addComponentProperty('Icon', 'INSTANCE_SWAP', ICONS.home.id);
    for (const v of variantsOf(set)) {
      child(v, 'Label', 'TEXT').componentPropertyReferences = { characters: kLabel };
      child(v, 'Icon', 'INSTANCE').componentPropertyReferences = { mainComponent: kIcon };
    }
    COMP.nav = set; place(set);
  }

  // Search box
  {
    const vs = [];
    for (const dir of ['LTR', 'RTL']) {
      const rtl = dir === 'RTL';
      const c = comp('Dir=' + dir, 'HORIZONTAL', { gap: 8, cross: 'CENTER', pad: rtl ? [0, 12, 0, 10] : [0, 10, 0, 12], radius: 4, fill: 'Background/Card', stroke: 'Stroke/Control' });
      fixSize(c, 248, 32);
      const ph = await T(rtl ? 'ابحث عن تطبيق' : 'Find an app', 'Body', 'Text/Tertiary', { name: 'Placeholder', ar: rtl });
      const icon = ic('search', 16, 'Text/Secondary');
      if (rtl) { add(c, icon); add(c, ph, 'FILL'); } else { add(c, ph, 'FILL'); add(c, icon); }
      vs.push(c);
    }
    const set = combine('Search box', vs, 'HORIZONTAL', 'AutoSuggestBox used for search.');
    const k = set.addComponentProperty('Placeholder', 'TEXT', 'Find an app');
    for (const v of variantsOf(set)) child(v, 'Placeholder', 'TEXT').componentPropertyReferences = { characters: k };
    COMP.search = set; place(set);
  }

  // Combo box
  {
    const c = comp('Combo box', 'HORIZONTAL', { gap: 16, cross: 'CENTER', pad: [0, 10, 0, 12], radius: 4, fill: 'Background/Card', stroke: 'Stroke/Control' });
    add(c, await T('All drives', 'Body', 'Text/Primary', { name: 'Label' }));
    add(c, ic('chevron-down', 16, 'Text/Secondary'));
    c.resize(120, 32); c.primaryAxisSizingMode = 'AUTO'; c.counterAxisSizingMode = 'FIXED';
    c.description = 'ComboBox (closed). Used for filters and sort order.';
    const k = c.addComponentProperty('Label', 'TEXT', 'All drives');
    child(c, 'Label', 'TEXT').componentPropertyReferences = { characters: k };
    COMP.combo = c; place(c);
  }

  // Mode switch (segmented control)
  {
    const vs = [];
    for (const sel of ['First', 'Second']) {
      const c = comp('Selected=' + sel, 'HORIZONTAL', { pad: 2, gap: 2, radius: 6, fill: 'Background/Control alt', cross: 'CENTER' });
      for (const which of ['First', 'Second']) {
        const on = which === sel;
        const seg = box(which, 'HORIZONTAL', { pad: [0, 14], radius: 4, main: 'CENTER', cross: 'CENTER', fill: on ? 'Background/Card' : null });
        add(seg, await T(which === 'First' ? 'Simple' : 'Advanced', on ? 'Body Strong' : 'Body', on ? 'Text/Primary' : 'Text/Secondary', { name: which + ' label' }));
        add(c, seg, undefined, 28);
        if (on) await seg.setEffectStyleIdAsync(ES.control.id);
      }
      vs.push(c);
    }
    const set = combine('Mode switch', vs, 'HORIZONTAL', 'Simple / Advanced mode switch. For Arabic, put the first label on the right by swapping the labels and selection.');
    const k1 = set.addComponentProperty('First', 'TEXT', 'Simple');
    const k2 = set.addComponentProperty('Second', 'TEXT', 'Advanced');
    for (const v of variantsOf(set)) {
      child(v, 'First label', 'TEXT').componentPropertyReferences = { characters: k1 };
      child(v, 'Second label', 'TEXT').componentPropertyReferences = { characters: k2 };
    }
    COMP.mode = set; place(set);
  }

  // Legend item
  {
    const vs = [];
    for (const dir of ['LTR', 'RTL']) {
      const rtl = dir === 'RTL';
      const c = comp('Dir=' + dir, 'HORIZONTAL', { gap: 6, cross: 'CENTER' });
      const dot = figma.createEllipse();
      dot.name = 'Dot';
      dot.resize(8, 8);
      dot.fills = [paint('Chart/Apps')];
      const label = await T(rtl ? 'التطبيقات · 142 جيجابايت' : 'Apps · 142 GB', 'Caption', 'Text/Secondary', { name: 'Label', ar: rtl });
      if (rtl) { add(c, label); add(c, dot); } else { add(c, dot); add(c, label); }
      vs.push(c);
    }
    const set = combine('Legend item', vs, 'HORIZONTAL', 'Chart legend entry. Override the Dot fill with the matching Chart token.');
    const k = set.addComponentProperty('Label', 'TEXT', 'Apps · 142 GB');
    for (const v of variantsOf(set)) child(v, 'Label', 'TEXT').componentPropertyReferences = { characters: k };
    COMP.legend = set; place(set);
  }

  // Title bar
  {
    const vs = [];
    for (const dir of ['LTR', 'RTL']) {
      const rtl = dir === 'RTL';
      const c = comp('Dir=' + dir, 'HORIZONTAL', { gap: 12, cross: 'CENTER', pad: rtl ? [0, 16, 0, 0] : [0, 0, 0, 16] });
      fixSize(c, 1280, 48);
      const logo = box('Logo', 'HORIZONTAL', { fill: 'Accent/Default', radius: 4, main: 'CENTER', cross: 'CENTER' });
      add(logo, ic('drive', 12, 'Text/On accent'));
      fixSize(logo, 18, 18);
      const title = await T('Files Save', 'Caption', 'Text/Primary', { name: 'Title' });
      const caps = box('Caption buttons', 'HORIZONTAL', {});
      const glyphs = rtl ? ['x', 'maximize', 'minimize'] : ['minimize', 'maximize', 'x'];
      for (const g of glyphs) {
        const b = box(g === 'x' ? 'Close' : (g === 'maximize' ? 'Maximize' : 'Minimize'), 'HORIZONTAL', { main: 'CENTER', cross: 'CENTER' });
        add(b, ic(g, 12, 'Text/Primary'));
        fixSize(b, 46, 48);
        caps.appendChild(b);
      }
      const items = [[logo], [title], [spacer(), 'FILL', 1], [caps]];
      const list = rtl ? items.slice().reverse() : items;
      for (const it of list) add(c, it[0], it[1], it[2]);
      vs.push(c);
    }
    const set = combine('Title bar', vs, 'VERTICAL', 'Window title bar on Mica. Caption buttons move to the left in RTL, as Windows mirrors them.');
    const k = set.addComponentProperty('Title', 'TEXT', 'Files Save');
    for (const v of variantsOf(set)) child(v, 'Title', 'TEXT').componentPropertyReferences = { characters: k };
    COMP.titleBar = set; place(set);
  }

  // Check item
  {
    const vs = [];
    for (const state of ['Done', 'Running', 'Pending']) {
      const c = comp('State=' + state, 'HORIZONTAL', { gap: 12, pad: [8, 0] });
      fixW(c, 300);
      let mark;
      if (state === 'Done') {
        mark = box('Mark', 'HORIZONTAL', { fill: 'Status/Success', radius: 10, main: 'CENTER', cross: 'CENTER' });
        add(mark, ic('check', 12, 'Text/On accent'));
        fixSize(mark, 20, 20);
      } else if (state === 'Running') {
        mark = box('Mark', 'HORIZONTAL', { main: 'CENTER', cross: 'CENTER' });
        add(mark, ic('loader', 20, 'Accent/Default'));
        fixSize(mark, 20, 20);
      } else {
        mark = box('Mark', 'HORIZONTAL', { radius: 10, stroke: 'Stroke/Control' });
        mark.strokeWeight = 1.5;
        fixSize(mark, 20, 20);
      }
      const texts = box('Texts', 'VERTICAL', {});
      add(texts, await T('Checks passed', state === 'Running' ? 'Body Strong' : 'Body', state === 'Pending' ? 'Text/Secondary' : 'Text/Primary', { name: 'Title' }));
      add(texts, await T('Space, NTFS, open files', 'Caption', 'Text/Secondary', { name: 'Detail' }));
      add(c, mark);
      add(c, texts, 'FILL');
      vs.push(c);
    }
    const set = combine('Check item', vs, 'VERTICAL', 'One pre-flight check or one step of a move.');
    const k1 = set.addComponentProperty('Title', 'TEXT', 'Checks passed');
    const k2 = set.addComponentProperty('Detail', 'TEXT', 'Space, NTFS, open files');
    for (const v of variantsOf(set)) {
      child(v, 'Title', 'TEXT').componentPropertyReferences = { characters: k1 };
      child(v, 'Detail', 'TEXT').componentPropertyReferences = { characters: k2 };
    }
    COMP.check = set; place(set);
  }

  // Step (wizard stepper)
  {
    const vs = [];
    for (const state of ['Done', 'Current', 'Upcoming']) {
      const c = comp('State=' + state, 'HORIZONTAL', { gap: 8, cross: 'CENTER' });
      const circle = box('Circle', 'HORIZONTAL', {
        main: 'CENTER', cross: 'CENTER', radius: 12,
        fill: state === 'Done' ? 'Accent/Default' : (state === 'Current' ? 'Background/Card' : null),
        stroke: state === 'Done' ? null : (state === 'Current' ? 'Accent/Default' : 'Stroke/Control'),
      });
      if (state === 'Current') circle.strokeWeight = 2;
      const num = await T('1', 'Caption Strong', state === 'Current' ? 'Accent/Default' : 'Text/Secondary', { name: 'Number' });
      add(circle, num);
      if (state === 'Done') {
        num.visible = false;
        const chk = ic('check', 14, 'Text/On accent');
        add(circle, chk);
      }
      fixSize(circle, 24, 24);
      add(c, circle);
      add(c, await T('Choose target', state === 'Current' ? 'Body Strong' : 'Body', state === 'Upcoming' ? 'Text/Secondary' : 'Text/Primary', { name: 'Label' }));
      vs.push(c);
    }
    const set = combine('Step', vs, 'HORIZONTAL', 'Wizard step marker.');
    const k1 = set.addComponentProperty('Number', 'TEXT', '1');
    const k2 = set.addComponentProperty('Label', 'TEXT', 'Choose target');
    for (const v of variantsOf(set)) {
      child(v, 'Number', 'TEXT').componentPropertyReferences = { characters: k1 };
      child(v, 'Label', 'TEXT').componentPropertyReferences = { characters: k2 };
    }
    COMP.step = set; place(set);
  }

  // Recommendation row
  {
    const vs = [];
    for (const dir of ['LTR', 'RTL']) {
      const rtl = dir === 'RTL';
      const c = comp('Dir=' + dir, 'HORIZONTAL', { gap: 12, pad: [12, 20], cross: 'CENTER' });
      fixW(c, 628);
      topBorder(c);
      const tile = COMP.tile.defaultVariant.createInstance(); tile.name = 'Tile';
      const texts = box('Texts', 'VERTICAL', { cross: rtl ? 'MAX' : 'MIN' });
      const nm = await T('Adobe Photoshop 2026', 'Body Strong', 'Text/Primary', { name: 'Name', ar: rtl });
      const dt = await T('Program and data · Move to D:', 'Caption', 'Text/Secondary', { name: 'Detail', ar: rtl });
      const badge = setProps(COMP.badge.defaultVariant.createInstance(), { Tone: 'Success', Label: rtl ? 'آمن' : 'Safe' }); badge.name = 'Badge';
      const size = await T('16.4 GB', 'Body Strong', 'Text/Primary', { name: 'Size', align: rtl ? 'LEFT' : 'RIGHT', ar: rtl });
      const btn = setProps(COMP.button.defaultVariant.createInstance(), { Style: 'Standard', Label: rtl ? 'نقل' : 'Move' }); btn.name = 'Button';
      const items = [[tile], [texts, 'FILL'], [badge], [size, rtl ? 104 : 72], [btn]];
      const list = rtl ? items.slice().reverse() : items;
      for (const it of list) add(c, it[0], it[1], it[2]);
      add(texts, nm, 'FILL'); add(texts, dt, 'FILL');
      vs.push(c);
    }
    const set = combine('Recommendation row', vs, 'VERTICAL', 'One suggested move on Home. Size is the space it frees on C:.');
    const kN = set.addComponentProperty('Name', 'TEXT', 'Adobe Photoshop 2026');
    const kD = set.addComponentProperty('Detail', 'TEXT', 'Program and data · Move to D:');
    const kS = set.addComponentProperty('Size', 'TEXT', '16.4 GB');
    for (const v of variantsOf(set)) {
      child(v, 'Name', 'TEXT').componentPropertyReferences = { characters: kN };
      child(v, 'Detail', 'TEXT').componentPropertyReferences = { characters: kD };
      child(v, 'Size', 'TEXT').componentPropertyReferences = { characters: kS };
    }
    COMP.rec = set; place(set);
  }

  // App row (table)
  {
    const c = comp('App row', 'HORIZONTAL', { pad: [0, 16], cross: 'CENTER' });
    fixSize(c, 944, 48);
    topBorder(c);
    const nameCell = box('Name cell', 'HORIZONTAL', { gap: 12, cross: 'CENTER' });
    add(c, nameCell, 304);
    const tile = COMP.tile.defaultVariant.createInstance(); tile.name = 'Tile';
    add(nameCell, tile);
    const texts = box('Texts', 'VERTICAL', {});
    add(nameCell, texts, 'FILL');
    add(texts, await T('Adobe Photoshop 2026', 'Body Strong', 'Text/Primary', { name: 'Name' }), 'FILL');
    add(texts, await T('Adobe Inc.', 'Caption', 'Text/Secondary', { name: 'Publisher' }), 'FILL');
    add(c, await T('Desktop app', 'Body', 'Text/Secondary', { name: 'Type' }), 120);
    add(c, await T('C:', 'Body', 'Text/Primary', { name: 'Location' }), 92);
    add(c, await T('4.1 GB', 'Body', 'Text/Secondary', { name: 'Program', align: 'RIGHT' }), 84);
    add(c, await T('12.3 GB', 'Body', 'Text/Secondary', { name: 'Data', align: 'RIGHT' }), 84);
    add(c, await T('16.4 GB', 'Body Strong', 'Text/Primary', { name: 'Total', align: 'RIGHT' }), 84);
    const status = box('Status cell', 'HORIZONTAL', { pad: [0, 0, 0, 24], cross: 'CENTER' });
    add(c, status, 128);
    const badge = setProps(COMP.badge.defaultVariant.createInstance(), { Tone: 'Success', Label: 'Safe to move' }); badge.name = 'Badge';
    add(status, badge);
    add(c, ic('chevron-right', 16, 'Text/Tertiary'));
    c.description = 'Row of the Apps table. Columns: name, type, location, program size, data size, total, status.';
    const props = ['Name', 'Publisher', 'Type', 'Location', 'Program', 'Data', 'Total'];
    for (const p of props) {
      const t = child(c, p, 'TEXT');
      const k = c.addComponentProperty(p, 'TEXT', t.characters);
      t.componentPropertyReferences = { characters: k };
    }
    COMP.appRow = c; place(c);
  }

  // Location row (app details)
  {
    const c = comp('Location row', 'HORIZONTAL', { gap: 12, pad: [12, 20], cross: 'CENTER' });
    fixW(c, 628);
    topBorder(c);
    const iconTile = box('Icon tile', 'HORIZONTAL', { fill: 'Background/Hover', radius: 6, main: 'CENTER', cross: 'CENTER' });
    const icon = ic('folder', 16, 'Text/Secondary');
    add(iconTile, icon);
    fixSize(iconTile, 32, 32);
    add(c, iconTile);
    const texts = box('Texts', 'VERTICAL', {});
    add(c, texts, 'FILL');
    add(texts, await T('Program files', 'Body Strong', 'Text/Primary', { name: 'Place' }), 'FILL');
    add(texts, await T('C:\\Program Files\\Adobe\\Adobe Photoshop 2026', 'Caption', 'Text/Tertiary', { name: 'Path' }), 'FILL');
    const badge = setProps(COMP.badge.defaultVariant.createInstance(), { Tone: 'Info', Label: 'Confirmed' }); badge.name = 'Badge';
    add(c, badge);
    add(c, await T('4.1 GB', 'Body Strong', 'Text/Primary', { name: 'Size', align: 'RIGHT' }), 64);
    const open = box('Open folder', 'HORIZONTAL', { radius: 4, main: 'CENTER', cross: 'CENTER' });
    add(open, ic('folder-open', 16, 'Text/Secondary'));
    fixSize(open, 32, 32);
    add(c, open);
    c.description = 'One place where an app keeps files. Confirmed comes from rules or the app\u2019s registry entries; Likely comes from name matching.';
    for (const [p, layer] of [['Label', 'Place'], ['Path', 'Path'], ['Size', 'Size']]) {
      const t = child(c, layer, 'TEXT');
      const k = c.addComponentProperty(p, 'TEXT', t.characters);
      t.componentPropertyReferences = { characters: k };
    }
    const kI = c.addComponentProperty('Icon', 'INSTANCE_SWAP', ICONS.folder.id);
    icon.componentPropertyReferences = { mainComponent: kI };
    COMP.locRow = c; place(c);
  }

  // History row
  {
    const c = comp('History row', 'HORIZONTAL', { pad: [0, 16], cross: 'CENTER' });
    fixSize(c, 944, 60);
    topBorder(c);
    add(c, await T('Today, 10:43', 'Body', 'Text/Secondary', { name: 'When' }), 140);
    const what = box('What', 'HORIZONTAL', { gap: 12, cross: 'CENTER' });
    add(c, what, 380);
    const iconTile = box('Icon tile', 'HORIZONTAL', { fill: 'Background/Hover', radius: 6, main: 'CENTER', cross: 'CENTER' });
    const icon = ic('arrow-right', 16, 'Text/Secondary');
    add(iconTile, icon);
    fixSize(iconTile, 32, 32);
    add(what, iconTile);
    const texts = box('Texts', 'VERTICAL', {});
    add(what, texts, 'FILL');
    add(texts, await T('Moved Adobe Photoshop 2026', 'Body Strong', 'Text/Primary', { name: 'Title' }), 'FILL');
    add(texts, await T('C: \u2192 D:\\Apps\\Adobe Photoshop 2026', 'Caption', 'Text/Secondary', { name: 'Detail' }), 'FILL');
    add(c, await T('16.4 GB', 'Body', 'Text/Primary', { name: 'Size' }), 90);
    const result = box('Result cell', 'HORIZONTAL', { cross: 'CENTER' });
    add(c, result, 150);
    const badge = setProps(COMP.badge.defaultVariant.createInstance(), { Tone: 'Success', Label: 'Completed' }); badge.name = 'Badge';
    add(result, badge);
    const action = box('Action cell', 'HORIZONTAL', { main: 'MAX', cross: 'CENTER' });
    add(c, action, 152);
    const btn = setProps(COMP.button.defaultVariant.createInstance(), { Style: 'Standard', Label: 'Bring back', 'Show icon': true, Icon: ICONS.undo.id }); btn.name = 'Button';
    add(action, btn);
    c.description = 'One entry in History. Every move keeps a Bring back action.';
    for (const p of ['When', 'Title', 'Detail', 'Size']) {
      const t = child(c, p, 'TEXT');
      const k = c.addComponentProperty(p, 'TEXT', t.characters);
      t.componentPropertyReferences = { characters: k };
    }
    const kI = c.addComponentProperty('Icon', 'INSTANCE_SWAP', ICONS['arrow-right'].id);
    icon.componentPropertyReferences = { mainComponent: kI };
    COMP.histRow = c; place(c);
  }
}

// ---------------------------------------------------------------- instance factories

function button(style, label, iconName) {
  const b = COMP.button.defaultVariant.createInstance();
  const p = { Style: style, Label: label, 'Show icon': !!iconName };
  if (iconName) p.Icon = ICONS[iconName].id;
  setProps(b, p);
  if (iconName) tint(iconIn(b), style === 'Accent' ? 'Text/On accent' : 'Text/Primary');
  b.name = 'Button/' + label;
  return b;
}

function badge(tone, label) {
  const b = setProps(COMP.badge.defaultVariant.createInstance(), { Tone: tone, Label: label });
  b.name = 'Badge/' + label;
  return b;
}

function tile(initials, color, size) {
  const t = setProps(COMP.tile.defaultVariant.createInstance(), { Size: size || 'Small', Initials: initials });
  t.fills = rawFill(color);
  t.name = 'Tile/' + initials;
  return t;
}

function navItem(label, iconName, selected, rtl) {
  const n = setProps(COMP.nav.defaultVariant.createInstance(), {
    State: selected ? 'Selected' : 'Rest', Dir: rtl ? 'RTL' : 'LTR', Label: label, Icon: ICONS[iconName].id,
  });
  n.name = 'Nav/' + label;
  return n;
}

function modeSwitch(rtl) {
  const m = COMP.mode.defaultVariant.createInstance();
  if (rtl) setProps(m, { Selected: 'Second', First: 'متقدم', Second: 'بسيط' });
  else setProps(m, { Selected: 'First', First: 'Simple', Second: 'Advanced' });
  m.name = 'Mode switch';
  return m;
}

function card(name, o) {
  o = o || {};
  const c = box(name, 'VERTICAL', Object.assign({ fill: 'Background/Card', stroke: 'Stroke/Card', radius: 8 }, o));
  return c;
}

async function applyCardShadow(c) { await c.setEffectStyleIdAsync(ES.card.id); }

async function infoBar(tone, title, message, btn, rtl) {
  const MAP = {
    Caution: ['Status/Caution bg', 'alert', 'Status/Caution'],
    Success: ['Status/Success bg', 'check-circle', 'Status/Success'],
    Info: ['Accent/Subtle', 'info', 'Accent/Default'],
  };
  const m = MAP[tone];
  const bar = box('InfoBar/' + tone, 'HORIZONTAL', { gap: 12, pad: [12, 16], cross: 'CENTER', radius: 6, fill: m[0], stroke: 'Stroke/Card' });
  const icon = ic(m[1], 16, m[2]);
  const texts = box('Texts', 'HORIZONTAL', { gap: 8, cross: 'CENTER', wrap: true, wrapGap: 2, main: rtl ? 'MAX' : 'MIN' });
  const t1 = await T(title, 'Body Strong', 'Text/Primary', { ar: rtl });
  const t2 = await T(message, 'Body', 'Text/Primary', { ar: rtl });
  const items = [[icon], [texts, 'FILL']];
  if (btn) items.push([btn]);
  const list = rtl ? items.slice().reverse() : items;
  for (const it of list) add(bar, it[0], it[1], it[2]);
  if (rtl) { add(texts, t2); add(texts, t1); } else { add(texts, t1); add(texts, t2); }
  return bar;
}

function titleBlock(title, subtitle, rtl) {
  return (async () => {
    const b = box('Title block', 'VERTICAL', { gap: 2, cross: rtl ? 'MAX' : 'MIN' });
    add(b, await T(title, 'Title', 'Text/Primary', { ar: rtl }));
    if (subtitle) add(b, await T(subtitle, 'Body', 'Text/Secondary', { ar: rtl }));
    return b;
  })();
}

// ---------------------------------------------------------------- window shell

async function windowFrame(name, rtl, sel, x, y) {
  const w = box(name, 'VERTICAL', { fill: 'Background/Mica', clip: true, radius: 8 });
  fixSize(w, 1280, 800);
  w.x = x; w.y = y;
  w.strokes = [{ type: 'SOLID', color: hex('#C8C8C8') }];
  w.strokeWeight = 1;
  w.strokeAlign = 'OUTSIDE';
  await w.setEffectStyleIdAsync(ES.window.id);

  const tb = setProps(COMP.titleBar.defaultVariant.createInstance(), { Dir: rtl ? 'RTL' : 'LTR' });
  tb.name = 'Title bar';
  add(w, tb, 'FILL');

  const body = box('Body', 'HORIZONTAL', {});
  add(w, body, 'FILL', 'FILL');

  const nav = box('Navigation', 'VERTICAL', { gap: 4, pad: [4, 8, 12, 8] });
  const content = box('Content', 'VERTICAL', { gap: 20, pad: [24, 36, 28, 36], fill: 'Background/Layer' });
  content.strokes = [paint('Stroke/Card')];
  content.strokeAlign = 'INSIDE';
  content.strokeTopWeight = 1; content.strokeBottomWeight = 0;
  content.strokeLeftWeight = rtl ? 0 : 1; content.strokeRightWeight = rtl ? 1 : 0;
  if (rtl) content.topRightRadius = 8; else content.topLeftRadius = 8;
  if (rtl) { add(body, content, 'FILL', 'FILL'); add(body, nav, 264, 'FILL'); }
  else { add(body, nav, 264, 'FILL'); add(body, content, 'FILL', 'FILL'); }

  const search = setProps(COMP.search.defaultVariant.createInstance(), { Dir: rtl ? 'RTL' : 'LTR', Placeholder: rtl ? 'ابحث عن تطبيق' : 'Find an app' });
  search.name = 'Search';
  add(nav, search, 'FILL');
  const gap = figma.createFrame(); gap.name = 'Gap'; gap.fills = []; gap.resize(1, 8);
  add(nav, gap, 'FILL', 8);

  const NAV = [
    ['home', 'home', 'Home', 'الرئيسية'],
    ['apps', 'apps', 'Apps', 'التطبيقات'],
    ['folders', 'folder', 'User folders', 'مجلدات المستخدم'],
    ['cleanup', 'trash', 'Cleanup', 'التنظيف'],
    ['history', 'history', 'History', 'السجل'],
  ];
  const items = {};
  for (const [key, icon, en, ar] of NAV) {
    const it = navItem(rtl ? ar : en, icon, key === sel, rtl);
    add(nav, it, 'FILL');
    items[key] = it;
  }
  const sp = spacer();
  add(nav, sp, 'FILL', 'FILL');
  const st = navItem(rtl ? 'الإعدادات' : 'Settings', 'settings', false, rtl);
  add(nav, st, 'FILL');
  items.settings = st;

  const lang = button('Subtle', rtl ? 'English' : 'العربية', 'globe');
  lang.name = 'Language switch';
  w.appendChild(lang);
  lang.layoutPositioning = 'ABSOLUTE';
  lang.x = rtl ? 46 * 3 + 8 : 1280 - 46 * 3 - 8 - lang.width;
  lang.y = 8;

  return { frame: w, content: content, items: items, lang: lang };
}

// ---------------------------------------------------------------- screens

const HOME_TEXT = {
  en: {
    title: 'Home', sub: 'Last scan 2 minutes ago \u00b7 214 apps on 2 drives', rescan: 'Rescan',
    infoTitle: 'C: is almost full.', infoMsg: 'Moving 4 items to D: would free 96.5 GB.', review: 'Review moves',
    c: { name: 'Windows (C:)', sub: 'SSD \u00b7 476 GB', free: '18.4 GB free' },
    d: { name: 'Data (D:)', sub: 'HDD \u00b7 1.82 TB', free: '1.21 TB free' },
    cLegend: ['Apps \u00b7 142 GB', 'App data \u00b7 168 GB', 'User folders \u00b7 96 GB', 'Other \u00b7 51.6 GB', 'Free \u00b7 18.4 GB'],
    dLegend: ['Apps \u00b7 214 GB', 'App data \u00b7 98 GB', 'User folders \u00b7 271 GB', 'Other \u00b7 40 GB', 'Free \u00b7 1.21 TB'],
    recTitle: 'Recommended moves', recSub: 'Safe moves that free up to 96.5 GB on C:', seeAll: 'See all',
    recs: [
      ['St', '#1B2838', 'Steam game library', 'Game library \u00b7 Moved with Steam\u2019s own tool', '42.6 GB'],
      ['AS', '#2E7D32', 'Android Studio', 'Program, SDK and caches \u00b7 Move to D:', '27.7 GB'],
      ['Ps', '#0B2A4A', 'Adobe Photoshop 2026', 'Program and data \u00b7 Move to D:', '16.4 GB'],
      ['Sp', '#168D40', 'Spotify', 'Store app \u00b7 Moved with Windows\u2019 own tool', '9.8 GB'],
    ],
    safe: 'Safe', move: 'Move',
    summary: 'Summary', apps: 'apps found on 2 drives', moved: 'items moved to D:',
    health: 'All 3 links work', healthSub: 'Checked at startup today', openHistory: 'Open History',
  },
  ar: {
    title: 'الرئيسية', sub: 'آخر فحص قبل دقيقتين \u00b7 214 تطبيقًا على قرصين', rescan: 'إعادة الفحص',
    infoTitle: 'القرص C: ممتلئ تقريبًا.', infoMsg: 'نقل 4 عناصر إلى القرص D: يوفّر 96.5 جيجابايت.', review: 'مراجعة النقل',
    c: { name: 'Windows (C:)', sub: 'قرص SSD \u00b7 سعة 476 جيجابايت', free: '18.4 جيجابايت متاحة' },
    d: { name: 'البيانات (D:)', sub: 'قرص HDD \u00b7 سعة 1.82 تيرابايت', free: '1.21 تيرابايت متاحة' },
    cLegend: ['التطبيقات \u00b7 142 جيجابايت', 'بيانات التطبيقات \u00b7 168 جيجابايت', 'مجلدات المستخدم \u00b7 96 جيجابايت', 'أخرى \u00b7 51.6 جيجابايت', 'متاح \u00b7 18.4 جيجابايت'],
    dLegend: ['التطبيقات \u00b7 214 جيجابايت', 'بيانات التطبيقات \u00b7 98 جيجابايت', 'مجلدات المستخدم \u00b7 271 جيجابايت', 'أخرى \u00b7 40 جيجابايت', 'متاح \u00b7 1.21 تيرابايت'],
    recTitle: 'عمليات نقل مقترحة', recSub: 'عمليات آمنة توفّر حتى 96.5 جيجابايت على القرص C:', seeAll: 'عرض الكل',
    recs: [
      ['St', '#1B2838', 'مكتبة ألعاب Steam', 'مكتبة ألعاب \u00b7 تُنقل بأداة Steam نفسها', '42.6 جيجابايت'],
      ['AS', '#2E7D32', 'Android Studio', 'البرنامج وحزمة SDK والملفات المؤقتة \u00b7 النقل إلى D:', '27.7 جيجابايت'],
      ['Ps', '#0B2A4A', 'Adobe Photoshop 2026', 'البرنامج والبيانات \u00b7 النقل إلى D:', '16.4 جيجابايت'],
      ['Sp', '#168D40', 'Spotify', 'تطبيق من المتجر \u00b7 يُنقل بأداة Windows', '9.8 جيجابايت'],
    ],
    safe: 'آمن', move: 'نقل',
    summary: 'ملخص', apps: 'تطبيقًا على قرصين', moved: 'عناصر منقولة إلى القرص D:',
    health: 'جميع الروابط الثلاثة تعمل', healthSub: 'تم الفحص اليوم عند بدء التشغيل', openHistory: 'فتح السجل',
  },
};

async function driveCard(rtl, d, legend, segs, total, freeToken) {
  const c = card('Drive ' + d.name, { pad: 20, gap: 12 });
  await applyCardShadow(c);
  const titles = box('Titles', 'VERTICAL', { cross: rtl ? 'MAX' : 'MIN' });
  add(titles, await T(d.name, 'Body Strong', 'Text/Primary', { ar: rtl }));
  add(titles, await T(d.sub, 'Caption', 'Text/Secondary', { ar: rtl }));
  const free = await T(d.free, 'Body Strong', freeToken, { ar: rtl });
  const header = row('Header', [[ic('drive', 20, 'Text/Secondary')], [titles], [spacer(), 'FILL', 1], [free]], { gap: 12, cross: 'CENTER', rtl: rtl });
  add(c, header, 'FILL');

  const bar = box('Usage bar', 'HORIZONTAL', { gap: 2, radius: 6, clip: true, fill: 'Chart/Free', main: rtl ? 'MAX' : 'MIN' });
  add(c, bar, 'FILL', 12);
  const inner = 464 - 40;
  const ordered = rtl ? segs.slice().reverse() : segs;
  for (const s of ordered) {
    const r = figma.createRectangle();
    r.name = s[0];
    r.fills = [paint(s[1])];
    add(bar, r, Math.max(2, Math.round(inner * s[2] / total)), 12);
  }

  // Legend in explicit rows, so reading order is right in both directions
  // (auto-layout wrap always fills rows left to right).
  const lg = box('Legend', 'VERTICAL', { gap: 6, cross: rtl ? 'MAX' : 'MIN' });
  add(c, lg, 'FILL');
  const tokens = ['Chart/Apps', 'Chart/App data', 'Chart/User folders', 'Chart/Other', 'Chart/Free'];
  const groups = rtl ? [[0, 1], [2, 3], [4]] : [[0, 1, 2], [3, 4]];
  for (const g of groups) {
    const items = [];
    for (const i of g) {
      const li = setProps(COMP.legend.defaultVariant.createInstance(), { Dir: rtl ? 'RTL' : 'LTR', Label: legend[i] });
      child(li, 'Dot').fills = [paint(tokens[i])];
      li.name = 'Legend/' + legend[i];
      items.push([li]);
    }
    add(lg, row('Legend row', items, { gap: 16, cross: 'CENTER', rtl: rtl }));
  }
  return c;
}

async function buildHome(rtl, x, y) {
  const L = HOME_TEXT[rtl ? 'ar' : 'en'];
  const w = await windowFrame(rtl ? 'Home \u2014 Arabic (RTL)' : 'Home', rtl, 'home', x, y);
  const c = w.content;

  // Header
  const tb = await titleBlock(L.title, L.sub, rtl);
  const rescan = rtl ? button('Standard', L.rescan) : button('Standard', L.rescan, 'refresh');
  const actions = row('Actions', [[modeSwitch(rtl)], [rescan]], { gap: 8, cross: 'CENTER', rtl: rtl });
  add(c, row('Header', [[tb], [spacer(), 'FILL', 1], [actions]], { cross: 'CENTER', rtl: rtl }), 'FILL');

  // InfoBar
  const review = button('Accent', L.review);
  const ib = await infoBar('Caution', L.infoTitle, L.infoMsg, review, rtl);
  add(c, ib, 'FILL');

  // Drives
  const drives = box('Drives', 'HORIZONTAL', { gap: 16 });
  add(c, drives, 'FILL');
  const cSegs = [['Apps', 'Chart/Apps', 142], ['App data', 'Chart/App data', 168], ['User folders', 'Chart/User folders', 96], ['Other', 'Chart/Other', 51.6]];
  const dSegs = [['Apps', 'Chart/Apps', 214], ['App data', 'Chart/App data', 98], ['User folders', 'Chart/User folders', 271], ['Other', 'Chart/Other', 40]];
  const dc = await driveCard(rtl, L.c, L.cLegend, cSegs, 476, 'Status/Caution');
  const dd = await driveCard(rtl, L.d, L.dLegend, dSegs, 1863, 'Text/Primary');
  if (rtl) { add(drives, dd, 'FILL'); add(drives, dc, 'FILL'); } else { add(drives, dc, 'FILL'); add(drives, dd, 'FILL'); }

  // Bottom: recommendations + summary
  const bottom = box('Bottom', 'HORIZONTAL', { gap: 16 });
  add(c, bottom, 'FILL');

  const recCard = card('Recommended moves', { clip: true });
  await applyCardShadow(recCard);
  const recTitles = box('Titles', 'VERTICAL', { cross: rtl ? 'MAX' : 'MIN' });
  add(recTitles, await T(L.recTitle, 'Body Strong', 'Text/Primary', { ar: rtl }));
  add(recTitles, await T(L.recSub, 'Caption', 'Text/Secondary', { ar: rtl }));
  const seeAll = button('Subtle', L.seeAll);
  const recHeader = row('Header', [[recTitles], [spacer(), 'FILL', 1], [seeAll]], { pad: [16, 20], cross: 'CENTER', rtl: rtl });
  add(recCard, recHeader, 'FILL');
  const recRows = {};
  for (const [ini, col, name, detail, size] of L.recs) {
    const r = setProps(COMP.rec.defaultVariant.createInstance(), { Dir: rtl ? 'RTL' : 'LTR', Name: name, Detail: detail, Size: size });
    const t = child(r, 'Tile', 'INSTANCE');
    setProps(t, { Initials: ini });
    t.fills = rawFill(col);
    setProps(child(r, 'Badge', 'INSTANCE'), { Tone: 'Success', Label: L.safe });
    setProps(child(r, 'Button', 'INSTANCE'), { Label: L.move });
    r.name = 'Recommendation/' + name;
    add(recCard, r, 'FILL');
    recRows[ini] = r;
  }

  const sum = card('Summary', { pad: 20, gap: 16, cross: rtl ? 'MAX' : 'MIN' });
  await applyCardShadow(sum);
  add(sum, await T(L.summary, 'Body Strong', 'Text/Primary', { ar: rtl }));
  const stat = async (value, label) => {
    const s = box('Stat', 'VERTICAL', { cross: rtl ? 'MAX' : 'MIN' });
    add(s, await T(value, 'Title', 'Text/Primary', { ar: rtl }));
    add(s, await T(label, 'Caption', 'Text/Secondary', { ar: rtl }));
    return s;
  };
  add(sum, await stat('214', L.apps));
  add(sum, await stat('3', L.moved));
  const hTexts = box('Texts', 'VERTICAL', { cross: rtl ? 'MAX' : 'MIN' });
  add(hTexts, await T(L.health, 'Body Strong', 'Text/Primary', { ar: rtl }));
  add(hTexts, await T(L.healthSub, 'Caption', 'Text/Secondary', { ar: rtl }));
  const health = row('Health', [[ic('shield', 20, 'Status/Success')], [hTexts]], { gap: 10, cross: 'CENTER', rtl: rtl });
  add(sum, health, 'FILL');
  const link = await T(L.openHistory, 'Body Strong', 'Accent/Default', { ar: rtl, name: 'Link/Open History' });
  add(sum, link);

  if (rtl) { add(bottom, sum, 300, 'FILL'); add(bottom, recCard, 'FILL'); }
  else { add(bottom, recCard, 'FILL'); add(bottom, sum, 300, 'FILL'); }

  return { w: w, review: review, recRows: recRows, link: link };
}

const APPS = [
  ['St', '#1B2838', 'Steam', 'Valve', 'Game launcher', 'C:', '0.9 GB', '41.7 GB', '42.6 GB', 'Success', 'Safe to move'],
  ['Dk', '#1D63ED', 'Docker Desktop', 'Docker Inc.', 'Desktop app', 'C:', '2.6 GB', '38.2 GB', '40.8 GB', 'Caution', 'Caution'],
  ['AS', '#2E7D32', 'Android Studio', 'Google', 'Desktop app', 'C:', '3.2 GB', '24.5 GB', '27.7 GB', 'Success', 'Safe to move'],
  ['Ps', '#0B2A4A', 'Adobe Photoshop 2026', 'Adobe Inc.', 'Desktop app', 'C:', '4.1 GB', '12.3 GB', '16.4 GB', 'Success', 'Safe to move'],
  ['Sp', '#168D40', 'Spotify', 'Spotify AB', 'Store app', 'C:', '0.4 GB', '9.4 GB', '9.8 GB', 'Success', 'Safe to move'],
  ['Ch', '#1A73E8', 'Google Chrome', 'Google', 'Desktop app', 'C:', '0.7 GB', '6.8 GB', '7.5 GB', 'Success', 'Safe to move'],
  ['M3', '#C43E1C', 'Microsoft 365 Apps', 'Microsoft', 'Desktop app', 'C:', '4.6 GB', '1.3 GB', '5.9 GB', 'Critical', 'Not movable'],
  ['Te', '#5B5FC7', 'Microsoft Teams', 'Microsoft', 'Store app', 'C:', '0.4 GB', '3.1 GB', '3.5 GB', 'Success', 'Safe to move'],
  ['VS', '#0065A9', 'Visual Studio Code', 'Microsoft', 'Desktop app', 'D: \u00b7 linked', '0.4 GB', '2.2 GB', '2.6 GB', 'Info', 'Moved'],
  ['Zm', '#0B5CFF', 'Zoom Workplace', 'Zoom', 'Desktop app', 'D: \u00b7 linked', '0.5 GB', '1.1 GB', '1.6 GB', 'Info', 'Moved'],
];

function headerCell(text, w, align, padLeft) {
  return (async () => {
    const t = await T(text, 'Caption Strong', 'Text/Secondary', { align: align || 'LEFT' });
    if (!padLeft) return [t, w];
    const b = box('Header ' + text, 'HORIZONTAL', { pad: [0, 0, 0, padLeft] });
    add(b, t);
    return [b, w];
  })();
}

async function buildApps(x, y) {
  const w = await windowFrame('Apps', false, 'apps', x, y);
  const c = w.content;
  const tb = await titleBlock('Apps', '214 apps \u00b7 310 GB on C: \u00b7 312 GB on D:', false);
  const actions = row('Actions', [[modeSwitch(false)], [button('Standard', 'Export list', 'download')]], { gap: 8, cross: 'CENTER' });
  add(c, row('Header', [[tb], [spacer(), 'FILL', 1], [actions]], { cross: 'CENTER' }), 'FILL');

  const search = setProps(COMP.search.defaultVariant.createInstance(), { Dir: 'LTR', Placeholder: 'Search apps' });
  const combo = (label) => setProps(COMP.combo.createInstance(), { Label: label });
  const showing = await T('Showing 10 of 214, largest first', 'Caption', 'Text/Secondary');
  add(c, row('Toolbar', [[search, 280], [combo('All drives')], [combo('All types')], [combo('All statuses')], [spacer(), 'FILL', 1], [showing]], { gap: 8, cross: 'CENTER' }), 'FILL');

  const table = card('Apps table', { clip: true });
  await applyCardShadow(table);
  add(c, table, 'FILL');
  const head = box('Column headers', 'HORIZONTAL', { pad: [0, 16], cross: 'CENTER', fill: 'Background/Layer' });
  add(table, head, 'FILL', 36);
  const cols = [
    await headerCell('Name', 304), await headerCell('Type', 120), await headerCell('Location', 92),
    await headerCell('Program', 84, 'RIGHT'), await headerCell('Data', 84, 'RIGHT'), await headerCell('Total', 84, 'RIGHT'),
    await headerCell('Status', 128, 'LEFT', 24),
  ];
  for (const [n, cw] of cols) add(head, n, cw);
  const rows = {};
  for (const a of APPS) {
    const r = setProps(COMP.appRow.createInstance(), { Name: a[2], Publisher: a[3], Type: a[4], Location: a[5], Program: a[6], Data: a[7], Total: a[8] });
    const t = child(r, 'Tile', 'INSTANCE');
    setProps(t, { Initials: a[0] });
    t.fills = rawFill(a[1]);
    setProps(child(r, 'Badge', 'INSTANCE'), { Tone: a[9], Label: a[10] });
    r.name = 'App/' + a[2];
    add(table, r, 'FILL');
    rows[a[0]] = r;
  }
  rows.Ps.fills = [paint('Background/Hover')];
  return { w: w, psRow: rows.Ps };
}

async function buildDetails(x, y) {
  const w = await windowFrame('App details \u2014 Adobe Photoshop 2026', false, 'apps', x, y);
  const c = w.content;

  const crumbApps = await T('Apps', 'Title', 'Text/Secondary', { name: 'Breadcrumb/Apps' });
  const crumbName = await T('Adobe Photoshop 2026', 'Title', 'Text/Primary');
  add(c, row('Breadcrumb', [[crumbApps], [ic('chevron-right', 20, 'Text/Secondary')], [crumbName]], { gap: 8, cross: 'CENTER' }), 'FILL');

  // Hero card
  const hero = card('Summary card', { pad: 20, gap: 16 });
  await applyCardShadow(hero);
  add(c, hero, 'FILL');
  const info = box('Info', 'VERTICAL', { gap: 4 });
  add(info, await T('Adobe Photoshop 2026', 'Subtitle'));
  add(info, await T('Adobe Inc. \u00b7 Version 27.2 \u00b7 Desktop app \u00b7 Installed 3 Mar 2026', 'Body', 'Text/Secondary'));
  const badges = row('Badges', [[badge('Success', 'Safe to move')], [badge('Neutral', 'Community rules: verified')]], { gap: 8, cross: 'CENTER' });
  const badgeWrap = box('Badge spacing', 'VERTICAL', { pad: [6, 0, 0, 0] });
  add(badgeWrap, badges);
  add(info, badgeWrap);
  const total = box('Total', 'VERTICAL', { cross: 'MAX' });
  add(total, await T('Total on C:', 'Caption', 'Text/Secondary'));
  add(total, await T('16.4 GB', 'Title'));
  add(hero, row('Top', [[tile('Ps', '#0B2A4A', 'Large')], [info, 'FILL'], [total]], { gap: 16, cross: 'CENTER' }), 'FILL');
  const sep = figma.createRectangle(); sep.name = 'Divider'; sep.fills = [paint('Background/Control alt')];
  add(hero, sep, 'FILL', 1);
  const moveBtn = button('Accent', 'Move to D:', 'arrow-right');
  const target = await T('Target: D:\\Apps\\Adobe Photoshop 2026', 'Caption', 'Text/Secondary');
  add(hero, row('Actions', [[moveBtn], [button('Standard', 'Open install folder', 'folder-open')], [button('Standard', 'Choose another drive', 'drive')], [spacer(), 'FILL', 1], [target]], { gap: 8, cross: 'CENTER' }), 'FILL');

  // Two columns
  const cols = box('Columns', 'HORIZONTAL', { gap: 16 });
  add(c, cols, 'FILL');
  const loc = card('Where it\u2019s stored', { clip: true });
  await applyCardShadow(loc);
  add(cols, loc, 'FILL');
  const lt = box('Titles', 'VERTICAL', {});
  add(lt, await T('Where it\u2019s stored', 'Body Strong'));
  add(lt, await T('5 locations \u00b7 16.4 GB \u00b7 3 confirmed, 2 likely', 'Caption', 'Text/Secondary'));
  add(loc, row('Header', [[lt], [spacer(), 'FILL', 1], [button('Subtle', 'Copy all paths')]], { pad: [16, 20], cross: 'CENTER' }), 'FILL');
  const LOCS = [
    ['apps', 'Program files', 'C:\\Program Files\\Adobe\\Adobe Photoshop 2026', 'Info', 'Confirmed', '4.1 GB'],
    ['folder', 'Settings and presets', '%APPDATA%\\Adobe\\Adobe Photoshop 2026', 'Info', 'Confirmed', '1.2 GB'],
    ['folder', 'Local data', '%LOCALAPPDATA%\\Adobe\\Photoshop', 'Info', 'Confirmed', '2.8 GB'],
    ['database', 'Scratch and cache files', '%LOCALAPPDATA%\\Temp\\Photoshop Temp', 'Caution', 'Likely', '7.9 GB'],
    ['layers', 'Shared Adobe components', 'C:\\Program Files\\Common Files\\Adobe', 'Caution', 'Likely', '0.4 GB'],
  ];
  for (const l of LOCS) {
    const r = setProps(COMP.locRow.createInstance(), { Icon: ICONS[l[0]].id, Label: l[1], Path: l[2], Size: l[5] });
    tint(iconIn(child(r, 'Icon tile')), 'Text/Secondary');
    setProps(child(r, 'Badge', 'INSTANCE'), { Tone: l[3], Label: l[4] });
    r.name = 'Location/' + l[1];
    add(loc, r, 'FILL');
  }

  const checks = card('Before you move', { pad: 20, gap: 4 });
  await applyCardShadow(checks);
  add(cols, checks, 300, 'FILL');
  add(checks, await T('Before you move', 'Body Strong'));
  add(checks, await T('All 4 checks passed', 'Caption', 'Status/Success'));
  const gap = figma.createFrame(); gap.name = 'Gap'; gap.fills = []; gap.resize(1, 8);
  add(checks, gap, 'FILL', 8);
  const CHECKS = [
    ['Enough space on D:', '1.21 TB free, 16.4 GB needed'],
    ['D: is an internal NTFS drive', 'Permissions and links supported'],
    ['Photoshop is not running', 'No files are in use'],
    ['No drivers or services', 'Safe to link from C:'],
  ];
  for (const [t1, t2] of CHECKS) {
    const ci = setProps(COMP.check.defaultVariant.createInstance(), { State: 'Done', Title: t1, Detail: t2 });
    add(checks, ci, 'FILL');
  }
  const note = box('Note', 'HORIZONTAL', { gap: 8, pad: [12, 0, 0, 0] });
  add(checks, note, 'FILL');
  add(note, ic('info', 16, 'Text/Secondary'));
  add(note, await T('Files are copied and verified before anything on C: is deleted. You can bring the app back from History at any time.', 'Caption', 'Text/Secondary'), 'FILL');

  return { w: w, crumbApps: crumbApps, moveBtn: moveBtn };
}

async function buildWizard(x, y) {
  const w = await windowFrame('Move wizard \u2014 copying', false, 'apps', x, y);
  const c = w.content;
  const tb = await titleBlock('Moving Adobe Photoshop 2026', 'From C: to D:\\Apps\\Adobe Photoshop 2026', false);
  const pause = button('Standard', 'Pause', 'pause');
  const cancel = button('Standard', 'Cancel');
  add(c, row('Header', [[tb], [spacer(), 'FILL', 1], [row('Actions', [[pause], [cancel]], { gap: 8, cross: 'CENTER' })]], { cross: 'CENTER' }), 'FILL');

  // Stepper
  const stepper = card('Stepper', { pad: [16, 24], gap: 12 });
  stepper.layoutMode = 'HORIZONTAL';
  stepper.counterAxisAlignItems = 'CENTER';
  await applyCardShadow(stepper);
  add(c, stepper, 'FILL');
  const STEPS = [['Done', '1', 'Choose target'], ['Done', '2', 'Check'], ['Current', '3', 'Copy and verify'], ['Upcoming', '4', 'Link and test'], ['Upcoming', '5', 'Done']];
  STEPS.forEach((s, i) => {
    const st = setProps(COMP.step.defaultVariant.createInstance(), { State: s[0], Number: s[1], Label: s[2] });
    st.name = 'Step ' + s[1];
    add(stepper, st);
    if (i < STEPS.length - 1) {
      const line = figma.createRectangle();
      line.name = 'Connector';
      line.fills = [paint(i < 2 ? 'Accent/Default' : 'Background/Control alt')];
      line.cornerRadius = 1;
      add(stepper, line, 'FILL', 2);
    }
  });

  const cols = box('Columns', 'HORIZONTAL', { gap: 16 });
  add(c, cols, 'FILL');
  const left = box('Left', 'VERTICAL', { gap: 16 });
  add(cols, left, 'FILL');

  const prog = card('Progress', { pad: 24, gap: 12 });
  await applyCardShadow(prog);
  add(left, prog, 'FILL');
  add(prog, row('Top', [[await T('Copying and verifying files', 'Body Strong')], [spacer(), 'FILL', 1], [await T('62%', 'Subtitle', 'Accent/Default')]], { cross: 'CENTER' }), 'FILL');
  const track = box('Progress bar', 'HORIZONTAL', { radius: 2, fill: 'Background/Control alt', clip: true });
  add(prog, track, 'FILL', 4);
  const fillBar = figma.createRectangle();
  fillBar.name = 'Value';
  fillBar.fills = [paint('Accent/Default')];
  fillBar.cornerRadius = 2;
  add(track, fillBar, Math.round(520 * 0.62), 4);
  add(prog, await T('10.2 GB of 16.4 GB \u00b7 182 MB/s \u00b7 About 35 seconds left', 'Body', 'Text/Secondary'), 'FILL');
  add(prog, await T('Now copying: %LOCALAPPDATA%\\Adobe\\Photoshop\\Presets\\Brushes\\Default.abr', 'Caption', 'Text/Tertiary'), 'FILL');
  const sep = figma.createRectangle(); sep.name = 'Divider'; sep.fills = [paint('Background/Control alt')];
  add(prog, sep, 'FILL', 1);
  const mini = async (label, value, token) => {
    const b = box(label, 'VERTICAL', {});
    add(b, await T(label, 'Caption', 'Text/Secondary'));
    add(b, await T(value, 'Body Strong', token || 'Text/Primary'));
    return b;
  };
  add(prog, row('Stats', [[await mini('Files copied', '48,213 of 77,920'), 'FILL'], [await mini('Verified', '47,960'), 'FILL'], [await mini('Errors', '0', 'Status/Success'), 'FILL']], { gap: 16 }), 'FILL');

  const note = await infoBar('Info', 'Nothing on C: has changed yet.', 'Cancel at any time and your files stay where they are.', null, false);
  add(left, note, 'FILL');

  const steps = card('Steps', { pad: 20, gap: 4 });
  await applyCardShadow(steps);
  add(cols, steps, 360, 'FILL');
  add(steps, await T('Steps', 'Body Strong'));
  add(steps, await T('Each step is saved, so a crash can resume or roll back.', 'Caption', 'Text/Secondary'), 'FILL');
  const g = figma.createFrame(); g.name = 'Gap'; g.fills = []; g.resize(1, 8);
  add(steps, g, 'FILL', 8);
  const SL = [
    ['Done', 'Checks passed', 'Space, NTFS, open files, compatibility'],
    ['Done', 'Restore point created', 'Windows restore point at 10:41'],
    ['Running', 'Copy and verify', 'Sizes and hashes must match'],
    ['Pending', 'Swap in a link', 'Original renamed, junction created'],
    ['Pending', 'Test the link', 'Rolls back automatically if it fails'],
  ];
  for (const s of SL) add(steps, setProps(COMP.check.defaultVariant.createInstance(), { State: s[0], Title: s[1], Detail: s[2] }), 'FILL');

  return { w: w, cancel: cancel };
}

async function buildHistory(x, y) {
  const w = await windowFrame('History', false, 'history', x, y);
  const c = w.content;
  const tb = await titleBlock('History', 'Every move can be undone. This record stays on your PC.', false);
  add(c, row('Header', [[tb], [spacer(), 'FILL', 1], [button('Standard', 'Export log', 'download')]], { cross: 'CENTER' }), 'FILL');

  add(c, await infoBar('Success', 'Health check passed.', 'All 4 links work. Checked today at 10:43.', button('Standard', 'Run again'), false), 'FILL');

  const table = card('History table', { clip: true });
  await applyCardShadow(table);
  add(c, table, 'FILL');
  const tabs = box('Tabs', 'HORIZONTAL', { gap: 24, pad: [12, 16, 0, 16] });
  add(table, tabs, 'FILL');
  for (const [label, on] of [['All', true], ['Moves', false], ['Cleanups', false], ['Problems', false]]) {
    const tab = box('Tab/' + label, 'VERTICAL', { gap: 6, pad: [0, 0, on ? 0 : 9, 0] });
    add(tab, await T(label, on ? 'Body Strong' : 'Body', on ? 'Text/Primary' : 'Text/Secondary'));
    if (on) {
      const u = figma.createRectangle();
      u.name = 'Underline';
      u.fills = [paint('Accent/Default')];
      u.cornerRadius = 1.5;
      add(tab, u, 'FILL', 3);
    }
    add(tabs, tab);
  }
  const head = box('Column headers', 'HORIZONTAL', { pad: [0, 16], cross: 'CENTER', fill: 'Background/Layer' });
  add(table, head, 'FILL', 36);
  for (const [n, cw] of [await headerCell('When', 140), await headerCell('What happened', 380), await headerCell('Size', 90), await headerCell('Result', 150)]) add(head, n, cw);

  const H = [
    ['arrow-right', 'Today, 10:43', 'Moved Adobe Photoshop 2026', 'C: \u2192 D:\\Apps\\Adobe Photoshop 2026', '16.4 GB', 'Success', 'Completed', 'Bring back', 'undo'],
    ['folder', 'Yesterday, 18:05', 'Moved the Downloads folder', 'C:\\Users\\\u2026\\Downloads \u2192 D:\\Downloads', '21.3 GB', 'Success', 'Completed', 'Bring back', 'undo'],
    ['arrow-right', '18 Dec, 21:12', 'Moved Visual Studio Code', 'Program and data \u2192 D:\\Apps\\Visual Studio Code', '2.6 GB', 'Success', 'Completed', 'Bring back', 'undo'],
    ['alert', '18 Dec, 20:57', 'Move of Docker Desktop stopped', 'Docker Desktop was running. Nothing changed.', '\u2014', 'Caution', 'Stopped', 'Try again', 'refresh'],
    ['arrow-right', '15 Dec, 09:30', 'Moved Zoom Workplace', 'Program and data \u2192 D:\\Apps\\Zoom', '1.6 GB', 'Success', 'Completed', 'Bring back', 'undo'],
    ['undo', '11 Dec, 16:20', 'Brought back Discord', 'D:\\Apps\\Discord \u2192 C:', '1.1 GB', 'Neutral', 'Undone', 'View log', null],
    ['trash', '10 Dec, 13:02', 'Cleaned browser caches', 'Chrome and Edge caches, sent to the Recycle Bin', '3.4 GB', 'Success', 'Completed', 'View log', null],
  ];
  let first = null;
  for (const h of H) {
    const r = setProps(COMP.histRow.createInstance(), { Icon: ICONS[h[0]].id, When: h[1], Title: h[2], Detail: h[3], Size: h[4] });
    tint(iconIn(child(r, 'Icon tile')), h[5] === 'Caution' ? 'Status/Caution' : 'Text/Secondary');
    setProps(child(r, 'Badge', 'INSTANCE'), { Tone: h[5], Label: h[6] });
    const b = child(r, 'Button', 'INSTANCE');
    const bp = { Label: h[7], 'Show icon': !!h[8] };
    if (h[8]) bp.Icon = ICONS[h[8]].id;
    setProps(b, bp);
    if (h[8]) tint(iconIn(b), 'Text/Primary');
    r.name = 'History/' + h[2];
    add(table, r, 'FILL');
    if (!first) first = r;
  }
  first.fills = [paint('Accent/Subtle')];
  return { w: w };
}

// ---------------------------------------------------------------- canvas labels

// Canvas labels are plain text (not frames) so they don't add frame-name tags above the screens.
async function label(text, sub, x, y) {
  const t1 = await T(text, 'Subtitle');
  t1.x = x; t1.y = y;
  const out = [t1];
  if (sub) {
    const t2 = await T(sub, 'Body', 'Text/Secondary');
    t2.x = x; t2.y = y + 30;
    out.push(t2);
  }
  return out;
}

// ---------------------------------------------------------------- prototype

function go(from, to, trigger) {
  return from.setReactionsAsync([{
    trigger: trigger || { type: 'ON_CLICK' },
    actions: [{
      type: 'NODE', destinationId: to.id, navigation: 'NAVIGATE',
      transition: { type: 'DISSOLVE', easing: { type: 'EASE_OUT' }, duration: 0.2 },
    }],
  }]);
}

// ---------------------------------------------------------------- main

async function main() {
  stage('pages');
  let screensPage = figma.root.children.find((p) => p.name === 'Screens');
  let compPage = figma.root.children.find((p) => p.name === 'Components');
  if (!screensPage) {
    screensPage = figma.root.children.find((p) => p !== compPage) || figma.createPage();
    screensPage.name = 'Screens';
  }
  if (!compPage) { compPage = figma.createPage(); compPage.name = 'Components'; }
  await screensPage.loadAsync();
  for (const n of screensPage.children.slice()) n.remove();
  await compPage.loadAsync();
  for (const n of compPage.children.slice()) n.remove();

  stage('clean styles');
  for (const s of await figma.getLocalTextStylesAsync()) if (s.name.indexOf('Type/') === 0) s.remove();
  for (const s of await figma.getLocalEffectStylesAsync()) if (s.name.indexOf('Elevation/') === 0) s.remove();
  for (const col of await figma.variables.getLocalVariableCollectionsAsync()) if (col.name === 'Color tokens') col.remove();

  stage('fonts'); await setupFonts();
  stage('variables'); setupVariables();
  stage('text styles'); setupTextStyles();
  stage('effect styles'); setupEffects();

  await figma.setCurrentPageAsync(compPage);
  stage('icons'); buildIcons();
  stage('components'); await buildComponents();

  await figma.setCurrentPageAsync(screensPage);
  stage('canvas header');
  const h1 = await T('Files Save \u2014 UI design', 'Title Large');
  h1.x = 0; h1.y = 0;
  const h2 = await T('Windows 11 desktop app \u00b7 Fluent, light theme \u00b7 English and Arabic (RTL) \u00b7 Draft 0.1 \u00b7 21 Dec 2026', 'Body Large', 'Text/Secondary');
  h2.x = 0; h2.y = 60;
  const h3 = await T('Prototype: select the Home frame and press Present. Click the navigation, the recommendation for Photoshop, its row in Apps, Move to D:, and the language switch.', 'Body', 'Text/Secondary');
  h3.x = 0; h3.y = 92;

  const X = [0, 1440, 2880];
  const Y1 = 260, Y2 = 1260;

  stage('screen: home');
  await label('01  Home', 'Drive space, safe recommendations and a summary', X[0], Y1 - 100);
  const home = await buildHome(false, X[0], Y1);
  stage('screen: apps');
  await label('02  Apps', 'Every installed app with its size, location and status', X[1], Y1 - 100);
  const apps = await buildApps(X[1], Y1);
  stage('screen: details');
  await label('03  App details', 'Where an app keeps its files, and the checks before a move', X[2], Y1 - 100);
  const det = await buildDetails(X[2], Y1);
  stage('screen: wizard');
  await label('04  Move wizard', 'Copy and verify in progress; nothing on C: has changed yet', X[0], Y2 - 100);
  const wiz = await buildWizard(X[0], Y2);
  stage('screen: history');
  await label('05  History', 'Every operation with its result and a Bring back action', X[1], Y2 - 100);
  const hist = await buildHistory(X[1], Y2);
  stage('screen: home arabic');
  await label('06  Home in Arabic (RTL)', 'The same screen mirrored right to left', X[2], Y2 - 100);
  const homeAr = await buildHome(true, X[2], Y2);

  stage('prototype');
  const EN = [home.w, apps.w, det.w, wiz.w, hist.w];
  for (const s of EN) {
    if (s !== home.w) await go(s.items.home, home.w.frame);
    if (s !== apps.w) await go(s.items.apps, apps.w.frame);
    if (s !== hist.w) await go(s.items.history, hist.w.frame);
    await go(s.lang, homeAr.w.frame);
  }
  await go(homeAr.w.lang, home.w.frame);
  await go(home.review, apps.w.frame);
  await go(home.recRows.Ps, det.w.frame);
  await go(home.link, hist.w.frame);
  await go(apps.psRow, det.w.frame);
  await go(det.crumbApps, apps.w.frame);
  await go(det.moveBtn, wiz.w.frame);
  await go(wiz.cancel, det.w.frame);
  await go(wiz.w.frame, hist.w.frame, { type: 'AFTER_TIMEOUT', timeout: 4 });

  screensPage.flowStartingPoints = [
    { nodeId: home.w.frame.id, name: 'Main flow (English)' },
    { nodeId: homeAr.w.frame.id, name: 'Arabic (RTL)' },
  ];

  figma.viewport.scrollAndZoomIntoView(screensPage.children);
  return { font: F.regular.family + ' / ' + AR.regular.family };
}

async function showError(e) {
  try {
    await figma.loadFontAsync({ family: 'Inter', style: 'Regular' });
    const t = figma.createText();
    t.fontName = { family: 'Inter', style: 'Regular' };
    t.fontSize = 24;
    t.characters = 'Design builder error at stage "' + STATE.stage + '":\n' + (e && e.message ? e.message : String(e)) + '\n' + (e && e.stack ? e.stack : '');
    t.fills = [{ type: 'SOLID', color: { r: 0.8, g: 0.1, b: 0.1 } }];
    t.x = 0; t.y = -400;
    figma.viewport.scrollAndZoomIntoView([t]);
  } catch (_) { /* ignore */ }
}

main().then((r) => {
  figma.closePlugin('Done: 6 screens, components and prototype built (fonts: ' + r.font + ').');
}).catch(async (e) => {
  await showError(e);
  figma.closePlugin('Error at ' + STATE.stage + ': ' + (e && e.message ? e.message : e));
});
