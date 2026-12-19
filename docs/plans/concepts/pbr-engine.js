/* CPU Cook-Torrance PBR surface baker for the KX-9 concept art (v2).
 * Model: GGX NDF + Smith-Schlick geometry + Schlick Fresnel, Burley diffuse,
 * metallic workflow, clearcoat lobe, split-sum environment approximation
 * (Karis envBRDFApprox), perspective view vector, studio softbox environment.
 * All shading is in linear light; ACES tonemap + sRGB encode at the end.
 */
(function (global) {
  'use strict';
  const PI = Math.PI;
  const clamp = (x, a, b) => (x < a ? a : x > b ? b : x);
  const sat = (x) => (x < 0 ? 0 : x > 1 ? 1 : x);
  const mix = (a, b, t) => a + (b - a) * t;
  const smooth = (e0, e1, x) => {
    let t = (x - e0) / (e1 - e0);
    t = t < 0 ? 0 : t > 1 ? 1 : t;
    return t * t * (3 - 2 * t);
  };
  const norm3 = (x, y, z) => {
    const l = 1 / Math.sqrt(x * x + y * y + z * z);
    return [x * l, y * l, z * l];
  };
  const lin = (r, g, b) => [Math.pow(r / 255, 2.2), Math.pow(g / 255, 2.2), Math.pow(b / 255, 2.2)];

  // ---------- procedural noise ----------
  function hash(ix, iy, seed) {
    let h = Math.imul(ix, 374761393) ^ Math.imul(iy, 668265263) ^ Math.imul(seed | 0, 1442695041);
    h = Math.imul(h ^ (h >>> 13), 1274126177);
    h ^= h >>> 16;
    return (h >>> 0) / 4294967296;
  }
  function vnoise(x, y, seed) {
    const ix = Math.floor(x), iy = Math.floor(y);
    let fx = x - ix, fy = y - iy;
    fx = fx * fx * (3 - 2 * fx);
    fy = fy * fy * (3 - 2 * fy);
    const a = hash(ix, iy, seed), b = hash(ix + 1, iy, seed);
    const c = hash(ix, iy + 1, seed), d = hash(ix + 1, iy + 1, seed);
    return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
  }
  function fbm(x, y, oct, seed) {
    let s = 0, amp = 0.5, f = 1, nrm = 0;
    for (let i = 0; i < oct; i++) {
      s += amp * vnoise(x * f, y * f, seed + i * 131);
      nrm += amp; amp *= 0.5; f *= 2.03;
    }
    return s / nrm;
  }

  // ---------- camera / studio (world units = CSS px, y-up, origin = screen centre) ----------
  const VIEW = { cx: 800, cy: 500, camZ: 1450 };
  const STUDIO = {
    exposure: 1.05,
    sky: [0.09, 0.105, 0.12], horizon: [0.050, 0.058, 0.062], ground: [0.022, 0.020, 0.017],
    // soft boxes: dir (y-up world, view-aligned), inner/outer angular half-widths, spec = peak radiance
    boxes: [
      { dir: norm3(-0.12, 0.42, 0.90), inner: 0.050, outer: 0.220, col: [1.00, 0.96, 0.90], spec: 2.2, irr: 0.22, gain: 0.80 },
      { dir: norm3(-0.60, 0.16, 0.78), inner: 0.040, outer: 0.160, col: [1.00, 0.92, 0.82], spec: 1.4, irr: 0.10, gain: 0.80 },
      { dir: norm3(0.62, 0.05, 0.78), inner: 0.035, outer: 0.150, col: [0.72, 0.84, 1.00], spec: 1.1, irr: 0.06, gain: 0.80 },
      { dir: norm3(0.00, 0.82, 0.57), inner: 0.025, outer: 0.120, col: [0.90, 0.95, 1.00], spec: 1.9, irr: 0.05, gain: 0.80 },
      { dir: norm3(-0.25, -0.70, 0.67), inner: 0.150, outer: 0.600, col: [0.60, 0.44, 0.30], spec: 0.22, irr: 0.03, gain: 0.80 }
    ],
    // point lights in world px around screen centre (y up). power vs ref distance.
    lights: [
      { x: -470, y: 430, z: 1450, col: [1.00, 0.94, 0.86], power: 1.20, ref: 1500 },
      { x: 760, y: 40, z: 1500, col: [0.74, 0.86, 1.00], power: 0.22, ref: 1600 },
      { x: 120, y: 820, z: 1150, col: [0.88, 0.94, 1.00], power: 0.30, ref: 1500 }
    ]
  };

  function baseEnv(rx, ry, rz) {
    const h = 0.5 + 0.5 * ry;
    const t1 = smooth(0.02, 0.50, h);
    const t2 = smooth(0.46, 0.98, h);
    const S = STUDIO;
    return [
      mix(mix(S.ground[0], S.horizon[0], t1), S.sky[0], t2),
      mix(mix(S.ground[1], S.horizon[1], t1), S.sky[1], t2),
      mix(mix(S.ground[2], S.horizon[2], t1), S.sky[2], t2)
    ];
  }

  // mirror-ish specular environment lookup with roughness-blurred softboxes
  function envSpec(rx, ry, rz, rough, out) {
    const S = STUDIO;
    const e = baseEnv(rx, ry, rz);
    let cr = e[0], cg = e[1], cb = e[2];
    for (let i = 0; i < S.boxes.length; i++) {
      const bx = S.boxes[i];
      const c = rx * bx.dir[0] + ry * bx.dir[1] + rz * bx.dir[2];
      if (c < 0.0) continue;
      const a = Math.acos(c > 1 ? 1 : c);
      const spread = bx.outer + rough * bx.gain;
      if (a >= spread) continue;
      const core = bx.inner + rough * bx.gain * 0.60;
      const t = 1 - smooth(core, spread, a);
      // widen & flatten with roughness, energy conserving-ish
      const dim = bx.spec / (1 + rough * 2.2 + rough * rough * 4.0);
      cr += bx.col[0] * dim * t; cg += bx.col[1] * dim * t; cb += bx.col[2] * dim * t;
    }
    const blur = rough * rough * 0.80;
    out[0] = mix(cr, 0.060, blur); out[1] = mix(cg, 0.067, blur); out[2] = mix(cb, 0.072, blur);
  }

  function irradiance(nx, ny, nz, out) {
    const S = STUDIO;
    const h = 0.5 + 0.5 * ny;
    const t1 = smooth(0.02, 0.50, h), t2 = smooth(0.46, 0.98, h);
    let r = mix(mix(S.ground[0], S.horizon[0], t1), S.sky[0], t2) * 0.8;
    let g = mix(mix(S.ground[1], S.horizon[1], t1), S.sky[1], t2) * 0.8;
    let b = mix(mix(S.ground[2], S.horizon[2], t1), S.sky[2], t2) * 0.8;
    for (let i = 0; i < S.boxes.length; i++) {
      const bx = S.boxes[i];
      const d = nx * bx.dir[0] + ny * bx.dir[1] + nz * bx.dir[2];
      if (d <= 0) continue;
      const w = Math.pow(d, 1.5) * bx.irr;
      r += bx.col[0] * w; g += bx.col[1] * w; b += bx.col[2] * w;
    }
    out[0] = r; out[1] = g; out[2] = b;
  }

  // Karis / UE4 split-sum environment BRDF approximation
  function envBRDF(f0r, f0g, f0b, rough, ndv, out) {
    const rxv = 1 - rough;
    const ry = 0.0425 - 0.0275 * rough;
    const rz = 1.04 - 0.572 * rough;
    const rw = -0.04 + 0.022 * rough;
    const e = Math.pow(2, -9.28 * ndv);
    const a004 = Math.min(rxv * rxv, e) * rxv + ry;
    const abx = -1.04 * a004 + rz;
    const aby = 1.04 * a004 + rw;
    out[0] = f0r * abx + aby; out[1] = f0g * abx + aby; out[2] = f0b * abx + aby;
  }

  function aces(x) {
    x = sat(x);
    return sat((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14));
  }
  const srgb = (x) => (x <= 0.0031308 ? 12.92 * x : 1.055 * Math.pow(x, 1 / 2.4) - 0.055);

  // ---------- core shading ----------
  const _irr = [0, 0, 0], _es = [0, 0, 0], _fenv = [0, 0, 0], _escc = [0, 0, 0];
  // N in world (y-up, z toward viewer), V = normalize(view vector toward camera)
  function shadePBR(nx, ny, nz, ar, ag, ab, metallic, rough, ao, cc, ccRough, wx, wy, out) {
    // view vector from surface point (wx, wy, 0) to camera (0, 0, VIEW.camZ)
    let vx = -wx, vy = -wy, vz = VIEW.camZ;
    const vinv = 1 / Math.sqrt(vx * vx + vy * vy + vz * vz);
    vx *= vinv; vy *= vinv; vz *= vinv;
    const ndv = Math.max(nx * vx + ny * vy + nz * vz, 0.0001);
    const rgh = clamp(rough, 0.06, 1);
    const alpha = rgh * rgh;
    const a2 = alpha * alpha;
    const k = ((rgh + 1) * (rgh + 1)) / 8;
    const f0r = mix(0.04, ar, metallic), f0g = mix(0.04, ag, metallic), f0b = mix(0.04, ab, metallic);
    let R = 0, G = 0, B = 0;
    const S = STUDIO;
    const ccOn = cc > 0.002;
    let ccAlpha = 0.01, ccD = 0, ccK = 0;
    if (ccOn) {
      const cr = clamp(ccRough, 0.05, 1);
      ccAlpha = cr * cr; ccD = ccAlpha * ccAlpha;
      ccK = ((cr + 1) * (cr + 1)) / 8;
    }
    for (let li = 0; li < S.lights.length; li++) {
      const L = S.lights[li];
      let lx = L.x - wx, ly = L.y - wy, lz = L.z;
      const d2 = lx * lx + ly * ly + lz * lz;
      const linv = 1 / Math.sqrt(d2);
      lx *= linv; ly *= linv; lz *= linv;
      const ndl = nx * lx + ny * ly + nz * lz;
      if (ndl <= 0) continue;
      const atten = (L.ref * L.ref) / d2;
      const er = L.col[0] * L.power * atten, eg = L.col[1] * L.power * atten, eb = L.col[2] * L.power * atten;
      let hx = lx + vx, hy = ly + vy, hz = lz + vz;
      const hinv = 1 / Math.sqrt(hx * hx + hy * hy + hz * hz);
      hx *= hinv; hy *= hinv; hz *= hinv;
      const ndh = Math.max(nx * hx + ny * hy + nz * hz, 0);
      const vdh = Math.max(vx * hx + vy * hy + vz * hz, 0);
      const ndh2 = ndh * ndh;
      const den = ndh2 * (a2 - 1) + 1;
      const D = a2 / (PI * den * den);
      const g1v = ndv / (ndv * (1 - k) + k);
      const g1l = ndl / (ndl * (1 - k) + k);
      const specK = (D * g1v * g1l) / (4 * ndl * ndv + 0.0001);
      const f5 = Math.pow(1 - vdh, 5);
      const Fr = f0r + (1 - f0r) * f5, Fg = f0g + (1 - f0g) * f5, Fb = f0b + (1 - f0b) * f5;
      // Burley diffuse retro-reflection
      const fd90 = 0.5 + 2 * rgh * vdh * vdh;
      const fl = 1 + (fd90 - 1) * Math.pow(1 - ndl, 5);
      const fv = 1 + (fd90 - 1) * Math.pow(1 - ndv, 5);
      const diffK = ((1 - metallic) / PI) * fl * fv;
      // clearcoat specular
      let ccR = 0, ccG = 0, ccB = 0, ccF = 0;
      if (ccOn) {
        const dencc = ndh2 * (ccAlpha * ccAlpha - 1) + 1;
        const Dcc = ccD / (PI * dencc * dencc);
        const Gcc = (ndv / (ndv * (1 - ccK) + ccK)) * (ndl / (ndl * (1 - ccK) + ccK));
        ccF = 0.04 + 0.96 * f5;
        const sc = cc * (Dcc * Gcc * ccF) / (4 * ndl * ndv + 0.0001);
        ccR = er * sc; ccG = eg * sc; ccB = eb * sc;
      }
      const layerAtten = 1 - cc * ccF * 0.65; // clearcoat reflects some energy before base
      const dr = ar * (1 - Fr) * diffK * layerAtten, dg = ag * (1 - Fg) * diffK * layerAtten, db = ab * (1 - Fb) * diffK * layerAtten;
      R += ndl * (er * dr + er * Fr * specK * layerAtten + ccR);
      G += ndl * (eg * dg + eg * Fg * specK * layerAtten + ccG);
      B += ndl * (eb * db + eb * Fb * specK * layerAtten + ccB);
    }
    // ---- IBL ----
    irradiance(nx, ny, nz, _irr);
    const fr5 = Math.pow(1 - ndv, 5);
    const FrI = f0r + (Math.max(1 - rgh, f0r) - f0r) * fr5;
    const FgI = f0g + (Math.max(1 - rgh, f0g) - f0g) * fr5;
    const FbI = f0b + (Math.max(1 - rgh, f0b) - f0b) * fr5;
    const kdr = (1 - FrI) * (1 - metallic), kdg = (1 - FgI) * (1 - metallic), kdb = (1 - FbI) * (1 - metallic);
    envBRDF(f0r, f0g, f0b, rgh, ndv, _fenv);
    const rdt = 2 * (nx * vx + ny * vy + nz * vz);
    const rfx = rdt * nx - vx, rfy = rdt * ny - vy, rfz = rdt * nz - vz;
    envSpec(rfx, rfy, rfz, rgh, _es);
    let ambr = (kdr * ar * _irr[0] + _fenv[0] * _es[0]) * ao;
    let ambg = (kdg * ag * _irr[1] + _fenv[1] * _es[1]) * ao;
    let ambb = (kdb * ab * _irr[2] + _fenv[2] * _es[2]) * ao;
    if (ccOn) {
      envSpec(rfx, rfy, rfz, ccRough, _escc);
      envBRDF(0.04, 0.04, 0.04, ccRough, ndv, _fenv);
      const c = cc * ao;
      ambr = ambr * (1 - 0.22 * cc) + _escc[0] * _fenv[0] * c;
      ambg = ambg * (1 - 0.22 * cc) + _escc[1] * _fenv[1] * c;
      ambb = ambb * (1 - 0.22 * cc) + _escc[2] * _fenv[2] * c;
    }
    out[0] = R + ambr; out[1] = G + ambg; out[2] = B + ambb;
  }

  // ---------- shape helpers ----------
  function sdRoundRect(x, y, cx, cy, hx, hy, r) {
    const qx = Math.abs(x - cx) - (hx - r), qy = Math.abs(y - cy) - (hy - r);
    const ax = Math.max(qx, 0), ay = Math.max(qy, 0);
    return Math.sqrt(ax * ax + ay * ay) + Math.min(Math.max(qx, qy), 0) - r;
  }
  function sdCircle(x, y, cx, cy, r) {
    return Math.sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - r;
  }
  // rounded bevel profile: 0 at rim, 1 on top. sqrt gives a quarter-round chamfer.
  function bevelProf(t) {
    t = t < 0 ? 0 : t > 1 ? 1 : t;
    return Math.sqrt(t * (2 - t));
  }

  // ---------- generic surface baker ----------
  // cfg: { cssW, cssH, dpr, offX, offY, sdf(lx,ly), height(lx,ly,gx,gy,sd), material(...,out), exposure }
  // material out: [aR,aG,aB, metallic, roughness, ao, clearcoat, clearcoatRough] linear.
  // gx/gy are GLOBAL css px with origin at screen top-left; world = (gx-VIEW.cx, VIEW.cy-gy).
  function bake(cfg) {
    const dpr = cfg.dpr || 1;
    const W = Math.max(1, Math.round(cfg.cssW * dpr));
    const Hh = Math.max(1, Math.round(cfg.cssH * dpr));
    const N = W * Hh;
    const sdArr = new Float32Array(N);
    const hArr = new Float32Array(N);
    const offX = cfg.offX || 0, offY = cfg.offY || 0;
    const sdf = cfg.sdf, hfn = cfg.height, mfn = cfg.material;
    const aa = 0.5 / dpr;
    for (let y = 0; y < Hh; y++) {
      const ly = (y + 0.5) / dpr, gy = ly + offY;
      for (let x = 0; x < W; x++) {
        const lx = (x + 0.5) / dpr, gx = lx + offX;
        const i = y * W + x;
        const sd = sdf(lx, ly);
        sdArr[i] = sd;
        if (sd < aa * 1.7) hArr[i] = hfn(lx, ly, gx, gy, sd);
      }
    }
    const canvas = document.createElement('canvas');
    canvas.width = W; canvas.height = Hh;
    const ctx = canvas.getContext('2d');
    const img = ctx.createImageData(W, Hh);
    const data = img.data;
    const mat = new Float32Array(8);
    const rgb = new Float32Array(3);
    const exp = cfg.exposure || STUDIO.exposure;
    for (let y = 0; y < Hh; y++) {
      const ly = (y + 0.5) / dpr, gy = ly + offY;
      const y0 = y > 0 ? y - 1 : y, y1 = y < Hh - 1 ? y + 1 : y;
      for (let x = 0; x < W; x++) {
        const i = y * W + x;
        const sd = sdArr[i];
        const alpha = sat(0.5 - sd * dpr);
        if (alpha <= 0.004) continue;
        const lx = (x + 0.5) / dpr, gx = lx + offX;
        const x0 = x > 0 ? x - 1 : x, x1 = x < W - 1 ? x + 1 : x;
        const dhdx = (hArr[y * W + x1] - hArr[y * W + x0]) / ((x1 - x0) / dpr);
        const dhdy = (hArr[y1 * W + x] - hArr[y0 * W + x]) / ((y1 - y0) / dpr);
        let nx = -dhdx, ny = dhdy, nz = 1; // world: y up
        const inv = 1 / Math.sqrt(nx * nx + ny * ny + 1);
        nx *= inv; ny *= inv; nz *= inv;
        mfn(lx, ly, gx, gy, sd, -sd, mat);
        shadePBR(nx, ny, nz, mat[0], mat[1], mat[2], mat[3], mat[4], mat[5], mat[6], mat[7], gx - VIEW.cx, VIEW.cy - gy, rgb);
        if (cfg.debugAt && Math.abs(gx - cfg.debugAt[0]) < 0.51 && Math.abs(gy - cfg.debugAt[1]) < 0.51 && typeof console !== 'undefined') {
          console.log('DBG', JSON.stringify({ gx, gy, sd: +sd.toFixed(2), n: [+nx.toFixed(3), +ny.toFixed(3), +nz.toFixed(3)], mat: Array.from(mat).map(v => +v.toFixed(3)), rgb: Array.from(rgb).map(v => +v.toFixed(3)) }));
        }
        const p = i * 4;
        data[p] = Math.round(255 * srgb(aces(rgb[0] * exp)));
        data[p + 1] = Math.round(255 * srgb(aces(rgb[1] * exp)));
        data[p + 2] = Math.round(255 * srgb(aces(rgb[2] * exp)));
        data[p + 3] = Math.round(255 * alpha);
      }
    }
    ctx.putImageData(img, 0, 0);
    return canvas;
  }

  const api = {
    PI, clamp, sat, mix, smooth, norm3, lin, hash, vnoise, fbm,
    VIEW, STUDIO, shadePBR, envSpec, irradiance, sdRoundRect, sdCircle, bevelProf, bake, aces, srgb
  };
  global.PBR = api;
  // ================= material renderers =================
  function microPeel(gx, gy, freq, amp, seed) {
    return ((vnoise(gx * freq, gy * freq, seed) - 0.5) * 0.68 +
            (vnoise(gx * freq * 2.3 + 17.1, gy * freq * 2.3 - 9.4, seed + 31) - 0.5) * 0.32) * amp;
  }

  // ---- 1. painted steel casing / painted sheet: satin enamel + clustered edge chipping ----
  function paintSurface(opts) {
    const o = Object.assign({
      cssW: 100, cssH: 100, dpr: 1, offX: 0, offY: 0,
      radius: 8, bevelW: 3.2, bevelH: 2.6,
      color: lin(70, 88, 78), rough: 0.44, cc: 0.16, ccRough: 0.34,
      wearW: 16, wearAmt: 1.0, wearSeed: 23, seed: 14, tone: 0.12,
      peelFreq: 0.55, peelAmp: 0.055, waviness: 0.5,
      grime: 0.16, edgeAO: 0.12, metalCol: [0.62, 0.64, 0.63], metalRough: 0.34
    }, opts || {});
    const W = o.cssW, H = o.cssH, base = o.color;
    const sdf = (lx, ly) => sdRoundRect(lx, ly, W / 2, H / 2, W / 2, H / 2, o.radius);
    // clustered edge chipping: returns wear / primer / rim darkening
    const wearAt = (gx, gy, ed) => {
      const t = sat(1 - ed / o.wearW);
      const n1 = fbm(gx * 0.085, gy * 0.085, 3, o.wearSeed);
      const n2 = fbm(gx * 0.021, gy * 0.021, 2, o.wearSeed + 7);
      const n3 = fbm(gx * 0.0075, gy * 0.0075, 2, o.wearSeed + 29);
      const fine = vnoise(gx * 0.52, gy * 0.52, o.wearSeed + 19);
      const cluster = 0.42 + 0.58 * fbm(gx * 0.013, gy * 0.013, 2, o.wearSeed + 61);
      const c = t * t * (0.36 + 0.85 * n1 + 0.60 * n2 + 0.50 * n3) * cluster + fine * 0.045;
      const wear = smooth(0.725, 0.795, c) * o.wearAmt;
      const primer = smooth(0.665, 0.725, c) * (1 - wear) * o.wearAmt;
      const rim = smooth(0.700, 0.745, c) * (1 - smooth(0.745, 0.795, c));
      return { c, wear, primer, rim };
    };
    const height = (lx, ly, gx, gy, sd) => {
      const ed = Math.max(-sd, 0);
      let h = bevelProf(ed / o.bevelW) * o.bevelH;
      h += (fbm(gx * 0.013, gy * 0.013, 2, o.seed + 5) - 0.5) * o.waviness;
      h += microPeel(gx, gy, o.peelFreq, o.peelAmp, o.seed);
      // chipped paint sits in a shallow recess
      const w = wearAt(gx, gy, ed);
      h -= w.wear * 0.5 + w.primer * 0.18;
      return h;
    };
    const mat = (lx, ly, gx, gy, sd, ed, out) => {
      const w = wearAt(gx, gy, ed);
      const wear = w.wear, primer = w.primer;
      // paint colour variation + grime gather near edges
      const tone = (fbm(gx * 0.0055, gy * 0.0055, 2, o.seed + 71) - 0.5) * o.tone;
      const dirtN = 0.45 + 0.55 * vnoise(gx * 0.07, gy * 0.07, o.seed + 3);
      const edgeGrime = o.grime * smooth(18, 0, ed) * dirtN;
      const rimDirt = 0.20 * smooth(0.60, 0.665, w.c) * (1 - wear);
      const pscale = (1 + tone) * (1 - edgeGrime) * (1 - rimDirt) * (1 - 0.20 * w.rim);
      let ar = base[0] * pscale, ag = base[1] * pscale, ab = base[2] * pscale;
      // exposed primer under chipped paint (warm grey)
      ar = mix(ar, 0.115, primer * 0.75); ag = mix(ag, 0.100, primer * 0.75); ab = mix(ab, 0.085, primer * 0.75);
      let metallic = 0;
      let rough = o.rough + (vnoise(gx * 0.22, gy * 0.22, o.seed + 19) - 0.5) * 0.07
        + (fbm(gx * 0.03, gy * 0.03, 2, o.seed + 43) - 0.5) * 0.08 + edgeGrime * 1.15;
      // bare metal inside chips
      if (wear > 0.001) {
        const ox = smooth(0.56, 0.86, fbm(gx * 0.07, gy * 0.07, 2, o.wearSeed + 41));
        const mr = mix(o.metalCol[0], 0.38, ox * 0.45), mg = mix(o.metalCol[1], 0.28, ox * 0.45), mb = mix(o.metalCol[2], 0.20, ox * 0.45);
        const metRough = mix(o.metalRough, 0.60, ox * 0.75);
        ar = mix(ar, mr, wear); ag = mix(ag, mg, wear); ab = mix(ab, mb, wear);
        metallic = mix(0, 1 - ox * 0.42, wear);
        rough = mix(rough, metRough, wear);
      }
      out[0] = ar; out[1] = ag; out[2] = ab;
      out[3] = metallic; out[4] = clamp(rough, 0.10, 0.95);
      out[5] = 1 - o.edgeAO * smooth(9, 0, ed) - primer * 0.15 - wear * 0.10;
      out[6] = o.cc * (1 - wear * 0.85) * (1 - primer * 0.5) * (1 - edgeGrime);
      out[7] = o.ccRough + edgeGrime * 0.25;
    };
    return bake({ cssW: W, cssH: H, dpr: o.dpr, offX: o.offX, offY: o.offY, sdf, height, material: mat, exposure: o.exposure, debugAt: o.debugAt });
  }

  // ---- 2. khaki enamel inlay inside brushed aluminium frame ----
  function framedPanel(opts) {
    const o = Object.assign({
      cssW: 280, cssH: 300, dpr: 1, offX: 0, offY: 0,
      frame: 7, radius: 6.5, innerRadius: 2.4,
      khaki: lin(142, 127, 93), khakiRough: 0.42, khakiCC: 0.14, khakiCCRough: 0.36,
      frameCol: [0.60, 0.62, 0.61], frameRough: 0.34,
      wearW: 7, wearAmt: 0.6, seed: 31, wearSeed: 67, grime: 0.24, exposure: 1.0
    }, opts || {});
    const W = o.cssW, H = o.cssH, f = o.frame;
    const sdfOuter = (lx, ly) => sdRoundRect(lx, ly, W / 2, H / 2, W / 2, H / 2, o.radius);
    const sdfInner = (lx, ly) => sdRoundRect(lx, ly, W / 2, H / 2, W / 2 - f, H / 2 - f, o.innerRadius);
    const frameTop = 2.4, recess = 0.95, transW = 1.5;
    const height = (lx, ly, gx, gy, sd) => {
      const edOuter = Math.max(-sd, 0);
      const sdIn = sdfInner(lx, ly);
      // brushed streaks run horizontally along the frame
      const brush = (vnoise(gx * 0.035 + 5.2, gy * 1.4, 9) - 0.5) * 0.045;
      const hOuter = bevelProf(edOuter / 2.4) * frameTop + brush;
      const hKhaki = frameTop - recess
        + (fbm(gx * 0.016, gy * 0.016, 2, o.seed + 5) - 0.5) * 0.45
        + microPeel(gx, gy, 0.55, 0.05, o.seed);
      // rounded shoulder between frame and inlay
      const inside = smooth(transW * 0.5, -transW * 0.5, sdIn);
      // lip highlight rounding on inlay border
      const lip = bevelProf(sat((Math.abs(sdIn) - 0.4) < 0 ? 1 : 0));
      return mix(hOuter, hKhaki, inside);
    };
    const mat = (lx, ly, gx, gy, sd, ed, out) => {
      const sdIn = sdfInner(lx, ly);
      const inside = smooth(0.9, -0.9, sdIn);
      const edIn = Math.max(-sdIn, 0);
      // ---- brushed aluminium frame ----
      const brushN = vnoise(gx * 0.035 + 5.2, gy * 1.4, 11) - 0.5;
      const seam = Math.max(sdIn, 0); // frame distance to inlay edge
      const seamGrim = smooth(5, 0, seam) * (0.45 + 0.55 * vnoise(gx * 0.11, gy * 0.11, 39));
      const edgeGrimF = smooth(6, 0, ed) * (0.4 + 0.6 * vnoise(gx * 0.07, gy * 0.07, 17));
      const fdirt = 1 - o.grime * (0.65 * seamGrim + 0.45 * edgeGrimF);
      let fr = o.frameCol[0] * fdirt, fg = o.frameCol[1] * fdirt, fb = o.frameCol[2] * fdirt;
      // faint oxidation tint
      fg *= 0.99;
      const frameRough = o.frameRough + brushN * 0.10 + (0.65 * seamGrim + 0.45 * edgeGrimF) * 0.22;
      // ---- khaki enamel ----
      const t = sat(1 - edIn / o.wearW);
      const n1 = fbm(gx * 0.10, gy * 0.10, 3, o.wearSeed);
      const n2 = fbm(gx * 0.026, gy * 0.026, 2, o.wearSeed + 7);
      const fine = vnoise(gx * 0.55, gy * 0.55, o.wearSeed + 19);
      const c = t * t * (0.28 + 0.74 * n1 + 0.52 * n2) + fine * 0.05;
      const wear = smooth(0.745, 0.81, c) * o.wearAmt;
      const primer = smooth(0.68, 0.745, c) * (1 - wear) * o.wearAmt;
      const tone = (fbm(gx * 0.006, gy * 0.006, 2, o.seed + 55) - 0.5) * 0.13;
      const dirtN = 0.4 + 0.6 * vnoise(gx * 0.08, gy * 0.08, o.seed + 3);
      const edgeGrim = o.grime * smooth(13, 0, edIn) * dirtN;
      const seamAO = smooth(6.5, 0, edIn);
      const ks = (1 + tone) * (1 - edgeGrim) * (1 - 0.26 * seamAO);
      let kr = o.khaki[0] * ks, kg = o.khaki[1] * ks, kb = o.khaki[2] * ks;
      kr = mix(kr, 0.13, primer * 0.7); kg = mix(kg, 0.115, primer * 0.7); kb = mix(kb, 0.09, primer * 0.7);
      let kMet = 0;
      let kRough = o.khakiRough + (vnoise(gx * 0.24, gy * 0.24, 21) - 0.5) * 0.07
        + (fbm(gx * 0.035, gy * 0.035, 2, o.seed + 37) - 0.5) * 0.07 + edgeGrim * 1.2;
      if (wear > 0.001) {
        const ox = smooth(0.55, 0.86, fbm(gx * 0.08, gy * 0.08, 2, o.wearSeed + 43));
        const mr = mix(0.68, 0.36, ox * 0.42), mg = mix(0.69, 0.28, ox * 0.42), mb = mix(0.68, 0.20, ox * 0.42);
        kr = mix(kr, mr, wear); kg = mix(kg, mg, wear); kb = mix(kb, mb, wear);
        kMet = mix(0, 1 - ox * 0.42, wear);
        kRough = mix(kRough, mix(0.30, 0.60, ox * 0.7), wear);
      }
      // composite frame vs khaki
      out[0] = mix(fr, kr, inside); out[1] = mix(fg, kg, inside); out[2] = mix(fb, kb, inside);
      out[3] = mix(1, kMet, inside);
      out[4] = clamp(mix(frameRough, kRough, inside), 0.10, 0.95);
      out[5] = mix(1 - 0.26 * Math.min(1, seamGrim + edgeGrimF), 1 - 0.34 * seamAO - 0.12 * edgeGrim, inside);
      out[6] = inside * o.khakiCC * (1 - wear * 0.7) * (1 - edgeGrim * 0.6);
      out[7] = o.khakiCCRough + edgeGrim * 0.2;
    };
    return bake({ cssW: W, cssH: H, dpr: o.dpr, offX: o.offX, offY: o.offY, sdf: sdfOuter, height, material: mat, exposure: o.exposure });
  }

  // ---- 3. moulded plastic key with clearcoat ----
  const PLASTIC = {
    red: lin(168, 48, 32),
    cream: lin(206, 190, 152),
    dark: lin(40, 48, 48),
    olive: lin(82, 94, 64),
    orange: lin(190, 102, 34),
    green: lin(72, 104, 76)
  };
  function plasticButton(opts) {
    const o = Object.assign({
      cssW: 84, cssH: 32, dpr: 1, offX: 0, offY: 0,
      color: PLASTIC.red, radius: 4.2, bevelW: 2.4, bevelH: 1.7, crown: 0.5,
      cc: 0.62, ccRough: 0.115, rough: 0.46, seed: 51, exposure: 1.0
    }, opts || {});
    const W = o.cssW, H = o.cssH, base = o.color, half = Math.min(W, H) / 2;
    const sdf = (lx, ly) => sdRoundRect(lx, ly, W / 2, H / 2, W / 2, H / 2, o.radius);
    const height = (lx, ly, gx, gy, sd) => {
      const ed = Math.max(-sd, 0);
      let h = bevelProf(ed / o.bevelW) * o.bevelH;
      const ux = (lx - W / 2) / half, uy = (ly - H / 2) / half;
      const r2 = Math.min(ux * ux + uy * uy, 2.2);
      h += sat(1 - r2 * 0.78) * o.crown; // soft crowned top
      h += microPeel(gx, gy, 0.85, 0.022, o.seed);
      return h;
    };
    const mat = (lx, ly, gx, gy, sd, ed, out) => {
      const tone = (vnoise(gx * 0.075, gy * 0.075, o.seed + 7) - 0.5) * 0.06;
      const edge = smooth(2.4, 0, ed);
      const grime = smooth(3.6, 0.0, ed) * (0.35 + 0.65 * vnoise(gx * 0.12, gy * 0.12, o.seed + 23));
      const s = (1 + tone) * (1 - 0.13 * edge) * (1 - 0.07 * grime);
      out[0] = base[0] * s; out[1] = base[1] * s; out[2] = base[2] * s;
      out[3] = 0;
      out[4] = clamp(o.rough + (vnoise(gx * 0.3, gy * 0.3, o.seed + 13) - 0.5) * 0.05 + edge * 0.14, 0.15, 0.9);
      out[5] = 1 - 0.14 * smooth(2.6, 0, ed);
      out[6] = o.cc * (1 - edge * 0.35) * (1 - grime * 0.25);
      out[7] = o.ccRough + edge * 0.10 + grime * 0.05;
    };
    return bake({ cssW: W, cssH: H, dpr: o.dpr, offX: o.offX, offY: o.offY, sdf, height, material: mat, exposure: o.exposure, debugAt: o.debugAt });
  }

  // ---- 4. bakelite instrument knob: knurled rim + polished dome ----
  function bakeliteKnob(opts) {
    const o = Object.assign({
      cssW: 64, cssH: 64, dpr: 1, offX: 0, offY: 0,
      color: lin(50, 29, 18), seed: 83, ribs: 40, ribDepth: 0.050,
      cc: 0.50, ccRough: 0.095, rough: 0.31, exposure: 1.0
    }, opts || {});
    const W = o.cssW, H = o.cssH, R = W / 2 - 0.4, base = o.color;
    const sdf = (lx, ly) => sdCircle(lx, ly, W / 2, H / 2, R);
    function polar(lx, ly) {
      const dx = lx - W / 2, dy = ly - H / 2;
      return [Math.sqrt(dx * dx + dy * dy) / R, Math.atan2(dy, dx)];
    }
    function ringWin(r) { return smooth(0.965, 0.905, r) * smooth(0.745, 0.80, r); }
    const height = (lx, ly, gx, gy, sd) => {
      const [r, ang] = polar(lx, ly);
      const ed = Math.max(-sd, 0);
      let h = bevelProf(sat(ed / (R * 0.10))) * R * 0.085;
      h += sat(1 - r * r) * R * 0.048;
      const rib = Math.pow(0.5 + 0.5 * Math.cos(ang * o.ribs), 1.35);
      h += ringWin(r) * rib * R * o.ribDepth;
      h += (fbm(gx * 0.045, gy * 0.045, 2, o.seed + 3) - 0.5) * 0.22;
      h += microPeel(gx, gy, 0.8, 0.018, o.seed);
      return h;
    };
    const mat = (lx, ly, gx, gy, sd, ed, out) => {
      const [r, ang] = polar(lx, ly);
      const rw = ringWin(r);
      const rib = 0.5 + 0.5 * Math.cos(ang * o.ribs);
      const groove = rw * Math.pow(1 - rib, 0.75);
      const rimWear = smooth(0.93, 1.0, r);
      const tone = (vnoise(gx * 0.07, gy * 0.07, o.seed + 21) - 0.5) * 0.07;
      const s = (1 + tone) * (1 - 0.30 * groove) * (1 - 0.12 * rimWear);
      out[0] = base[0] * s; out[1] = base[1] * s; out[2] = base[2] * s;
      out[3] = 0;
      out[4] = clamp(o.rough + groove * 0.20 + rimWear * 0.14, 0.18, 0.85);
      out[5] = 1 - 0.34 * groove - 0.16 * smooth(0.10, 0, 1 - r);
      out[6] = o.cc * (1 - 0.62 * groove) * (1 - 0.30 * rimWear);
      out[7] = o.ccRough + groove * 0.15 + rimWear * 0.12;
    };
    return bake({ cssW: W, cssH: H, dpr: o.dpr, offX: o.offX, offY: o.offY, sdf, height, material: mat, exposure: o.exposure, debugAt: o.debugAt });
  }

  // ---- 5. perforated speaker grille: painted bezel + dark perforated plate ----
  function speakerGrille(opts) {
    const o = Object.assign({
      cssW: 210, cssH: 210, dpr: 1, offX: 0, offY: 0,
      holePitch: 6.4, holeRatio: 0.30, bezelFrac: 0.115,
      bezelColor: lin(72, 88, 78), plateColor: lin(44, 53, 48), seed: 44, exposure: 1.0
    }, opts || {});
    const W = o.cssW, H = o.cssH, R = W / 2 - 1.5, cx = W / 2, cy = H / 2;
    const bezelW = Math.max(8, R * o.bezelFrac);
    const plateR = R - bezelW;
    const pitch = o.holePitch, rowH = pitch * 0.8660254, holeR = pitch * o.holeRatio;
    const sdf = (lx, ly) => sdCircle(lx, ly, cx, cy, R);
    function nearestHole(lx, ly) {
      const dx = lx - cx, dy = ly - cy;
      const j0 = Math.floor(dy / rowH);
      let best = 1e9;
      for (let j = j0 - 1; j <= j0 + 1; j++) {
        const ox = (j & 1) ? pitch * 0.5 : 0;
        const hy = (j + 0.5) * rowH;
        const i0 = Math.floor((dx - ox) / pitch);
        for (let i = i0 - 1; i <= i0 + 1; i++) {
          const hx = i * pitch + ox;
          const ddx = dx - hx, ddy = dy - hy;
          const d = Math.sqrt(ddx * ddx + ddy * ddy);
          if (d < best) best = d;
        }
      }
      return best;
    }
    function inPlateR(lx, ly) {
      const dx = lx - cx, dy = ly - cy;
      const d = Math.sqrt(dx * dx + dy * dy);
      // bezel inner boundary with rounded transition
      return smooth(plateR + 0.6, plateR - 0.6, d);
    }
    const height = (lx, ly, gx, gy, sd) => {
      const dx = lx - cx, dy = ly - cy, dist = Math.sqrt(dx * dx + dy * dy);
      const ed = Math.max(-sd, 0);
      const pl = inPlateR(lx, ly);
      // painted bezel: domed ring, outer rounded edge, inner step down to plate
      const bez = bevelProf(sat(ed / (bezelW * 0.42))) * 2.2
        + bevelProf(sat((dist - plateR) / (bezelW * 0.34))) * 0.55
        + microPeel(gx, gy, 0.55, 0.045, o.seed);
      // plate: slightly dished + micro waviness, holes pressed inward with a rounded lip
      const pr = dist / plateR;
      let ph = 1.45 - sat(pr) * pr * 0.45 + microPeel(gx, gy, 0.55, 0.04, o.seed + 7);
      if (pl > 0.01) {
        // only evaluate holes well inside the plate
        if (dist < plateR - 2) {
          const dH = nearestHole(lx, ly);
          const dip = 1 - smooth(holeR - 0.9, holeR + 1.05, dH);
          ph -= dip * dip * 3.0;
        }
      }
      return mix(bez, ph, pl);
    };
    const mat = (lx, ly, gx, gy, sd, ed, out) => {
      const dx = lx - cx, dy = ly - cy, dist = Math.sqrt(dx * dx + dy * dy);
      const pl = inPlateR(lx, ly);
      // ---- painted bezel (same recipe as casing) ----
      const n1 = fbm(gx * 0.10, gy * 0.10, 3, o.seed + 17);
      const n2 = fbm(gx * 0.03, gy * 0.03, 2, o.seed + 29);
      const fine = vnoise(gx * 0.55, gy * 0.55, o.seed + 31);
      const edgeBez = Math.min(ed, Math.max(dist - plateR, 0));
      const t = sat(1 - edgeBez / 7.5);
      const c = t * t * (0.28 + 0.74 * n1 + 0.5 * n2) + fine * 0.05;
      const wear = smooth(0.73, 0.795, c) * 0.85;
      const primer = smooth(0.67, 0.73, c) * (1 - wear) * 0.85;
      const tone = (fbm(gx * 0.007, gy * 0.007, 2, o.seed + 67) - 0.5) * 0.12;
      const dirtN = 0.4 + 0.6 * vnoise(gx * 0.09, gy * 0.09, o.seed + 5);
      const innerAO = smooth(6, 0, Math.max(dist - plateR, 0));
      const s = (1 + tone) * (1 - 0.13 * innerAO * dirtN) * (1 - 0.18 * smooth(0.58, 0.67, c) * (1 - wear));
      let br = o.bezelColor[0] * s, bg = o.bezelColor[1] * s, bb = o.bezelColor[2] * s;
      br = mix(br, 0.11, primer * 0.7); bg = mix(bg, 0.095, primer * 0.7); bb = mix(bb, 0.08, primer * 0.7);
      let bMet = 0;
      let bRough = 0.42 + (vnoise(gx * 0.24, gy * 0.24, o.seed + 41) - 0.5) * 0.07 + innerAO * 0.12;
      if (wear > 0.001) {
        const ox = smooth(0.55, 0.86, fbm(gx * 0.08, gy * 0.08, 2, o.seed + 59));
        br = mix(br, mix(0.80, 0.42, ox * 0.4), wear); bg = mix(bg, mix(0.81, 0.32, ox * 0.4), wear); bb = mix(bb, mix(0.80, 0.23, ox * 0.4), wear);
        bMet = mix(0, 1 - ox * 0.4, wear);
        bRough = mix(bRough, mix(0.30, 0.58, ox * 0.7), wear);
      }
      // ---- perforated plate ----
      let pr = o.plateColor[0], pg = o.plateColor[1], pb = o.plateColor[2];
      const ptone = (fbm(gx * 0.009, gy * 0.009, 2, o.seed + 83) - 0.5) * 0.14;
      const edgeShade = smooth(9, 0, plateR - dist);
      const dirtP = (1 - edgeShade) * (0.4 + 0.6 * vnoise(gx * 0.08, gy * 0.08, o.seed + 13));
      const ps = (1 + ptone) * (1 - 0.22 * dirtP);
      pr *= ps; pg *= ps; pb *= ps;
      let pMet = 0, pAO = 1 - 0.30 * dirtP, pRough = 0.44 + (vnoise(gx * 0.25, gy * 0.25, o.seed + 47) - 0.5) * 0.08;
      let pCC = 0.12;
      if (pl > 0.01 && dist < plateR - 2) {
        const dH = nearestHole(lx, ly);
        if (dH < holeR - 0.15) {
          // dark cavity: glimpsed cone
          const cone = 0.45 + 0.55 * sat(1 - dist / plateR);
          const cav = 0.007 + 0.008 * cone;
          out[0] = cav; out[1] = cav * 1.02; out[2] = cav * 0.92;
          out[3] = 0; out[4] = 0.93; out[5] = 0.22; out[6] = 0; out[7] = 0;
          return;
        }
        const lip = smooth(holeR + 2.0, holeR - 0.15, dH);
        // worn paint edge around holes + darkened recess lip
        const holeEdge = smooth(holeR + 2.6, holeR + 0.1, dH);
        pr = mix(pr, 0.24, holeEdge * 0.30); pg = mix(pg, 0.24, holeEdge * 0.30); pb = mix(pb, 0.22, holeEdge * 0.30);
        pAO = pAO * (1 - 0.55 * lip) * (1 - 0.18 * holeEdge);
        pRough = pRough + holeEdge * 0.12;
        pCC = pCC * (1 - holeEdge * 0.7);
      }
      out[0] = mix(br, pr, pl); out[1] = mix(bg, pg, pl); out[2] = mix(bb, pb, pl);
      out[3] = mix(bMet, pMet, pl);
      out[4] = clamp(mix(bRough, pRough, pl), 0.12, 0.95);
      out[5] = mix(1 - 0.30 * innerAO, pAO, pl);
      out[6] = mix(0.16 * (1 - wear * 0.8), pCC, pl);
      out[7] = 0.36 + (1 - pl) * 0;
    };
    return bake({ cssW: W, cssH: H, dpr: o.dpr, offX: o.offX, offY: o.offY, sdf, height, material: mat, exposure: o.exposure, debugAt: o.debugAt });
  }

  // ---- 6. chart recorder paper ----
  function paperSheet(opts) {
    const o = Object.assign({
      cssW: 300, cssH: 200, dpr: 1, offX: 0, offY: 0,
      color: lin(230, 218, 190), seed: 5, exposure: 1.0, radius: 1.5, bow: 0.012
    }, opts || {});
    const W = o.cssW, H = o.cssH, base = o.color;
    const sdf = (lx, ly) => sdRoundRect(lx, ly, W / 2, H / 2, W / 2, H / 2, o.radius);
    const height = (lx, ly, gx, gy, sd) => {
      const ed = Math.max(-sd, 0);
      const ux = lx / W - 0.5, uy = ly / H - 0.5;
      let h = bevelProf(sat(ed / 1.6)) * 0.55;
      h += (ux * ux * 0.55 + uy * uy * 0.25) * W * o.bow; // gentle curl toward lower-right
      h += (fbm(gx * 0.022, gy * 0.022, 2, o.seed + 9) - 0.5) * 0.5; // cockle
      h += microPeel(gx, gy, 1.1, 0.025, o.seed); // fibres
      return h;
    };
    const mat = (lx, ly, gx, gy, sd, ed, out) => {
      const fibre = (vnoise(gx * 1.15, gy * 0.85, 33) - 0.5) * 0.035 + (vnoise(gx * 0.4, gy * 1.4, 35) - 0.5) * 0.02;
      const speck = smooth(0.86, 0.94, vnoise(gx * 0.62, gy * 0.62, 45)) * 0.06;
      const tone = (fbm(gx * 0.01, gy * 0.01, 2, o.seed + 21) - 0.5) * 0.05;
      const edge = smooth(14, 0, ed) * (0.35 + 0.65 * vnoise(gx * 0.08, gy * 0.08, 12));
      const s = (1 + fibre - speck + tone) * (1 - 0.07 * edge);
      out[0] = base[0] * s; out[1] = base[1] * s; out[2] = base[2] * s;
      out[3] = 0;
      out[4] = 0.80 + (vnoise(gx * 0.3, gy * 0.3, 3) - 0.5) * 0.07;
      out[5] = 1 - 0.06 * smooth(7, 0, ed);
      out[6] = 0.03; out[7] = 0.35;
    };
    return bake({ cssW: W, cssH: H, dpr: o.dpr, offX: o.offX, offY: o.offY, sdf, height, material: mat, exposure: o.exposure, debugAt: o.debugAt });
  }

  // ---- 7. slotted steel screw ----
  function steelScrew(opts) {
    const o = Object.assign({ size: 14, dpr: 1, offX: 0, offY: 0, seed: 61, angle: 0.55, exposure: 1.0 }, opts || {});
    const S = o.size, R = S / 2 - 0.8, c = S / 2;
    const sdf = (lx, ly) => sdCircle(lx, ly, c, c, R);
    const ca = Math.cos(o.angle), sa = Math.sin(o.angle);
    const slotHalfW = R * 0.17, slotHalfL = R * 0.72;
    const height = (lx, ly, gx, gy, sd) => {
      const dx = lx - c, dy = ly - c;
      const u = sat(Math.sqrt(dx * dx + dy * dy) / R);
      let h = (1 - u * u) * R * 0.42 + bevelProf(sat((1 - u) / 0.25)) * R * 0.16;
      // slot groove
      const sx = dx * ca + dy * sa, sy = -dx * sa + dy * ca;
      const across = Math.abs(sy);
      const along = Math.abs(sx);
      const groove = (1 - smooth(slotHalfW - 0.4, slotHalfW + 0.6, across)) * (1 - smooth(slotHalfL - 0.5, slotHalfL + 0.5, along));
      h -= groove * Math.min(R * 0.34, 1.5);
      return h;
    };
    const mat = (lx, ly, gx, gy, sd, ed, out) => {
      const dx = lx - c, dy = ly - c;
      const sx = dx * ca + dy * sa, sy = -dx * sa + dy * ca;
      const groove = (1 - smooth(slotHalfW - 0.4, slotHalfW + 0.6, Math.abs(sy))) * (1 - smooth(slotHalfL - 0.5, slotHalfL + 0.5, Math.abs(sx)));
      const dirt = 1 - 0.30 * smooth(2.2, 0, ed) - 0.45 * groove;
      out[0] = 0.79 * dirt; out[1] = 0.81 * dirt; out[2] = 0.80 * dirt;
      out[3] = 1;
      out[4] = clamp(0.27 + (vnoise(gx * 0.35, gy * 0.35, o.seed) - 0.5) * 0.08 + groove * 0.25 + smooth(2.2, 0, ed) * 0.12, 0.15, 0.8);
      out[5] = 1 - 0.25 * smooth(2.0, 0, ed) - 0.35 * groove;
      out[6] = 0; out[7] = 0;
    };
    return bake({ cssW: S, cssH: S, dpr: o.dpr, offX: o.offX, offY: o.offY, sdf, height, material: mat, exposure: o.exposure });
  }

  // ---- 8. rust-red military panel connector: anodised knurled shell + dark insert + gold pins ----
  function panelConnector(opts) {
    const o = Object.assign({
      cssW: 110, cssH: 110, dpr: 1, offX: 0, offY: 0,
      color: lin(142, 58, 38), metalCol: [0.68, 0.69, 0.68], seed: 97,
      rough: 0.36, cc: 0.20, ccRough: 0.24, ribs: 60, exposure: 1.0
    }, opts || {});
    const W = o.cssW, H = o.cssH, R = W / 2 - 1, c = W / 2;
    const pinR = R * 0.085, pinOrbit = R * 0.27;
    const pinAngles = [Math.PI / 2, Math.PI / 2 + 2.0944, Math.PI / 2 + 4.1888];
    const sdf = (lx, ly) => sdCircle(lx, ly, c, c, R);
    function polar(lx, ly) {
      const dx = lx - c, dy = ly - c;
      return [Math.sqrt(dx * dx + dy * dy) / R, Math.atan2(dy, dx), dx, dy];
    }
    function pinAt(lx, ly) {
      let best = 1e9;
      for (let i = 0; i < 3; i++) {
        const px = Math.cos(pinAngles[i]) * pinOrbit, py = Math.sin(pinAngles[i]) * pinOrbit;
        const d = Math.hypot(lx - c - px, ly - c - py);
        if (d < best) best = d;
      }
      return best;
    }
    const height = (lx, ly, gx, gy, sd) => {
      const [r, ang] = polar(lx, ly);
      const ed = Math.max(-sd, 0);
      const shoulder = smooth(0.565, 0.625, r);
      const rib = Math.pow(0.5 + 0.5 * Math.cos(ang * o.ribs), 1.5);
      const collar = smooth(0.845, 0.885, r);
      // outer shell: rounded rim + knurled collar + smooth shoulder + inner chamfer
      let hs = bevelProf(sat(ed / (R * 0.075))) * 2.9;
      hs += (1 - shoulder) * 0.0;
      hs += collar * rib * 0.55;
      hs += (fbm(gx * 0.06, gy * 0.06, 2, o.seed + 3) - 0.5) * 0.12;
      // recessed insert with slightly dished face and three raised pins
      let hi = 1.05 - sat(r / 0.565) * 0.22 + microPeel(gx, gy, 0.7, 0.02, o.seed);
      const dp = pinAt(lx, ly);
      hi += bevelProf(sat((pinR - dp) / (pinR * 0.42))) * 0.85;
      return mix(hi, hs, shoulder);
    };
    const mat = (lx, ly, gx, gy, sd, ed, out) => {
      const [r, ang] = polar(lx, ly);
      const shoulder = smooth(0.575, 0.61, r);
      const edR = Math.max(-sd, 0);
      const rib = Math.pow(0.5 + 0.5 * Math.cos(ang * o.ribs), 1.5);
      const collar = smooth(0.845, 0.885, r);
      const valley = collar * Math.pow(1 - rib, 0.8);
      const seamAO = 1 - smooth(0.635, 0.585, r);
      // shell: anodised rust paint-metal
      const tone = (fbm(gx * 0.012, gy * 0.012, 2, o.seed + 17) - 0.5) * 0.14;
      const rimWear = smooth(0.90, 1.0, r) * (0.45 + 0.55 * vnoise(ang * 7.3 + 3.1, r * 40, o.seed + 23));
      const ribWear = collar * smooth(0.55, 0.92, rib) * smooth(0.45, 0.8, fbm(gx * 0.09, gy * 0.09, 2, o.seed + 29)) * 0.55;
      const wear = sat((rimWear * 0.9 + ribWear) * 0.9);
      const dirt = 1 - 0.42 * valley - 0.28 * seamAO - 0.10 * smooth(6, 0, edR);
      const s = (1 + tone) * dirt;
      let ar = o.color[0] * s, ag = o.color[1] * s, ab = o.color[2] * s;
      let met = 0.62, rough = o.rough + valley * 0.22 + (vnoise(gx * 0.3, gy * 0.3, o.seed + 31) - 0.5) * 0.07;
      let cc = o.cc * (1 - valley * 0.7) * (1 - seamAO * 0.6);
      let ccR = o.ccRough + valley * 0.18;
      if (wear > 0.001) {
        // worn-through bare aluminium on knurl crests / rim
        ar = mix(ar, o.metalCol[0], wear); ag = mix(ag, o.metalCol[1], wear); ab = mix(ab, o.metalCol[2], wear);
        met = mix(met, 1, wear); rough = mix(rough, 0.28, wear); cc = mix(cc, 0.05, wear);
      }
      // insert + pins
      const dp = pinAt(lx, ly);
      const isPin = dp < pinR ? 1 : 0;
      const pinEdge = smooth(pinR + 1.6, pinR - 0.2, dp);
      let ia = 0.026, ig = 0.026, ib = 0.024, iMet = 0.04, iRough = 0.42, iCC = 0.18, iAO = 1 - 0.55 * pinEdge - 0.25 * smooth(0, 0.08, r - 0.50);
      if (isPin) {
        const glow = 0.85 + 0.15 * sat(1 - dp / pinR);
        ia = 0.72 * glow; ig = 0.50 * glow; ib = 0.19 * glow;
        iMet = 1; iRough = 0.24; iCC = 0; iAO = 1 - 0.25 * smooth(pinR - 1.5, pinR, dp);
      }
      out[0] = mix(ia, ar, shoulder); out[1] = mix(ig, ag, shoulder); out[2] = mix(ib, ab, shoulder);
      out[3] = mix(iMet, met, shoulder);
      out[4] = clamp(mix(iRough, rough, shoulder), 0.10, 0.95);
      out[5] = mix(iAO, 1 - 0.16 * seamAO - 0.14 * smooth(5, 0, edR) - valley * 0.22, shoulder);
      out[6] = mix(iCC, cc, shoulder);
      out[7] = ccR;
    };
    return bake({ cssW: W, cssH: H, dpr: o.dpr, offX: o.offX, offY: o.offY, sdf, height, material: mat, exposure: o.exposure, debugAt: o.debugAt });
  }

  Object.assign(api, {
    microPeel, paintSurface, framedPanel, plasticButton, bakeliteKnob,
    speakerGrille, paperSheet, steelScrew, panelConnector, PLASTIC
  });
})(typeof window !== 'undefined' ? window : globalThis);
