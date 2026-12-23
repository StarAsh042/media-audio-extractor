/* KX-9 concept v5 — bake all PBR surfaces into canvases and place them. */
(function () {
  'use strict';
  const P = window.PBR;
  const stage = document.getElementById('stage');
  const lin = P.lin;

  function add(cv, x, y, z, filter) {
    cv.style.left = x + 'px';
    cv.style.top = y + 'px';
    if (z != null) cv.style.zIndex = z;
    if (filter) cv.style.filter = filter;
    stage.appendChild(cv);
    return cv;
  }
  const KEY_SHADOW = 'drop-shadow(0 3px 3px rgba(0,0,0,.6)) drop-shadow(0 1px 1px rgba(0,0,0,.5))';
  const BIG_SHADOW = 'drop-shadow(0 5px 5px rgba(0,0,0,.62)) drop-shadow(0 1px 2px rgba(0,0,0,.55))';

  try {
    // ---------------- casing ----------------
    add(P.paintSurface({
      cssW: 1512, cssH: 928, dpr: 1, offX: 44, offY: 36,
      radius: 22, bevelW: 4.0, bevelH: 3.4,
      color: lin(70, 88, 78), rough: 0.44, cc: 0.16, ccRough: 0.34,
      wearW: 20, wearAmt: 1.0, wearSeed: 23, seed: 14, tone: 0.12,
      grime: 0.18, edgeAO: 0.12
    }), 44, 36, 2);

    // ---------------- khaki panels (320 / 780 / 292) ----------------
    add(P.framedPanel({
      cssW: 320, cssH: 828, dpr: 1, offX: 84, offY: 96,
      frame: 7, radius: 7, innerRadius: 3.2,
      khaki: lin(142, 127, 93), khakiRough: 0.42, khakiCC: 0.14, khakiCCRough: 0.36,
      frameCol: [0.56, 0.58, 0.57], frameRough: 0.36,
      wearW: 7, wearAmt: 0.5, seed: 31, wearSeed: 67, grime: 0.24
    }), 84, 96, 4, 'drop-shadow(0 2px 2px rgba(0,0,0,.5))');

    add(P.framedPanel({
      cssW: 292, cssH: 828, dpr: 1, offX: 1228, offY: 96,
      frame: 7, radius: 7, innerRadius: 3.2,
      khaki: lin(142, 127, 93), khakiRough: 0.42, khakiCC: 0.14, khakiCCRough: 0.36,
      frameCol: [0.56, 0.58, 0.57], frameRough: 0.36,
      wearW: 7, wearAmt: 0.5, seed: 35, wearSeed: 71, grime: 0.24
    }), 1228, 96, 4, 'drop-shadow(0 2px 2px rgba(0,0,0,.5))');

    add(P.framedPanel({
      cssW: 780, cssH: 828, dpr: 1, offX: 424, offY: 96,
      frame: 8, radius: 7, innerRadius: 3.2,
      khaki: lin(62, 74, 66), khakiRough: 0.44, khakiCC: 0.12, khakiCCRough: 0.36,
      frameCol: [0.50, 0.52, 0.51], frameRough: 0.38,
      wearW: 9, wearAmt: 0.7, seed: 47, wearSeed: 89, grime: 0.26
    }), 424, 96, 4, 'drop-shadow(0 2px 2px rgba(0,0,0,.5))');

    // ---------------- chart paper ----------------
    const paper = P.paperSheet({
      cssW: 712, cssH: 432, dpr: 1, offX: 458, offY: 178,
      color: lin(230, 218, 190), radius: 1.2, bow: 0.010
    });
    paper.style.filter = 'drop-shadow(0 2px 4px rgba(0,0,0,.55))';
    document.getElementById('paperHolder').appendChild(paper);

    // ---------------- speaker grille ----------------
    add(P.speakerGrille({
      cssW: 224, cssH: 224, dpr: 1, offX: 1262, offY: 272,
      holePitch: 6.4, holeRatio: 0.30, bezelFrac: 0.115,
      bezelColor: lin(64, 80, 70), plateColor: lin(42, 51, 46), seed: 44
    }), 1262, 272, 12, 'drop-shadow(0 8px 10px rgba(0,0,0,.5)) drop-shadow(0 2px 2px rgba(0,0,0,.5))');

    // ---------------- knobs ----------------
    add(P.bakeliteKnob({
      cssW: 128, cssH: 128, dpr: 1, offX: 1310, offY: 558,
      ribs: 46, ribDepth: 0.050, color: lin(64, 37, 23), cc: 0.60
    }), 1310, 558, 12, 'drop-shadow(0 9px 9px rgba(0,0,0,.6)) drop-shadow(0 2px 2px rgba(0,0,0,.5))');

    add(P.bakeliteKnob({
      cssW: 80, cssH: 80, dpr: 1, offX: 1044, offY: 646,
      ribs: 38, ribDepth: 0.048, color: lin(62, 35, 22), cc: 0.52
    }), 1044, 646, 12, 'drop-shadow(0 6px 6px rgba(0,0,0,.6))');

    // ---------------- output trim knob (patch section) ----------------
    add(P.bakeliteKnob({
      cssW: 88, cssH: 88, dpr: 1, offX: 122, offY: 630,
      ribs: 40, ribDepth: 0.048, color: lin(62, 35, 22), cc: 0.56
    }), 122, 630, 12, 'drop-shadow(0 7px 7px rgba(0,0,0,.6)) drop-shadow(0 2px 2px rgba(0,0,0,.5))');

    // ---------------- keys ----------------
    function key(x, y, w, h, color, radius, bevelW, bevelH, crown, shadow) {
      const cv = P.plasticButton({
        cssW: w, cssH: h, dpr: 1, offX: x, offY: y,
        color: color, radius: radius, bevelW: bevelW, bevelH: bevelH, crown: crown
      });
      add(cv, x, y, 18, shadow || KEY_SHADOW);
      return cv;
    }
    key(112, 246, 142, 46, P.PLASTIC.cream, 6.5, 2.8, 2.1, 0.75);
    key(264, 246, 112, 46, P.PLASTIC.dark, 6.5, 2.8, 2.1, 0.75);
    key(454, 118, 140, 32, P.PLASTIC.cream, 5, 2.2, 1.6, 0.55);
    key(602, 118, 88, 32, P.PLASTIC.dark, 5, 2.2, 1.6, 0.55);
    key(464, 656, 40, 40, P.PLASTIC.dark, 7, 2.4, 1.9, 0.55);
    key(512, 650, 68, 54, P.PLASTIC.red, 9, 3.0, 2.3, 0.85, BIG_SHADOW);
    key(588, 656, 40, 40, P.PLASTIC.dark, 7, 2.4, 1.9, 0.55);
    key(636, 656, 40, 40, P.PLASTIC.dark, 7, 2.4, 1.9, 0.55);
    key(464, 806, 92, 36, P.PLASTIC.cream, 6, 2.4, 1.7, 0.5);
    key(564, 806, 92, 36, P.PLASTIC.dark, 6, 2.4, 1.7, 0.5);
    key(664, 806, 92, 36, P.PLASTIC.dark, 6, 2.4, 1.7, 0.5);
    key(764, 806, 92, 36, P.PLASTIC.dark, 6, 2.4, 1.7, 0.5);
    key(864, 806, 92, 36, P.PLASTIC.dark, 6, 2.4, 1.7, 0.5);
    key(1014, 810, 148, 64, P.PLASTIC.red, 9, 3.0, 2.3, 0.85, BIG_SHADOW);

    // source key labels (icons + text)
    const label = document.createElement('div');
    label.className = 'keycap';
    label.style.cssText = 'left:112px;top:246px;width:142px;height:46px;color:#2a2e25;font-size:10.5px;font-weight:700;letter-spacing:.11em';
    label.innerHTML = '<svg width="15" height="13" viewBox="0 0 15 13"><path d="M1.2 3.1h4.4l1.4 1.7h6.8v6.6a1 1 0 0 1-1 1H2.2a1 1 0 0 1-1-1z" fill="none" stroke="#2a2e25" stroke-width="1.5" stroke-linejoin="round"/></svg>Open File';
    stage.appendChild(label);

    const label2 = document.createElement('div');
    label2.className = 'keycap';
    label2.style.cssText = 'left:264px;top:246px;width:112px;height:46px;color:#e7dabb;font-size:10.5px;font-weight:600;letter-spacing:.09em';
    label2.innerHTML = '<svg width="14" height="14" viewBox="0 0 14 14"><path d="M5.6 8.4 8.4 5.6M4.2 10.8 2.8 12.2a2.4 2.4 0 0 1-3.4-3.4l2.4-2.4M9.8 3.2l1.4-1.4a2.4 2.4 0 0 1 3.4 3.4l-2.4 2.4" fill="none" stroke="#e7dabb" stroke-width="1.5" stroke-linecap="round"/></svg>From URL';
    stage.appendChild(label2);

    // ---------------- screws / rivets ----------------
    function screw(cx, cy, size, angle, seed) {
      add(P.steelScrew({ size: size, dpr: 1, offX: cx - size / 2, offY: cy - size / 2, angle: angle, seed: seed }),
        cx - size / 2, cy - size / 2, 30, 'drop-shadow(0 2px 2px rgba(0,0,0,.55))');
    }
    screw(66, 58, 17, 0.55, 61); screw(1534, 58, 17, 1.15, 62);
    screw(66, 942, 17, 0.2, 63); screw(1534, 942, 17, 0.9, 64);
    screw(88, 100, 11, 0.7, 65); screw(400, 100, 11, 1.2, 66);
    screw(88, 920, 11, 0.3, 67); screw(400, 920, 11, 1.0, 68);
    screw(428, 100, 11, 0.5, 69); screw(1200, 100, 11, 1.3, 70);
    screw(428, 920, 11, 0.2, 71); screw(1200, 920, 11, 0.8, 72);
    screw(1232, 100, 11, 0.6, 73); screw(1516, 100, 11, 1.1, 74);
    screw(1232, 920, 11, 0.35, 75); screw(1516, 920, 11, 0.95, 76);
  } catch (err) {
    window.onerror('bake: ' + err.message, '', 0, 0);
    throw err;
  }
})();
