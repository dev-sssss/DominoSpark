import * as THREE from './three.module.js';
import { RoundedBoxGeometry } from './jsm/geometries/RoundedBoxGeometry.js';
import { RoomEnvironment } from './jsm/environments/RoomEnvironment.js';
import { EffectComposer } from './jsm/postprocessing/EffectComposer.js';
import { RenderPass } from './jsm/postprocessing/RenderPass.js';
import { UnrealBloomPass } from './jsm/postprocessing/UnrealBloomPass.js';
import { OutputPass } from './jsm/postprocessing/OutputPass.js';

const P = new URLSearchParams(location.search);
const THEME = P.get('theme') || 'juicy';
const MODE = P.get('mode') || 'board';
const ITEM = P.get('item') || 'spring';
const W = +(P.get('w') || 1080), H = +(P.get('h') || 1500);

const TH = {
  juicy: { tileA: 0x7fc4b8, tileB: 0x56a497, slab: 0x2f6a63, frame: 0xdc8467, frameTop: 0xe6977a, pit: 0x173b3a,
    dom: 0xf7efdc, domRough: 0.35, pip: 0xc9a24a, line: 0xc9a24a, gold: 0xe2b04a, accent: 0x46d6ff, coral: 0xff6b5e,
    rail: 0xf1e2c4, glowY: 0x5ff3ff, bloom: [0.12, 0.3, 0.97], expo: 0.95, flat: 0xf1cba6, bg: 0xf4d3b4, bg2: [ '#f8dcc0', '#ebbf98' ] },
  neon: { tileA: 0x1d1845, tileB: 0x17133a, slab: 0x0c0a24, frame: 0x221a52, frameTop: 0x2a1f60, pit: 0x05030f,
    dom: 0x14102e, domRough: 0.25, pip: 0xff3bd8, line: 0x29f0ff, gold: 0xffc94a, accent: 0x29f0ff, coral: 0xff3b8d,
    rail: 0x1a1540, glowY: 0x29f0ff, grid: 0x29f0ff, rim: 0xff2bd6, neonCols: [0x29f0ff, 0xff3bd8, 0xffe14a],
    bloom: [0.55, 0.35, 0.72], expo: 1.0, flat: 0x15102f, bg: 0x140f33, bg2: [ '#231a5a', '#0b0920' ] },
  glass: { tileA: 0xeee6ff, tileB: 0xd7efee, slab: 0x9aa2cf, frame: 0xd7dbe8, frameTop: 0xeef0f7, pit: 0x3a3f66,
    dom: 0xf2f4ff, domRough: 0.18, pip: 0x2c3157, line: 0x8a94c4, gold: 0xc9cfe4, accent: 0x7fd8ff, coral: 0xb89cff,
    rail: 0xe8ecfa, glowY: 0x9fdcff, bloom: [0.15, 0.3, 0.95], expo: 0.92, flat: 0xdfdcf4, bg: 0xdcd8f2, bg2: [ '#e7defb', '#cfeeea' ] },
}[THEME];
const NEON = THEME === 'neon', GLASS = THEME === 'glass';

// ---------- renderer / scene ----------
const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true, preserveDrawingBuffer: true });
renderer.setPixelRatio(1);
renderer.setSize(W, H);
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
renderer.toneMapping = THREE.NeutralToneMapping;
renderer.toneMappingExposure = TH.expo;
renderer.setClearColor(TH.bg, 1);
document.body.appendChild(renderer.domElement);
const scene = new THREE.Scene();
{ const c = document.createElement('canvas'); c.width = 4; c.height = 256; const x = c.getContext('2d'); const gr = x.createLinearGradient(0, 0, 0, 256); gr.addColorStop(0, TH.bg2[0]); gr.addColorStop(1, TH.bg2[1]); x.fillStyle = gr; x.fillRect(0, 0, 4, 256); const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; scene.background = t; }
const pmrem = new THREE.PMREMGenerator(renderer);
scene.environment = pmrem.fromScene(new RoomEnvironment(), 0.04).texture;
scene.environmentIntensity = NEON ? 0.3 : 0.55;

const hemi = new THREE.HemisphereLight(0xffffff, NEON ? 0x221144 : 0xd9b89a, NEON ? 0.3 : 0.45);
scene.add(hemi);
const sun = new THREE.DirectionalLight(0xfff4e6, NEON ? 0.5 : 1.7);
sun.position.set(-4, 12, 6);
sun.castShadow = true;
sun.shadow.mapSize.set(2048, 2048);
sun.shadow.camera.left = -9; sun.shadow.camera.right = 9; sun.shadow.camera.top = 10; sun.shadow.camera.bottom = -10;
sun.shadow.bias = -0.0004; sun.shadow.radius = 4;
scene.add(sun);

// ---------- materials ----------
const std = (c, o = {}) => new THREE.MeshStandardMaterial({ color: c, roughness: 0.5, metalness: 0, ...o });
const phys = (c, o = {}) => new THREE.MeshPhysicalMaterial({ color: c, roughness: 0.3, ...o });
const emis = (c, k = 2) => new THREE.MeshStandardMaterial({ color: c, emissive: c, emissiveIntensity: k, roughness: 0.4 });
const gold = std(GLASS ? 0xdfe3f2 : 0xe0ad45, { metalness: 1, roughness: GLASS ? 0.12 : 0.28 });
const chrome = std(0xe8ecf6, { metalness: 1, roughness: 0.1 });
const glassMat = phys(0xffffff, { transmission: 1, thickness: 0.3, roughness: 0.08, ior: 1.45, transparent: true });
const tileMat = (a) => GLASS
  ? phys(a ? TH.tileA : TH.tileB, { transmission: 0.35, thickness: 0.4, roughness: 0.3, clearcoat: 1, clearcoatRoughness: 0.15, iridescence: 0.8, iridescenceIOR: 1.5 })
  : std(a ? TH.tileA : TH.tileB, { roughness: NEON ? 0.35 : 0.6, metalness: NEON ? 0.2 : 0 });
const TILE_A = tileMat(true), TILE_B = tileMat(false);
const domMat = GLASS
  ? phys(TH.dom, { transmission: 0.35, thickness: 0.2, roughness: 0.2, iridescence: 1, iridescenceIOR: 1.6, clearcoat: 1 })
  : std(TH.dom, { roughness: TH.domRough, metalness: NEON ? 0.3 : 0 });
const pipMat = NEON ? null : (GLASS ? std(TH.pip, { roughness: 0.3 }) : std(TH.pip, { metalness: 1, roughness: 0.3 }));

function mesh(g, m, cast = true, recv = true) { const o = new THREE.Mesh(g, m); o.castShadow = cast; o.receiveShadow = recv; return o; }
const rbox = (w, h, d, r, s = 3) => new RoundedBoxGeometry(w, h, d, s, r);

// ---------- board constants ----------
const COLS = 7, ROWS = 12, T = 0.24; // tile top height
const cx = (c) => c - (COLS - 1) / 2, cz = (r) => r - (ROWS - 1) / 2;

// ---------- domino ----------
const DW = 0.5, DH = 0.8, DT = 0.12;
const PIPS = { 0: [], 1: [[0, 0]], 2: [[-1, 1], [1, -1]], 3: [[-1, 1], [0, 0], [1, -1]], 4: [[-1, 1], [1, 1], [-1, -1], [1, -1]],
  5: [[-1, 1], [1, 1], [0, 0], [-1, -1], [1, -1]], 6: [[-1, 1], [1, 1], [-1, 0], [1, 0], [-1, -1], [1, -1]] };
const domGeo = rbox(DW, DH, DT, 0.04, 4);
const pipGeo = new THREE.CylinderGeometry(0.03, 0.03, 0.02, 16).rotateX(Math.PI / 2);
const lineGeo = new THREE.BoxGeometry(DW * 0.72, 0.016, 0.012);
const HALF = DH / 4;
let domSeed = 7;
const rnd = () => (domSeed = (domSeed * 16807) % 2147483647) / 2147483647;
function domino(col) {
  const g = new THREE.Group();
  const body = mesh(domGeo, domMat); g.add(body);
  const nc = NEON ? (col ?? TH.neonCols[0]) : null;
  const pm = NEON ? emis(nc, 1.6) : pipMat;
  const lm = NEON ? emis(nc, 1.4) : (GLASS ? std(TH.line) : pipMat);
  const a = Math.floor(rnd() * 6) + 1, b = Math.floor(rnd() * 6) + 1;
  for (const side of [1, -1]) {
    const z = side * (DT / 2 + 0.002);
    const ln = mesh(lineGeo, lm, false); ln.position.set(0, 0, z); g.add(ln);
    [[a, HALF], [b, -HALF]].forEach(([n, yc]) => PIPS[n].forEach(([px, py]) => {
      const p = mesh(pipGeo, pm, false); p.position.set(px * 0.12, yc + py * 0.095, z); g.add(p);
    }));
    if (NEON) { // neon outline on each face
      const em = emis(nc, 1.6), t = 0.02;
      [[DW - 0.06, t, 0, DH / 2 - 0.04], [DW - 0.06, t, 0, -DH / 2 + 0.04], [t, DH - 0.06, DW / 2 - 0.04, 0], [t, DH - 0.06, -DW / 2 + 0.04, 0]]
        .forEach(([w, h, x, y]) => { const e = mesh(new THREE.BoxGeometry(w, h, 0.01), em, false); e.position.set(x, y, z * 1.02); g.add(e); });
    }
  }
  g.position.y = DH / 2;
  const wrap = new THREE.Group(); wrap.add(g); return wrap;
}
// dir: 'NS' faces toward camera (travel along z), 'EW' travel along x
function straightDominoes(dir, col, n = 3) {
  const g = new THREE.Group();
  for (let i = 0; i < n; i++) {
    const d = domino(col); const off = (i - (n - 1) / 2) * 0.31;
    if (dir === 'NS') d.position.z = off; else { d.position.x = off; d.rotation.y = Math.PI / 2; }
    g.add(d);
  }
  return g;
}
// corner: from edge a to edge b, among 'N','S','E','W'
const EDGE = { N: [0, -0.5], S: [0, 0.5], E: [0.5, 0], W: [-0.5, 0] };
function cornerCenter(a, b) { return [EDGE[a][0] + EDGE[b][0], EDGE[a][1] + EDGE[b][1]]; }
function arcPoints(a, b, rad, n) {
  const [ox, oz] = cornerCenter(a, b);
  const pa = EDGE[a], pb = EDGE[b];
  let a0 = Math.atan2(pa[1] - oz, pa[0] - ox), a1 = Math.atan2(pb[1] - oz, pb[0] - ox);
  let d = a1 - a0; while (d > Math.PI) d -= 2 * Math.PI; while (d < -Math.PI) d += 2 * Math.PI;
  const out = [];
  for (let i = 0; i < n; i++) { const t = (i + 0.5) / n, ang = a0 + d * t; out.push([ox + rad * Math.cos(ang), oz + rad * Math.sin(ang), ang]); }
  return { out, ox, oz, a0, d };
}
function cornerDominoes(a, b, col) {
  const g = new THREE.Group();
  arcPoints(a, b, 0.5, 2).out.forEach(([x, z, ang]) => {
    const d = domino(col); d.position.set(x, 0, z); d.rotation.y = -ang; g.add(d);
  });
  return g;
}

// ---------- tiles / board ----------
const tileGeo = rbox(0.93, 0.26, 0.93, 0.09, 4);
function tile(c, r) { const m = mesh(tileGeo, (c + r) % 2 === 0 ? TILE_A : TILE_B); m.position.set(cx(c), T - 0.13, cz(r)); return m; }

function boardBase(chasm) {
  const g = new THREE.Group();
  const fw = COLS + 0.55, fd = ROWS + 0.55;
  const fmat = NEON ? std(TH.frame, { roughness: 0.4, metalness: 0.3 }) : (GLASS ? chrome : std(TH.frame, { roughness: 0.55 }));
  const base = mesh(rbox(fw, 0.3, fd, 0.12, 4), fmat); base.position.y = -0.62; g.add(base);
  const bw = 0.32, bh = 0.62, by = -0.2;
  [[fw, fd / 2 - bw / 2 + 0.02, 'x'], [fw, -(fd / 2 - bw / 2 + 0.02), 'x'], [fd, fw / 2 - bw / 2 + 0.02, 'z'], [fd, -(fw / 2 - bw / 2 + 0.02), 'z']].forEach(([len, off, ax]) => {
    const b = mesh(ax === 'x' ? rbox(len, bh, bw, 0.13, 4) : rbox(bw, bh, len, 0.13, 4), fmat);
    if (ax === 'x') b.position.set(0, by, off); else b.position.set(off, by, 0); g.add(b);
  });
  if (NEON) { // glowing rim
    const rim = mesh(rbox(fw + 0.04, 0.05, fd + 0.04, 0.02, 2), emis(TH.rim, 1.3), false);
    rim.position.y = 0.12; g.add(rim);
  }
  // inner floor (with pits)
  for (let r = 0; r < ROWS; r++) for (let c = 0; c < COLS; c++) {
    const key = c + ',' + r;
    if (chasm.has(key)) {
      const pit = mesh(new THREE.BoxGeometry(1, 0.02, 1), NEON ? emis(0x5a0a6a, 0.1) : std(TH.pit, { roughness: 1 }), false);
      pit.position.set(cx(c), -0.42, cz(r)); g.add(pit);
      continue;
    }
    const s = mesh(new THREE.BoxGeometry(1, 0.5, 1), std(TH.slab, { roughness: 0.9 }));
    s.position.set(cx(c), -0.25 + 0.02, cz(r)); g.add(s);
    g.add(tile(c, r));
  }
  if (NEON) { // grid lines
    const gm = emis(TH.grid, 0.9);
    for (let c = 0; c <= COLS; c++) { const b = mesh(new THREE.BoxGeometry(0.018, 0.02, ROWS), gm, false); b.position.set(c - COLS / 2, T - 0.005, 0); g.add(b); }
    for (let r = 0; r <= ROWS; r++) { const b = mesh(new THREE.BoxGeometry(COLS, 0.02, 0.018), gm, false); b.position.set(0, T - 0.005, r - ROWS / 2); g.add(b); }
  }
  return g;
}

// ---------- pieces ----------
function pedestal(color, ringCol) {
  const g = new THREE.Group();
  const base = mesh(rbox(0.8, 0.16, 0.8, 0.06), GLASS ? chrome : std(color, { roughness: 0.45 })); base.position.y = 0.08; g.add(base);
  const top = mesh(new THREE.CylinderGeometry(0.27, 0.3, 0.06, 40), GLASS ? phys(0xffffff, { roughness: 0.2, metalness: 0.6 }) : std(0xffffff, { roughness: 0.3 }));
  top.position.y = 0.19; g.add(top);
  const ring = mesh(new THREE.TorusGeometry(0.26, 0.025, 12, 48).rotateX(Math.PI / 2), emis(ringCol, 2.5), false); ring.position.y = 0.23; g.add(ring);
  return g;
}
function crystal(col) {
  const g = new THREE.Group();
  const geo = new THREE.CylinderGeometry(0.0, 0.16, 0.22, 6).translate(0, 0.11, 0);
  const geo2 = new THREE.CylinderGeometry(0.16, 0.16, 0.34, 6).translate(0, -0.17, 0);
  const geo3 = new THREE.CylinderGeometry(0.16, 0.06, 0.1, 6).translate(0, -0.39, 0);
  const m = phys(col, { roughness: 0.05, transmission: GLASS ? 0.6 : 0.3, thickness: 0.4, emissive: col, emissiveIntensity: NEON ? 1.6 : 0.55, flatShading: true, clearcoat: 1 });
  [geo, geo2, geo3].forEach((x) => g.add(mesh(x, m)));
  g.position.y = 0.8; g.scale.setScalar(1.35);
  const l = new THREE.PointLight(col, NEON ? 4 : 1.6, 2.2); l.position.y = 0.7; g.add(l);
  return g;
}
function gem(col) {
  const pts = [[0, -0.28], [0.27, 0.02], [0.22, 0.1], [0.12, 0.14], [0, 0.14]].map(([x, y]) => new THREE.Vector2(x, y));
  const m = phys(col, { roughness: 0.05, emissive: col, emissiveIntensity: NEON ? 1.2 : 0.35, flatShading: true, clearcoat: 1, transmission: 0.25, thickness: 0.4 });
  const g = mesh(new THREE.LatheGeometry(pts, 8), m); g.position.y = 0.7; g.scale.setScalar(1.35);
  const grp = new THREE.Group(); grp.add(g);
  const l = new THREE.PointLight(col, NEON ? 3 : 1.6, 2); l.position.y = 0.6; grp.add(l);
  return grp;
}
function start() { const g = pedestal(GLASS ? 0xdfe6ff : 0x8fa4d8, TH.accent); g.add(crystal(TH.accent)); return g; }
function goal() { const g = pedestal(GLASS ? 0xf1e6ff : 0xf2826f, TH.coral); g.add(gem(TH.coral)); return g; }

function stone() {
  const geo = new THREE.IcosahedronGeometry(0.34, 4);
  const p = geo.attributes.position; let s = 3;
  for (let i = 0; i < p.count; i++) { s = (s * 16807) % 2147483647; const k = 0.92 + (s / 2147483647) * 0.12; p.setXYZ(i, p.getX(i) * k * 1.1, p.getY(i) * k * 0.85, p.getZ(i) * k * 1.1); }
  geo.computeVertexNormals();
  const m = mesh(geo, std(NEON ? 0x3a3560 : (GLASS ? 0x9aa0bf : 0xa9a196), { roughness: 0.9 }));
  m.position.y = 0.3; const g = new THREE.Group(); g.add(m); return g;
}
function cracked() {
  const g = new THREE.Group();
  const b = mesh(rbox(0.8, 0.55, 0.8, 0.08), std(NEON ? 0x3a3560 : (GLASS ? 0x9aa0bf : 0x9a948c), { roughness: 0.9 })); b.position.y = 0.275; g.add(b);
  const cm = emis(NEON ? 0xff3b8d : 0xff7a2e, 2.4);
  const segs = [[-0.3, 0.1, 0.0, -0.05], [0.0, -0.05, 0.12, 0.15], [0.12, 0.15, 0.32, 0.05], [0.0, -0.05, -0.1, -0.3]];
  segs.forEach(([x1, z1, x2, z2]) => {
    const len = Math.hypot(x2 - x1, z2 - z1); const s = mesh(new THREE.BoxGeometry(len, 0.02, 0.035), cm, false);
    s.position.set((x1 + x2) / 2, 0.555, (z1 + z2) / 2); s.rotation.y = -Math.atan2(z2 - z1, x2 - x1); g.add(s);
  });
  [[-0.2, 0.35, 0.1, 0.05], [0.1, 0.05, 0.05, -0.25]].forEach(([y1, x1, y2, x2]) => {
    const len = Math.hypot(x2 - x1, y2 - y1); const s = mesh(new THREE.BoxGeometry(0.035, len, 0.02), cm, false);
    s.position.set((x1 + x2) / 2, 0.275 + (y1 + y2) / 2, 0.405); s.rotation.z = Math.atan2(x2 - x1, y2 - y1); g.add(s);
  });
  return g;
}
function slot() {
  const g = new THREE.Group(); const m = emis(NEON ? TH.accent : (GLASS ? 0x8f7bff : 0xffd36a), 1.6);
  const L = 0.36;
  for (const s of [-1, 1]) for (const k of [-1, 1]) {
    const a = mesh(new THREE.BoxGeometry(0.12, 0.02, 0.035), m, false); a.position.set(k * (L - 0.06), 0.012, s * L); g.add(a);
    const b = mesh(new THREE.BoxGeometry(0.035, 0.02, 0.12), m, false); b.position.set(s * L, 0.012, k * (L - 0.06)); g.add(b);
  }
  g.add(mesh(new THREE.BoxGeometry(0.24, 0.02, 0.05), m, false)); g.add(mesh(new THREE.BoxGeometry(0.05, 0.02, 0.24), m, false));
  g.children.slice(-2).forEach((x) => (x.position.y = 0.012));
  return g;
}
function pad(col) { const p = mesh(rbox(0.86, 0.06, 0.86, 0.025), col); p.position.y = 0.03; return p; }
const padMat = () => NEON ? std(0x241c58, { roughness: 0.3, metalness: 0.4 }) : (GLASS ? chrome : std(0xf4e6c8, { roughness: 0.45 }));

function cornerJoin(a, b, col) {
  const g = new THREE.Group();
  const { ox, oz, a0, d } = arcPoints(a, b, 0.5, 2);
  const sh = new THREE.Shape(); const ri = 0.27, ro = 0.73, n = 24;
  for (let i = 0; i <= n; i++) { const t = a0 + d * i / n; const x = ox + ro * Math.cos(t), z = oz + ro * Math.sin(t); i === 0 ? sh.moveTo(x, -z) : sh.lineTo(x, -z); }
  for (let i = n; i >= 0; i--) { const t = a0 + d * i / n; sh.lineTo(ox + ri * Math.cos(t), -(oz + ri * Math.sin(t))); }
  const plate = mesh(new THREE.ExtrudeGeometry(sh, { depth: 0.06, bevelEnabled: true, bevelThickness: 0.015, bevelSize: 0.015, bevelSegments: 2 }).rotateX(-Math.PI / 2),
    NEON ? std(0x241c58, { metalness: 0.4, roughness: 0.3 }) : (GLASS ? phys(0xffffff, { transmission: 0.6, roughness: 0.15, thickness: 0.2 }) : std(TH.rail, { roughness: 0.4 })));
  g.add(plate);
  for (const rr of [0.3, 0.7]) {
    const pts = []; for (let i = 0; i <= n; i++) { const t = a0 + d * i / n; pts.push(new THREE.Vector3(ox + rr * Math.cos(t), 0.12, oz + rr * Math.sin(t))); }
    const tube = mesh(new THREE.TubeGeometry(new THREE.CatmullRomCurve3(pts), 24, 0.022, 8), NEON ? emis(TH.accent, 1.8) : gold); g.add(tube);
  }
  // glowing chevrons (centre line)
  const cm = emis(TH.glowY, 1.6);
  [0.2, 0.5, 0.8].forEach((t) => {
    const ang = a0 + d * t, x = ox + 0.5 * Math.cos(ang), z = oz + 0.5 * Math.sin(ang);
    const ch = new THREE.Group(); [-1, 1].forEach((s) => { const b = mesh(new THREE.BoxGeometry(0.1, 0.012, 0.025), cm, false); b.position.x = s * 0.035; b.rotation.y = s * 0.7; ch.add(b); });
    ch.position.set(x, 0.085, z); ch.rotation.y = -ang + (d > 0 ? 0 : Math.PI); g.add(ch);
  });
  const doms = cornerDominoes(a, b, col); doms.position.y = 0.08; g.add(doms);
  return g;
}
function bridge(dir, col) { // deck flush with tile tops, rails both sides
  const g = new THREE.Group();
  const deckMat = TILE_A;
  for (let i = 0; i < 5; i++) {
    const p = mesh(rbox(0.9, 0.12, 0.17, 0.03), deckMat); p.position.set(0, -0.06, -0.38 + i * 0.19); g.add(p);
  }
  const beam = mesh(new THREE.BoxGeometry(0.06, 0.1, 1.12), NEON ? std(0x18123d) : gold);
  [-0.4, 0.4].forEach((x) => { const b = beam.clone(); b.position.set(x, -0.15, 0); g.add(b); });
  const railMat = NEON ? emis(TH.accent, 1.6) : gold;
  [-0.46, 0.46].forEach((x) => {
    [-0.45, -0.15, 0.15, 0.45].forEach((z) => {
      const post = mesh(new THREE.CylinderGeometry(0.03, 0.03, 0.3, 12), railMat); post.position.set(x, 0.15, z); g.add(post);
      const cap = mesh(new THREE.SphereGeometry(0.045, 16, 12), railMat); cap.position.set(x, 0.31, z); g.add(cap);
    });
    const top = mesh(new THREE.CylinderGeometry(0.025, 0.025, 0.95, 12).rotateX(Math.PI / 2), railMat); top.position.set(x, 0.27, 0); g.add(top);
    const mid = mesh(new THREE.CylinderGeometry(0.015, 0.015, 0.95, 10).rotateX(Math.PI / 2), railMat); mid.position.set(x, 0.14, 0); g.add(mid);
  });
  const d = straightDominoes('NS', col); g.add(d);
  if (dir === 'EW') g.rotation.y = Math.PI / 2;
  return g;
}
function helix(r, h, turns, tube, mat) {
  const pts = []; const n = turns * 32;
  for (let i = 0; i <= n; i++) { const t = i / n; pts.push(new THREE.Vector3(r * Math.cos(t * turns * 2 * Math.PI), t * h, r * Math.sin(t * turns * 2 * Math.PI))); }
  return mesh(new THREE.TubeGeometry(new THREE.CatmullRomCurve3(pts), n, tube, 8), mat);
}
function spring(dir = 'N') {
  const g = new THREE.Group();
  const base = mesh(new THREE.CylinderGeometry(0.3, 0.33, 0.06, 40), NEON ? std(0x241c58, { metalness: 0.5 }) : gold); base.position.y = 0.03; g.add(base);
  const coil = helix(0.26, 1.05, 6, 0.04, NEON ? emis(TH.gold, 0.9) : gold); coil.position.y = 0.05; g.add(coil);
  const plate = mesh(new THREE.CylinderGeometry(0.29, 0.29, 0.05, 40), NEON ? emis(TH.accent, 1.2) : (GLASS ? chrome : gold));
  plate.position.y = 1.12; plate.rotation.x = -0.28; plate.scale.set(0.85,1,0.85); g.add(plate);
  const arrow = mesh(new THREE.ConeGeometry(0.08, 0.16, 3).rotateX(-Math.PI / 2), emis(0xffffff, 1)); arrow.position.set(0, 1.17, -0.08); arrow.rotation.x = -0.28; g.add(arrow);
  g.rotation.y = { N: 0, E: -Math.PI / 2, S: Math.PI, W: Math.PI / 2 }[dir];
  return g;
}
function bomb() {
  const g = new THREE.Group();
  const b = mesh(new THREE.SphereGeometry(0.3, 40, 30), std(0x1d1f2b, { roughness: 0.25, metalness: 0.3 })); b.position.y = 0.32; g.add(b);
  const cap = mesh(new THREE.CylinderGeometry(0.09, 0.1, 0.08, 20), gold); cap.position.set(0.12, 0.6, 0); cap.rotation.z = -0.4; g.add(cap);
  const fuse = mesh(new THREE.TubeGeometry(new THREE.CatmullRomCurve3([new THREE.Vector3(0.15, 0.62, 0), new THREE.Vector3(0.25, 0.75, 0), new THREE.Vector3(0.34, 0.78, 0.05)]), 12, 0.02, 6), std(0xc9b08a));
  g.add(fuse);
  const sp = mesh(new THREE.IcosahedronGeometry(0.05, 0), emis(0xffc34a, 4), false); sp.position.set(0.36, 0.8, 0.06); g.add(sp);
  for (let i = 0; i < 6; i++) { const r = mesh(new THREE.BoxGeometry(0.012, 0.12, 0.012), emis(0xffd76a, 3), false); r.position.copy(sp.position); r.rotation.z = i * Math.PI / 3; r.rotation.x = 0.3; g.add(r); }
  const l = new THREE.PointLight(0xffb347, 2, 1.5); l.position.copy(sp.position); g.add(l);
  return g;
}
function yShape(arms) {
  const s = new THREE.Shape(); const w = 0.085;
  // build union-ish by drawing a polygon fan of arms around hub
  const pts = [];
  const angs = arms; // angles in radians (0 = +x)
  const hub = 0.1;
  for (let i = 0; i < angs.length; i++) {
    const a = angs[i];
    const dx = Math.cos(a), dz = Math.sin(a), px = -dz, pz = dx;
    pts.push([hub * dx - w * px, hub * dz - w * pz]);
    pts.push([0.44 * dx - w * px, 0.44 * dz - w * pz]);
    pts.push([0.44 * dx + w * px, 0.44 * dz + w * pz]);
    pts.push([hub * dx + w * px, hub * dz + w * pz]);
  }
  pts.sort((p, q) => Math.atan2(p[1], p[0]) - Math.atan2(q[1], q[0]));
  pts.forEach(([x, z], i) => (i ? s.lineTo(x, -z) : s.moveTo(x, -z)));
  return new THREE.ExtrudeGeometry(s, { depth: 0.1, bevelEnabled: true, bevelThickness: 0.02, bevelSize: 0.02, bevelSegments: 3 }).rotateX(-Math.PI / 2);
}
function splitter(n = 2, col) { // incoming from S (towards camera), exits W/E (or W/N/E)
  const g = new THREE.Group();
  g.add(pad(padMat()));
  const arms = n === 2 ? [Math.PI / 2, Math.PI + 0.55, -0.55] : [Math.PI / 2, Math.PI, -Math.PI / 2, 0];
  const y = mesh(yShape(arms), phys(TH.glowY, { emissive: TH.glowY, emissiveIntensity: NEON ? 1.8 : 0.9, roughness: 0.15, transmission: GLASS ? 0.5 : 0.2, thickness: 0.2 }));
  y.position.y = 0.06; g.add(y);
  const exits = n === 2 ? [[-0.3, -0.22, 0.9], [0.3, -0.22, -0.9]] : [[-0.32, 0.0, Math.PI / 2], [0, -0.32, 0], [0.32, 0.0, Math.PI / 2]];
  exits.forEach(([x, z, ry]) => { const d = domino(col); d.scale.setScalar(0.85); d.position.set(x, 0.06, z); d.rotation.y = ry; g.add(d); });
  return g;
}
function capacitor() {
  const g = new THREE.Group();
  const base = mesh(new THREE.CylinderGeometry(0.34, 0.37, 0.12, 48), NEON ? std(0x241c58, { metalness: 0.5 }) : gold); base.position.y = 0.06; g.add(base);
  const coil = helix(0.13, 0.36, 9, 0.022, std(0xd8813f, { metalness: 1, roughness: 0.3 })); coil.position.y = 0.13; g.add(coil);
  const core = mesh(new THREE.CylinderGeometry(0.06, 0.06, 0.4, 16), emis(TH.accent, 1.6)); core.position.y = 0.32; g.add(core);
  const dome = mesh(new THREE.SphereGeometry(0.27, 40, 24, 0, Math.PI * 2, 0, Math.PI / 2), glassMat); dome.position.y = 0.36; g.add(dome);
  const tubeG = mesh(new THREE.CylinderGeometry(0.27, 0.27, 0.24, 40, 1, true), glassMat); tubeG.position.y = 0.24; g.add(tubeG);
  const ring = mesh(new THREE.TorusGeometry(0.4, 0.025, 10, 64, Math.PI * 1.5).rotateX(Math.PI / 2), emis(TH.accent, 2.2), false); ring.position.y = 0.1; g.add(ring);
  const l = new THREE.PointLight(TH.accent, 1.5, 1.4); l.position.y = 0.35; g.add(l);
  return g;
}
function swirlTex() {
  const c = document.createElement('canvas'); c.width = c.height = 256; const x = c.getContext('2d');
  const gr = x.createRadialGradient(128, 128, 5, 128, 128, 128); gr.addColorStop(0, '#ffffff'); gr.addColorStop(0.25, '#d48bff'); gr.addColorStop(0.7, '#6a1fd1'); gr.addColorStop(1, '#2a0a5e');
  x.fillStyle = gr; x.fillRect(0, 0, 256, 256);
  x.strokeStyle = 'rgba(255,255,255,0.75)'; x.lineWidth = 6;
  for (let k = 0; k < 4; k++) { x.beginPath(); for (let t = 0; t < 1; t += 0.01) { const a = k * Math.PI / 2 + t * 5, r = 15 + t * 110; const px = 128 + r * Math.cos(a), py = 128 + r * Math.sin(a); t ? x.lineTo(px, py) : x.moveTo(px, py); } x.stroke(); }
  const t = new THREE.CanvasTexture(c); t.colorSpace = THREE.SRGBColorSpace; return t;
}
function portal() {
  const g = new THREE.Group();
  const base = mesh(new THREE.CylinderGeometry(0.4, 0.42, 0.06, 48), NEON ? std(0x241c58, { metalness: 0.5 }) : (GLASS ? chrome : std(0x5b3a8a, { roughness: 0.4 }))); base.position.y = 0.03; g.add(base);
  const tx = swirlTex();
  const disc = mesh(new THREE.CircleGeometry(0.33, 48).rotateX(-Math.PI / 2), new THREE.MeshStandardMaterial({ map: tx, emissive: 0xffffff, emissiveMap: tx, emissiveIntensity: NEON ? 1.6 : 0.9 }), false);
  disc.position.y = 0.065; disc.rotation.y = 0.4; g.add(disc);
  const rim = mesh(new THREE.TorusGeometry(0.35, 0.045, 16, 64).rotateX(Math.PI / 2), phys(0xa46bff, { metalness: 0.6, roughness: 0.2, emissive: 0x8b3bff, emissiveIntensity: NEON ? 1.5 : 0.5 })); rim.position.y = 0.09; g.add(rim);
  const l = new THREE.PointLight(0xa45cff, 2, 1.5); l.position.y = 0.3; g.add(l);
  return g;
}
function bolt(mat) {
  const s = new THREE.Shape(); [[0.02, 0.2], [-0.07, 0.0], [0.0, 0.0], [-0.04, -0.2], [0.08, 0.03], [0.01, 0.03], [0.06, 0.2]].forEach(([x, y], i) => i ? s.lineTo(x, y) : s.moveTo(x, y));
  return mesh(new THREE.ExtrudeGeometry(s, { depth: 0.03, bevelEnabled: false }), mat, false);
}
function overdrive(col) {
  const g = new THREE.Group();
  const plate = mesh(rbox(0.6, 0.06, 0.96, 0.025), NEON ? std(0x241c58, { metalness: 0.4 }) : (GLASS ? chrome : std(0x3b3f5c, { roughness: 0.4 }))); plate.position.y = 0.03; g.add(plate);
  [-0.31, 0.31].forEach((x) => {
    const r = mesh(rbox(0.07, 0.14, 0.98, 0.03), gold); r.position.set(x, 0.07, 0); g.add(r);
    const b = bolt(emis(0xffd23a, 2.4)); b.position.set(x + Math.sign(x) * 0.036, 0.13, 0); b.rotation.y = Math.sign(x) * Math.PI / 2; b.scale.setScalar(0.9); g.add(b);
  });
  const cm = emis(0xff9a2e, 2.2);
  [-0.3, 0.0, 0.3].forEach((z) => { [-1, 1].forEach((s) => { const c = mesh(new THREE.BoxGeometry(0.14, 0.012, 0.03), cm, false); c.position.set(s * 0.05, 0.065, z - 0.14); c.rotation.y = s * 0.7; g.add(c); }); });
  const d = straightDominoes('NS', col); d.position.y = 0.06; g.add(d);
  return g;
}
function pulse() {
  const g = new THREE.Group();
  g.add(pad(padMat()));
  const red = std(0xe2433b, { roughness: 0.35 }), tip = chrome;
  const u = mesh(new THREE.TorusGeometry(0.2, 0.075, 16, 40, Math.PI).rotateZ(Math.PI), red); u.position.y = 0.48; g.add(u);
  [-0.2, 0.2].forEach((x) => { const l = mesh(new THREE.CylinderGeometry(0.075, 0.075, 0.2, 20), red); l.position.set(x, 0.38, 0); g.add(l);
    const t = mesh(new THREE.CylinderGeometry(0.076, 0.076, 0.12, 20), tip); t.position.set(x, 0.22, 0); g.add(t); });
  const wm = emis(TH.accent, 2);
  [-1, 1].forEach((s) => [0.16, 0.26].forEach((rr, i) => {
    const a = mesh(new THREE.TorusGeometry(rr, 0.014, 8, 30, Math.PI * 0.7), wm, false);
    a.rotation.y = s > 0 ? 0 : Math.PI; a.rotation.z = -Math.PI * 0.35; a.position.set(s * (0.3 + i * 0.02), 0.32, 0); a.rotation.x = 0; g.add(a);
  }));
  return g;
}
function gearShape(R, r, teeth) {
  const s = new THREE.Shape(); const n = teeth * 4;
  for (let i = 0; i <= n; i++) { const a = i / n * Math.PI * 2; const rad = (i % 4 === 0 || i % 4 === 1) ? R : r; const x = rad * Math.cos(a), y = rad * Math.sin(a); i ? s.lineTo(x, y) : s.moveTo(x, y); }
  return s;
}
function turntable(col) {
  const g = new THREE.Group();
  const gear = mesh(new THREE.ExtrudeGeometry(gearShape(0.43, 0.37, 14), { depth: 0.1, bevelEnabled: true, bevelThickness: 0.015, bevelSize: 0.015 }).rotateX(-Math.PI / 2), NEON ? std(0x6b5a2a, { metalness: 1, roughness: 0.3 }) : gold);
  g.add(gear);
  const top = mesh(new THREE.CylinderGeometry(0.3, 0.3, 0.04, 48), NEON ? emis(0x0e3a52, 1) : (GLASS ? phys(0xbfe9ff, { transmission: 0.5, roughness: 0.1 }) : std(0x3ec6d8, { roughness: 0.3 }))); top.position.y = 0.14; g.add(top);
  const am = emis(NEON ? TH.accent : 0xffffff, 1.6);
  const arc = mesh(new THREE.TorusGeometry(0.22, 0.022, 8, 40, Math.PI * 1.3).rotateX(Math.PI / 2), am, false); arc.position.y = 0.17; g.add(arc);
  const head = mesh(new THREE.ConeGeometry(0.06, 0.12, 12).rotateZ(-Math.PI / 2), am, false); head.position.set(0.22 * Math.cos(Math.PI * 1.3), 0.17, -0.22 * Math.sin(Math.PI * 1.3)); head.rotation.y = Math.PI * 1.3 + Math.PI / 2; g.add(head);
  const d = domino(col); d.scale.setScalar(0.85); d.position.y = 0.16; g.add(d);
  return g;
}
function overpass(col) {
  const g = new THREE.Group();
  const p = mesh(rbox(0.9, 0.06, 0.9, 0.025), padMat()); p.position.y = 0.03; g.add(p);
  const ch = mesh(new THREE.BoxGeometry(0.34, 0.03, 0.92), std(NEON ? 0x0c0a24 : 0x2c4a52, { roughness: 0.9 }), false); ch.position.y = 0.06; g.add(ch);
  const d1 = straightDominoes('NS', col, 2); d1.scale.setScalar(0.6); d1.position.set(0, 0.06, 0); d1.children.forEach((c) => (c.position.z *= 2.4)); g.add(d1);
  const sh = new THREE.Shape(); sh.moveTo(-0.46, 0); sh.quadraticCurveTo(0, 0.95, 0.46, 0); sh.lineTo(0.4, 0); sh.quadraticCurveTo(0, 0.78, -0.4, 0); sh.lineTo(-0.46, 0);
  const archM = GLASS ? glassMat : phys(NEON ? 0x7a5cff : 0xbfe9ff, { transmission: 0.7, roughness: 0.1, thickness: 0.2, transparent: true });
  [-0.2, 0.2].forEach((z) => { const a = mesh(new THREE.ExtrudeGeometry(sh, { depth: 0.05, bevelEnabled: false }), archM); a.position.set(0, 0.06, z - 0.025); g.add(a);
    const rail = mesh(new THREE.TubeGeometry(new THREE.QuadraticBezierCurve3(new THREE.Vector3(-0.46, 0.06, z), new THREE.Vector3(0, 1.01, z), new THREE.Vector3(0.46, 0.06, z)), 20, 0.02, 8), NEON ? emis(TH.gold, 1.4) : gold); g.add(rail); });
  const deck = mesh(new THREE.BoxGeometry(0.2, 0.03, 0.44), archM); deck.position.set(0, 0.5, 0); g.add(deck);
  const d2 = straightDominoes('EW', col, 2); d2.scale.setScalar(0.55); d2.position.set(0, 0.52, 0); d2.children.forEach((c) => (c.position.x *= 0.5)); g.add(d2);
  return g;
}

// ---------- tether / launch arc ----------
function dots(curve, n, col, r = 0.03) {
  const g = new THREE.Group(); const m = emis(col, 2.2);
  for (let i = 1; i < n; i++) { const s = mesh(new THREE.SphereGeometry(r, 10, 8), m, false); s.position.copy(curve.getPoint(i / n)); g.add(s); }
  return g;
}

// ---------- composition ----------
function at(obj, c, r, y = T) { obj.position.x += cx(c); obj.position.z += cz(r); obj.position.y += y; scene.add(obj); return obj; }

function buildBoard() {
  const chasm = new Set(['4,5', '5,5', '4,4']);
  scene.add(boardBase(chasm));
  const cols = NEON ? TH.neonCols : [undefined, undefined, undefined];
  const [C0, C1, C2] = cols;
  at(start(), 0, 10);
  [1, 2, 3].forEach((c) => at(straightDominoes('EW', C0), c, 10));
  at(cornerJoin('W', 'N', C0), 4, 10);
  at(straightDominoes('NS', C0), 4, 9);
  at(splitter(2, C0), 4, 8);
  // west branch
  [3, 2].forEach((c) => at(straightDominoes('EW', C1), c, 8));
  at(cornerJoin('E', 'N', C1), 1, 8);
  [7, 6].forEach((r) => at(straightDominoes('NS', C1), 1, r));
  at(spring('N'), 1, 5);
  at(stone(), 1, 4); at(stone(), 1, 3);
  const arc = new THREE.QuadraticBezierCurve3(new THREE.Vector3(cx(1), T + 1.25, cz(5) - 0.1), new THREE.Vector3(cx(1), T + 2.4, cz(3.5)), new THREE.Vector3(cx(1), T + 0.15, cz(2)));
  scene.add(dots(arc, 14, NEON ? TH.accent : 0xffffff, 0.035));
  at(straightDominoes('NS', C1), 1, 2);
  at(cornerJoin('S', 'E', C1), 1, 1);
  at(straightDominoes('EW', C1), 2, 1);
  at(goal(), 3, 1);
  // east branch
  at(cornerJoin('W', 'N', C2), 5, 8);
  [7, 6].forEach((r) => at(straightDominoes('NS', C2), 5, r));
  at(bridge('NS', C2), 5, 5);
  at(straightDominoes('NS', C2), 5, 4);
  at(straightDominoes('NS', C2), 5, 3);
  at(straightDominoes('NS', C2), 5, 2);
  at(goal(), 5, 1);
  // scenery
  at(cracked(), 3, 5);
  at(stone(), 6, 11);
}

function buildItem() {
  const it = ITEM; const C = NEON ? TH.neonCols[0] : undefined;
  const one = (c) => { const g = new THREE.Group(); g.add(mesh(rbox(1.05, 0.5, 1.05, 0.08), std(TH.slab, { roughness: 0.9 }))); g.children[0].position.y = -0.27;
    const t = mesh(tileGeo, c ? TILE_A : TILE_B); t.position.y = T - 0.13; g.add(t); scene.add(g); };
  if (it === 'chasm' || it === 'bridgeplaced') {
    // 3x1 strip, middle is chasm
    for (const dz of [-1, 1]) { const s = mesh(new THREE.BoxGeometry(1, 0.5, 1), std(TH.slab, { roughness: 0.9 })); s.position.set(0, -0.23, dz); scene.add(s); const t = mesh(tileGeo, dz < 0 ? TILE_A : TILE_B); t.position.set(0, T - 0.13, dz); scene.add(t); }
    const pit = mesh(new THREE.BoxGeometry(1, 0.02, 1), NEON ? emis(0x5a0a6a, 0.1) : std(TH.pit, { roughness: 1 }), false); pit.position.y = -0.42; scene.add(pit);
    [-0.51, 0.51].forEach((x) => { const w = mesh(new THREE.BoxGeometry(0.02, 0.5, 1), std(TH.slab, { roughness: 0.9 })); w.position.set(x, -0.2, 0); scene.add(w); });
    if (it === 'bridgeplaced') { at(bridge('NS', C), 0, 5.5, T).position.set(0, T, 0); [-1, 1].forEach((dz) => { const d = straightDominoes('NS', C); d.position.set(0, T, dz); scene.add(d); }); }
    return 1.9;
  }
  one(true);
  const make = { start, goal, stone, cracked, slot, bomb, capacitor, portal, pulse,
    spring: () => spring('N'), corner: () => cornerJoin('S', 'E', C), splitter: () => splitter(2, C), trifork: () => splitter(3, C),
    overdrive: () => overdrive(C), turntable: () => turntable(C), overpass: () => overpass(C), bridge: () => bridge('NS', C),
    straight: () => straightDominoes('NS', C), dominoEW: () => straightDominoes('EW', C) }[it];
  const o = make(); o.position.y = T; scene.add(o);
  return 1;
}

// ---------- camera / render ----------
let cam;
if (MODE === 'board') {
  scene.background = new THREE.Color(TH.flat);
  buildBoard();
  cam = new THREE.PerspectiveCamera(30, W / H, 0.1, 100);
  cam.position.set(0, 18.5, 16.8); cam.lookAt(0, 0, 0.55);
  if (!NEON && !GLASS) { const sc = new THREE.Mesh(new THREE.PlaneGeometry(60, 60).rotateX(-Math.PI / 2), new THREE.ShadowMaterial({ opacity: 0.22 })); sc.position.y = -0.48; sc.receiveShadow = true; scene.add(sc); }
} else {
  const span = buildItem();
  cam = new THREE.PerspectiveCamera(30, W / H, 0.1, 50);
  const d = span > 1.5 ? 4.6 : (ITEM === 'spring' || ITEM === 'start' ? 3.3 : 2.75);
  cam.position.set(d * 0.55, d * 0.85, d * 0.95); cam.lookAt(0, span > 1.5 ? 0.1 : (ITEM === 'spring' || ITEM === 'start' ? 0.75 : 0.45), 0);
  sun.position.set(-3, 8, 5);
}
const composer = new EffectComposer(renderer, new THREE.WebGLRenderTarget(W, H, { type: THREE.HalfFloatType, samples: 4 }));
composer.addPass(new RenderPass(scene, cam));
const [bs, br, bt] = TH.bloom;
composer.addPass(new UnrealBloomPass(new THREE.Vector2(W, H), bs, br, bt));
composer.addPass(new OutputPass());
composer.render();
window.__png = renderer.domElement.toDataURL('image/png');
document.title = 'done';
