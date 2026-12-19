/* KX-9 concept v5 — vector overlays: chart paper print, VU meters, dials, pointers, DATA tag. */
(function () {
  'use strict';
  const stage = document.getElementById('stage');
  const NS = 'http://www.w3.org/2000/svg';

  // ============================ chart paper print ============================
  function paperSVG() {
    const W = 712, H = 432, x0 = 44, x1 = 668, yT = 46, yB = 370, yc = 208;
    let s = '';

    // sprocket holes on both paper margins
    let holes = '';
    for (let y = 12; y < H - 4; y += 16.8) {
      holes += `<circle cx="12" cy="${y.toFixed(1)}" r="3.3" fill="#1b221d"/>` +
               `<circle cx="12" cy="${y.toFixed(1)}" r="3.3" fill="none" stroke="rgba(92,104,88,.35)" stroke-width=".7"/>` +
               `<circle cx="700" cy="${y.toFixed(1)}" r="3.3" fill="#1b221d"/>` +
               `<circle cx="700" cy="${y.toFixed(1)}" r="3.3" fill="none" stroke="rgba(92,104,88,.35)" stroke-width=".7"/>`;
    }
    s += holes;
    s += `<line x1="27.5" y1="0" x2="27.5" y2="${H}" stroke="rgba(74,86,70,.28)" stroke-width="1"/>`;
    s += `<line x1="684.5" y1="0" x2="684.5" y2="${H}" stroke="rgba(74,86,70,.28)" stroke-width="1"/>`;

    // printed header / footer
    s += `<g fill="#4b5948" font-family="Bahnschrift,Segoe UI,sans-serif" font-weight="600" font-size="8" letter-spacing="2">` +
      `<text x="${x0}" y="27">KX-9 RECORDER · CH 1</text>` +
      `<text x="${x1}" y="27" text-anchor="end">CHART 50 mm/s</text>` +
      `<text x="${x0}" y="414">REC 0714</text>` +
      `<text x="${x1}" y="414" text-anchor="end">TIME (s)</text>` +
      `</g>`;

    // grid
    let grid = '';
    for (let i = 0; i <= 12; i++) {
      const x = x0 + i * 52;
      grid += `<line x1="${x}" y1="${yT}" x2="${x}" y2="${yB}" stroke="rgba(58,72,58,${i % 2 === 0 ? '.20' : '.10'})" stroke-width="1"/>`;
    }
    for (let i = 0; i <= 12; i++) {
      const y = yT + i * 27;
      const mid = i === 6;
      grid += `<line x1="${x0}" y1="${y}" x2="${x1}" y2="${y}" stroke="rgba(58,72,58,${mid ? '.34' : i % 3 === 0 ? '.18' : '.10'})" stroke-width="${mid ? 1.3 : 1}"/>`;
    }
    s += grid;

    // soft RMS band
    const N = 420;
    function rnd(i) { const v = Math.sin(i * 127.1 + 311.7) * 43758.5453; return v - Math.floor(v); }
    function envAt(t) {
      const bursts = [[0.10, 0.045, 0.28], [0.20, 0.05, 0.55], [0.33, 0.045, 0.38], [0.45, 0.07, 0.78],
                      [0.58, 0.035, 0.42], [0.68, 0.06, 0.88], [0.81, 0.05, 0.55], [0.92, 0.035, 0.30]];
      let e = 0.055;
      for (let k = 0; k < bursts.length; k++) {
        const b = bursts[k];
        e += b[2] * Math.exp(-Math.pow((t - b[0]) / b[1], 2));
      }
      return Math.min(e, 1);
    }
    const top = [], bot = [], rmsT = [], rmsB = [];
    for (let i = 0; i <= N; i++) {
      const t = i / N;
      const x = x0 + (x1 - x0) * t;
      const env = envAt(t);
      const grain = 0.32 + 0.68 * (0.52 * rnd(i) + 0.48 * Math.abs(Math.sin(i * 0.72 + Math.sin(i * 0.11) * 2.2)));
      const a = Math.min(1, env * grain);
      const y = a * 86;
      top.push([x, yc - y]);
      bot.push([x, yc + y * 0.92]);
      const r = env * 52;
      rmsT.push([x, yc - r]);
      rmsB.push([x, yc + r * 0.92]);
    }
    function poly(pts, close, ycLine) {
      let p = 'M' + pts[0][0].toFixed(1) + ',' + pts[0][1].toFixed(1);
      for (let i = 1; i < pts.length; i++) p += 'L' + pts[i][0].toFixed(1) + ',' + pts[i][1].toFixed(1);
      return p;
    }
    const rmsPath = poly(rmsT) + 'L' + rmsB.slice().reverse().map(p => p[0].toFixed(1) + ',' + p[1].toFixed(1)).join('L') + 'Z';
    const wavPath = poly(top) + 'L' + bot.slice().reverse().map(p => p[0].toFixed(1) + ',' + p[1].toFixed(1)).join('L') + 'Z';
    s += `<path d="${rmsPath}" fill="rgba(74,94,76,.13)"/>`;
    s += `<path d="${wavPath}" fill="#303e34" fill-opacity=".90" stroke="#26332b" stroke-width=".7" stroke-linejoin="round"/>`;

    // trim region 0–15 s
    const trimX = x0 + (15 / 30) * (x1 - x0);
    s += `<rect x="${x0}" y="${yT}" width="${trimX - x0}" height="${yB - yT}" fill="rgba(176,86,30,.07)"/>`;
    s += `<line x1="${x0}" y1="40" x2="${trimX}" y2="40" stroke="#a9581f" stroke-width="1.6" opacity=".85"/>`;
    s += `<line x1="${x0}" y1="40" x2="${x0}" y2="380" stroke="#a9581f" stroke-width="1.4" opacity=".8"/>`;
    s += `<line x1="${trimX}" y1="40" x2="${trimX}" y2="380" stroke="#a9581f" stroke-width="1.4" opacity=".8"/>`;
    s += `<rect x="${x0 - 6}" y="32" width="12" height="9" rx="2" fill="#a9581f"/>`;
    s += `<rect x="${trimX - 6}" y="32" width="12" height="9" rx="2" fill="#a9581f"/>`;
    s += `<text x="${x0 + 10}" y="58" fill="#9a511d" font-family="Bahnschrift,Segoe UI,sans-serif" font-weight="700" font-size="8.2" letter-spacing="1.3">TRIM 00:00–00:15</text>`;

    // playhead at 12.4 s
    const phx = x0 + (12.4 / 30) * (x1 - x0);
    s += `<line x1="${phx.toFixed(1)}" y1="38" x2="${phx.toFixed(1)}" y2="378" stroke="#b23a24" stroke-width="1.5"/>`;
    s += `<polygon points="${(phx - 5).toFixed(1)},34 ${(phx + 5).toFixed(1)},34 ${phx.toFixed(1)},43" fill="#b23a24"/>`;
    s += `<text x="${(phx + 8).toFixed(1)}" y="51" fill="#a63a24" font-family="Cascadia Mono,Consolas,monospace" font-weight="700" font-size="8.4">00:12.4</text>`;

    // ruler ticks + time labels
    for (let i = 0; i <= 12; i++) {
      const x = x0 + i * 52;
      const major = i % 2 === 0;
      s += `<line x1="${x}" y1="${yB}" x2="${x}" y2="${yB + (major ? 9 : 5)}" stroke="#4d5a4a" stroke-width="${major ? 1.3 : 1}" opacity=".8"/>`;
      if (major) {
        s += `<text x="${x}" y="398" text-anchor="middle" fill="#4d5a4a" font-family="Cascadia Mono,Consolas,monospace" font-weight="600" font-size="8.2">${i * 2.5}</text>`;
      }
    }
    s += `<line x1="${x0}" y1="${yB}" x2="${x1}" y2="${yB}" stroke="rgba(58,72,58,.5)" stroke-width="1"/>`;

    return `<svg width="${W}" height="${H}" viewBox="0 0 ${W} ${H}" style="position:absolute;left:0;top:0;z-index:2;pointer-events:none">${s}</svg>`;
  }
  document.getElementById('paperHolder').insertAdjacentHTML('beforeend', paperSVG());

  // ============================ VU meters ============================
  function vuMeter(angleDeg, ch) {
    const cx = 75, cy = 103, R = 84;
    let ticks = '';
    for (let i = 0; i <= 20; i++) {
      const a = (-52 + i * 5.2) * Math.PI / 180;
      const major = i % 2 === 0;
      const r0 = R - (major ? 10 : 6);
      const col = i >= 10 ? '#9c3722' : '#3a4438';
      ticks += `<line x1="${(cx + Math.sin(a) * r0).toFixed(1)}" y1="${(cy - Math.cos(a) * r0).toFixed(1)}" x2="${(cx + Math.sin(a) * R).toFixed(1)}" y2="${(cy - Math.cos(a) * R).toFixed(1)}" stroke="${col}" stroke-width="${major ? 1.5 : 1}" opacity=".9"/>`;
    }
    const a1 = -2 * Math.PI / 180, a2 = 52 * Math.PI / 180;
    ticks += `<path d="M ${(cx + Math.sin(a1) * R).toFixed(1)} ${(cy - Math.cos(a1) * R).toFixed(1)} A ${R} ${R} 0 0 1 ${(cx + Math.sin(a2) * R).toFixed(1)} ${(cy - Math.cos(a2) * R).toFixed(1)}" fill="none" stroke="#9c3722" stroke-width="2" opacity=".55"/>`;
    const labels = [[-52, '−20'], [-34, '−10'], [-24, '−7'], [-16, '−5'], [-8, '−3'], [0, '0'], [12, '+3']];
    let labs = '';
    for (let i = 0; i < labels.length; i++) {
      const a = labels[i][0] * Math.PI / 180;
      const rr = R - 23;
      const x = cx + Math.sin(a) * rr, y = cy - Math.cos(a) * rr;
      const red = labels[i][0] >= 0;
      labs += `<text x="${x.toFixed(1)}" y="${(y + 2.8).toFixed(1)}" text-anchor="middle" fill="${red ? '#8a3422' : '#3c4639'}" font-family="Bahnschrift,Segoe UI,sans-serif" font-weight="600" font-size="8.2">${labels[i][1]}</text>`;
    }
    const na = angleDeg * Math.PI / 180;
    const nx1 = cx + Math.sin(na) * 11, ny1 = cy - Math.cos(na) * 11;
    const nx2 = cx + Math.sin(na) * (R - 8), ny2 = cy - Math.cos(na) * (R - 8);
    const needle = `<line x1="${nx1.toFixed(1)}" y1="${ny1.toFixed(1)}" x2="${nx2.toFixed(1)}" y2="${ny2.toFixed(1)}" stroke="#6d2a1b" stroke-width="1.7" stroke-linecap="round"/>` +
      `<line x1="${(nx1 + 1.1).toFixed(1)}" y1="${(ny1 + 1.1).toFixed(1)}" x2="${(nx2 + 1.1).toFixed(1)}" y2="${(ny2 + 1.1).toFixed(1)}" stroke="rgba(0,0,0,.28)" stroke-width=".8"/>`;
    return `<svg width="119" height="89" viewBox="0 0 150 112" preserveAspectRatio="xMidYMid meet" style="display:block;filter:drop-shadow(0 4px 4px rgba(0,0,0,.5)) drop-shadow(0 1px 1px rgba(0,0,0,.5))">
      <defs>
        <linearGradient id="bez${ch}" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#45483f"/><stop offset=".45" stop-color="#22261f"/><stop offset="1" stop-color="#31352d"/></linearGradient>
        <radialGradient id="face${ch}" cx=".42" cy=".28" r=".9"><stop offset="0" stop-color="#f7efd8"/><stop offset=".7" stop-color="#eadfc2"/><stop offset="1" stop-color="#d8c9a5"/></radialGradient>
        <linearGradient id="glass${ch}" x1="0" y1="0" x2=".7" y2="1"><stop offset="0" stop-color="rgba(255,255,255,.20)"/><stop offset=".55" stop-color="rgba(255,255,255,.02)"/><stop offset="1" stop-color="rgba(255,255,255,0)"/></linearGradient>
      </defs>
      <rect x=".5" y="0" width="149" height="110" rx="7" fill="url(#bez${ch})" stroke="#0b0e0c" stroke-width="1"/>
      <rect x="6" y="5" width="138" height="100" rx="4" fill="url(#face${ch})"/>
      <rect x="6" y="5" width="138" height="100" rx="4" fill="none" stroke="rgba(0,0,0,.5)" stroke-width="1"/>
      ${ticks}${labs}${needle}
      <circle cx="${cx}" cy="${cy}" r="3.1" fill="#2a2c27" stroke="rgba(255,255,255,.3)" stroke-width=".7"/>
      <rect x="7" y="6" width="136" height="98" rx="4" fill="url(#glass${ch})"/>
      <text x="12" y="97" fill="#4a5445" opacity=".65" font-family="Bahnschrift,Segoe UI,sans-serif" font-weight="700" font-size="10.5">${ch}</text>
      <text x="138" y="97" text-anchor="end" fill="#4a5445" opacity=".55" font-family="Bahnschrift,Segoe UI,sans-serif" font-weight="600" font-size="7.5" letter-spacing="1">VU</text>
    </svg>`;
  }
  document.getElementById('vuL').innerHTML = vuMeter(-14, 'L');
  document.getElementById('vuR').innerHTML = vuMeter(-6, 'R');

  // ============================ monitor dial ticks + pointers ============================
  function monitorDial() {
    const cx = 146, cy = 526;
    let s = '';
    for (let i = 0; i <= 10; i++) {
      const a = (135 + i * 27) * Math.PI / 180;
      const major = i % 2 === 0;
      const r0 = major ? 72 : 76, r1 = 83;
      s += `<line x1="${(cx + Math.cos(a) * r0).toFixed(1)}" y1="${(cy + Math.sin(a) * r0).toFixed(1)}" x2="${(cx + Math.cos(a) * r1).toFixed(1)}" y2="${(cy + Math.sin(a) * r1).toFixed(1)}" stroke="#2b3128" stroke-width="${major ? 1.7 : 1.1}" opacity=".62"/>`;
      if (major) {
        const rr = 94;
        s += `<text x="${(cx + Math.cos(a) * rr).toFixed(1)}" y="${(cy + Math.sin(a) * rr + 2.8).toFixed(1)}" text-anchor="middle" fill="#2b3128" opacity=".62" font-family="Bahnschrift,Segoe UI,sans-serif" font-weight="600" font-size="7.8">${i}</text>`;
      }
    }
    const pa = 333 * Math.PI / 180;
    const x1 = cx + Math.cos(pa) * 24, y1 = cy + Math.sin(pa) * 24;
    const x2 = cx + Math.cos(pa) * 53, y2 = cy + Math.sin(pa) * 53;
    s += `<line x1="${(x1 + 1.6).toFixed(1)}" y1="${(y1 + 1.8).toFixed(1)}" x2="${(x2 + 1.6).toFixed(1)}" y2="${(y2 + 1.8).toFixed(1)}" stroke="rgba(0,0,0,.5)" stroke-width="4.2" stroke-linecap="round"/>`;
    s += `<line x1="${x1.toFixed(1)}" y1="${y1.toFixed(1)}" x2="${x2.toFixed(1)}" y2="${y2.toFixed(1)}" stroke="#eadfbe" stroke-width="3.4" stroke-linecap="round"/>`;
    return `<svg width="292" height="828" viewBox="0 0 292 828" style="position:absolute;left:1228px;top:96px;z-index:13;pointer-events:none">${s}</svg>`;
  }
  stage.insertAdjacentHTML('beforeend', monitorDial());

  function jogPointer() {
    const cx = 40, cy = 40;
    const a = 62 * Math.PI / 180;
    const x1 = cx + Math.cos(a) * 11, y1 = cy + Math.sin(a) * 11;
    const x2 = cx + Math.cos(a) * 28, y2 = cy + Math.sin(a) * 28;
    return `<svg width="80" height="80" viewBox="0 0 80 80" style="position:absolute;left:1044px;top:646px;z-index:13;pointer-events:none">
      <line x1="${(x1 + 1.2).toFixed(1)}" y1="${(y1 + 1.4).toFixed(1)}" x2="${(x2 + 1.2).toFixed(1)}" y2="${(y2 + 1.4).toFixed(1)}" stroke="rgba(0,0,0,.55)" stroke-width="3.4" stroke-linecap="round"/>
      <line x1="${x1.toFixed(1)}" y1="${y1.toFixed(1)}" x2="${x2.toFixed(1)}" y2="${y2.toFixed(1)}" stroke="#eadfbe" stroke-width="2.6" stroke-linecap="round"/>
    </svg>`;
  }
  stage.insertAdjacentHTML('beforeend', jogPointer());

  // ============================ DATA cloth tag ============================
  document.getElementById('dataTag').innerHTML = `
    <svg width="36" height="232" viewBox="0 0 36 232" style="display:block">
      <defs><linearGradient id="tagbg" x1="0" y1="0" x2="1" y2="1">
        <stop offset="0" stop-color="#78804f"/><stop offset=".5" stop-color="#666e44"/><stop offset="1" stop-color="#4e5634"/>
      </linearGradient></defs>
      <rect x="1" y="1" width="34" height="230" rx="3" fill="url(#tagbg)" stroke="#39412a" stroke-width="1.4"/>
      <rect x="4.5" y="4.5" width="27" height="223" rx="2" fill="none" stroke="#e7dcb8" stroke-width=".9" stroke-dasharray="3 3" opacity=".45"/>
      <text x="18" y="18" text-anchor="middle" fill="#efe4c4" font-family="Bahnschrift,Segoe UI,sans-serif" font-weight="700" font-size="6.5" letter-spacing="1.2" opacity=".8">CH1</text>
      <text x="18" y="126" transform="rotate(90 18 126)" text-anchor="middle" fill="#f0e5c6" font-family="Bahnschrift,Segoe UI,sans-serif" font-weight="700" font-size="25" letter-spacing="6">DATA</text>
      <text x="18" y="218" text-anchor="middle" fill="#efe4c4" font-family="Bahnschrift,Segoe UI,sans-serif" font-weight="700" font-size="6.5" letter-spacing="1.2" opacity=".75">KX9</text>
    </svg>`;

  // ============================ patch trim dial (ticks, labels, pointer) ============================
  function patchDial() {
    const cx = 166, cy = 674, SWEEP = 270, START = 135;
    let s = '';
    for (let i = 0; i <= 16; i++) {
      const a = (START + i * (SWEEP / 16)) * Math.PI / 180;
      const major = i % 4 === 0;
      const r0 = major ? 56 : 59.5, r1 = 64;
      s += `<line x1="${(cx + Math.cos(a) * r0).toFixed(1)}" y1="${(cy + Math.sin(a) * r0).toFixed(1)}" x2="${(cx + Math.cos(a) * r1).toFixed(1)}" y2="${(cy + Math.sin(a) * r1).toFixed(1)}" stroke="#2b3128" stroke-width="${major ? 1.7 : 1.1}" opacity=".68"/>`;
      if (major) {
        const label = i === 0 ? '−12' : i === 4 ? '−6' : i === 8 ? '0' : i === 12 ? '+6' : '+12';
        const rr = 73;
        s += `<text x="${(cx + Math.cos(a) * rr).toFixed(1)}" y="${(cy + Math.sin(a) * rr + 2.6).toFixed(1)}" text-anchor="middle" fill="#2b3128" opacity=".68" font-family="Bahnschrift,Segoe UI,sans-serif" font-weight="600" font-size="7.4">${label}</text>`;
      }
    }
    // pointer at 0 dB (straight up)
    const pa = (START + 8 * (SWEEP / 16)) * Math.PI / 180;
    const x1 = cx + Math.cos(pa) * 18, y1 = cy + Math.sin(pa) * 18;
    const x2 = cx + Math.cos(pa) * 40, y2 = cy + Math.sin(pa) * 40;
    s += `<line x1="${(x1 + 1.3).toFixed(1)}" y1="${(y1 + 1.5).toFixed(1)}" x2="${(x2 + 1.3).toFixed(1)}" y2="${(y2 + 1.5).toFixed(1)}" stroke="rgba(0,0,0,.5)" stroke-width="3.6" stroke-linecap="round"/>`;
    s += `<line x1="${x1.toFixed(1)}" y1="${y1.toFixed(1)}" x2="${x2.toFixed(1)}" y2="${y2.toFixed(1)}" stroke="#eadfbe" stroke-width="2.8" stroke-linecap="round"/>`;
    return `<svg width="1600" height="1000" viewBox="0 0 1600 1000" style="position:absolute;left:0;top:0;z-index:13;pointer-events:none">${s}</svg>`;
  }
  stage.insertAdjacentHTML('beforeend', patchDial());

  // ============================ line-out level ladder ============================
  const outBars = document.getElementById('outBars');
  if (outBars) {
    const hs = [5, 7, 9, 11, 10, 8, 11, 6, 9, 5];
    let html = '';
    for (let i = 0; i < hs.length; i++) {
      const lit = i < 7;
      const bg = lit
        ? 'linear-gradient(180deg, rgba(255,221,160,.95), rgba(240,160,70,.78))'
        : 'rgba(240,178,95,.20)';
      html += `<i style="display:block;width:4px;height:${hs[i]}px;border-radius:1px;background:${bg};opacity:${lit ? (0.55 + 0.045 * i).toFixed(3) : 0.9};box-shadow:${lit ? '0 0 5px rgba(240,160,70,.35)' : 'none'}"></i>`;
    }
    outBars.innerHTML = html;
  }
})();
