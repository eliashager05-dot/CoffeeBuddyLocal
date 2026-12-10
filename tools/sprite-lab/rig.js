// Coffee Buddy – Avatar-Rig (v4, Stil = Referenzbild). Läuft im Browser (window.Rig) und in Node.
// Starre Teile (Gesicht, Wuschelhaare, Rumpf, Hand, Ohr, Schuh, Tasse) sind Pixel für Pixel aus dem
// Referenzbild übernommen. Arme und Beine sind Gelenkketten und werden pro Frame gezeichnet.
// Alle übrigen Frisuren, Bärte und Kopfbedeckungen entstehen aus Formen mit demselben Farbschema.
(function (root) {
  "use strict";
  const W = 80, SIZE = W, GROUND = 76;
  const SKIN = 0, HAIR = 1, TOP = 2, PANTS = 3, SHOES = 4, ACC = 5;
  const MATS = ["skin", "hair", "top", "pants", "shoes", "accent"];
  const FX = {
    white: "#ffffff", eye: "#1c1418", mouth: "#8c3b2e", tongue: "#e8787a",
    mug1: "#fffbef", mug2: "#e4dbd4", mug3: "#b0a5aa", mugO: "#4a3a3e", coffee: "#54342c",
    gl1: "#f2fbff", gl2: "#bfe3f2", gl3: "#7fbcd9", glO: "#3d6f8e",
    cig1: "#fbf7f0", cig2: "#cfc4b8", cigF: "#e0a35c", ember: "#f2643a",
    br1: "#f6d28e", br2: "#d49a4e", brO: "#6e4420", lettuce: "#8fce6a", ham: "#e8787a",
    frame: "#2a2028", sun: "#2a2430", sunHi: "#5a5066", cord: "#f4f0ea",
    blush: "#f59a78", gold: "#f2c14e", gemR: "#d8434e", gemB: "#4a8ee0",
    spot: "#3a3436",
    beer1: "#f6c445", beer2: "#d9922a", beerHi: "#fde9a0", foam: "#fffdf4", beerO: "#7a4c1c",
    can1: "#f6f8fa", can2: "#cdd4da", canS: "#a7b0b8", canK: "#8c97a2", canO: "#3e4650",
    cola1: "#8a3e28", cola2: "#3a1c14", colaO: "#24140f", red: "#d8343c",
    mate1: "#f4c860", mate2: "#d2902e", mateO: "#5a3a14", mateL: "#f6e7a8", blue: "#3c64b4",
    tea: "#a8642a", teaStr: "#9c8a74",
    heartO: "#8c1c3a", heart1: "#ff9ab8", heart2: "#e8506e", red3d: "#e04a5a", cyan3d: "#3cb4e0", brow: "#6a3a24",
    lei1: "#f06a9a", lei2: "#fbd25a",
    dough1: "#e8b070", doughO: "#7a4a24", icing: "#f28cb4", icingHi: "#fcc6dc",
    cone1: "#e8b468", cone2: "#c88a40", scoop1: "#f6a6b8", scoop2: "#8a5236", scoopO: "#5a2e2a",
    cheese: "#f8d054", cheeseHi: "#fdeaa0", sauce: "#d8502e", crust: "#d9984a",
    cocktail1: "#ffa24a", cocktail2: "#f0603e", lime: "#9ad04a",
    wine1: "#9c2042", wine2: "#6a1430", wineHi: "#d8607a", champ1: "#f8e08a", champ2: "#e8c050",
    shake1: "#f8c8d8", shake2: "#e898b4", boba: "#3a2420", mtea1: "#e8c8a0", mtea2: "#c8a070", oj1: "#ffb030", oj2: "#f08a1c",
    syr1: "#e8f4fa", syrL: "#7ad0e8", syrO: "#4a5a68", needle: "#c8d0d8", screen: "#6ac0f0", screenHi: "#c8ecff",
    crois1: "#f0b860", crois2: "#c87c34", ban1: "#fbe36a", ban2: "#e0b838", banO: "#7a5a1c",
    lip: "#c8283c", avi1: "#6a5040", avi2: "#4a3428", ski1: "#ffb040", ski2: "#e86a2a",
  };
  const FXN = Object.keys(FX), fx = n => 64 + FXN.indexOf(n);
  const code = (mat, tone) => 1 + mat * 8 + tone;
  const matOf = c => (c && c < 64 ? (c - 1) >> 3 : -1), toneOf = c => (c - 1) & 7;

  // ---------- Farben ----------
  // Die Standardfarben benutzen exakt die Töne der Referenz; jede andere Farbe bekommt eine berechnete Rampe.
  const REF_RAMPS = {
    "#fccc8c": ["#fde4c0", "#fccc8c", "#f6ae74", "#e08654", "#5e2a22"],
    "#663d31": ["#86493a", "#663d31", "#4c2b25", "#38211f", "#1e1317"],
    "#3c74a4": ["#4a84b6", "#3c74a4", "#2d5886", "#24406c", "#18234a"],
    "#62a6ba": ["#74b6c8", "#62a6ba", "#3e6a8c", "#2c4a70", "#1e2d50"],
    "#335a86": ["#3f6a98", "#335a86", "#26426a", "#1c3054", "#151e3e"],
  };
  function hexToHsl(hex) {
    const n = parseInt(hex.slice(1), 16); let r = (n >> 16 & 255) / 255, g = (n >> 8 & 255) / 255, b = (n & 255) / 255;
    const mx = Math.max(r, g, b), mn = Math.min(r, g, b); let h = 0, s = 0; const l = (mx + mn) / 2;
    if (mx !== mn) { const d = mx - mn; s = l > .5 ? d / (2 - mx - mn) : d / (mx + mn); h = mx === r ? (g - b) / d + (g < b ? 6 : 0) : mx === g ? (b - r) / d + 2 : (r - g) / d + 4; h *= 60; }
    return [h, s * 100, l * 100];
  }
  function hslToRgb(h, s, l) {
    s /= 100; l /= 100; const k = n => (n + h / 30) % 12, a = s * Math.min(l, 1 - l);
    const f = n => Math.round(255 * (l - a * Math.max(-1, Math.min(k(n) - 3, Math.min(9 - k(n), 1)))));
    return [f(0), f(8), f(4)];
  }
  const hexRgb = hex => { const n = parseInt(hex.slice(1), 16); return [n >> 16 & 255, n >> 8 & 255, n & 255]; };
  const toward = (h, t, deg) => { const d = ((t - h + 540) % 360) - 180; return Math.abs(d) <= deg ? t : (h + Math.sign(d) * deg + 360) % 360; };
  const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
  function ramp(hex) {   // -> [hell, basis, schatten, tief, kontur]
    hex = hex.toLowerCase();
    if (REF_RAMPS[hex]) return REF_RAMPS[hex].map(hexRgb);
    const [h, s, l] = hexToHsl(hex), k = l < 30 ? 0.55 : 1;
    return [
      hslToRgb(toward(h, 55, 6), s * 0.92, clamp(l + (l > 70 ? 7 : 9), 0, 96)),
      hslToRgb(h, s, l),
      hslToRgb(toward(h, 250, 8), s * 0.9, clamp(l - 11 * k, 4, 100)),
      hslToRgb(toward(h, 250, 13), s * 0.82, clamp(l - 20 * k, 3, 100)),
      hslToRgb(toward(h, 250, 20), clamp(s * 0.6 + 10, 12, 55), clamp(l * 0.4, 7, 24)),
    ];
  }

  // ---------- Pixelraster aus der Referenz (Ursprung der Referenz liegt bei x=20, y=11) ----------
  const OX = 20, OY = 11;
  const CH = { a: code(SKIN, 0), b: code(SKIN, 1), c: code(SKIN, 2), d: code(SKIN, 3), D: code(SKIN, 4),
    1: code(HAIR, 0), 2: code(HAIR, 1), 3: code(HAIR, 2), 4: code(HAIR, 3), 5: code(HAIR, 4), H: code(HAIR, 4), h: code(HAIR, 0),
    T: code(TOP, 0), U: code(TOP, 1), V: code(TOP, 2), X: code(TOP, 4), P: code(PANTS, 1), Q: code(PANTS, 2), R: code(PANTS, 4),
    F: code(SHOES, 1), G: code(SHOES, 4), e: fx("eye"), m: fx("mouth"), u: fx("mug1"), v: fx("mug2"), x: fx("mug3"), y: fx("mugO"), k: fx("coffee") };
  const REF_HAIR = [   // Zeile 0..23, Spalte 0..34
    ".........................55........", ".............5555555555..535.......", ".............5222233344555325......",
    "..............542333333445425......", "..........5555322333344334425555...", ".........54422222333333334455445...",
    "........5422222223333334444443335..", "......5522222222234333333345444445.", "......4222422212244343333444444455.",
    ".......54422212344323333444334445..", "........52222234423233454433444445.", ".......532433344444224554434444445.",
    "......53344344551422451544444444435", "......544454455..4344...54444444435", ".......5551555...554....54444444445",
    ".........5.......5.......5545444445", ".........................555455445.", "..........................54455545.",
    "..........................55555555.", "..........................555...55.", "..........................55....5..",
    "................................5..", "...............................45..", "...............................5...",
  ];
  const REF_FACE = [   // ab Referenz-Zeile 16, Spalte 9
    "DdHHHbbbbbHHHbbb...", "Dhhhhdbbbbhhhdbbd..", ".Dbbbbbbbbbbbbbbb..", ".Dbeebbbbbeebbbbc..", ".Dbeebbbbbeebbbbc..",
    ".Dbeebcbbbeebbbbcdc", ".Dbbbdbbbbbbbbbbcdd", ".Dbbbdbbbbbbbbbccdd", ".DbbbbdbbbbbbbbcddD", ".DdbbbbmmmbbbbccdD.",
    "..DdbbbbbbbbbccdD..", "...DdbbbbbbccddD...", "....DDdddddddddd...",
  ];
  const REF_EAR = ["DdbdD", "dddcD", "ddccD", "ddcD.", "cccD.", "DDD.."];                 // ab Zeile 19, Spalte 28
  const REF_TORSO = [   // ab Zeile 28, Spalte 15
    "..........XXX.", "DDDDDDddddXXV.", "XVVXdddddXVVV.", "XUVXcccdXVUUU.", "XUUVXXXVUUUUU.", "XUUUUUUUUUUUV.", "XUUUUUUUUUUUV.",
    "XUUUUUUUUUUVX.", "XUUUUUUUUUUVX.", "XUUUUUUUUUUVX.", "XUUUUUUUUUVVX.", "XUUUUUUUUUUVX.", "XUUUUUUUUUUVX.", "XUUUUUUUUUVVVX",
    "XVUUUUUUUVVXVX", "XVVUUUUVVVVVVX", "XVVVUUUUUUUVVX", "XUVVVVVUUUVVVX",
  ];
  const REF_HAND = [".DbcccDD", "DcabbbdD", "DcdbbbdD", "DdDcbcDD", ".DDccDD.", "..DDDD.."];
  const REF_SHOE = [".....GFFFFG.", "..GGGFFFFFG.", ".GFFFFFFFFG.", "GFFFFFFFFFFG", "GFFFFFFFFFFG", "GGGGGGGGGGGG"];
  const SHOE_HEEL = ["......GFFFG.", ".GGGGFFFFFG.", "GFFFFFFFFFG.", "GFFFFFFFFFFG", ".GGFFFFFFFFG", "...GGGGGGGGG"];   // Spitze angehoben
  const SHOE_TOE = [".......GFFG.", "....GGGFFFFG", "..GGFFFFFFFG", ".GFFFFFFFFFG", "GFFFFFFFFGG.", "GGGGGGGGG..."];    // Ferse angehoben
  const SHOE_POSES = [REF_SHOE, SHOE_HEEL, SHOE_TOE];
  // Schuhstellungen 3–6: der flache Schuh um den Knöchel gedreht, für Füße in der Luft – 3/4 = Spitze 45°/90° angehoben, 5/6 = gesenkt (Wert: Achteldrehung)
  const SHOE_TURN = [0, 0, 0, 1, 2, 7, 6];
  const REF_MUG = ["...yyyyyyy.", "..yxvuuuuxy", "..yxkkkkkxy", ".yyuuuuuuxy", "yuyuuuuuuxy", "yuyuuuuuuxy", "yuyuuuuuuxy", "yuyuuuuuuxy", ".yyuuuuuuxy", "..yuuuuuuxy", "..yxuuuuvxy", "...yyyyyyy."];
  function stamp(T, rows, x0, y0, o) {
    o = o || {};
    for (let r = 0; r < rows.length; r++) {
      const y = y0 + r; if (y < 0 || y >= W || (o.minRow != null && r < o.minRow)) continue;
      const row = rows[r];
      for (let c = 0; c < row.length; c++) {
        let k = (o.key || CH)[row[c]]; if (!k) continue;
        const x = x0 + c; if (x < 0 || x >= W) continue;
        if (o.stripe != null && matOf(k) === TOP && toneOf(k) !== 4 && ((y - o.stripe) % 4 + 4) % 4 < 2) k = code(ACC, toneOf(k));
        T[y * W + x] = k;
      }
    }
  }

  // ---------- Masken ----------
  const mk = () => new Uint8Array(W * W);
  const inb = (x, y) => x >= 0 && y >= 0 && x < W && y < W;
  const set = (m, x, y, v = 1) => { x = Math.round(x); y = Math.round(y); if (inb(x, y)) m[y * W + x] = v; };
  function rect(m, x0, y0, x1, y1, v = 1) { for (let y = Math.round(y0); y <= Math.round(y1); y++) for (let x = Math.round(x0); x <= Math.round(x1); x++) if (inb(x, y)) m[y * W + x] = v; }
  function disc(m, cx, cy, r, v = 1) { for (let y = Math.floor(cy - r); y <= Math.ceil(cy + r); y++) for (let x = Math.floor(cx - r); x <= Math.ceil(cx + r); x++) if (inb(x, y) && (x - cx) ** 2 + (y - cy) ** 2 <= r * r) m[y * W + x] = v; }
  function capsule(m, x0, y0, x1, y1, r, v = 1) {
    const dx = x1 - x0, dy = y1 - y0, L = dx * dx + dy * dy || 1;
    for (let y = Math.floor(Math.min(y0, y1) - r); y <= Math.ceil(Math.max(y0, y1) + r); y++)
      for (let x = Math.floor(Math.min(x0, x1) - r); x <= Math.ceil(Math.max(x0, x1) + r); x++) {
        if (!inb(x, y)) continue;
        const t = clamp(((x - x0) * dx + (y - y0) * dy) / L, 0, 1), qx = x0 + t * dx, qy = y0 + t * dy;
        if ((x - qx) ** 2 + (y - qy) ** 2 <= r * r) m[y * W + x] = v;
      }
  }
  function tri(m, ax, ay, bx, by, cx, cy, v = 1) {
    const sg = (px, py, qx, qy, rx, ry) => (px - rx) * (qy - ry) - (qx - rx) * (py - ry);
    for (let y = Math.floor(Math.min(ay, by, cy)); y <= Math.ceil(Math.max(ay, by, cy)); y++)
      for (let x = Math.floor(Math.min(ax, bx, cx)); x <= Math.ceil(Math.max(ax, bx, cx)); x++) {
        if (!inb(x, y)) continue;
        const d1 = sg(x, y, ax, ay, bx, by), d2 = sg(x, y, bx, by, cx, cy), d3 = sg(x, y, cx, cy, ax, ay);
        if (!((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0))) m[y * W + x] = v;
      }
  }
  function shift(m, dx, dy) { if (!dx && !dy) return m; const o = mk(); for (let y = 0; y < W; y++) for (let x = 0; x < W; x++) if (m[y * W + x] && inb(x + dx, y + dy)) o[(y + dy) * W + x + dx] = m[y * W + x]; return o; }
  const px = (T, x, y, c) => { if (inb(x, y)) T[y * W + x] = c; };

  // ---------- Shader für berechnete Teile ----------
  const N4 = [[1, 0], [-1, 0], [0, 1], [0, -1]];
  const hash = (x, y) => { const s = Math.sin(x * 127.1 + y * 311.7) * 43758.5453; return s - Math.floor(s); };
  // Kontur am Rand, Schattenband unten rechts, sonst Grundton (wie Arme und Hose in der Referenz)
  function paint(T, M, mat, o) {
    o = o || {}; const hl = o.hl ?? 0, sh = o.sh ?? 1, soft = !!o.soft, hair = !!o.hair;
    const run = (x, y, dx, dy) => { let k = 1; while (k < 9 && inb(x + dx * k, y + dy * k) && M[(y + dy * k) * W + x + dx * k]) k++; return k; };
    const res = [];
    for (let y = 0; y < W; y++) for (let x = 0; x < W; x++) {
      const p = y * W + x, v = M[p]; if (!v) continue;
      let edge = false, allOver = true, allSame = true;
      for (const [dx, dy] of N4) {
        const nx = x + dx, ny = y + dy;
        if (!inb(nx, ny)) { edge = true; allOver = false; allSame = false; continue; }
        if (!M[ny * W + nx]) { edge = true; if (!T[ny * W + nx]) allOver = false; if (matOf(T[ny * W + nx]) !== mat) allSame = false; }
      }
      let tone = 1;
      // am Gelenk (merge) verschmilzt das Teil mit dem gleichfarbigen Nachbarn: weiche Schattenkante statt Kontur
      if (edge && o.merge && allSame && (x - o.merge[0]) ** 2 + (y - o.merge[1]) ** 2 <= o.merge[2] ** 2) tone = 2;
      else if (edge) tone = soft && allOver ? 3 : 4;
      else if (v === 2) tone = 3; else if (v === 3) tone = 0;
      else if (hair) {
        // große Farbflächen von hell (oben links) nach dunkel (unten rechts), in 2x2-Blöcken gebrochen wie die Strähnen der Referenz
        const u = ((x - 40.5) * 0.55 + (y - 24) * 0.83) / 15 + (hash(x >> 1, y >> 1) - 0.5) * 0.55;
        tone = u < -0.3 ? 1 : u < 0.3 ? 2 : 3;
        if (tone === 1 && hash(x * 3, y * 7) < 0.05) tone = 0;
        if (Math.min(run(x, y, 1, 0), run(x, y, 0, 1)) - 1 <= 1 && tone < 3) tone++;
      } else {
        const dark = Math.min(run(x, y, 1, 0), run(x, y, 0, 1)) - 1, light = Math.min(run(x, y, -1, 0), run(x, y, 0, -1)) - 1;
        if (dark <= sh) tone = 2; else if (hl && light <= hl) tone = 0;
      }
      let mm = mat;
      if (o.stripe != null && tone !== 4 && ((y - o.stripe) % 4 + 4) % 4 < 2) mm = ACC;
      res.push(p, code(mm, tone));
    }
    for (let i = 0; i < res.length; i += 2) T[res[i]] = res[i + 1];
  }

  // ---------- Geometrie (Blick nach links, 3/4-Ansicht; Werte aus der Referenz gemessen) ----------
  const HC = [40.5, 27.5];
  const inSkull = (x, y, g = 0) => Math.pow(Math.abs((x - HC[0]) / (11 + g)), 2.6) + Math.pow(Math.abs((y - HC[1]) / (12 + g)), 2.6) <= 1;
  const SH_F = [33.8, 44], SH_N = [49.3, 43.3], HIP_F = [38.5, 58], HIP_N = [45.5, 60];
  const UA = 7.5, FA = 7, TH = 5, SN = 5, ARM_R = 3.2, LEG_R = 3.7;
  const rad = d => d * Math.PI / 180, dir = a => [-Math.sin(rad(a)), Math.cos(rad(a))];   // 0° = unten, 90° = nach vorn (links)
  function limb(o, a1, a2, l1, l2) { const d1 = dir(a1), j = [o[0] + d1[0] * l1, o[1] + d1[1] * l1], d2 = dir(a1 + a2); return [j, [j[0] + d2[0] * l2, j[1] + d2[1] * l2], d2]; }

  // ---------- Frisuren ----------
  const HAIRSTYLES = {
    messy: { label: "Wuschelig" }, short: { label: "Kurz" }, sidepart: { label: "Seitenscheitel" }, quiff: { label: "Tolle" },
    buzz: { label: "Raspelkurz" }, curly: { label: "Locken" }, afro: { label: "Afro" }, bob: { label: "Bob" }, long: { label: "Lang" },
    wavy: { label: "Wellen" }, braid: { label: "Flechtzopf" }, pigtails: { label: "Zöpfe" },
    ponytail: { label: "Zopf" }, bun: { label: "Dutt" }, spacebuns: { label: "Space-Buns" }, mohawk: { label: "Irokese" }, spiky: { label: "Stachelig" },
    mullet: { label: "Vokuhila" }, bowl: { label: "Topfschnitt" }, undercut: { label: "Undercut" }, curtains: { label: "Mittelscheitel" },
    dreads: { label: "Dreadlocks" }, topknot: { label: "Samurai-Knoten" }, sides: { label: "Halbglatze" }, none: { label: "Glatze" },
  };
  function cap(m, g, fringe, nape, backX = 45) {
    for (let y = 4; y < 54; y++) for (let x = 18; x < 66; x++)
      if (inSkull(x, y, g) && (x <= backX ? y <= fringe(x) : y <= nape(x))) m[y * W + x] = 1;
  }
  // Lange Frisuren als Pixelraster wie REF_HAIR (Ursprung OX/OY), enthalten ihren Stirnschatten selbst (Hauttöne a–D);
  // K, L, M = Haargummi in Akzentfarbe (hell, Basis, Kontur). Ab DRAPE_ROW (Brusthöhe) liegen sie auch über den Armen.
  const HAIR_KEY = { ...CH, K: code(ACC, 0), L: code(ACC, 1), M: code(ACC, 4) };
  const HAIR_GRIDS = {
    long: [   // Lang: Mittelscheitel, vorn bis über die Schulter
      "",
      "",
      "",
      "...............555555555",
      ".............5524432334255",
      "...........55332443323334255",
      "..........5223314422111134245",
      ".........522311144232111224245",
      "........52221112443332331222245",
      ".......5122111224433323332222445",
      ".......512211344cc44322333222245",
      ".......5221114cc..cc422333221245",
      ".......522114c......c42333322245",
      ".......52213c........c443332224355",
      "......51223c..........cc4322224345",
      "......51224.............c434424345",
      "......51224..............4344243445",
      "......51224..............4344244445",
      "......52224..............4344444445",
      "......52234..............434..c..45",
      "......52334..............434.....45",
      "......52334..............434.....445",
      "......52334..............434....4445",
      "......52334..............434....4445",
      "......52334..............434...44445",
      "......52334..............434.4444445",
      "......52334..............434c4444445",
      "......52335..............44444444445",
      "......523325................44444445",
      "......5233235...............44444445",
      "......52332335..................4445",
      "......52333334...................445",
      "......52333344...................445",
      ".......5333444...................445",
      ".......5333444...................445",
      ".......5333444...................445",
      "........543444....................45",
      "........543444....................45",
      "........543444....................45",
      ".........53444....................45",
      ".........5344.....................45",
      "..........54......................45",
      "..................................5",
      "..................................5",
    ],
    wavy: [   // Wellen: viel Volumen, gewellt bis zur Brust
      "",
      "",
      "..................555",
      ".............5555533355555",
      "...........55223442333433355",
      ".........552222344111334333355",
      "........51122222441111222333335",
      ".......5212211224422332222233335",
      "......521121112344223333222233335",
      "......521211123244223333342223335",
      ".....52212112234cc4233333432233335",
      ".....5211111224c..c423333442223335",
      ".....521111144c....c44333442223333555",
      ".....5211113cc......cc433432223333445",
      ".....531213c..........c43432223333445",
      ".....531224............c4433333444445",
      "......52224.............c434444444445",
      ".....522334..............44444444445",
      ".....532334..............44444444445",
      ".....532224..............444..c..45",
      "....5333224..............444.....45",
      "....5333114..............444.....45",
      "....5222114..............444....4445",
      "....5222114..............434....4445",
      "....5222114..............434...444445",
      "....5222114..............434.44444445",
      "....5222124..............444c44444445",
      ".....5311224.............444444444445",
      ".....53222234...............444444445",
      ".....522333335..............444444445",
      "......523333345.................44445",
      "......533333444..................4445",
      ".....5333444444..................445",
      ".....5433444444..................445",
      ".....5433334444..................45",
      "....5444333334...................45",
      "....5444223334....................5",
      "....5333223334....................45",
      "....5333223334....................45",
      "....5333223334....................45",
      "....5333223334....................445",
      "....5333233334....................445",
      ".....5422333344...................445",
      "......5333334.....................555",
      ".......55544",
    ],
    braid: [   // Flechtzopf: vorn über die Schulter, Haargummi in Akzentfarbe
      "",
      "",
      "",
      "................5555555",
      ".............5554422334555",
      "...........55332442223234455",
      "..........5223324411111334445",
      ".........522331144111111244445",
      "........52221111442222311224445",
      ".......5122111224422223322224435",
      ".......512211324cc42222323224445",
      ".......52211144c..c4422322223445",
      ".......522114cc....cc42322322445",
      ".......52213c........c432232244355",
      "......51223c..........c44222244345",
      "......51224............cc434444345",
      "......51224..............434444345",
      "......51224..............434444445",
      "......52224..............434444445",
      "......52234..............434..c..45",
      ".....512334..............434.....45",
      ".....512334..............434.....45",
      "......52334..............434....445",
      "......52334..............434....445",
      "......52334..............434...445",
      "......52334..............434.4445",
      ".......5334..............444c445",
      ".......53324................445",
      ".......533234...............55",
      "........53235",
      ".......511224",
      ".......5222234",
      "........541114",
      "........5222224",
      ".......5113334",
      ".......511224",
      ".......522334",
      "........511224",
      "........522234",
      ".......511124",
      "......5222224",
      ".......54KLL4",
      "........53234",
      "........53234",
      "........54344",
      ".........544",
    ],
    pigtails: [   // Zöpfe: zwei Zöpfe auf Ohrhöhe, Haargummis in Akzentfarbe
      "",
      "",
      "",
      "................5555555",
      ".............5554432333555",
      "...........55223442323333255",
      "..........5122234412122333325",
      ".........512221244122122233325",
      "........51121122442232322223325",
      ".......5212111334422323332223245",
      ".......521211234cc42322333223325",
      ".......51111144c..c4422333222325",
      ".......511114cc....cc42333322325",
      ".......51113c........c4333322325",
      "......52113c..........c4432223245",
      "......52114............cc433332445",
      "......52114..............433332445",
      "......52114..............433335445",
      "......52114..............43345.545",
      "......52114..............434.....5",
      "......52114..............434.....5",
      "......53114..............434.....45",
      "......5313...............434....445",
      "......5313...............434....445",
      ".......5K3...............434....5K5",
      "......5LLL3..............434....5LL5",
      "......5LLL3..............444c...5LL5",
      ".....52MMM5.....................5MM35",
      ".....533435.....................52335",
      "....52333345....................523345",
      "....52233435....................4223345",
      "...522223334....................4222345",
      "...522222234....................4222235",
      "...522122234.....................412225",
      "...512112224.....................411225",
      "...512112224.....................4112225",
      "....52112224.....................4122235",
      "....52122234.....................322225",
      "....5222234.......................42235",
      ".....523344.......................43345",
      ".....533344.......................53445",
      "......5345.........................545",
      ".......55...........................5",
    ],
  };
  const DRAPE_ROW = 29;
  const hairCache = {};
  function hairMasks(style) {
    if (hairCache[style]) return hairCache[style];
    const f = mk(); let b = null, ear = true, ref = null, drape = false;
    switch (style) {
      case "messy": ref = REF_HAIR; break;
      case "long": case "wavy": case "braid": case "pigtails": ref = HAIR_GRIDS[style]; drape = true; break;
      case "short": cap(f, 2, x => 25, x => 34); break;
      case "sidepart": cap(f, 2, x => Math.round(21 + (x - 29) * 0.4), x => 34); for (let i = 0; i < 6; i++) set(f, 33 + i, 17 + i, 2); break;
      case "quiff": cap(f, 2, x => 23, x => 34); disc(f, 33, 17.5, 5); disc(f, 39, 16.5, 4.6); disc(f, 29.5, 20, 3); break;
      case "buzz": cap(f, 1, x => 23, x => 33); break;
      case "curly":
        cap(f, 2, x => 25, x => 36);
        for (const [cx, cy] of [[28, 23], [30, 18], [35, 15], [41, 14], [47, 15], [51, 18], [54, 23], [54, 29], [53, 34], [32, 25], [37, 26], [42, 25], [46, 27]]) disc(f, cx, cy, 2.9);
        break;
      case "afro":
        for (let y = 4; y < 48; y++) for (let x = 20; x < 64; x++)
          if ((x - 41.5) ** 2 + (y - 25) ** 2 <= 15.6 ** 2 && !(inSkull(x, y, 0) && x <= 45 && y > 25) && !(y > 38 && x < 48) && !(x < 30 && y > 33)) f[y * W + x] = 1;
        ear = false; break;
      case "bob": cap(f, 2, x => 25, x => 42); rect(f, 27, 24, 29, 40); ear = false; break;
      case "ponytail": cap(f, 2, x => Math.round(23 + (x - 29) * 0.2), x => 34); capsule(f, 54, 24, 58, 32, 3); capsule(f, 58, 32, 57, 41, 2.5); break;
      case "bun": cap(f, 2, x => 24, x => 34); disc(f, 47, 13.5, 4.4); break;
      case "spacebuns": cap(f, 2, x => Math.round(23 + (x - 29) * 0.2), x => 34); disc(f, 32.5, 12.5, 4.4); disc(f, 50, 13, 4.8); set(f, 32.5, 12.5, 3); set(f, 49, 12, 3); break;
      case "mohawk":   // Kamm vom Stirnansatz bis zum Hinterkopf, Seiten rasiert; Fächer aus Strähnen mit leichten Zacken
        for (let a = 136; a >= 26; a -= 2) {
          const c = Math.cos(rad(a)), s = Math.sin(rad(a)), r = 16.5 + (a % 16 < 8 ? 1.5 : 0);
          capsule(f, 40.5 + 10.5 * c, 27.5 - 11.5 * s, 40.5 + r * c, 27.5 - (r + 1) * s, 1.6);
        }
        break;
      case "spiky":   // kurz mit spitzen Zacken rundherum
        cap(f, 2, x => 24, x => 34);
        for (const a of [165, 140, 115, 90, 65, 40, 15]) {
          const c = Math.cos(rad(a)), s = Math.sin(rad(a)), c0 = Math.cos(rad(a - 11)), s0 = Math.sin(rad(a - 11)), c1 = Math.cos(rad(a + 11)), s1 = Math.sin(rad(a + 11));
          tri(f, 40.5 + 12 * c0, 27.5 - 13 * s0, 40.5 + 12 * c1, 27.5 - 13 * s1, 40.5 + 19 * c, 27.5 - 20 * s);
        }
        break;
      case "mullet":   // vorne kurz, hinten lang bis auf die Schultern
        cap(f, 2, x => 24, x => 34); capsule(f, 52, 26, 55, 40, 4); capsule(f, 55, 38, 58, 44, 2.4); capsule(f, 51, 36, 52, 44, 2.2); break;
      case "bowl": cap(f, 2.5, x => 26, x => 37); for (let x = 28; x <= 45; x += 3) set(f, x, 25, 2); break;   // Topfschnitt: gerader Pony bis zu den Brauen
      case "undercut":   // oben lang und zur Seite gekämmt, Seiten raspelkurz (dunkler)
        cap(f, 1, x => 26, x => 31);
        for (let y = 22; y < 40; y++) for (let x = 18; x < 66; x++) if (f[y * W + x]) f[y * W + x] = 2;
        cap(f, 2.4, x => 21, x => 21); capsule(f, 30, 19, 47, 14.5, 3.4); disc(f, 29.5, 21.5, 2.4); break;
      case "curtains":   // Mittelscheitel, Strähnen fallen zu beiden Seiten in die Stirn
        cap(f, 2, x => Math.round(19 + Math.abs(x - 37) * 0.6), x => 35);
        for (let y = 15; y <= 19; y++) set(f, 37, y, 2); break;
      case "dreads":   // Dreadlocks: dicke Strähnen hängen bis auf die Schultern
        cap(f, 2, x => 24, x => 34);
        for (const [x0, y0, x1, y1] of [[30, 22, 29, 33], [33, 21, 32.5, 26], [49, 30, 50, 44], [52.5, 27, 54, 45], [56, 25, 58.5, 42]]) {
          capsule(f, x0, y0, x1, y1, 1.7);
          for (let k = 2; k < 12; k += 3) set(f, x0 + (x1 - x0) * k / 12, y0 + (y1 - y0) * k / 12, 2);   // Wülste
        }
        break;
      case "topknot": cap(f, 1, x => 23, x => 33); disc(f, 48, 12.5, 3.6); capsule(f, 47, 15, 46, 18, 2); set(f, 47, 16, 3); set(f, 48, 11, 3); break;   // Samurai-Knoten auf dem Hinterkopf
      case "sides": for (let y = 26; y <= 36; y++) for (let x = 46; x < 58; x++) if (inSkull(x, y, 1.5) && x >= 46 + Math.max(0, 30 - y) * 1.3) f[y * W + x] = 1; break;
    }
    return (hairCache[style] = { front: f, back: b, ear, ref, drape });
  }

  // clip: ab dieser Zeile abwärts bleiben die Haare sichtbar, darüber verdeckt sie die Kopfbedeckung
  const HATS = { none: { label: "Keine" }, beanie: { label: "Mütze", clip: 25 }, pompom: { label: "Bommelmütze", clip: 25 }, cap: { label: "Cap", clip: 25 },
    tophat: { label: "Zylinder", clip: 22 }, cowboy: { label: "Cowboyhut", clip: 22 }, crown: { label: "Krone", clip: 22 }, chef: { label: "Kochmütze", clip: 22 },
    santa: { label: "Weihnachtsmütze", clip: 25 }, party: { label: "Partyhut" }, headband: { label: "Stirnband" }, bow: { label: "Schleife" }, headphones: { label: "Kopfhörer" },
    catears: { label: "Katzenohren" }, wizard: { label: "Zauberhut", clip: 22 }, viking: { label: "Wikingerhelm", clip: 23 }, beret: { label: "Baskenmütze" },
    halo: { label: "Heiligenschein" }, bucket: { label: "Fischerhut", clip: 25 }, pirate: { label: "Piratenhut", clip: 22 }, flowers: { label: "Blumenkranz" },
    antlers: { label: "Rentiergeweih" }, propeller: { label: "Propellermütze", clip: 24 } };
  const PHONE_CUP = ["..OOOO..", ".ODHAAO.", "ODDHAAAO", "ODDAAAAO", "ODDAAAAO", "ODDAASAO", "ODDAAASO", "ODDAASSO", "ODDASSSO", ".ODSSSO.", "..OOOO.."];
  const PHONE_KEY = { O: code(ACC, 4), A: code(ACC, 1), H: code(ACC, 0), S: code(ACC, 2), D: code(ACC, 3) };
  const NECK_KEY = { O: code(ACC, 4), A: code(ACC, 1), S: code(ACC, 3), w: fx("cord") };
  const NECK = { none: { label: "Nichts" }, scarf: { label: "Schal" }, tie: { label: "Krawatte" }, bowtie: { label: "Fliege" }, badge: { label: "Ausweis" }, necklace: { label: "Kette" }, diamonds: { label: "Diamantkette" },
    lei: { label: "Blumenkette" }, cape: { label: "Umhang" }, bandana: { label: "Halstuch" }, medal: { label: "Medaille" },
    pearls: { label: "Perlenkette" }, bell: { label: "Glöckchen" }, whistle: { label: "Trillerpfeife" }, camera: { label: "Kamera" } };
  const DIAMOND_KEY = { o: fx("glO"), a: fx("white"), b: fx("gl2"), c: fx("gl3") };
  const HEART_KEY = { o: fx("heartO"), a: fx("heart1"), b: fx("heart2") };
  const SKULL_KEY = { w: fx("white"), e: fx("eye") }, ANTLER_KEY = { o: fx("brO"), a: fx("br2"), b: fx("br1") }, PROP_KEY = { r: fx("gemB"), b: fx("gold"), o: fx("frame") };
  const AVIATOR_KEY = { o: fx("gold"), w: fx("white"), a: fx("avi1"), b: fx("avi2") }, CATEYE_KEY = { o: code(ACC, 3), p: code(ACC, 1) }, PIXEL_KEY = { o: fx("eye"), w: fx("white") };
  const SWEAT_KEY = { o: fx("glO"), a: fx("gl1"), b: fx("gl2") };
  const WHISTLE_KEY = { o: fx("canO"), a: fx("can1"), b: fx("canS") }, CAMERA_KEY = { o: fx("frame"), a: fx("canS"), s: fx("can1"), g: fx("glO"), h: fx("gl2") };
  const HERO_KEY = { o: code(ACC, 4), a: code(ACC, 1), w: fx("white") }, TUX_KEY = { o: fx("frame"), A: code(ACC, 1) }, SPORRAN_KEY = { o: fx("brO"), a: fx("br1"), b: fx("br2") };
  const BUNNY_KEY = { o: fx("mug3"), a: fx("ham") };
  const MEDAL_KEY = { o: fx("beerO"), g: fx("gold"), h: fx("beerHi"), s: fx("beer2"), a: fx("beerHi"), b: fx("gold") };
  const EXTRAS = { none: { label: "Nichts" }, freckles: { label: "Sommersprossen" }, blush: { label: "Rote Wangen" }, earring: { label: "Ohrring" }, plaster: { label: "Pflaster" },
    scar: { label: "Narbe" }, warpaint: { label: "Kriegsbemalung" }, mole: { label: "Schönheitsfleck" }, piercing: { label: "Nasenpiercing" },
    lashes: { label: "Wimpern" }, lipstick: { label: "Lippenstift" }, whiskers: { label: "Schnurrhaare" }, teardrop: { label: "Tränen-Tattoo" },
    eyebags: { label: "Augenringe" }, sweat: { label: "Schweißtropfen" } };
  const BEARDS = { none: { label: "Kein Bart" }, stubble: { label: "Stoppeln" }, mustache: { label: "Schnurrbart" }, goatee: { label: "Kinnbart" }, full: { label: "Vollbart" },
    handlebar: { label: "Zwirbelbart" }, sideburns: { label: "Koteletten" }, chinstrap: { label: "Kinnriemen" }, longbeard: { label: "Rauschebart" },
    pencil: { label: "Oberlippenbärtchen" }, soulpatch: { label: "Unterlippenbart" }, vandyke: { label: "Van Dyke" }, viking: { label: "Wikingerbart" } };
  const GLASSES = { none: { label: "Keine" }, round: { label: "Rund" }, square: { label: "Eckig" }, sun: { label: "Sonnenbrille" }, monocle: { label: "Monokel" }, patch: { label: "Augenklappe" },
    heart: { label: "Herzbrille" }, anaglyph: { label: "3D-Brille" }, browline: { label: "Hornbrille" }, visor: { label: "Cyber-Visor" },
    aviator: { label: "Pilotenbrille" }, cateye: { label: "Katzenaugenbrille" }, ski: { label: "Skibrille" }, pixel: { label: "Pixel-Brille" } };
  const TOPS = { sweater: { label: "Pulli" }, hoodie: { label: "Hoodie" }, tshirt: { label: "T-Shirt" }, shirt: { label: "Hemd" }, striped: { label: "Ringelpulli" }, cardigan: { label: "Strickjacke" },
    dress: { label: "Kleid" }, blazer: { label: "Sakko" }, overalls: { label: "Latzhose" }, apron: { label: "Schürze" }, gown: { label: "Prinzessinnenkleid" },
    flannel: { label: "Karohemd" }, polo: { label: "Poloshirt" }, croptop: { label: "Crop-Top" }, panther: { label: "Pinker Panther" }, cow: { label: "Kuh-Kostüm" },
    hawaii: { label: "Hawaiihemd" }, jersey: { label: "Trikot" }, labcoat: { label: "Laborkittel" }, dino: { label: "Dino-Kostüm" },
    tanktop: { label: "Tanktop" }, tuxedo: { label: "Smoking" }, superhero: { label: "Superheld" }, xmas: { label: "Weihnachtspulli" }, bathrobe: { label: "Bademantel" },
    maid: { label: "Maid-Outfit" } };
  // Kostüme haben eine feste Farbe (ersetzt die Oberteil-Farbe) und bedecken auch die Beine
  const COSTUMES = { panther: "#ec8fb5", cow: "#f4f0ea", dino: "#6cbf5a" };
  const PANTS_STYLES = { long: { label: "Lang" }, shorts: { label: "Kurz" }, skirt: { label: "Rock" }, lederhose: { label: "Lederhose" }, dolphin: { label: "Dolphin-Shorts" }, baggy: { label: "Baggy" },
    ripped: { label: "Zerrissene Jeans" }, cargo: { label: "Cargohose" }, flares: { label: "Schlaghose" }, tutu: { label: "Tutu" },
    camo: { label: "Tarnhose" }, jogger: { label: "Jogginghose" }, pajama: { label: "Pyjamahose" }, kilt: { label: "Schottenrock" } };
  const LEGWEAR = { none: { label: "Nichts" }, kneesocks: { label: "Kniestrümpfe" }, thighhighs: { label: "Overknees" }, furboots: { label: "Fellstiefel" },
    striped: { label: "Ringelstrümpfe" }, fishnet: { label: "Netzstrümpfe" }, rainboots: { label: "Gummistiefel" }, rollerskates: { label: "Rollschuhe" },
    sneakers: { label: "Turnschuhe" }, flipflops: { label: "Flip-Flops" }, sandals: { label: "Socken & Sandalen" }, slippers: { label: "Hasenpantoffeln" } };
  const SHIRT_COLLAR = [[[36, 41], [37, 41], [38, 41], [37, 42], [38, 42], [38, 43], [44, 41], [45, 41], [46, 41], [44, 42], [45, 42], [44, 43]],
    [[36, 42], [37, 43], [38, 44], [39, 43], [46, 42], [45, 43], [44, 44], [43, 43]]];   // Kragenspitzen hell, Schatten darunter
  const key = o => Object.fromEntries(Object.entries(o).map(([c, n]) => [c, fx(n)]));
  const ITEMS = {
    none: { label: "Nichts" },
    coffee: { label: "Kaffee", hold: [-8, -11], mouth: [-5, -6], grid: REF_MUG, key: CH, pose: [8, 82, 0.3], hideHand: true },
    water: { label: "Wasser", hold: [-4, -9], mouth: [-3, -6], key: key({ o: "glO", a: "gl1", b: "gl2", c: "gl3" }),
      grid: ["ooooooo", "oaaaaao", "oaaaaao", "oabbbco", "oabbbco", "oabbbco", "oabbbco", "obbbcco", ".ooooo."] },
    cigarette: { label: "Zigarette", hold: [-9, -2], mouth: [-5, -1], key: key({ e: "ember", a: "cig1", b: "cig2", f: "cigF", o: "mugO" }),
      grid: [".oooooooo.", "oeaaaaaffo", ".obbbbbffo", "..ooooooo."] },
    lunch: { label: "Mittagessen", hold: [-7, -7], mouth: [-5, -5], food: true, key: key({ o: "brO", a: "br1", b: "br2", l: "lettuce", h: "ham" }),
      grid: ["...oooooo.", "..oaaaaaao", ".oaaaaaabo", "ollllllllo", "ohhhhhhhho", "oabbbbbbbo", ".oooooooo."] },
    // Getränke: eins davon ist das Lieblingsgetränk (recipe.drink), das statt Wasser kommt
    beer: { label: "Bier", hold: [-4, -9], mouth: [-3, -6], key: key({ o: "beerO", f: "foam", a: "beer1", b: "beerHi", c: "beer2" }),
      grid: [".ff.ff.", "offfffo", "oaaaaco", "obaaaco", "oaabaco", "oaaaaco", "obaaaco", "oaaaaco", ".ooooo."] },
    monster: { label: "Monster Ultra White", hold: [-3, -9], mouth: [-2, -6], key: key({ o: "canO", s: "canS", w: "can1", g: "can2", k: "canK" }),
      grid: [".ssss.", "osssso", "owwwgo", "okwkgo", "okwkgo", "owkwgo", "owwwgo", "owwwgo", ".ssss."] },
    cola: { label: "Cola", hold: [-3, -10], mouth: [-2, -7], key: key({ o: "colaO", r: "red", a: "cola1", b: "cola2", l: "red", w: "white" }),
      grid: [".ooo.", ".oro.", ".oao.", "oabbo", "oabbo", "olllo", "olwlo", "oabbo", "oabbo", ".ooo."] },
    mate: { label: "Mate", hold: [-3, -10], mouth: [-2, -7], key: key({ o: "mateO", r: "blue", a: "mate1", b: "mate2", l: "mateL", w: "blue" }),
      grid: [".ooo.", ".oro.", ".oao.", "oabbo", "oabbo", "olllo", "olwlo", "oabbo", "oabbo", ".ooo."] },
    tea: { label: "Tee", hold: [-4, -8], mouth: [-3, -5], key: key({ o: "mugO", a: "mug1", b: "mug3", d: "tea", s: "teaStr", t: "gold" }),
      grid: ["oooooo..", "oddsdo..", "oaasaooo", "oattao.o", "oattao.o", "oaaabooo", "obbbbo..", ".oooo..."] },
    cocktail: { label: "Cocktail", hold: [-4, -10], mouth: [-3, -7], key: key({ r: "red", k: "brO", l: "lime", o: "glO", y: "cocktail1", z: "cocktail2", w: "gl1" }),
      grid: ["..rrr..", ".rrrrr.", "...k.l.", "ooooolo", "owyyyyo", ".oyzyo.", "..ozo..", "...o...", "...o...", ".ooooo."] },
    wine: { label: "Wein", hold: [-4, -10], mouth: [-3, -7], key: key({ o: "glO", w: "white", g: "gl1", h: "wineHi", r: "wine1", d: "wine2" }),
      grid: ["ooooooo", "owggggo", "ogggggo", "ohrrrdo", ".ohrdo.", "..ooo..", "...o...", "...o...", "...o...", ".ooooo."] },
    champagne: { label: "Sekt", hold: [-3, -11], mouth: [-2, -8], key: key({ o: "glO", f: "foam", c: "champ1", d: "champ2", w: "white" }),
      grid: ["ooooo", "offfo", "ocwdo", "occdo", "owcdo", "occdo", ".odo.", "..o..", "..o..", "..o..", ".ooo."] },
    milkshake: { label: "Milchshake", hold: [-4, -11], mouth: [-3, -8], key: key({ o: "glO", w: "cord", c: "mug2", p: "shake1", b: "shake2", r: "red", s: "white" }),
      grid: ["....rr.", "...r...", "..sswc.", ".swwwwc", "ooooooo", "opppppo", "opsppbo", "oppppbo", "opppbbo", ".opbbo.", "..ooo.."] },
    bubbletea: { label: "Bubble Tea", hold: [-4, -11], mouth: [-3, -8], key: key({ o: "glO", w: "gl1", s: "shake2", m: "mtea1", n: "mtea2", b: "boba" }),
      grid: ["....s..", "....s..", "..oosoo", ".owwsww", "ooooooo", "ommmmno", "ommmmno", "ommmmno", "obmbmbo", ".obbbo.", "..ooo.."] },
    juice: { label: "O-Saft", hold: [-4, -9], mouth: [-3, -6], key: key({ o: "glO", w: "white", j: "oj1", k: "oj2", a: "beerHi", b: "oj2" }),
      grid: [".....oo.", "....oabo", "oooooabo", "owjjjoo.", "ojjjjko.", "ojjjjko.", "ojjjjko.", "ojjjkko.", ".ooooo.."] },
    // Essen: wird beim Benutzen wie das Mittagessen gegessen
    donut: { label: "Donut", hold: [-6, -7], mouth: [-5, -5], food: true, key: key({ o: "doughO", d: "dough1", i: "icing", h: "icingHi", r: "red", b: "blue", y: "gold" }),
      grid: ["..ooooo..", ".oihiyio.", "oiriooibo", "oiio..oio", "odiiooido", ".odddddo.", "..ooooo.."] },
    icecream: { label: "Eis", hold: [-4, -11], mouth: [-3, -8], food: true, key: key({ o: "scoopO", p: "scoop1", w: "white", c: "scoop2", n: "brO", z: "cone1", y: "cone2" }),
      grid: ["..ooo..", ".oppwo.", "opppppo", "occccco", "onzyzno", ".nyzyn.", ".nzyzn.", "..nyn..", "..nzn..", "...n..."] },
    pizza: { label: "Pizza", hold: [-6, -7], mouth: [-5, -5], food: true, key: key({ o: "brO", r: "crust", c: "cheese", h: "cheeseHi", p: "sauce" }),
      grid: ["oooooooo", "orrrrrro", "ochcppco", ".occcpo.", ".opcco..", "..oco...", "..oo...."] },
    croissant: { label: "Croissant", hold: [-6, -6], mouth: [-5, -5], food: true, key: key({ o: "brO", a: "crois1", b: "crois2", h: "br1" }),
      grid: ["...ooo...", ".ooahboo.", "oaabahbao", "obao.obao", ".oo...oo."] },
    banana: { label: "Banane", hold: [-5, -9], mouth: [-4, -6], food: true, key: key({ o: "banO", a: "ban1", b: "ban2", t: "brO" }),
      grid: [".......t", "......oo", ".....oao", ".....oab", "....oaab", "o..oaabo", "ooaaabo.", ".obbbo..", "..ooo..."] },
    // Sonstiges: die Spritze piekst beim Benutzen in die Wange
    syringe: { label: "Spritze", hold: [-10, -2], mouth: [-8, -1], key: key({ o: "syrO", n: "needle", l: "syrL", a: "syr1", s: "canS" }),
      grid: ["...oooooooo.o.", "nnnolllllaaoso", "...olllllaaoso", "...oooooooo.o."] },
    phone: { label: "Handy", hold: [-4, -9], mouth: [-3, -7], key: key({ o: "frame", s: "screen", h: "screenHi", b: "canS" }),
      grid: ["ooooo", "ohsso", "oshso", "ossso", "ossso", "ossso", "ooboo", ".ooo."] },
    book: { label: "Buch", hold: [-6, -8], mouth: [-7, -8], key: key({ o: "frame", d: "wine2", r: "red", g: "gold", p: "cord" }),
      grid: ["ooooooo.", "odrrrrro", "odrgggro", "odrrrrro", "odrrrrro", "odrrrrro", "oopppppo", ".ooooooo"] },
    // Werkzeuge: werden entlang einer Richtung (dir) gezeichnet statt gestempelt und haben eine eigene Benutzen-Animation (ITEM_ANIMS)
    saber: { label: "Lichtschwert", hold: [0, 0], mouth: [0, 0], tool: true, dir: [0, -1], key: {}, grid: [] },
    rod: { label: "Angel", hold: [0, 0], mouth: [0, 0], tool: true, dir: [-0.6, -0.8], key: {}, grid: [] },
  };

  // Richtungen sind Pythagoras-Tripel (0.6/0.8), damit beide Ports Bit für Bit gleich runden
  // Fisch (Maul links in Zeile 2), zappelnd mit hochgeschlagener Schwanzflosse, kleiner springender Fisch im Teich
  const FISH = ["...oooo.....", "..obbbbo..oo", ".oebbbbbooto", "obbbbbbbbtto", ".owwwwwbooto", "..ooooo...oo"];
  const FISH_WIGGLE = ["...oooo...oo", "..obbbbo.oto", ".oebbbbboott", "obbbbbbbbto.", ".owwwwwboo..", "..ooooo....."];
  const FISH_LEAP = [".oo.o", "obbbo", ".oo.o"], FISH_KEY = { o: fx("doughO"), b: fx("oj1"), t: fx("oj2"), w: fx("cord"), e: fx("eye") };
  const Z_SMALL = ["ooo", ".o.", "ooo"], Z_BIG = ["oooo", "..o.", ".o..", "oooo"], BANG = ["o", "o", "o", ".", "o"];
  const POND = [10, 74];   // Mitte des Teichs vor den Füßen
  // Werkzeug-Maske entlang v ab dem Punkt (x, y): Kapsel von k0 bis k1 mit Radius r
  const toolMask = (x, y, v, k0, k1, r) => { const m = mk(); capsule(m, x + v[0] * k0, y + v[1] * k0, x + v[0] * k1, y + v[1] * k1, r); return m; };
  const edgeOf = (m, p) => { const x = p % W, y = (p / W) | 0; return N4.some(([dx, dy]) => !inb(x + dx, y + dy) || !m[(y + dy) * W + x + dx]); };
  const star = (T, x, y, arm) => { px(T, x, y, fx("white")); px(T, x - 1, y, arm); px(T, x + 1, y, arm); px(T, x, y - 1, arm); px(T, x, y + 1, arm); };   // Funkeln
  const unit = (x, y) => { const l = Math.sqrt(x * x + y * y); return [x / l, y / l]; };
  // hx, hy = Hand mit dem Werkzeug; ox, oy = Kopfversatz; nh = nahe Hand
  function drawTool(T, id, hx, hy, P, uy, ox, oy, nh) {
    const d = P.tool || ITEMS[id].dir;
    if (id === "saber") {   // Lichtschwert: Hieb-Bogen, summende Klinge in Akzentfarbe mit weißem Kern, Metallgriff
      if (P.trail) {   // Bogen zwischen alter und neuer Klingenrichtung, nur eine schmale Sichel außen; Nachglühen gepunktet
        const t = P.trail, mid = unit(t[0] + d[0], t[1] + d[1]), m = mk();
        tri(m, hx, hy, hx + t[0] * 16, hy + t[1] * 16, hx + mid[0] * 16, hy + mid[1] * 16); tri(m, hx, hy, hx + mid[0] * 16, hy + mid[1] * 16, hx + d[0] * 16, hy + d[1] * 16);
        for (let p = 0; p < W * W; p++) {
          const x = p % W, y = (p / W) | 0, r2 = (x - hx) ** 2 + (y - hy) ** 2;
          if (m[p] && r2 >= 121 && (!P.afterglow || (x + y) % 2 === 0)) T[p] = code(ACC, P.afterglow || r2 >= 225 ? 1 : 0);
        }
      }
      const glow = toolMask(hx, hy, d, 4, 16, P.hum ? 1.3 : 1.7), core = toolMask(hx, hy, d, 4, 16, 0.8);
      for (let p = 0; p < W * W; p++) if (glow[p]) T[p] = core[p] ? fx("white") : code(ACC, 0);
      const hilt = toolMask(hx, hy, d, -6, 3, 1.2);   // langer Griff für zwei Hände
      for (let p = 0; p < W * W; p++) if (hilt[p]) T[p] = fx(edgeOf(hilt, p) ? "canO" : "canS");
      px(T, Math.round(hx + d[0] * 3), Math.round(hy + d[1] * 3), fx("frame")); px(T, Math.round(hx - d[0] * 6), Math.round(hy - d[1] * 6), fx("canO"));
      const tx = Math.round(hx + d[0] * 16), ty = Math.round(hy + d[1] * 16);
      if (P.sparks) for (const [x, y, c] of [[-2, -1, "gold"], [1, -3, "white"], [-1, 2, "gold"], [3, 1, "white"], [-4, 1, "beerHi"], [2, 3, "gold"]]) px(T, tx + x, ty + y, fx(c));   // Treffer-Funken
      if (P.sparkle) star(T, tx - 2, ty - 2, code(ACC, 0));
      if (P.sparkle > 1) { star(T, tx + 3, ty + 1, fx("gold")); px(T, tx - 4, ty + 3, fx("white")); }
      return;
    }
    // Angel: Teich vor den Füßen mit Wellen, Rute mit Korkgriff und Rolle (biegt sich in einer Kurve), Schnur zur Pose bzw. zum Fisch
    const c = P.cast, [px0, py0] = [POND[0], POND[1] + uy];
    if (c >= 2) {
      for (let y = py0 - 2; y <= py0 + 2; y++) for (let x = px0 - 9; x <= px0 + 9; x++) {
        const e = ((x - px0) / 9.2) ** 2 + ((y - py0) / 2.3) ** 2; if (e > 1) continue;
        px(T, x, y, fx(e > 0.6 ? "gl3" : (x + y) % 5 === 0 ? "gl1" : "gl2"));
      }
      if (P.leap) { stamp(T, FISH_LEAP, px0 - 8, py0 - 7, { key: FISH_KEY }); px(T, px0 - 6, py0 - 2, fx("white")); px(T, px0 - 4, py0 - 3, fx("gl1")); }   // ein Fisch springt
    }
    const m = mk(), segs = P.bend ? [[d, 8], [unit(d[0] + P.bend[0], d[1] + P.bend[1]), 7], [P.bend, 6]] : [[d, 20]];
    let [jx, jy] = [hx - d[0] * 3, hy - d[1] * 3];
    segs.forEach(([v, l], k) => { const L = k === 0 ? l + 3 : l; capsule(m, jx, jy, jx + v[0] * L, jy + v[1] * L, 0.7); jx += v[0] * L; jy += v[1] * L; });
    for (let p = 0; p < W * W; p++) if (m[p]) T[p] = fx(edgeOf(m, p) ? "brO" : "br2");
    const grip = toolMask(hx, hy, d, -4, 2, 1.2);
    for (let p = 0; p < W * W; p++) if (grip[p]) T[p] = fx(edgeOf(grip, p) ? "brO" : "br1");
    const rx = Math.round(hx + d[0] * 3 + d[1] * 2), ry = Math.round(hy + d[1] * 3 - d[0] * 2);   // Rolle unter der Rute
    stamp(T, [".o.", "oso", ".o."], rx - 1, ry - 1, { key: { o: fx("canO"), s: fx("canS") } });
    const tx = Math.round(jx), ty = Math.round(jy);
    if (c === 6) {   // Fisch vom Haken, stolz in der nahen Hand
      stamp(T, P.wiggle ? FISH_WIGGLE : FISH, nh[0] - 5, nh[1] + 1, { key: FISH_KEY });
      px(T, tx, ty + 1, fx("mug3")); px(T, tx, ty + 2, fx("mug3"));
    } else {
      const [ex, ey] = c === 0 ? [tx, ty + 5] : c === 1 ? [tx - 9, ty + 3] : c === 2 ? [px0, py0 - 2] : c === 3 ? [px0, py0 - 1] : c === 4 ? [tx - 4, ty + 10] : [tx, ty + 7];
      const n = Math.max(Math.abs(ex - tx), Math.abs(ey - ty), 1);
      for (let k = 1; k < n; k++) px(T, Math.round(tx + (ex - tx) * k / n), Math.round(ty + (ey - ty) * k / n), fx("mug3"));
      if (c === 2 || c === 3) {   // Wellenringe um die Pose, beim Biss weiter
        const r = (P.ripple || 2) + (c === 3 ? 1 : 0);
        for (const sx of [-1, 1]) { px(T, ex + sx * r, ey + 2, fx("gl1")); px(T, ex + sx * (r + 2), ey + 2, fx("white")); px(T, ex + sx * (r - 1), ey + 1, fx("gl1")); }
      }
      if (c === 3) { for (const [x, y] of [[-3, -1], [3, -1], [-2, -3], [2, -3], [0, -4]]) px(T, ex + x, ey + y, fx("white")); }   // Biss: Pose taucht ab, es spritzt
      else if (c >= 4) {
        stamp(T, P.wiggle ? FISH_WIGGLE : FISH, ex, ey - 2, { key: FISH_KEY });
        if (c === 4) for (const [x, y] of [[-2, 4], [3, 5], [8, 3], [1, 7], [11, 6], [6, 8]]) px(T, ex + x, ey + y, fx(y > 5 ? "gl2" : "gl1"));   // Tropfen
      } else { px(T, ex, ey, fx("red")); px(T, ex + 1, ey, fx("red")); px(T, ex, ey - 1, fx("white")); px(T, ex + 1, ey - 1, fx("white")); }
    }
    if (P.sparkle && c >= 5) {
      const [fx0, fy0] = c === 6 ? [nh[0] - 5, nh[1] + 1] : [tx, ty + 5];
      star(T, fx0 + 13, fy0, fx("gold")); if (P.sparkle > 1) star(T, fx0 - 2, fy0 - 2, fx("gold"));
    }
    if (P.zzz) { stamp(T, Z_SMALL, 57 + ox, 18 + oy, { key: { o: fx("blue") } }); if (P.zzz > 1) stamp(T, Z_BIG, 61 + ox, 11 + oy, { key: { o: fx("blue") } }); }   // döst
    if (P.alert) stamp(T, BANG, 47 + ox, 5 + oy, { key: { o: fx("red") } });   // Biss!
  }



  // Schuhe, die das Schuhraster umfärben: r = Zeile (5 = Sohle), c = Spalte (0 = Spitze), ch = F (Fläche) oder G (Kontur)
  const SHOE_STYLES = ["sneakers", "flipflops", "sandals", "slippers"];
  function shoeStyle(legs, ch, r, c) {
    if (legs === "sneakers") return r === 5 ? fx("cord") : ch === "F" && (r === 2 || r === 3) && c >= 5 && c <= 7 ? code(ACC, 1) : ch === "F" && r === 1 && c % 2 === 0 ? fx("cord") : code(SHOES, ch === "G" ? 4 : 1);
    if (legs === "flipflops") return r === 5 ? code(SHOES, 1) : r === 2 && (c === 4 || c === 5) ? code(SHOES, 3) : code(SKIN, ch === "G" ? 4 : 1);
    if (legs === "sandals") return r === 5 ? code(SHOES, 4) : ch === "F" && (r === 1 || r === 3) ? code(SHOES, 1) : fx(ch === "G" ? "mug3" : "cord");
    return r === 5 ? fx("mug2") : fx(ch === "G" ? "mug3" : "cord");   // Hasenpantoffeln: flauschig weiß
  }

  // Getränke: eigene Kategorie im Konfigurator; das gewählte ist das Lieblingsgetränk (recipe.drink), das statt Wasser kommt
  const DRINKS = ["water", "beer", "monster", "cola", "mate", "tea", "cocktail", "wine", "champagne", "milkshake", "bubbletea", "juice"];

  // ---------- Animationen ----------
  // Animationen und Gesichtsformen werden nur hier gepflegt; `node export-anims.js` rechnet sie für den C#-Port fertig aus (RigAnims.json).
  //
  // Pose eines Frames. Arme: [Schulter, Ellbogen, Unterarm-Verkürzung]; Beine: [Hüfte, Knie, Schuhstellung, Länge].
  // Ein neues Feld braucht einen Standardwert hier, das gleichnamige Feld in Pose (RigAnims.cs) und Zeichencode in beiden Renderern.
  const HOLD = [8, 82, 0.75], HANG_F = [4, 6, 1], HANG_N = [-8, 5, 1], MOUTH = [95, 115, 1], MID = [50, 100, 0.8];
  const POSE0 = { far: HANG_F, near: HANG_N, legF: [0, 0], legN: [0, 0], bob: 0, jump: 0, dx: 0, lean: 0, rot: 0, flip: false, tornado: 0, swirl: 0, head: [0, 0],
    eyes: "open", mouth: "flat", brows: "n", itemT: 0, puff: 0, lowArm: false, tool: null, trail: null, cast: 0, twoHand: false, bend: null,
    sparkle: 0, wiggle: false, hum: false, afterglow: false, sparks: false, ripple: 0, leap: false, zzz: 0, alert: false, gleam: 0 };

  // Posen-Bibliothek: benannte Arm- und Beinstellungen zum Wiederverwenden (F = ferner, N = naher Arm; Beine als [fern, nah])
  const ARM = { hold: HOLD, hangF: HANG_F, hangN: HANG_N, mouth: MOUTH, mid: MID, readyF: [-43, 113, 0.9], readyN: [42, 22, 1.2], cheerF: [125, 35, 1], cheerN: [-140, -25, 1],
    hip: [-60, 63, 0.7], guardF: [45, 105, 0.9], guardN: [25, 115, 0.9], back: [-40, 20, 1], upF: [165, 5, 1], upN: [170, 5, 1], sideF: [90, 0, 1], sideN: [-90, 0, 1] };
  const LEGS = { stand: [[0, 0], [0, 0]], stance: [[-16, 12], [18, 12]], lunge: [[20, 10], [-15, 5]], crouch: [[15.6, 41.6], [15.6, 41.6]], tuck: [[55, 100], [45, 95]], kick: [[-8, 6], [86, 0, 1, 1.9]] };

  const holdOf = r => (ITEMS[r.item] && ITEMS[r.item].pose) || HOLD;
  const lerp = (a, b, t) => a.map((v, i) => v + ((b[i] ?? 1) - v) * t);
  // Keyframe (Teil-Pose) auf die Pose legen; legs: [fern, nah] setzt beide Beine
  const put = (b, o) => { if (!o) return; const { legs, ...rest } = o; Object.assign(b, rest); if (legs) { b.legF = legs[0]; b.legN = legs[1]; } };
  // Spur: ein Wert je Frame – als Array oder als Text, in dem name*anzahl wiederholt ("flat*2 big o")
  const track = t => Array.isArray(t) ? t : t.trim().split(/\s+/).flatMap(s => { const [v, c] = s.split("*"); return Array(c ? +c : 1).fill(v); });

  // Zeitleiste: Schlüsselposen mit Dauer – die Zwischenbilder rechnet timeline() aus, das Ergebnis ist eine frames-Liste.
  // Je Schlüsselpose zusätzlich zu den Pose-Feldern:
  //   t:    Frames bis die Pose erreicht ist (Standard 1 = ohne Zwischenbild); bei der ersten Pose der Rückweg vom Ende der Schleife
  //   ease: Verlauf dorthin – "io" weich (Standard), "in" beschleunigt (ausholen), "out" bremst ab (Schlag), "lin" gleichmäßig
  //   hold: Frames, die die Pose danach stehen bleibt
  //   on:   Felder nur für die Zwischenbilder dorthin (z. B. Mund auf)
  // base (2. Argument) gilt für alle Schlüsselposen; { feet: false } (3. Argument) lässt die Schuhstellungen, wie sie angegeben sind.
  // Gelenke, Werkzeugrichtung, Kopf, Sprung, Wippen, Versatz und Neigung laufen weich; alles andere (Gesicht, Effekte) wechselt erst mit der Ankunft.
  const EASE = { lin: u => u, in: u => u * u, out: u => 1 - (1 - u) * (1 - u), io: u => u * u * (3 - 2 * u) };
  const r1 = v => Math.round(v * 10) / 10, r3 = v => Math.round(v * 1000) / 1000;
  const mixNum = (a, b, u) => r3(a + (b - a) * u), mixInt = (a, b, u) => Math.round(a + (b - a) * u);
  const mixArm = (a, b, u) => [0, 1, 2].map(i => { const x = a[i] ?? 1, y = b[i] ?? 1; return i < 2 ? r1(x + (y - x) * u) : r3(x + (y - x) * u); });
  const mixLeg = (a, b, u) => {   // die Schuhstellung (Index 2) ist eine Stufe und springt in der Mitte
    const o = [r1(a[0] + (b[0] - a[0]) * u), r1(a[1] + (b[1] - a[1]) * u), (u < 0.5 ? a[2] : b[2]) ?? 0], la = a[3] ?? 1, lb = b[3] ?? 1;
    if (la !== 1 || lb !== 1) o.push(r3(la + (lb - la) * u));
    return o;
  };
  const mixDir = (a, b, u) => {   // Richtung dreht auf dem kürzeren Weg
    if (!a || !b) return u < 0.5 ? a : b;
    const A = Math.atan2(a[1], a[0]), B = Math.atan2(b[1], b[0]), d = Math.atan2(Math.sin(B - A), Math.cos(B - A)), w = A + d * u;
    return [r3(Math.cos(w)), r3(Math.sin(w))];
  };
  const TWEEN = { far: mixArm, near: mixArm, legF: mixLeg, legN: mixLeg, tool: mixDir, bend: mixDir, head: (a, b, u) => [mixInt(a[0], b[0], u), mixInt(a[1], b[1], u)],
    jump: mixInt, bob: mixInt, dx: mixInt, lean: mixInt, itemT: mixNum };
  function timeline(keys, base, o = {}) {
    const used = new Set(Object.keys(base || {}));   // Felder, die keine Schlüsselpose nennt, bleiben den anderen Schichten überlassen (z. B. der Arm mit dem Gegenstand)
    const K = keys.map(({ t = 1, hold = 0, ease = "io", on, legs, ...p }) => {
      const full = { ...POSE0, ...base, ...p };
      if (legs) { full.legF = legs[0]; full.legN = legs[1]; p.legF = p.legN = 1; }
      for (const k of [...Object.keys(p), ...Object.keys(on || {})]) used.add(k);
      return { t, hold, ease, on, p: full };
    });
    const out = [];
    const move = (a, b) => { for (let j = 1; j < b.t; j++) { const u = EASE[b.ease](j / b.t), fr = { ...a.p }; for (const k in TWEEN) fr[k] = TWEEN[k](a.p[k], b.p[k], u); out.push({ ...fr, ...b.on }); } };
    K.forEach((k, i) => { if (i) move(K[i - 1], k); for (let h = 0; h <= k.hold; h++) out.push(k.p); });
    move(K[K.length - 1], K[0]);   // zurück zum Anfang
    const only = p => Object.fromEntries(Object.entries(p).filter(([k]) => used.has(k)));
    return out.map(p => only(o.feet === false || !used.has("legF") ? p : feet(p)));
  }
  // Füße: der tiefere steht flach; einer, der in der Luft ist (angehoben oder im Sprung), folgt dem Unterschenkel in 45°-Schritten (Schuhstellung 3–6)
  function feet(p) {
    const ankle = a => limb([0, 0], a[0], -a[1], TH * (a[3] ?? 1), SN * (a[3] ?? 1))[1][1];
    const yF = HIP_F[1] + ankle(p.legF), yN = HIP_N[1] + ankle(p.legN) - 2, ground = Math.max(yF, yN);
    const turn = (a, y) => {
      if (p.jump >= 0 && ground - y < 2.5) return a;
      const q = Math.max(-2, Math.min(2, Math.round((a[0] - a[1]) / 45))), o = [a[0], a[1], [6, 5, a[2] ?? 0, 3, 4][q + 2]];
      if (a[3] != null) o.push(a[3]);
      return o;
    };
    return { ...p, legF: turn(p.legF, yF), legN: turn(p.legN, yN) };
  }

  // Eine Animation setzt sich aus bis zu vier Schichten zusammen, die in dieser Reihenfolge auf die Grundpose gelegt werden:
  //   all:    Keyframe für jeden Frame                       all: { eyes: "happy", mouth: "big" }
  //   tracks: je Pose-Feld (oder legs) ein Wert pro Frame    tracks: { mouth: "flat*2 big o", jump: [0, -3, -5, -3] }
  //   frames: Keyframes – Liste (ergibt die Länge) oder { Frame: Keyframe } für einzelne Frames; für fließende Bewegung frames: timeline([...])
  //   pose(i, b, recipe): rechnet, was sich nicht als Tabelle schreiben lässt; sieht die Werte der Schichten davor
  // Die Länge n ergibt sich aus frames bzw. den Spuren; nur rein berechnete Animationen geben sie an.
  function defineAnims(anims) {
    for (const [id, a] of Object.entries(anims)) {
      a.tracks = Object.fromEntries(Object.entries(a.tracks || {}).map(([k, t]) => [k, track(t)]));
      const lens = [a.n, Array.isArray(a.frames) ? a.frames.length : null, ...Object.values(a.tracks).map(t => t.length)].filter(l => l != null);
      if (!lens.length || lens.some(l => l !== lens[0])) throw new Error(`Animation „${id}“: Länge fehlt oder Frames und Spuren sind unterschiedlich lang (${lens.join(", ")})`);
      a.n = lens[0];
    }
    return anims;
  }
  function play(a, k, b, recipe) {
    put(b, a.all);
    for (const f in a.tracks) put(b, { [f]: a.tracks[f][k] });
    if (a.frames) put(b, a.frames[k]);
    if (a.pose) a.pose(k, b, recipe);
  }

  // Benutzen und Freuen hängen an der Haltepose des Gegenstands: je Haltepose eine eigene Zeitleiste
  const perHold = build => { const cache = new Map(); return r => { const hold = r.item !== "none" ? holdOf(r) : HANG_F, k = JSON.stringify(hold); if (!cache.has(k)) cache.set(k, build(hold)); return cache.get(k); }; };
  // Benutzen: zum Mund führen (Frames 2–4), dort halten mit kurzem Kopfneigen (5–10), absetzen (11–13), genießen (14–19)
  const useFrames = perHold(hold => {
    const sip = { far: MOUTH, itemT: 1, eyes: "closed", mouth: "none" };
    return timeline([
      { far: hold, t: 2, hold: 1 },
      { ...sip, t: 4 },
      { ...sip, head: [1, -1], hold: 3 },
      { ...sip },
      { far: hold, t: 4, hold: 4, on: { eyes: "open", mouth: "flat" } },
    ]);
  });
  // Freuen: in die Knie, abspringen, oben kurz stehen, fallen, in den Knien abfedern
  const happyFrames = perHold(hold => {
    const down = { far: hold, near: HANG_N, legs: LEGS.crouch }, up = { far: ARM.cheerF, near: ARM.cheerN, itemT: 0.001 };
    return timeline([
      { far: hold, near: HANG_N, t: 2 },
      { ...down, near: [-25, 10, 1], t: 2, ease: "out" },
      { ...up, jump: -4, legs: [[10, 25], [10, 25]] },
      { ...up, jump: -6, legs: [[22, 50], [22, 50]], t: 2, ease: "out", hold: 1 },
      { ...up, jump: -3, legs: [[10, 25], [10, 25]], t: 2, ease: "in" },
      { ...down },
    ], { eyes: "happy", mouth: "big" });
  });

  const ANIMS = defineAnims({
    idle: { label: "Stehen", fps: 5, tracks: { bob: [0, 0, 0, 1, 1, 1] } },
    walk: { label: "Laufen", fps: 20,
      // Laufzyklus aus acht Schrittphasen mit je einem Zwischenbild: das vordere Bein setzt mit der Ferse auf, das hintere stößt mit den Zehen ab
      frames: (() => {
        const front = [[32, 0, 1], [20, 24, 0], [2, 0, 0], [-16, 4, 0]], back = [[-30, 6, 2], [-26, 52, 2], [10, 78, 2], [34, 38, 1]];   // [Hüfte, Knie, Schuhstellung]
        return timeline([...Array(8)].map((_, i) => ({ legs: i < 4 ? [front[i], back[i]] : [back[i - 4], front[i - 4]], t: 2, ease: "lin" })), { head: [-1, 0] }, { feet: false });
      })(),
      pose(i, b, r) {
        const swing = a => [-a * 0.55 - 4, 8 + Math.max(0, -a * 0.55) * 0.9, 1];   // Arm schwingt gegen das Bein derselben Seite
        b.near = swing(b.legN[0]);
        b.far = r.item !== "none" ? [holdOf(r)[0] + ((i >> 1) % 4 === 1 ? 2 : 0), 82, holdOf(r)[2]] : swing(b.legF[0]);
      } },
    use: { label: "Benutzen", fps: 12, n: 20, pose(i, b, r) {
      if (r.item === "none") { b.bob = (i >> 2) % 2; return; }
      put(b, useFrames(r)[i]);
      const after = i >= 11, item = ITEMS[r.item] || {};
      if (item.food) { if (after) { b.eyes = "happy"; b.mouth = ((i - 11) >> 1) % 2 ? "flat" : "o"; } }   // kauen
      else if (r.item === "cigarette") { if (i >= 11 && i <= 14) b.mouth = "o"; if (i === 11) b.puff = 1; if (i === 13) b.puff = 2; }
      else if (r.item === "syringe") { if (i >= 5 && i <= 10) b.mouth = "sad"; if (i >= 12) { b.eyes = "happy"; b.mouth = "big"; } }
      else if (i >= 12) { b.eyes = "happy"; b.mouth = i >= 14 && i <= 17 ? "big" : "flat"; }
    } },
    wave: { label: "Winken", fps: 12, all: { eyes: "happy", mouth: "big" },
      frames: timeline([
        { near: [-115, -68, 1], bob: 0, t: 3 }, { near: [-115, -34, 1], bob: 0, t: 3 },
        { near: [-115, -68, 1], bob: 0, t: 3 }, { near: [-115, -34, 1], bob: 1, t: 3 },
      ]) },
    happy: { label: "Freuen", fps: 12, n: 11, pose(i, b, r) { put(b, happyFrames(r)[i]); } },
    sad: { label: "Enttäuscht", fps: 8,
      // hängender Kopf, dann ein Seufzer: der Oberkörper sinkt tiefer, die Augen gehen zu
      frames: timeline([
        { head: [-1, 2], bob: 1, lean: 1, t: 4, hold: 2 },
        { head: [-1, 3], bob: 2, lean: 2, eyes: "closed", t: 3, hold: 2 },
      ], { eyes: "sad", brows: "sad", mouth: "sad" }),
      pose(i, b, r) { if (r.item !== "none") { b.far = [5, 50, 0.6]; b.lowArm = true; } } },
    backflip: { label: "Salto", fps: 12,
      // in die Hocke, Absprung, sieben Achteldrehungen in der Luft (rot), Landung in den Knien und „Ta-da!“
      frames: (() => {
        const tuck = { legs: [[95, 110], [100, 110]], far: [70, 70, 1], near: [75, 70, 1], eyes: "closed", mouth: "o" };
        return timeline([
          { legs: LEGS.crouch, far: ARM.back, near: ARM.back, lean: 1, t: 3, hold: 1 },
          { jump: -4, far: ARM.upF, near: ARM.upN, lean: -1 },
          ...[-14, -18, -20, -21, -21, -20, -18].map((jump, k) => ({ ...tuck, rot: k + 1, jump })),
          { jump: -6, far: ARM.upF, near: ARM.upN, legs: [[3.6, 9.6], [3.6, 9.6]] },
          { legs: LEGS.crouch, far: [70, 20, 1], near: [70, 20, 1], hold: 1 },
          { far: ARM.cheerF, near: ARM.cheerN, t: 2, ease: "out", hold: 3 },
        ], { itemT: 0.001, eyes: "happy", mouth: "big" });
      })() },
    karate: { label: "Karate", fps: 12,
      // Deckung im breiten Stand – Fauststoß mit dem fernen Arm – Fauststoß mit dem nahen (die andere Faust zieht zur Hüfte) – Knie anziehen, Tritt, absetzen.
      // Vor jedem Schlag eine kleine Gegenbewegung, der Schlag selbst ohne Zwischenbild, danach kurz stehen und weich zurück in die Deckung.
      frames: (() => {
        const guard = { far: ARM.guardF, near: ARM.guardN, legs: LEGS.stance }, drive = [[-24, 4], [26, 24]];   // drive: hinteres Bein streckt, vorderes Knie beugt
        const chamber = [[-6, 12], [80, 105]], kick = [[-4, 16], [98, 16, 0, 1.9]];   // Standbein leicht gebeugt; das Trittbein bleibt im Knie etwas angewinkelt
        return timeline([
          { ...guard, t: 3, hold: 1 },
          { ...guard, bob: 1, t: 2 },
          { ...guard, far: [5, 130, 0.9], lean: -1, t: 2, ease: "in" },   // Faust zurück
          { ...guard, far: ARM.sideF, legs: drive, lean: 2, head: [-2, 0], mouth: "big", hold: 2 },
          { ...guard, t: 3, ease: "out", on: { mouth: "o" } },
          { ...guard, near: [0, 125, 0.9], lean: -1, t: 2, ease: "in" },
          { ...guard, near: [88, 0, 1.9], far: [-35, 40, 1], legs: drive, lean: 2, head: [-2, 0], mouth: "big", hold: 2 },   // der nahe Arm muss am Rumpf vorbei
          { ...guard, t: 3, ease: "out", on: { mouth: "o" } },
          { ...guard, legs: chamber, lean: -1, t: 2, ease: "in", hold: 1 },   // Knie anziehen
          { far: [30, 95, 0.9], near: [-25, 70, 1], legs: kick, lean: -3, mouth: "big", hold: 2 },
          { ...guard, legs: chamber, lean: -1, t: 2, on: { mouth: "o" } },
        ], { head: [-1, 0], brows: "angry", itemT: 0.001 });
      })() },
    dance: { label: "Tanzen", fps: 12,
      // Disco: zwei Takte mit dem nahen Arm nach oben zeigen, zwei mit dem fernen; die Hüfte wiegt mit, im Takt geht es in die Knie
      frames: (() => {
        const a = { near: [-150, -10, 1], far: [-25, 95, 0.8], head: [-1, 0] }, b = { near: [30, -95, 0.8], far: [155, 10, 1], head: [1, 0] };
        const up = [[4, 2], [-4, 2]], dipN = [[4, 2], [14, 32]], dipF = [[14, 32], [-4, 2]];
        return timeline([
          { ...a, dx: -1, legs: up, t: 3 }, { ...a, dx: -2, bob: 1, legs: dipN, t: 2, hold: 1 },
          { ...a, dx: -1, legs: up, t: 2 }, { ...a, dx: -2, bob: 1, legs: dipN, eyes: "closed", t: 2, hold: 1 },
          { ...b, dx: 1, legs: up, t: 3 }, { ...b, dx: 2, bob: 1, legs: dipF, t: 2, hold: 1 },
          { ...b, dx: 1, legs: up, t: 2 }, { ...b, dx: 2, bob: 1, legs: dipF, eyes: "closed", t: 2, hold: 1 },
        ], { eyes: "happy", mouth: "big", itemT: 0.001 });
      })() },
    spin: { label: "Wirbelsturm", fps: 12,
      // Easter Egg: aus der Hocke hochspringen, nach hinten ausholen, treten – dann im Wirbelsturm kreiseln und im breiten Stand landen
      frames: (() => {
        const base = { brows: "angry" };
        const intro = timeline([
          { legs: LEGS.crouch, far: ARM.back, near: ARM.back, hold: 1 },
          { jump: -8, far: ARM.upF, near: ARM.upN, mouth: "o", t: 2, ease: "out" },
          { jump: -10, far: [-60, 10, 1], near: [-60, 10, 1], head: [1, 0], t: 2 },
          { jump: -8, legs: LEGS.kick, far: ARM.guardF, near: ARM.guardN, mouth: "big", hold: 1 },
        ], base);
        // Arme ausgebreitet, jedes zweite Frame gespiegelt (= halbe Drehung); der Wirbel schließt sich um die Figur und öffnet sich wieder
        const whirl = [...Array(11)].map((_, k) => ({ ...base, flip: k % 2 === 0, jump: k === 0 ? -8 : -6 - (k % 2), far: ARM.sideF, near: ARM.sideN,
          tornado: k + 1, swirl: k === 0 ? 8 : k === 1 ? 16 : k === 10 ? 12 : 24, eyes: "closed", itemT: 0.001 }));
        const land = { ...base, legF: LEGS.stance[0], legN: LEGS.stance[1], far: ARM.guardF, near: ARM.guardN, mouth: "big" };
        return [...intro, ...whirl, { ...land, tornado: 12, swirl: 4 }, land];
      })() },
    mog: { label: "Mogging", fps: 12,
      // Mogg-Battle: Hand ans Kinn, mit dem Finger zweimal langsam die Jawline entlang bis unters Ohr, dann Kinn hoch,
      // Hunter-Eyes und Grinsen – umdrehen und das Seitenprofil von der anderen Seite flexen (auch dort einmal die
      // Jawline entlang), zurückdrehen, zum Schluss blitzt die Jawline. Die Arena (MogArenaWindow) kennt den Takt:
      // Seitenprofil ab Frame 25, Länge 49 Frames.
      frames: (() => {
        const chin = [50, 128, 1], ear = [70, 116, 1], look = { eyes: "hunter", brows: "angry" };
        const mog = { ...look, mouth: "smirk", head: [0, -1] };
        return timeline([
          { t: 3, hold: 1 },
          { ...look, near: chin, t: 3, ease: "out", hold: 1 },
          { ...look, near: ear, head: [0, -1], t: 5, ease: "lin", hold: 1 },
          { ...look, near: chin, t: 2 },
          { ...look, near: ear, head: [0, -1], t: 5, ease: "lin", hold: 1 },
          { ...mog, t: 3, ease: "out", hold: 2 },
          { ...mog, flip: true, hold: 2 },   // Seitenprofil-Check: umdrehen, Kinn hoch
          { ...mog, flip: true, near: chin, t: 2 },
          { ...mog, flip: true, near: ear, t: 4, ease: "lin", hold: 1 },
          { ...mog, flip: true, t: 2, hold: 2 },
          { ...mog, gleam: 1 },
          { ...mog, gleam: 2, hold: 4 },
          { ...mog, gleam: 1, hold: 1 },
        ]);
      })() },
  });

  // Gegenstände mit eigener Animation (Werkzeuge): mit ihnen gibt es nur diese, in eigener Länge und eigenem Tempo (fps) – siehe animInfo
  const ITEM_ANIMS = defineAnims({
    // Kampfhaltung (Griff auf Bauchhöhe) – ausholen, Hieb mit Funken, ausschwingen – Hocke, Drehsprung, Hieb in der Luft – Landung im Stich – Siegerpose.
    // Ausholen langsam, der Hieb ohne Zwischenbild; der Körper lehnt sich jeweils mit.
    saber: { fps: 12, pose(i, b) { b.hum = (i >> 1) % 2; },   // die Klinge summt
      frames: (() => {
        const ready = { far: ARM.readyF, near: ARM.readyN, twoHand: true, tool: [-0.6, -0.8], legs: LEGS.stance, head: [-1, 0], brows: "angry" };
        const up = { far: [150, 10, 1], near: [-150, -10, 1], tool: [0, -1], legs: LEGS.tuck, eyes: "happy", mouth: "o" };
        const win = { far: [150, 15, 1], near: ARM.cheerN, tool: [-0.6, -0.8], eyes: "happy", mouth: "big" };
        return timeline([
          { ...ready, t: 4, hold: 2 },
          { ...ready, bob: 1, t: 2, hold: 1 },
          { far: [142, 26, 0.9], near: ARM.back, tool: [0.2, -0.98], legs: LEGS.stance, head: [1, -1], lean: -2, brows: "angry", t: 3, ease: "out", hold: 1 },   // ausholen
          { far: [95, 15, 1], near: ARM.back, tool: [-0.8, 0.6], trail: [0, -1], legs: LEGS.lunge, head: [-1, 0], lean: 2, dx: -1, mouth: "big", brows: "angry" },   // Hieb
          { far: [55, 25, 1], near: ARM.back, tool: [-0.6, 0.8], trail: [-0.8, 0.6], afterglow: 1, sparks: 1, legs: LEGS.lunge, lean: 3, dx: -1, eyes: "closed", mouth: "big", brows: "angry", hold: 1 },
          { far: [-60, 50, 0.7], near: [22, 18, 1], twoHand: true, tool: [-0.6, -0.8], legs: LEGS.crouch, head: [0, 1], lean: 1, brows: "angry", t: 3, hold: 1 },   // Hocke
          { ...up, jump: -7, t: 2, ease: "out" },
          { ...up, jump: -8, flip: true, hold: 1 },   // Drehung in der Luft
          { far: [100, 10, 1], near: [-60, 10, 1], tool: [-1, 0], trail: [0, -1], jump: -4, legs: [[20, 40], [10, 30]], lean: 1, mouth: "big", brows: "angry" },
          { far: [85, 5, 0.9], near: ARM.back, tool: [-0.8, -0.6], legs: LEGS.lunge, lean: 2, dx: -1, mouth: "big", brows: "angry", sparkle: 1, hold: 2 },   // Landung im Stich
          { ...win, jump: -4, legs: [[10, 20], [-5, 15]], sparkle: 2, t: 3, ease: "out" },
          { ...win, legs: [[6, 10], [6, 10]], bob: 1, sparkle: 1, t: 2, hold: 2 },
        ], { far: HOLD });
      })() },
    // pfeifend warten – ausholen, auswerfen – dösen (Zzz, ein Fisch springt) – Biss (!), gegen die gebogene Rute stemmen, herausziehen – Freudensprung, Fisch stolz zeigen
    rod: { fps: 10,
      frames: (() => {
        const wait = { far: ARM.hold, near: ARM.hip, tool: [-0.6, -0.8], mouth: "o" };
        const doze = { far: [55, 45, 1], near: ARM.hip, tool: [-0.8, -0.6], cast: 2, eyes: "closed" };
        const fight = { near: ARM.guardN, cast: 3, legs: LEGS.stance, brows: "angry", mouth: "big" };
        const show = { far: [10, 40, 0.8], near: [-95, 10, 1], tool: [-0.6, -0.8], cast: 6, head: [1, 0], eyes: "happy", mouth: "big" };
        return timeline([
          { ...wait, t: 4, hold: 2 },
          { ...wait, bob: 1, t: 2, hold: 1 },
          { far: [120, 30, 1], near: ARM.back, tool: [0.3, -0.954], legs: LEGS.stance, head: [1, 0], lean: -2, brows: "angry", t: 3, ease: "out", hold: 1 },   // ausholen
          { far: [80, 30, 1], near: [-30, 10, 1], tool: [-0.8, -0.6], cast: 1, legs: LEGS.lunge, head: [-1, 0], lean: 2, mouth: "o", eyes: "happy", hold: 1 },   // auswerfen
          { ...doze, eyes: "open", ripple: 2, t: 3, hold: 1 },
          { ...doze, bob: 1, ripple: 2, zzz: 1, t: 3, hold: 2 },
          { ...doze, bob: 2, head: [0, 1], ripple: 3, zzz: 2, mouth: "o", leap: 1, t: 3, hold: 2 },
          { ...doze, bob: 1, ripple: 2, zzz: 1, t: 3, hold: 1 },
          { far: [60, 40, 1], near: ARM.guardN, tool: [-0.8, -0.6], bend: [-0.6, 0.8], cast: 3, jump: -2, alert: 1, mouth: "o", head: [0, -1] },   // Biss!
          { far: [60, 40, 1], near: ARM.guardN, tool: [-0.8, -0.6], bend: [-0.6, 0.8], cast: 3, alert: 1, mouth: "o", hold: 1 },
          { ...fight, far: [88, 35, 1], tool: [-0.5, -0.866], bend: [-0.8, 0.6], lean: -2, t: 2, hold: 1 },   // dagegen stemmen
          { ...fight, far: [66, 40, 1], tool: [-0.75, -0.661], bend: [-0.6, 0.8], lean: 1, t: 2 },   // der Fisch zieht zurück
          { ...fight, far: [110, 30, 1], tool: [0, -1], bend: [-0.8, -0.6], cast: 4, head: [1, 0], lean: -3, t: 2, ease: "in", hold: 1 },   // herausziehen
          { far: [95, 45, 1], near: ARM.cheerN, tool: [-0.6, -0.8], cast: 5, jump: -4, legs: [[10, 20], [-5, 15]], eyes: "happy", mouth: "big", sparkle: 1, t: 2, hold: 1 },
          { ...show, sparkle: 1, t: 3, hold: 1 },
          { ...show, wiggle: 1, bob: 1, sparkle: 2, hold: 1 },
          { ...show, sparkle: 1, hold: 1 },
          { ...show, wiggle: 1, bob: 1, sparkle: 2, hold: 1 },
        ], { far: HOLD });
      })() },
  });

  function poseOf(recipe, anim, i) {
    const A = ANIMS[anim], b = { ...POSE0, far: recipe.item !== "none" ? holdOf(recipe) : HANG_F };
    const k = ((i % A.n) + A.n) % A.n, own = ITEM_ANIMS[recipe.item];
    if (own) play(own, ((i % own.n) + own.n) % own.n, b, recipe); else play(A, k, b, recipe);
    return b;
  }
  // Länge und Tempo einer Animation für ein Rezept: Gegenstände mit eigener Animation bringen beides selbst mit
  const animInfo = (recipe, anim) => { const A = ANIMS[anim], own = ITEM_ANIMS[recipe.item]; return own ? { label: A.label, fps: own.fps, n: own.n } : { label: A.label, fps: A.fps, n: A.n }; };

  // ---------- Gesichtsausdruck (ändert nur Augen, Brauen, Mund des Referenz-Gesichts) ----------
  // Formen als Pixelraster, das an jeder Stelle aus `at` über das Referenz-Gesicht gelegt wird (Koordinaten relativ zum Kopf).
  // . = unverändert, s = Haut, d = Hautschatten, m = Mund, t = Zunge, e = Auge, b = Braue (Zeichen: FACE_KEY, im C#-Port RigRenderer.FaceKey).
  // Neue Mundform: eine Zeile in shapes, dann in einer Animation verwenden (mouth: "name").
  const FACE = {
    eyes: { at: [[31, 30], [38, 30]], shapes: { open: [], closed: [".ss.", ".ss.", "eeee"], happy: [".ss.", ".ee.", "esse"], sad: [".ss.", ".ee.", ".ee."], hunter: ["bbbb", ".ee.", ".ss."] } },   // hunter: schmale Augen unter schwerem Lid (Mogg-Face)
    brows: { at: [[30, 27]], shapes: { n: [], sad: ["dssb.....bss.", "sbbs.....sbb.", "b...........b"], angry: ["bsss.....sssb", "sbbs.....sbb.", "...b.....b..."] } },   // angry: entschlossen, zur Mitte hin gesenkt
    mouth: { at: [[35, 35]], shapes: { flat: [], none: [".....", ".sss."], big: ["mmmmm", ".mtm."], o: [".mm..", ".mms."], sad: [".....", ".mmm.", "m...m"], smirk: ["....m", "mmmm."] } },   // smirk: einseitiges, selbstgefälliges Grinsen
  };
  const FACE_KEY = { s: code(SKIN, 1), d: code(SKIN, 4), m: fx("mouth"), t: fx("tongue"), e: fx("eye"), b: code(HAIR, 4) };
  function face(T, hx, hy, part, id) {
    const rows = FACE[part].shapes[id];
    if (!rows) throw new Error(`Unbekannte Form „${id}“ für ${part}`);
    for (const [x0, y0] of FACE[part].at) rows.forEach((row, r) => { for (let c = 0; c < row.length; c++) if (row[c] !== ".") px(T, x0 + c + hx, y0 + r + hy, FACE_KEY[row[c]]); });
  }
  function expression(T, hx, hy, P, recipe) {
    face(T, hx, hy, "eyes", recipe.blink && P.eyes === "open" ? "closed" : P.eyes);
    face(T, hx, hy, "brows", P.brows);
    face(T, hx, hy, "mouth", P.mouth);
  }

  // Alle Posen fertig ausgerechnet für den C#-Port: je Gegenstand und Animation die Frames als Index in eine Liste ohne Doppelte,
  // jede Pose nur mit den Feldern, die von der Grundpose (base) abweichen. „*“ steht für Gegenstände, die das Rig nicht kennt.
  function bakeAnims() {
    const poses = [], index = new Map(), items = {};
    const bake = b => {
      const o = {};
      for (const [k, v] of Object.entries(b)) {
        if (!(k in POSE0)) throw new Error(`Unbekanntes Pose-Feld „${k}“`);
        const w = typeof POSE0[k] === "boolean" ? !!v : v;
        if (JSON.stringify(w) !== JSON.stringify(POSE0[k])) o[k] = w;
      }
      for (const part of Object.keys(FACE)) if (!FACE[part].shapes[b[part]]) throw new Error(`Unbekannte Form „${b[part]}“ für ${part}`);
      const s = JSON.stringify(o);
      if (!index.has(s)) { index.set(s, poses.length); poses.push(o); }
      return index.get(s);
    };
    for (const item of [...Object.keys(ITEMS), "*"]) {
      items[item] = {};
      for (const id of Object.keys(ANIMS)) items[item][id] = [...Array(animInfo({ item }, id).n)].map((_, i) => bake(poseOf({ item }, id, i)));
    }
    const fps = Object.fromEntries(Object.entries(ITEM_ANIMS).map(([item, a]) => [item, a.fps]));   // Tempo der Gegenstände mit eigener Animation
    return { fps, anims: Object.entries(ANIMS).map(([id, a]) => ({ id, label: a.label, fps: a.fps, n: a.n })), face: FACE, base: POSE0, poses, items };
  }

  // cos/sin der Achteldrehungen als Literale, damit der C#-Port Bit für Bit dasselbe rechnet
  const R2 = 0.7071067811865476, ROT8 = [[1, 0], [R2, R2], [0, 1], [-R2, R2], [-1, 0], [-R2, -R2], [0, -1], [R2, -R2]];

  // ---------- Ein Frame ----------
  function drawFrame(recipe, anim, i, info) {
    let T = new Uint16Array(W * W); const P = poseOf(recipe, anim, i);
    const legLen = a => a[3] ?? 1, lf0 = limb(HIP_F, P.legF[0], -P.legF[1], TH * legLen(P.legF), SN * legLen(P.legF)), ln0 = limb(HIP_N, P.legN[0], -P.legN[1], TH * legLen(P.legN), SN * legLen(P.legN));   // [Hüfte, Knie, Schuh, Länge]
    const lift = recipe.legs === "rollerskates" ? 4 : 0;   // Rollschuhe heben die ganze Figur an
    const by = Math.round(68 - Math.max(lf0[1][1], ln0[1][1] - 2)) + P.jump - lift, uy = by + P.bob;   // der tiefere Fuß steht, daraus entsteht das Wippen
    const hx = P.head[0], hy = uy + P.head[1];
    const hair = hairMasks(recipe.hair), top = recipe.top, stripe = top === "striped" ? uy + 41 : null;
    const hat = HATS[recipe.hat] ? recipe.hat : "none", clipY = HATS[hat].clip || 0;

    // 1) Haare hinten, Kapuze
    if (hair.back) paint(T, shift(hair.back, hx, hy), HAIR, { hair: true });
    const costume = COSTUMES[top] ? top : null;
    // Kuh-Flecken: färbt Kostüm-Pixel (ohne Kontur) in den Kreisen dunkel
    const spots = discs => { for (const [cx, cy, r] of discs) for (let y = Math.floor(cy - r); y <= Math.ceil(cy + r); y++) for (let x = Math.floor(cx - r); x <= Math.ceil(cx + r); x++) {
      if (!inb(x, y) || (x - cx) ** 2 + (y - cy) ** 2 > r * r) continue; const c = T[y * W + x]; if (matOf(c) === TOP && toneOf(c) !== 4) T[y * W + x] = fx("spot"); } };
    if (costume) {   // Schwanz hinter dem Körper: Panther lang und hochgebogen, Kuh hängend mit Quaste, Dino dick mit Zacken
      const dino = costume === "dino", m = mk();
      const pts = costume === "panther" ? [[49, 56], [54, 58], [58, 56], [60, 51], [60, 46], [62, 43]] : dino ? [[47, 55], [53, 60], [59, 63], [65, 63]] : [[49, 55], [53, 59], [55, 64]];
      if (dino) for (const [x, y] of [[52, 56], [57, 59], [62, 60.5]]) tri(m, x - 2.2, y + 1 + uy, x + 2.2, y + 1.6 + uy, x + 1.2, y - 2.6 + uy, 2);   // Zacken obenauf
      for (let k = 1; k < pts.length; k++) capsule(m, pts[k - 1][0], pts[k - 1][1] + uy, pts[k][0], pts[k][1] + uy, costume === "panther" ? 1.3 : dino ? 3.2 - k * 0.6 : 1);
      paint(T, m, TOP, { sh: 0 });
      if (dino) for (let p = 0; p < W * W; p++) if (m[p] === 2 && toneOf(T[p]) !== 4) T[p] = code(ACC, 1);
      if (costume === "cow") stamp(T, [".oo.", "osso", "osso", ".oo."], 54, 64 + uy, { key: key({ o: "frame", s: "spot" }) });
    }
    if (recipe.neck === "cape") {   // Umhang hinter dem Körper, weht nach hinten
      const m = mk(); tri(m, 36, 41 + uy, 50, 41 + uy, 61, 66 + uy); tri(m, 36, 41 + uy, 61, 66 + uy, 43, 68 + uy);
      for (const [x0, x1] of [[48, 56], [45, 51]]) for (let y = 50; y < 66; y++) set(m, x0 + (x1 - x0) * (y - 50) / 16, y + uy, 2);
      paint(T, m, ACC, { sh: 1, hl: 1 });
    }

    // 2) Beine und Schuhe (ferner Fuß steht 2 Pixel höher, wie in der Referenz)
    const pants = costume ? "long" : recipe.pants, legs = LEGWEAR[recipe.legs] ? recipe.legs : "none", PM = costume ? TOP : PANTS;
    const noLegs = pants === "skirt" || pants === "tutu" || pants === "kilt";   // Röcke: Oberschenkel nackt, keine Hosenbeine
    const skinThigh = noLegs || pants === "dolphin", skinShin = skinThigh || pants === "shorts" || pants === "lederhose";   // nackte Beine unter kurzen Hosen
    const fullLeg = ["long", "baggy", "ripped", "cargo", "flares", "camo", "jogger", "pajama"].includes(pants), overShoe = pants === "baggy" || pants === "flares";
    const at = (a, b, f) => [a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f];
    const leg = (hip, ang, near) => {
      const h = [hip[0], hip[1] + by], [knee, ank] = limb(h, ang[0], -ang[1], TH * legLen(ang), SN * legLen(ang));
      if (skinShin) {
        const s = mk(); if (skinThigh) capsule(s, h[0], h[1], knee[0], knee[1], 3); capsule(s, knee[0], knee[1], ank[0], ank[1], 2.8); paint(T, s, SKIN);
        if (legs === "sandals") {   // weiße Socken bis über den Knöchel
          const s1 = at(ank, knee, 0.3), st = mk(); capsule(st, s1[0], s1[1], ank[0], ank[1], 2.9); paint(T, st, ACC);
          for (let p = 0; p < W * W; p++) if (st[p]) T[p] = fx(toneOf(T[p]) === 4 ? "mug3" : toneOf(T[p]) >= 2 ? "mug2" : "cord");
        }
        if (legs === "fishnet")   // Netzstrümpfe: Rautengitter auf der Haut
          for (let p = 0; p < W * W; p++) { const x = p % W, y = (p / W) | 0; if (s[p] && toneOf(T[p]) !== 4 && ((x + y) % 3 === 0 || ((x - y) % 3 + 3) % 3 === 0)) T[p] = code(SKIN, 4); }
        if (legs === "kneesocks" || legs === "thighhighs" || legs === "striped") {   // Strümpfe in Akzentfarbe mit dunklem Bündchen
          const thigh = legs !== "kneesocks", s0 = thigh ? at(h, knee, 0.45) : at(knee, ank, 0.2), st = mk();
          if (thigh) capsule(st, s0[0], s0[1], knee[0], knee[1], 3.1);
          const k0 = thigh ? knee : s0; capsule(st, k0[0], k0[1], ank[0], ank[1], 2.9);
          const nx = (thigh ? knee : ank)[0] - s0[0], ny = (thigh ? knee : ank)[1] - s0[1], nl = Math.hypot(nx, ny) || 1;
          for (let p = 0; p < W * W; p++) if (st[p] && ((p % W - s0[0]) * nx + (((p / W) | 0) - s0[1]) * ny) / nl < 1.5) st[p] = 2;
          paint(T, st, ACC);
          if (legs === "striped")   // Ringel: jede zweite Doppelzeile hell
            for (let p = 0; p < W * W; p++) if (st[p] === 1 && toneOf(T[p]) !== 4 && matOf(T[p]) === ACC && (((p / W) | 0) - by) % 4 < 2) T[p] = fx(toneOf(T[p]) >= 2 ? "mug2" : "cord");
        }
      }
      const m = mk(), r = pants === "baggy" ? LEG_R + 1 : LEG_R, hem = mk();
      if (pants === "dolphin") { const e = at(h, knee, 0.45); capsule(m, h[0], h[1], e[0], e[1], LEG_R + 0.3); capsule(hem, h[0], h[1], e[0], e[1], LEG_R + 0.3); }
      else if (!noLegs) capsule(m, h[0], h[1], knee[0], knee[1], r);
      if (fullLeg) capsule(m, knee[0], knee[1], ank[0], ank[1] + (pants === "baggy" ? 1.5 : 0), r);
      if (pants === "flares") for (let k = 3; k <= 10; k++) { const f = k / 10, c = at(knee, ank, f); disc(m, c[0], c[1] + f * 1.5, r + (f - 0.3) * 3.4); }   // Schlag ab dem Knie
      if (near && !noLegs) rect(m, 35, 57 + by, 49, 61 + by);
      const shoeX = Math.round(ank[0]) - 7, shoeY = Math.min(Math.round(ank[1]), (near ? 70 : 68) + P.jump - lift) + 1;
      const shoe = () => {
        const sp = ang[2] | 0, turn = SHOE_TURN[sp] || 0, g = SHOE_POSES[sp] || REF_SHOE, T0 = T;
        if (turn) T = new Uint16Array(W * W);   // gedrehter Schuh: erst für sich zeichnen
        stamp(T, g, shoeX, shoeY, costume ? { key: costume === "cow" ? key({ F: "spot", G: "frame" }) : { F: code(TOP, 1), G: code(TOP, 4) } } : undefined);   // Pfoten bzw. Hufe
        if (SHOE_STYLES.includes(legs)) g.forEach((row, r) => { for (let c = 0; c < row.length; c++) if (row[c] !== ".") px(T, shoeX + c, shoeY + r, shoeStyle(legs, row[c], r, c)); });
        if (legs === "slippers") {   // Hasenohren an der Spitze, Auge und Näschen
          stamp(T, ["o.o.", "aoao", "oooo"], shoeX, shoeY - 2, { key: BUNNY_KEY });
          px(T, shoeX + 3, shoeY + 2, fx("eye")); px(T, shoeX + 1, shoeY + 3, fx("ham"));
        }
        if (turn) {   // um den Knöchel drehen (wie rot in der Transformation) und auf die Figur legen
          const D = T, [c, s] = ROT8[turn], cx = Math.round(ank[0]), cy = shoeY + 1;
          T = T0;
          for (let y = cy - 14; y <= cy + 14; y++) for (let x = cx - 14; x <= cx + 14; x++) {
            const u = x - cx, v = y - cy, sx = Math.round(cx + c * u + s * v), sy = Math.round(cy - s * u + c * v);
            if (inb(x, y) && inb(sx, sy) && D[sy * W + sx]) T[y * W + x] = D[sy * W + sx];
          }
        }
      };
      if (overShoe) shoe();   // weite Hosenbeine fallen über den Schuh
      paint(T, m, PM);
      for (let y = 57 + by; y <= 59 + by; y++) for (let x = 30; x < 56; x++) { const p = y * W + x; if (matOf(T[p]) === PM && toneOf(T[p]) === 1) T[p] = code(PM, 2); }
      if (pants === "dolphin")   // Einfassung in Akzentfarbe am Saum
        for (let p = W; p < W * (W - 2); p++) if (hem[p] && !m[p + W]) { T[p] = code(ACC, 2); if (hem[p - W]) T[p - W] = code(ACC, 1); }
      const onPants = (x, y) => inb(x, y) && matOf(T[y * W + x]) === PM && toneOf(T[y * W + x]) !== 4;
      if (pants === "ripped")   // Risse am Knie und am Oberschenkel, mit hellen Fäden
        for (const [c, w] of [[knee, 2], [at(h, knee, 0.5), 1]]) {
          const x = Math.round(c[0]) - (near ? 0 : 1), y = Math.round(c[1]);
          for (let k = 0; k < w; k++) { if (onPants(x + k, y)) px(T, x + k, y, code(SKIN, 1)); if (onPants(x + k, y - 1)) px(T, x + k, y - 1, fx("cord")); if (onPants(x + k, y + 1)) px(T, x + k, y + 1, fx("mug2")); }
        }
      if (pants === "cargo") {   // aufgesetzte Seitentasche mit Klappe
        const c = at(h, knee, 0.62), x0 = Math.round(c[0]) - 1, y0 = Math.round(c[1]) - 2;
        for (let y = 0; y < 4; y++) for (let x = 0; x < 3; x++) if (onPants(x0 + x, y0 + y)) px(T, x0 + x, y0 + y, code(PM, y === 0 ? 0 : y === 1 || x !== 1 || y === 3 ? 3 : 2));
      }
      if (pants === "camo" || pants === "pajama")   // Tarnflecken in hellem und dunklem Hosenton bzw. Pünktchen in Akzentfarbe
        for (let p = 0; p < W * W; p++) {
          if (!m[p] || matOf(T[p]) !== PM || toneOf(T[p]) === 4) continue;
          const x = p % W, y = ((p / W) | 0) - by;
          if (pants === "pajama") { if (y % 3 === 0 && (x + y) % 4 === 0) T[p] = code(ACC, 1); continue; }
          const n = hash(x >> 1, y >> 1); if (n < 0.3) T[p] = code(PM, 3); else if (n > 0.72) T[p] = code(PM, 0);
        }
      if (pants === "jogger") {   // Seitenstreifen in Akzentfarbe, Bündchen am Knöchel
        for (let k = 0; k <= 20; k++) { const c = k <= 10 ? at(h, knee, k / 10) : at(knee, ank, (k - 10) / 10), x = Math.round(c[0]) + 1, y = Math.round(c[1]); if (onPants(x, y)) px(T, x, y, code(ACC, 1)); }
        for (let p = 0; p < W * W; p++) if (m[p] && matOf(T[p]) === PM && toneOf(T[p]) !== 4 && (p % W - ank[0]) ** 2 + (((p / W) | 0) - ank[1]) ** 2 < 5) T[p] = code(PM, ((p / W) | 0) % 2 ? 2 : 3);
      }
      if (costume === "cow") spots(near ? [[...at(h, knee, 0.5), 1.8]] : [[...at(knee, ank, 0.4), 1.6]]);
      if (!overShoe) shoe();
      if (legs === "rollerskates")   // Platte und zwei Rollen unter dem Schuh
        stamp(T, ["oooooooooooo", ".oAAo..oAAo.", ".oASo..oASo.", "..oo....oo.."], shoeX, shoeY + 6, { key: { o: fx("frame"), A: code(ACC, 1), S: code(ACC, 3) } });
      if (legs === "rainboots") {   // glatte Gummistiefel bis unters Knie mit Glanzstreifen
        const b = mk(), t0 = at(ank, knee, 0.75);
        capsule(b, t0[0], t0[1], ank[0], ank[1] + 1, 3.7);
        for (let p = 0; p < W * W; p++) if (b[p] && (p % W - t0[0]) ** 2 + (((p / W) | 0) - t0[1]) ** 2 < 2.56) b[p] = 2;
        for (let k = 2; k <= 7; k++) { const c = at(t0, ank, k / 10); set(b, c[0] - 1.5, c[1], 3); }
        paint(T, b, SHOES, { hl: 0, sh: 1 });
      }
      if (legs === "furboots") {   // flauschiger Schaft bis über die halbe Wade, ausgefranster Rand
        const b = mk(), o = mk(), t0 = at(ank, knee, 0.6), ax = Math.round(ank[0]), ay = Math.round(ank[1]);
        capsule(b, t0[0], t0[1], ank[0], ank[1] + 1, 3.8); capsule(o, t0[0], t0[1], ank[0], ank[1] + 1, 4.8);
        for (let y = 0; y < W; y++) for (let x = 0; x < W; x++) {
          const p = y * W + x;
          if (o[p] && !b[p] && hash(x - ax, y - ay) < 0.45) b[p] = 1;
          if (b[p]) { const n = hash(x - ax + 7, y - ay + 3); if (n < 0.18) b[p] = 3; else if (n < 0.3) b[p] = 2; }
        }
        paint(T, b, SHOES, { hl: 1, sh: 1 });
      }
    };
    leg(HIP_F, P.legF, false); leg(HIP_N, P.legN, true);
    if (pants === "lederhose") {   // Hosenlatz mit Hirschhorn-Knöpfen
      for (let y = 57; y <= 60; y++) { px(T, 38, y + by, code(PANTS, 3)); px(T, 44, y + by, code(PANTS, 3)); }
      for (let x = 39; x <= 43; x++) px(T, x, 60 + by, code(PANTS, 3));
      px(T, 39, 58 + by, fx("mug2")); px(T, 43, 58 + by, fx("mug2"));
    }
    // Rock und Kleid: ausgestellter Saum über den Oberschenkeln, oben vom Rumpf verdeckt, mit Falten
    const skirt = (mat, y1, flare = 0.32, folds = [37.5, 41.5, 45.5], spread = 0.03) => {
      const m = mk();
      for (let y = 54; y <= y1; y++) { const w = (y - 54) * flare; for (let x = Math.round(35 - w); x <= Math.round(48 + w); x++) set(m, x, y + uy); }
      for (const f of folds) for (let y = 59; y < y1; y++) set(m, 41.5 + (f - 41.5) * (1 + (y - 54) * spread), y + uy, 2);
      paint(T, m, mat, { sh: 1 });
    };
    if (pants === "skirt") skirt(PANTS, 65);
    if (pants === "kilt") {   // Schottenrock: Karo in Akzentfarbe, Felltasche vorn
      skirt(PANTS, 66, 0.2, [36.5, 39.5, 42.5, 45.5], 0.02);
      for (let y = 54 + uy; y <= 66 + uy; y++) for (let x = 28; x <= 56; x++) {
        const c = T[y * W + x]; if (matOf(c) !== PANTS || toneOf(c) === 4) continue;
        const t = toneOf(c), hz = (y - uy) % 4 === 1, vt = x % 4 === 1;
        T[y * W + x] = hz && vt ? code(ACC, Math.min(3, t + 1)) : vt || hz ? code(ACC, t) : c;
      }
      stamp(T, ["oooo", "obbo", "oaao", ".oo."], 40, 57 + uy, { key: SPORRAN_KEY });
    }
    if (pants === "tutu") {   // Tüllrock: weit abstehend, gezackter Saum, Glanzpunkte
      const m = mk();
      for (let y = 54; y <= 63; y++) { const w = y < 57 ? 0 : 2 + (y - 57) * 1.25; for (let x = Math.round(35 - w); x <= Math.round(48 + w); x++) if (y < 63 || x % 2 === 0) set(m, x, y + uy, (y === 59 && x % 3 === 0) || (y === 61 && x % 3 === 1) ? 3 : 1); }
      paint(T, m, PANTS, { hl: 1, sh: 1 });
    }
    if (top === "dress") skirt(TOP, 67);
    if (top === "labcoat" || top === "bathrobe") skirt(TOP, 66, 0.14, [41.5], 0);   // Kittel reicht über die Oberschenkel, vorn geknöpft
    if (top === "maid") {   // Maid-Kleid: weiter Rock mit weißem Petticoat, der unten hervorschaut
      skirt(TOP, 66, 0.42, [37.5, 41.5, 45.5], 0.04);
      for (let x = 20; x < 64; x++) {
        const c = T[(66 + uy) * W + x], c1 = T[(65 + uy) * W + x];
        if (matOf(c) === TOP) px(T, x, 66 + uy, fx(x % 2 ? "mug2" : "cord"));
        if (matOf(c1) === TOP && toneOf(c1) !== 4 && x % 2 === 0) px(T, x, 65 + uy, fx("cord"));
      }
    }
    if (top === "gown") {   // Prinzessinnenkleid: bodenlanger Reifrock, Borte in Akzentfarbe am Saum, Glitzer
      skirt(TOP, 71, 0.55, [35.5, 39.5, 43.5, 47.5], 0.05);
      const on = (x, y) => { const c = T[(y + uy) * W + x]; return matOf(c) === TOP && toneOf(c) !== 4; };
      for (let x = 20; x < 64; x++) { if (on(x, 69)) px(T, x, 69 + uy, code(ACC, 1)); if (on(x, 70)) px(T, x, 70 + uy, code(ACC, 2)); }
      for (const [x, y] of [[33, 62], [40, 66], [47, 60], [51, 66], [37, 59], [44, 63], [30, 67], [54, 63]]) if (on(x, y)) px(T, x, y + uy, fx("white"));
    }

    // 3) Rumpf: Pixel aus der Referenz, Varianten ändern nur Details
    stamp(T, REF_TORSO, OX + 15, OY + 28 + uy, { stripe });
    const tp = (x, y, c) => px(T, x, y + uy, c);
    // Karomuster: senkrechte Streifen in Akzentfarbe, waagerechte als dunkler Ton, Kreuzungen dunkler Akzent
    const plaid = p => {
      const c = T[p]; if (matOf(c) !== TOP || toneOf(c) === 4) return;
      const t = toneOf(c), x = p % W, y = (p / W) | 0, h = ((y - uy - 41) % 5 + 5) % 5 < 2, v = (x % 5 + 5) % 5 < 2;
      if (h && v) T[p] = code(ACC, Math.min(3, t + 1)); else if (v) T[p] = code(ACC, t); else if (h) T[p] = code(TOP, Math.min(3, t + 2));
    };
    // Hawaii-Blüten: je 6×6 Kachel zwei Blüten in Akzentfarbe mit heller Mitte
    const flowers = p => {
      const c = T[p]; if (matOf(c) !== TOP || toneOf(c) === 4) return;
      const tx = (p % W) % 6, ty = ((((p / W) | 0) - uy) % 6 + 6) % 6;
      for (const [fx0, fy0] of [[1, 1], [4, 4]]) {
        const d = Math.abs(tx - fx0) + Math.abs(ty - fy0);
        if (d === 0) T[p] = fx("cord"); else if (d === 1) T[p] = code(ACC, Math.min(3, toneOf(c)));
      }
    };
    if (top === "flannel") for (let y = 39 + uy; y <= 57 + uy; y++) for (let x = 33; x <= 50; x++) if (inb(x, y)) plaid(y * W + x);
    if (top === "hawaii") for (let y = 39 + uy; y <= 57 + uy; y++) for (let x = 33; x <= 50; x++) if (inb(x, y)) flowers(y * W + x);
    if (top === "shirt" || top === "flannel" || top === "polo" || top === "hawaii") {   // Kragenspitzen; Hemd mit Knopfleiste, Polo mit kurzer Leiste und Logo
      const [y1, btn] = top === "polo" ? [47, [44, 46]] : [55, [46, 50, 54]];
      for (let y = 44; y <= y1; y++) tp(41, y, code(TOP, 2));
      for (const y of btn) tp(41, y, code(TOP, 4));
      for (const [x, y] of SHIRT_COLLAR[0]) tp(x, y, code(TOP, 0));
      for (const [x, y] of SHIRT_COLLAR[1]) tp(x, y, code(TOP, 3));
      if (top === "polo") { tp(45, 46, code(ACC, 1)); tp(46, 46, code(ACC, 1)); tp(45, 47, code(ACC, 2)); tp(46, 47, code(ACC, 2)); }
    }
    if (top === "croptop") {   // endet über dem Bauchnabel: darunter Haut, Saum etwas dunkler
      for (let y = 50; y <= 56; y++) for (let x = 34; x <= 49; x++) {
        const c = T[(y + uy) * W + x]; if (matOf(c) !== TOP) continue; const t = toneOf(c);
        if (y === 50) { if (t !== 4) tp(x, y, code(TOP, 3)); } else tp(x, y, code(SKIN, t === 4 ? 4 : t >= 2 ? 2 : 1));
      }
      tp(41, 54, code(SKIN, 3));
    }
    if (costume === "cow") spots([[37, 46 + uy, 2.2], [46, 51 + uy, 2.6], [40, 55 + uy, 1.8], [47, 43 + uy, 1.4]]);
    if (top === "hoodie") {
      const m = mk(); capsule(m, 35.5, 41.6 + uy, 38, 42.6 + uy, 2); capsule(m, 44.5, 42.8 + uy, 49.5, 42 + uy, 2.1);   // flacher Kapuzenwulst auf den Schultern
      paint(T, m, TOP, { sh: 1 });
      for (let x = 38; x <= 45; x++) tp(x, 50, code(TOP, 2));
      for (let y = 51; y <= 55; y++) { tp(37, y, code(TOP, 2)); tp(46, y, code(TOP, 2)); }
      for (const x of [39, 43]) { for (let y = 43; y <= 47; y++) tp(x, y, fx("cord")); tp(x, 48, fx("mug3")); }
    }
    if (top === "cardigan") for (let y = 43; y <= 56; y++) for (let x = 38; x <= 43; x++) tp(x, y, code(ACC, x === 38 || x === 43 ? 2 : 1));
    if (top === "dress" || top === "gown") for (let x = 36; x <= 47; x++) { tp(x, 55, code(ACC, 1)); tp(x, 56, code(ACC, 3)); }   // Gürtel
    if (top === "gown") {   // Borte am Ausschnitt, spitze Taille
      for (let x = 35; x <= 48; x++) { const c = T[(41 + uy) * W + x]; if (matOf(c) === TOP && toneOf(c) !== 4) tp(x, 41, code(ACC, 0)); }
      tp(40, 57, code(ACC, 3)); tp(41, 57, code(ACC, 1)); tp(42, 57, code(ACC, 1)); tp(43, 57, code(ACC, 3)); tp(41, 58, code(ACC, 3)); tp(42, 58, code(ACC, 3));
    }
    if (top === "maid") {   // weiße Schürze mit Latz und Rüschenkante, Bubikragen, Bund mit Schleife
      const apron = (x, y, edge) => tp(x, y, fx(edge ? "mug3" : "cord"));
      for (let y = 45; y <= 52; y++) for (let x = 38; x <= 45; x++) apron(x, y, x === 38 || x === 45 || y === 45);
      for (let x = 38; x <= 45; x += 2) tp(x, 44, fx("cord"));
      for (let y = 53; y <= 64; y++) {
        const w = (y - 53) * 0.3, x0 = Math.round(37 - w), x1 = Math.round(46 + w);
        for (let x = x0; x <= x1; x++) apron(x, y, x === x0 || x === x1);
        if (y >= 56 && y < 64) tp(x1 - 1, y, fx("mug2"));
      }
      for (let x = 36; x <= 48; x++) tp(x, 64, fx((x % 2) ? "mug2" : "cord"));
      for (let x = 36; x <= 47; x++) tp(x, 54, code(TOP, 3));
      tp(48, 53, fx("cord")); tp(49, 54, fx("cord")); tp(48, 55, fx("mug2")); tp(49, 56, fx("mug2"));   // Schleife hinten
      for (const [x, y] of [[36, 40], [37, 40], [38, 41], [39, 41], [40, 42], [43, 42], [44, 41], [45, 41], [46, 40], [47, 40]]) tp(x, y, fx("cord"));
      tp(41, 42, fx("mug2")); tp(42, 42, fx("mug2")); tp(36, 41, fx("mug3")); tp(47, 41, fx("mug3"));
    }
    if (top === "tanktop")   // Tanktop: schmale Träger, Schultern und Ausschnitt frei
      for (let y = 39; y <= 44; y++) for (let x = 33; x <= 50; x++) {
        const c = T[(y + uy) * W + x]; if (matOf(c) !== TOP || x === 37 || x === 38 || x === 45 || x === 46) continue;
        const t = toneOf(c);
        if (y === 44 && x > 38 && x < 45) tp(x, y, code(TOP, 3)); else tp(x, y, code(SKIN, t === 4 ? 4 : t >= 2 ? 2 : 1));
      }
    if (top === "superhero")   // Superheld: Wappen mit Blitz auf der Brust
      stamp(T, ["ooooooo", "oaaawao", "oaawaao", ".owwwo.", "..oawo.", "...wo.."], 38, 45 + uy, { key: HERO_KEY });
    if (top === "xmas") {   // Weihnachtspulli: Bordüre mit Rauten, Schneeflocken
      for (let y = 46; y <= 50; y++) for (let x = 33; x <= 50; x++) {
        const c = T[(y + uy) * W + x]; if (matOf(c) !== TOP || toneOf(c) === 4) continue;
        if (y === 46 || y === 50) tp(x, y, code(ACC, 1));
        else if (Math.abs((x % 4) - 1.5) + Math.abs(y - 48) <= 1.5) tp(x, y, fx("cord"));
      }
      for (const [x, y] of [[37, 43], [44, 42], [40, 53], [46, 55], [36, 55]]) { const c = T[(y + uy) * W + x]; if (matOf(c) === TOP && toneOf(c) !== 4) tp(x, y, fx("cord")); }
    }
    if (top === "jersey") {   // Trikot: V-Kragen und Rückennummer 10 vorn in Akzentfarbe
      for (let i = 0; i <= 3; i++) { tp(37 + i, 41 + i, code(ACC, 1)); tp(46 - i, 41 + i, code(ACC, 2)); }
      const dg = ["xxx.xxx", ".xx.x.x", "..x.x.x", "..x.x.x", "..x.xxx"];   // „1“ und „0“
      dg.forEach((r, y) => { for (let x = 0; x < r.length; x++) if (r[x] === "x") tp(38 + x, 47 + y, code(ACC, y === 4 ? 2 : 1)); });
      tp(38, 47, code(TOP, 1)); tp(39, 47, code(ACC, 1));
    }
    if (costume === "dino")   // heller Bauch
      for (let y = 45; y <= 57; y++) for (let x = 35; x <= 46; x++) {
        const c = T[(y + uy) * W + x]; if (matOf(c) !== TOP || toneOf(c) === 4 || ((x - 40.5) / 4.6) ** 2 + ((y - 51.5) / 6.6) ** 2 > 1) continue;
        tp(x, y, fx((y - 45) % 3 === 0 ? "mate1" : "mateL"));
      }
    if (top === "bathrobe") {   // Bademantel: Schalkragen, Haut im Ausschnitt, Gürtel in Akzentfarbe
      for (let y = 41; y <= 49; y++) { const w = (49 - y) * 0.42; for (let x = 36; x <= 47; x++) { const d = Math.abs(x - 41.5); if (d <= w) tp(x, y, code(SKIN, y === 41 ? 2 : 1)); else if (d <= w + 2) tp(x, y, code(TOP, d <= w + 1 ? 0 : 2)); } }
      for (let x = 35; x <= 48; x++) { tp(x, 53, code(ACC, 1)); tp(x, 54, code(ACC, 3)); }
      tp(39, 55, code(ACC, 1)); tp(39, 56, code(ACC, 1)); tp(40, 55, code(ACC, 3)); tp(38, 57, code(ACC, 1)); tp(40, 57, code(ACC, 2));
    }
    if (top === "blazer" || top === "labcoat" || top === "tuxedo") {   // Revers: V-Ausschnitt mit Hemd in Akzentfarbe (Smoking: weiß), helle Revers-Kante, Knöpfe, Brusttasche
      for (let y = 41; y <= 49; y++) {
        const w = (49 - y) * 0.42;
        for (let x = 36; x <= 47; x++) {
          const d = Math.abs(x - 41.5);
          if (d <= w) tp(x, y, top === "tuxedo" ? fx(y === 41 ? "mug2" : "cord") : code(ACC, y === 41 ? 2 : 1)); else if (d <= w + 1) tp(x, y, code(TOP, 4)); else if (d <= w + 2) tp(x, y, code(TOP, 0));
        }
      }
      for (const y of [51, 54]) tp(41, y, code(TOP, 4));
      for (let x = 44; x <= 46; x++) tp(x, 46, code(TOP, 3));
      if (top === "tuxedo") { stamp(T, ["o...o", "ooAoo", "o...o"], 39, 42 + uy, { key: TUX_KEY }); tp(44, 45, fx("cord")); tp(45, 45, fx("cord")); tp(45, 44, fx("cord")); }   // Fliege, Einstecktuch
      if (top === "labcoat") { tp(44, 44, fx("blue")); tp(44, 45, fx("blue")); tp(46, 45, fx("red")); tp(45, 45, fx("frame")); }   // Stifte in der Brusttasche
    }
    if (top === "overalls") {   // Latz und Träger in Hosenfarbe, goldene Knöpfe
      const m = mk(); rect(m, 37, 48 + uy, 46, 57 + uy); rect(m, 37, 41 + uy, 38, 47 + uy); rect(m, 45, 41 + uy, 46, 47 + uy);
      for (let x = 39; x <= 44; x++) m[(51 + uy) * W + x] = 2;
      paint(T, m, PANTS, { sh: 1 });
      tp(38, 48, fx("gold")); tp(45, 48, fx("gold"));
    }
    if (top === "apron") {   // Barista-Schürze in Akzentfarbe: Latz, Bänder, breiter Rock über den Oberschenkeln, Tasche
      const m = mk(); rect(m, 38, 46 + uy, 45, 52 + uy); rect(m, 36, 53 + uy, 47, 62 + uy);
      for (let x = 36; x <= 47; x++) m[(53 + uy) * W + x] = 2;
      for (let y = 57; y <= 59; y++) for (let x = 39; x <= 44; x++) if (y === 57 || x === 39 || x === 44) m[(y + uy) * W + x] = 2;
      paint(T, m, ACC, { sh: 1 });
      for (let y = 41; y <= 45; y++) { tp(38, y, code(ACC, 3)); tp(45, y, code(ACC, 3)); }
      tp(48, 53, code(ACC, 3)); tp(49, 54, code(ACC, 3)); tp(48, 55, code(ACC, 3));
    }
    if (pants === "lederhose" && !["dress", "gown", "apron", "overalls", "labcoat", "maid", "bathrobe"].includes(top)) {   // Hosenträger mit Quersteg und Stickerei
      const m = mk(); rect(m, 37, 41 + uy, 38, 56 + uy); rect(m, 45, 41 + uy, 46, 56 + uy); rect(m, 37, 46 + uy, 46, 48 + uy);
      paint(T, m, PANTS, { sh: 0 });
      tp(41, 47, code(ACC, 1)); tp(42, 47, code(ACC, 1)); tp(40, 47, fx("white")); tp(43, 47, fx("white"));
    }

    // 4) Kopf: berechneter Schädel, darüber das Gesicht aus der Referenz
    const skull = mk(); for (let y = 12; y < 44; y++) for (let x = 24; x < 56; x++) if (inSkull(x, y)) skull[y * W + x] = 1;
    const head = shift(skull, hx, hy), before = T.slice();
    paint(T, head, SKIN, { sh: 2 });
    for (let y = 27 + hy; y < W; y++) {   // links vom Referenz-Gesicht und unter dem Kinn gilt nur die Referenz
      const row = REF_FACE[y - 27 - hy], first = row ? row.search(/[^.]/) : 99;
      for (let x = 0; x < W; x++) if (head[y * W + x] && x < OX + 9 + hx + first) T[y * W + x] = before[y * W + x];
    }
    stamp(T, REF_FACE, OX + 9 + hx, OY + 16 + hy);
    const beard = recipe.beard, beardLow = [];
    if (beard === "stubble") { for (let y = 34; y <= 39; y++) for (let x = 30; x <= 46; x++) { const p = (y + hy) * W + x + hx; if ((x + 2 * y) % 4 === 0 && matOf(T[p]) === SKIN && toneOf(T[p]) < 3) T[p] = code(HAIR, 0); } }
    else if (beard !== "none") {
      const m = mk(), face = (x, y) => { const c = T[(y + hy) * W + x + hx]; return matOf(c) === SKIN || c === fx("mouth"); };
      if (beard === "full") for (let y = 33; y <= 40; y++) for (let x = 28; x <= 47; x++) if (face(x, y) && (y >= 37 || x >= 44 || x <= 31)) m[y * W + x] = 1;
      if (beard === "goatee") for (let y = 37; y <= 40; y++) for (let x = 33; x <= 41; x++) if (face(x, y)) m[y * W + x] = 1;
      if (beard === "longbeard") {   // Rauschebart: Vollbart, der spitz bis auf die Brust fällt
        for (let y = 33; y <= 40; y++) for (let x = 28; x <= 47; x++) if (face(x, y) && (y >= 36 || x >= 44 || x <= 31)) m[y * W + x] = 1;
        for (let y = 40; y <= 52; y++) { const k = (y - 40) / 12; for (let x = Math.round(31 + k * 7); x <= Math.round(46 - k * 5); x++) m[y * W + x] = 1; }
        for (const [x0, y0] of [[36, 41], [40, 43], [38, 47], [42, 46]]) for (let k = 0; k < 4; k++) set(m, x0 + k * 0.3, y0 + k, 2);   // Strähnen
      }
      if (beard === "viking") {   // Wikingerbart: Vollbart mit zwei geflochtenen Zöpfen bis auf die Brust
        for (let y = 33; y <= 40; y++) for (let x = 28; x <= 47; x++) if (face(x, y) && (y >= 37 || x >= 44 || x <= 31)) m[y * W + x] = 1;
        for (const x0 of [34, 41]) { capsule(m, x0 + 0.5, 40, x0, 47, 1.4); for (let y = 42; y <= 46; y += 2) set(m, x0, y, 2); }
      }
      if (beard === "pencil") { rect(m, 35, 34, 39, 34); set(m, 34, 35); set(m, 40, 35); }   // dünnes Oberlippenbärtchen mit hängenden Spitzen
      if (beard === "soulpatch") { rect(m, 36, 38, 38, 38); set(m, 37, 39); }
      if (beard === "vandyke") {   // Spitzbart mit Schnurrbart, unten spitz zulaufend
        for (let y = 37; y <= 40; y++) for (let x = 34; x <= 40; x++) if (face(x, y) && !(y === 37 && x >= 36 && x <= 38)) m[y * W + x] = 1;
        rect(m, 35, 41, 39, 41); rect(m, 36, 42, 38, 42); set(m, 37, 43);
      }
      if (beard === "sideburns") for (let y = 28; y <= 36; y++) for (let x = 44; x <= 47; x++) if (face(x, y) && x >= (y >= 34 ? 45 : 44)) m[y * W + x] = 1;
      if (beard === "chinstrap") for (let y = 30; y <= 40; y++) for (let x = 28; x <= 47; x++) if (face(x, y) && (y >= 39 || (x >= 45 && y >= 31) || (x >= 43 && y >= 37))) m[y * W + x] = 1;
      if (!["sideburns", "chinstrap", "pencil", "soulpatch"].includes(beard)) { rect(m, 34, 34, 40, 34); rect(m, 33, 35, 35, 35); rect(m, 39, 35, 41, 35); }
      if (beard === "handlebar") for (const [x, y] of [[32, 35], [31, 34], [31, 33], [30, 32], [42, 35], [43, 34], [43, 33], [44, 32]]) m[y * W + x] = 1;   // hochgezwirbelte Enden
      paint(T, shift(m, hx, hy), HAIR, { hair: true, soft: true });
      if (P.mouth === "flat") stamp(T, ["mmm"], 36 + hx, 36 + hy);
      if (beard === "viking") for (const x of [34, 41]) { px(T, x + hx, 44 + hy, code(ACC, 1)); px(T, x + 1 + hx, 44 + hy, code(ACC, 2)); px(T, x + hx, 45 + hy, code(ACC, 3)); }   // Perlen in Akzentfarbe
      if (beard === "longbeard" || beard === "viking")   // der Teil auf der Brust liegt über Schal, Krawatte und Co.
        for (let y = 41; y < W; y++) for (let x = 0; x < W; x++) if (m[y * W + x] && inb(x + hx, y + hy)) { const q = (y + hy) * W + x + hx; beardLow.push([q, T[q]]); }
    }
    expression(T, hx, hy, P, recipe);

    // 5) Haare, Ohr, Kopfbedeckung
    // Rasterfrisuren: Krone und Kochmütze sitzen schmal oben im Haar, darunter nichts kappen; sonst bekommt die Schnittkante eine Kontur
    const hairClip = hair.drape && (hat === "crown" || hat === "chef") ? 0 : clipY;
    if (hair.ref) {
      stamp(T, hair.ref, OX + hx, OY + hy, { minRow: hairClip ? hairClip - OY : 0, key: HAIR_KEY });
      if (hair.drape && hairClip) { const r = hair.ref[hairClip - OY] || ""; for (let c = 0; c < r.length; c++) if ("12345".includes(r[c])) px(T, OX + c + hx, hairClip + hy, code(HAIR, 4)); }
    } else {
      let hf = hair.front; if (clipY) { hf = hf.slice(); hf.fill(0, 0, clipY * W); }
      paint(T, shift(hf, hx, hy), HAIR, { hair: true, soft: true });
    }
    if (!hair.drape) for (let y = 2; y < W; y++) for (let x = 0; x < W; x++) {   // Schlagschatten der Haare auf der Stirn
      const p = y * W + x; if (y - hy < 27 && head[p] && matOf(T[p]) === SKIN && toneOf(T[p]) < 2 && (matOf(T[p - W]) === HAIR || matOf(T[p - 2 * W]) === HAIR)) T[p] = code(SKIN, 2);
    }
    if (hair.ear || (clipY && !hair.back && recipe.hair !== "bob" && recipe.hair !== "afro")) stamp(T, REF_EAR, OX + 28 + hx, OY + 19 + hy);
    let hairTop = 15;
    for (let y = 1; y < 30 + hy; y++) if ([39, 40, 41, 42, 43].some(x => T[y * W + x + hx])) { hairTop = y - hy; break; }
    if (top === "maid" && hat === "none") {   // Rüschenhaube: weißes Band mit gezacktem Rand auf dem Scheitel
      const topAt = x => { for (let y = 1; y < 40 + hy; y++) if (T[y * W + x + hx]) return y - hy; return 20; };
      for (let x = 33; x <= 50; x++) {
        const y0 = topAt(x) + 2;
        px(T, x + hx, y0 - 1 + hy, fx(x % 2 ? "mug3" : "cord")); px(T, x + hx, y0 + hy, fx("cord")); px(T, x + hx, y0 + 1 + hy, fx("mug2"));
        if (x % 2 === 0) px(T, x + hx, y0 - 2 + hy, fx("mug3"));
      }
    }
    if (hat === "catears" || (hat === "none" && costume)) {
      const topAt = x => { for (let y = 1; y < 40 + hy; y++) if (T[y * W + x + hx]) return y - hy; return 20; };   // oberste belegte Zeile der Spalte, relativ zum Kopf
      if (costume === "cow" && hat === "none") {   // Schlappohren seitlich, kleine Hörner oben
        const m = mk(); capsule(m, 50.5, 23, 55, 27, 1.9); capsule(m, 30.5, 22.5, 27, 26, 1.6);
        paint(T, shift(m, hx, hy), TOP, { sh: 1 });
        for (const [x, y] of [[52, 24], [53, 25], [54, 26], [29, 24], [28, 25]]) px(T, x + hx, y + hy, fx("ham"));
        const hk = key({ o: "mugO", a: "mug1", b: "mug3" });
        stamp(T, ["o...", "oo..", "oao.", "oabo", ".oao"], 32 + hx, topAt(34) - 3 + hy, { key: hk });
        stamp(T, ["...o", "..oo", ".oao", "obao", "oao."], 45 + hx, topAt(47) - 3 + hy, { key: hk });
      } else if (costume === "dino" && hat === "none") {   // Rückenzacken in Akzentfarbe vom Scheitel bis in den Nacken
        const m = mk();
        for (const [x, dy] of [[37, 0], [42, 0], [47, 1], [51, 3]]) { const b = topAt(x) + 2; tri(m, x - 2.6, b, x + 2.6, b + dy * 0.6, x + 0.8, b - 6); }
        tri(m, 52.5, 27, 56, 31, 58, 24);
        paint(T, shift(m, hx, hy), ACC, { hl: 1, sh: 1 });
      } else {   // spitze Ohren mit rosa Innenseite, sitzen auf der Frisur
        const mat = hat === "catears" ? ACC : TOP, fb = topAt(34) + 3, bb = topAt(47) + 3, m = mk(), im = mk();
        tri(m, 29.5, fb + 1, 37.5, fb - 1, 31.5, fb - 7); tri(m, 44, bb - 1, 52, bb + 1, 50, bb - 7);
        tri(im, 31.5, fb, 35.5, fb - 1, 32.2, fb - 4.5); tri(im, 46, bb - 1, 50, bb, 49.4, bb - 4.5);
        paint(T, shift(m, hx, hy), mat, { hl: 1, sh: 1 });
        const sim = shift(im, hx, hy);
        for (let p = 0; p < W * W; p++) if (sim[p] && matOf(T[p]) === mat && toneOf(T[p]) !== 4) T[p] = fx("ham");
      }
    }
    if (hat !== "none" && hat !== "headphones" && hat !== "catears") {
      const m = mk(), hp = (x, y, c) => px(T, x + hx, y + hy, c); let o = { hl: 2, sh: 2, soft: true }, post = null;
      const topAt = x => { for (let y = 1; y < 40 + hy; y++) if (T[y * W + x + hx]) return y - hy; return 20; };   // oberste belegte Zeile der Spalte (Haare bzw. Kopf), relativ zum Kopf
      const dome = (g, lim) => { for (let y = 6; y <= lim; y++) for (let x = 20; x < 62; x++) if (inSkull(x, y, g)) m[y * W + x] = 1; };
      switch (hat) {
        case "beanie": case "pompom": {
          // runde Strickkuppel, darunter ein gerippter Umschlag
          for (let y = 9; y <= 21; y++) for (let x = 20; x < 62; x++) if (((x - 40.5) / 14.3) ** 2 + ((y - 23) / 12) ** 2 <= 1) m[y * W + x] = 1;
          for (let y = 22; y <= 25; y++) for (let x = 20; x < 62; x++) if (inSkull(x, y, 3.6)) m[y * W + x] = y === 22 ? 2 : x % 2 === 0 ? 3 : 1;
          o = { hl: 1, sh: 2, soft: true };
          if (hat === "pompom") post = () => { const b = mk(); disc(b, 41 + hx, 8.6 + hy, 3.1); b[(8 + hy) * W + 40 + hx] = 3; b[(10 + hy) * W + 42 + hx] = 2; paint(T, b, ACC, { hl: 1, sh: 1 }); };
          break; }
        case "cap":
          for (let y = 11; y <= 24; y++) for (let x = 20; x < 62; x++) if (((x - 41) / 13.6) ** 2 + ((y - 24.5) / 11.6) ** 2 <= 1) m[y * W + x] = 1;
          for (let i = 0; i <= 9; i++) set(m, 40 - i * 0.45, 14 + i, 2);                       // Naht
          capsule(m, 20.5, 24.8, 33, 23.6, 1.9); set(m, 41, 13, 3); set(m, 42, 13, 3);        // Schirm, Knopf
          o = { hl: 1, sh: 2, soft: true }; break;
        case "tophat": rect(m, 31, 8, 50, 20); capsule(m, 25, 21, 56, 21, 1.6); rect(m, 32, 16, 49, 18, 3); break;
        case "cowboy":
          rect(m, 33, 12, 48, 20); rect(m, 32, 14, 49, 20); m[12 * W + 40] = 0; m[12 * W + 41] = 0;
          capsule(m, 23, 21, 58, 21, 1.7); disc(m, 23, 19.6, 1.6); disc(m, 58, 19.6, 1.6); rect(m, 33, 18, 48, 19, 2); break;
        case "crown":
          rect(m, 31, 15, 50, 21); for (const cx of [32.5, 38, 43, 48.5]) tri(m, cx - 2.6, 15, cx + 2.6, 15, cx, 9);
          post = () => { hp(35, 18, fx("gemR")); hp(36, 18, fx("gemR")); hp(40, 18, fx("gemB")); hp(41, 18, fx("gemB")); hp(45, 18, fx("gemR")); hp(46, 18, fx("gemR")); }; break;
        case "chef": rect(m, 32, 15, 49, 22); disc(m, 34, 13, 4.5); disc(m, 41, 11.5, 5); disc(m, 48, 13, 4.5); rect(m, 33, 19, 48, 19, 2); break;
        case "party": {
          // sitzt oben auf der Frisur, leicht schräg; Höhe richtet sich nach den Haaren
          const base = Math.min(hairTop + 5, 21), tip = Math.max(8, base - 12);
          const half = Math.max(4.5, (base - tip) * 0.62);   // Breite passt sich der Höhe an, damit der Kegel nicht flach wird
          tri(m, 43 - half, base, 43 + half, base - 1, 44, tip); capsule(m, 43 - half, base, 43 + half, base - 1, 0.7);
          for (let y = tip; y < base; y++) for (let x = 30; x < 54; x++) if (m[y * W + x] && (x + y) % 4 === 0) m[y * W + x] = 3;
          o = { hl: 0, sh: 1, soft: true };
          post = () => { const b = mk(); disc(b, 44 + hx, tip - 1 + hy, 1.5); paint(T, b, ACC, { hl: 1, sh: 0 }); };   // Bommel in Hutfarbe mit Kontur
          break; }
        case "headband": for (let y = 21; y <= 24; y++) for (let x = 20; x < 62; x++) if (inSkull(x, y, 2.6)) m[y * W + x] = 1; o = { sh: 1, soft: true }; break;
        case "bow": { const by2 = Math.max(hairTop + 3, 14);   // sitzt seitlich oben auf den Haaren bzw. auf dem Kopf
          tri(m, 47, by2, 41.5, by2 - 4.5, 41.5, by2 + 4.5); tri(m, 47, by2, 52.5, by2 - 4.5, 52.5, by2 + 4.5); disc(m, 47, by2, 1.7); set(m, 47, by2, 2);
          o = { hl: 1, sh: 1 }; break; }
        case "wizard":   // hoher Spitzhut mit geknickter Spitze, Hutband und Sternen
          tri(m, 30, 20, 52, 20, 45, 5); capsule(m, 45, 6, 50, 2, 1.3); capsule(m, 24, 21.5, 57, 21.5, 1.8); rect(m, 32, 17, 50, 18, 2);
          post = () => { for (const [x, y] of [[40, 12], [44, 9], [37, 15], [47, 14]]) { hp(x, y, fx("gold")); } hp(43, 10, fx("white")); hp(39, 13, fx("beerHi")); };
          break;
        case "viking":   // Helmkuppel mit Nietenband und zwei Hörnern
          dome(2.4, 22); for (let y = 21; y <= 23; y++) for (let x = 20; x < 62; x++) if (inSkull(x, y, 2.8)) m[y * W + x] = y === 21 ? 2 : 1;
          for (let y = 10; y <= 20; y++) set(m, 41, y, 3);
          post = () => {
            const hk = key({ o: "mugO", a: "mug1", b: "mug3" });
            stamp(T, ["o......", "oo.....", "oao....", "oaao...", ".oaaoo.", ".oaaabo", "..oaabo", "...oooo"], 23 + hx, 11 + hy, { key: hk });
            stamp(T, ["......o", ".....oo", "....oao", "...oaao", ".ooaao.", "obaaao.", "obaao..", "oooo..."], 52 + hx, 11 + hy, { key: hk });
            for (const x of [26, 31, 36, 46, 51, 56]) if (inSkull(x, 22, 2.8)) hp(x, 22, code(ACC, 0));
          };
          break;
        case "beret": {   // flache Baskenmütze, schräg auf den Haaren, mit Stiel
          const b = Math.min(hairTop + 3, 19);
          for (let y = b - 5; y <= b + 1; y++) for (let x = 24; x < 58; x++) if (((x - 39) / 12.5) ** 2 + ((y - b + 1.5 - (x - 39) * 0.08) / 3.6) ** 2 <= 1) m[y * W + x] = 1;
          capsule(m, 42, b - 5, 43, b - 7, 0.8); for (let x = 30; x <= 48; x++) if (m[(b + 1) * W + x]) m[(b + 1) * W + x] = 2;
          o = { hl: 1, sh: 1, soft: true }; break; }
        case "halo":   // schwebender goldener Ring
          post = () => {
            let top = hairTop; for (let x = 33; x <= 49; x++) top = Math.min(top, topAt(x));   // über der höchsten Stelle, auch über Dutt und Knoten
            const cy = Math.max(top - 4, 3);
            for (let a = 0; a < 360; a += 4) {
              const x = Math.round(41 + 8.5 * Math.cos(rad(a))), y = Math.round(cy + 2.2 * Math.sin(rad(a)));
              hp(x, y, fx(a > 200 && a < 300 ? "beerHi" : a < 180 ? "beer2" : "gold"));
            }
            hp(36, cy - 2, fx("white")); hp(37, cy - 2, fx("white"));
          };
          break;
        case "bucket":   // Fischerhut: runde Kuppel, Krempe hängt rundum schräg nach unten
          for (let y = 9; y <= 21; y++) for (let x = 20; x < 62; x++) if (((x - 40.5) / 11.6) ** 2 + ((y - 21) / 11.5) ** 2 <= 1) m[y * W + x] = 1;
          for (let y = 20; y <= 24; y++) { const w = 12.5 + (y - 20) * 0.9; for (let x = Math.round(40.5 - w); x <= Math.round(40.5 + w); x++) set(m, x, y, y === 20 ? 2 : 1); }
          o = { hl: 1, sh: 1, soft: true }; break;
        case "pirate":   // Dreispitz: Krempe hochgeschlagen, seitlich spitz, vorn ein Totenkopf
          for (let x = 22; x <= 59; x++) { const e = ((x - 40.5) / 18.5) ** 2; for (let y = Math.round(17 - 7 * e); y <= Math.round(22 - 2 * e); y++) set(m, x, y); }
          rect(m, 33, 11, 48, 16);
          for (let x = 24; x <= 57; x++) set(m, x, 20 - 4 * ((x - 40.5) / 17) ** 2, 2);
          post = () => stamp(T, [".www.", "wewew", "wwwww", ".w.w."], 39 + hx, 13 + hy, { key: SKULL_KEY });
          break;
        case "flowers":   // Blumenkranz: Blüten rund um den Kopf, dazwischen Blätter
          post = () => [31, 36, 41, 46, 51].forEach((x, i) => {   // jede Blüte liegt auf der Haar- bzw. Kopfkontur ihrer Spalte
            const y = topAt(x) + 1, pe = fx(i % 2 ? "lei2" : "lei1");
            if (i < 4) { hp(x + 2, topAt(x + 2) + 1, fx("lettuce")); hp(x + 3, topAt(x + 3) + 1, fx("lettuce")); }
            hp(x, y - 1, pe); hp(x - 1, y, pe); hp(x + 1, y, pe); hp(x, y + 1, pe); hp(x, y, fx(i % 2 ? "white" : "lei2"));
          });
          break;
        case "antlers": {   // Rentiergeweih auf einem Haarreif, der der Haar- bzw. Kopfkontur folgt, dazu eine rote Nase
          for (let x = 31; x <= 51; x++) { const t0 = topAt(x); set(m, x, t0); set(m, x, t0 + 1); }
          o = { sh: 0, soft: true };
          const lb = topAt(33), rb = topAt(49);   // Fuß des Geweihs steckt im Reif
          post = () => {
            stamp(T, [".o..o..", ".ao.ao.", "..aoa..", "o..ba..", "ao.ba..", ".aaba..", "...ba..", "...oo.."], 29 + hx, lb - 6 + hy, { key: ANTLER_KEY });
            stamp(T, ["..o..o.", ".oa.oa.", "..aoa..", "..ab..o", "..ab.oa", "..abaa.", "..ab...", "..oo..."], 47 + hx, rb - 6 + hy, { key: ANTLER_KEY });
            hp(34, 34, fx("red")); hp(35, 34, fx("red")); hp(34, 35, fx("gemR")); hp(35, 33, fx("white"));
          };
          break; }
        case "propeller":   // Propellermütze: Kappe mit rotem Mittelteil, kleiner Schirm, Propeller obenauf
          dome(2.2, 23); capsule(m, 21.5, 23.6, 31, 23, 1.5);
          for (let y = 12; y <= 21; y++) { set(m, 34, y, 2); set(m, 47, y, 2); }
          post = () => {
            const sm = shift(m, hx, hy);
            for (let p = 0; p < W * W; p++) { const x = p % W - hx; if (sm[p] === 1 && x >= 35 && x <= 46 && matOf(T[p]) === ACC && toneOf(T[p]) !== 4) T[p] = fx(toneOf(T[p]) <= 1 ? "gemR" : "red"); }
            stamp(T, ["rrrr.bbbb", "...ooo...", "....o....", "....o...."], 37 + hx, 10 + hy, { key: PROP_KEY });
          };
          break;
        case "santa":
          dome(3.2, 22); capsule(m, 47, 12, 56, 19, 3);
          post = () => {
            for (let y = 22; y <= 25; y++) for (let x = 20; x < 62; x++) if (inSkull(x, y, 3.6)) hp(x, y, fx(!inSkull(x - 1, y, 3.6) || !inSkull(x + 1, y, 3.6) || y === 25 ? "mug3" : y === 22 ? "white" : "mug1"));
            for (let y = -3; y <= 3; y++) for (let x = -3; x <= 3; x++) if (x * x + y * y <= 8) hp(58 + x, 22 + y, fx(x * x + y * y > 4 ? "mug3" : x + y > 1 ? "mug2" : "white"));
          }; break;
      }
      paint(T, shift(m, hx, hy), ACC, o);
      if (post) post();
    }
    if (hat === "headphones") {
      // Bügel: Viertelbogen von der Ohrmuschel hinauf zum Scheitel. Die Höhe richtet sich nach der Frisur,
      // damit er aufliegt. Hinter dem Scheitel läuft er auf der abgewandten Seite weiter und ist dort verdeckt.
      let topY = 15 + hy;
      for (let y = 1; y < 30 + hy; y++) if ([39, 40, 41, 42, 43].some(x => T[y * W + x + hx])) { topY = y; break; }
      const cx = 41 + hx, cy = 29 + hy, rx = 10, ry = cy - topY + 0.2;
      const arc = (t0, t1) => { const m = mk(); for (let t = t0; t <= t1; t += 1.5) disc(m, cx + rx * Math.cos(rad(t)), cy - ry * Math.sin(rad(t)), 1.9); return m; };
      const seen = T.slice();
      paint(T, arc(90, 128), ACC, { hl: 1, sh: 0 });
      for (let p = 0; p < W * W; p++) if (seen[p]) T[p] = seen[p];
      paint(T, arc(2, 90), ACC, { hl: 1, sh: 0 });
      // Muschel: runde Schale, Polster (dunkel) zur Gesichtsseite
      stamp(T, PHONE_CUP, 47 + hx, 28 + hy, { key: PHONE_KEY });
    }

    // 6) Gesichts-Extras und Brille
    const extra = recipe.extra || "none", fp = (x, y, c) => px(T, x + hx, y + hy, c);
    if (extra === "freckles") for (const [x, y] of [[30, 34], [32, 33], [34, 34], [40, 34], [42, 33], [44, 34]]) { if (matOf(T[(y + hy) * W + x + hx]) === SKIN) fp(x, y, code(SKIN, 3)); }
    if (extra === "blush") for (const [x, y] of [[30, 34], [31, 34], [42, 34], [43, 34], [44, 34]]) { if (matOf(T[(y + hy) * W + x + hx]) === SKIN) fp(x, y, fx("blush")); }
    if (extra === "earring" && hair.ear) { fp(50, 36, fx("gold")); fp(50, 37, fx("gold")); fp(51, 37, fx("gold")); }
    if (extra === "plaster") { for (let x = 41; x <= 44; x++) { fp(x, 33, fx("cord")); fp(x, 34, fx("mug2")); } fp(42, 33, fx("mug2")); }
    const onSkin = (x, y) => matOf(T[(y + hy) * W + x + hx]) === SKIN;
    if (extra === "scar") for (const [x, y, c] of [[45, 29, 4], [44, 30, 4], [44, 31, 4], [43, 32, 4], [43, 33, 4], [42, 34, 4], [43, 30, 3], [45, 31, 3], [42, 33, 3], [44, 33, 3]]) { if (onSkin(x, y)) fp(x, y, code(SKIN, c)); }
    if (extra === "warpaint") for (const [x, y] of [[29, 34], [30, 34], [31, 34], [32, 34], [30, 36], [31, 36], [32, 36], [41, 34], [42, 34], [43, 34], [44, 34], [41, 36], [42, 36], [43, 36]]) { if (onSkin(x, y)) fp(x, y, code(ACC, y === 34 ? 1 : 2)); }
    if (extra === "mole") fp(41, 37, code(SKIN, 4));
    if (extra === "piercing") { fp(33, 34, fx("canO")); fp(32, 35, fx("canS")); fp(32, 36, fx("can1")); fp(33, 36, fx("canS")); fp(34, 35, fx("canO")); }   // silberner Ring am Nasenflügel
    if (extra === "lashes") for (const ex of [32, 39]) { fp(ex - 1, 29, fx("eye")); fp(ex - 2, 30, fx("eye")); fp(ex + 2, 29, fx("eye")); }   // Wimpernschlag an den Lidern
    if (extra === "lipstick") {   // Lippen in Kräftigrot, beim geschlossenen Mund auch die Unterlippe
      for (let y = 34; y <= 38; y++) for (let x = 33; x <= 41; x++) if (T[(y + hy) * W + x + hx] === fx("mouth")) fp(x, y, fx("lip"));
      if (P.mouth === "flat") { fp(37, 37, fx("lip")); fp(36, 37, fx("heart2")); }
    }
    if (extra === "whiskers") {   // Schnurrhaare und rosa Nasenspitze
      for (const [x, y] of [[27, 33], [28, 33], [29, 34], [26, 35], [27, 35], [28, 35], [29, 35], [27, 37], [28, 36], [43, 34], [44, 33], [45, 33], [43, 35], [44, 35], [45, 35], [46, 35], [43, 36], [44, 37]]) fp(x, y, fx("frame"));
      fp(34, 34, fx("ham")); fp(35, 34, fx("ham"));
    }
    if (extra === "teardrop") { fp(41, 34, fx("frame")); fp(40, 35, fx("frame")); fp(41, 35, fx("frame")); }
    if (extra === "eyebags") for (const ex of [32, 39]) { fp(ex - 1, 33, code(SKIN, 2)); fp(ex, 33, code(SKIN, 3)); fp(ex + 1, 33, code(SKIN, 3)); fp(ex + 2, 33, code(SKIN, 2)); }
    if (extra === "sweat") stamp(T, ["..o.", ".oao", "oaab", "oabb", ".oo."], 45 + hx, 24 + hy, { key: SWEAT_KEY });
    const g0 = recipe.glasses;
    if (g0 === "heart") {   // Herzbrille: zwei rosa Herzen, Bügel in Herzrot
      for (const ex of [32, 39]) stamp(T, [".oo.oo.", "oaaobbo", "oabbbbo", ".obbbo.", "..obo..", "...o..."], ex - 3 + hx, 29 + hy, { key: HEART_KEY });
      for (let x = 43; x <= 48; x++) fp(x, 31, fx("heartO"));
    } else if (g0 === "anaglyph") {   // 3D-Brille: Papprahmen, links rot, rechts cyan
      for (let y = 29; y <= 34; y++) for (let x = 29; x <= 43; x++) {
        if (y === 34 && (x === 36 || x === 37)) continue;   // Aussparung für die Nase
        const lens = y > 29 && y < 34 && ((x > 29 && x < 35) || (x > 37 && x < 43));
        fp(x, y, lens ? fx(x < 36 ? "red3d" : "cyan3d") : fx("cord"));
      }
      fp(33, 30, fx("white")); fp(41, 30, fx("white"));
      for (let x = 44; x <= 48; x++) fp(x, 31, fx("cord"));
    } else if (g0 === "browline") {   // Hornbrille: dicker Steg oben, unten dünner Rand
      for (const ex of [32, 39]) for (let y = 29; y <= 34; y++) for (let x = ex - 2; x <= ex + 3; x++) {
        if (y <= 30) fp(x, y, fx(y === 29 && (x === ex - 2 || x === ex + 3) ? "frame" : "brow"));
        else if (x === ex - 2 || x === ex + 3 || y === 34) { if (!((x === ex - 2 || x === ex + 3) && y === 34)) fp(x, y, fx("frame")); }
        if (y === 31 && x === ex + 2) fp(x, y, fx("white"));
      }
      fp(36, 30, fx("brow")); for (let x = 43; x <= 48; x++) fp(x, 30, fx("brow"));
    } else if (g0 === "visor") {   // Cyber-Visor: durchgehendes Band in Akzentfarbe mit Lichtstreifen
      for (let y = 29; y <= 33; y++) for (let x = 28; x <= 46; x++) {
        if ((x === 28 || x === 46) && (y === 29 || y === 33)) continue;
        fp(x, y, y === 29 || y === 33 || x === 28 || x === 46 ? code(ACC, 4) : code(ACC, y === 30 ? 0 : y === 31 ? 1 : 2));
      }
      for (const x of [31, 32, 33, 39, 40]) fp(x, 31, fx("white")); fp(30, 30, fx("white"));
      for (let x = 47; x <= 49; x++) { fp(x, 30, fx("frame")); fp(x, 31, fx("frame")); }
    } else if (g0 === "aviator") {   // Pilotenbrille: Tropfengläser mit Goldrand und Doppelsteg
      for (const ex of [32, 39]) stamp(T, ["oooooo", "owaaao", "oaaabo", "oabbbo", ".obbo.", "..oo.."], ex - 2 + hx, 29 + hy, { key: AVIATOR_KEY });
      fp(36, 29, fx("gold")); for (let x = 43; x <= 48; x++) fp(x, 30, fx("gold"));
    } else if (g0 === "cateye") {   // Katzenaugenbrille: Rahmen in Akzentfarbe mit spitzen Ecken nach außen
      stamp(T, ["o......", ".oppppo", ".o....o", ".o....o", "..oooo."], 29 + hx, 29 + hy, { key: CATEYE_KEY });
      stamp(T, ["......o", "oppppo.", "o....o.", "o....o.", ".oooo.."], 37 + hx, 29 + hy, { key: CATEYE_KEY });
      fp(36, 30, code(ACC, 3)); for (let x = 44; x <= 48; x++) fp(x, 30, code(ACC, 3)); fp(34, 31, fx("white")); fp(41, 31, fx("white"));
    } else if (g0 === "ski") {   // Skibrille: großes verspiegeltes Glas, Band in Akzentfarbe
      for (let y = 29; y <= 34; y++) for (let x = 28; x <= 46; x++) {
        if (((x === 28 || x === 46) && (y === 29 || y === 34)) || (y === 34 && x >= 36 && x <= 37)) continue;
        fp(x, y, y === 29 || y === 34 || x === 28 || x === 46 || (y === 33 && (x === 35 || x === 38)) ? fx("frame") : fx(y <= 30 ? "ski1" : y <= 32 ? "ski2" : "wine1"));
      }
      fp(30, 30, fx("white")); fp(31, 30, fx("white")); fp(30, 31, fx("white")); fp(41, 30, fx("white"));
      for (let x = 47; x <= 50; x++) { fp(x, 30, code(ACC, 1)); fp(x, 31, code(ACC, 1)); fp(x, 32, code(ACC, 3)); }
    } else if (g0 === "pixel") {   // Pixel-Sonnenbrille: schwarz mit Treppenglanz
      stamp(T, ["oooooooooooooooooooo", ".owoooo.owoooo", "..owooo..owooo", "...ooo....ooo"], 29 + hx, 29 + hy, { key: PIXEL_KEY });
    } else if (recipe.glasses !== "none") {
      const g = recipe.glasses, dark = g === "sun" || g === "patch", F = fx(dark ? "sun" : "frame"), p = fp;
      for (const ex of g === "monocle" ? [39] : g === "patch" ? [32] : [32, 39]) {
        const x0 = ex - 2, x1 = ex + 3, y0 = 29, y1 = 34;
        for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
          const border = x === x0 || x === x1 || y === y0 || y === y1, corner = (x === x0 || x === x1) && (y === y0 || y === y1);
          if (g !== "square" && corner) continue;
          if (border || dark) p(x, y, F);
        }
        if (g === "sun") { p(ex - 1, 30, fx("sunHi")); p(ex, 30, fx("sunHi")); p(ex - 1, 31, fx("sunHi")); }
        else if (g !== "patch") { p(ex + 2, 30, fx("white")); p(ex + 2, 31, fx("gl2")); }   // Glanz im Glas
      }
      if (g === "monocle") for (const [x, y] of [[42, 35], [43, 36], [43, 37], [44, 38], [44, 39], [45, 40], [45, 41]]) p(x, y, fx("gold"));
      else if (g === "patch") { for (let i = 0; i <= 10; i++) p(36 + i, 29 - Math.round(i * 0.45), F); p(29, 29, F); }
      else { p(36, 31, F); for (let x = 43; x <= 48; x++) p(x, 31, F); }
    }

    if (hat === "headphones" && g0 !== "none") stamp(T, PHONE_CUP, 47 + hx, 28 + hy, { key: PHONE_KEY });   // Brillenbügel verschwinden unter der Ohrmuschel

    // 6b) Hals: Schal, Krawatte, Fliege, Ausweis
    const neck = recipe.neck || "none", np = (x, y, c) => px(T, x, y + uy, c);
    if (neck === "scarf") {
      const m = mk(); rect(m, 35, 39 + uy, 47, 42 + uy); for (const [x, y] of [[35, 39], [47, 39], [35, 42], [47, 42]]) m[(y + uy) * W + x] = 0;
      rect(m, 43, 43 + uy, 46, 50 + uy); for (let x = 36; x <= 46; x += 3) m[(41 + uy) * W + x] = 2;
      paint(T, m, ACC, { sh: 1 }); np(43, 51, code(ACC, 4)); np(45, 51, code(ACC, 4));
    } else if (neck === "tie") {
      stamp(T, ["w.OOO.w", "wwOAOww", ".wOSOw.", "..OAO..", "..OAO..", ".OAAAO.", ".OASAO.", ".OAAAO.", ".OAAAO.", ".OAAAO.", "..OAO..", "...O..."], 38, 40 + uy, { key: NECK_KEY });
    } else if (neck === "bowtie") {
      stamp(T, ["OO.....OO", "OAOO.OOAO", "OAAASAAAO", "OASO.OSAO", "OO.....OO"], 37, 40 + uy, { key: NECK_KEY });
    } else if (neck === "badge") {
      for (let i = 0; i <= 8; i++) { np(37 + Math.round(i * 0.5), 41 + i, code(ACC, 1)); np(45 - Math.round(i * 0.5), 41 + i, code(ACC, 2)); }
      for (let y = 50; y <= 55; y++) for (let x = 39; x <= 43; x++) np(x, y, x === 39 || x === 43 || y === 50 || y === 55 ? fx("frame") : y === 51 ? code(ACC, 1) : fx("white"));
      np(41, 53, fx("mug3"));
    } else if (neck === "necklace") {
      for (const [x, y] of [[38, 42], [39, 43], [40, 44], [41, 44], [42, 44], [43, 43], [44, 42]]) np(x, y, fx("gold")); np(41, 45, fx("gemB"));
    } else if (neck === "diamonds") {   // Steinchen abwechselnd weiß und eisblau, darunter ein geschliffener Diamant
      [[37, 41], [38, 42], [39, 43], [40, 44], [41, 44], [42, 44], [43, 43], [44, 42], [45, 41]].forEach(([x, y], i) => np(x, y, fx(i % 2 ? "gl2" : "white")));
      stamp(T, [".ooo.", "oabco", ".obo.", "..o.."], 39, 45 + uy, { key: DIAMOND_KEY });
    } else if (neck === "lei") {   // Blumenkette: Blüten abwechselnd pink und gelb mit Blättchen
      [[36, 41], [37, 44], [40, 46], [43, 46], [46, 44], [47, 41]].forEach(([x, y], i) => {
        const pe = fx(i % 2 ? "lei2" : "lei1");
        np(x, y - 1, pe); np(x - 1, y, pe); np(x + 1, y, pe); np(x, y + 1, pe); np(x, y, fx(i % 2 ? "lei1" : "lei2"));
        if (i < 5) np(x + (i < 2 ? 1 : 2), y + (i < 2 ? 2 : 1), fx("lettuce"));
      });
    } else if (neck === "cape") {   // Schließe des Umhangs, der Umhang selbst hängt hinter dem Körper
      for (const x of [36, 37, 46, 47]) { np(x, 40, code(ACC, 1)); np(x, 41, code(ACC, 2)); }
      np(35, 41, code(ACC, 4)); np(48, 41, code(ACC, 4));
      stamp(T, [".oo.", "oabo", "obbo", ".oo."], 40, 40 + uy, { key: MEDAL_KEY });
    } else if (neck === "bandana") {   // Halstuch: Dreieck in Akzentfarbe mit Pünktchen
      const m = mk(); tri(m, 34.5, 40.5 + uy, 48.5, 40.5 + uy, 42, 49 + uy);
      paint(T, m, ACC, { sh: 1, hl: 1 });
      for (let y = 42; y <= 47; y++) for (let x = 36; x <= 47; x++) if ((x + y * 2) % 4 === 0 && y % 2 === 0) { const c = T[(y + uy) * W + x]; if (matOf(c) === ACC && toneOf(c) !== 4) np(x, y, fx("cord")); }
    } else if (neck === "medal") {   // Medaille am Band: „Buddy des Monats“
      for (let i = 0; i <= 7; i++) { np(37 + Math.round(i * 0.5), 41 + i, code(ACC, 1)); np(38 + Math.round(i * 0.5), 41 + i, code(ACC, 3)); np(46 - Math.round(i * 0.5), 41 + i, code(ACC, 2)); }
      stamp(T, [".ooo.", "ohggo", "oghso", "oggso", ".ooo."], 39, 48 + uy, { key: MEDAL_KEY });
    }
    else if (neck === "pearls") {   // zwei Reihen Perlen
      [[37, 41], [38, 42], [39, 43], [40, 44], [41, 44], [42, 44], [43, 43], [44, 42], [45, 41]].forEach(([x, y], i) => np(x, y, fx(i % 2 ? "mug2" : "white")));
      [[36, 42], [37, 44], [38, 45], [40, 46], [42, 46], [44, 45], [45, 44], [46, 42]].forEach(([x, y], i) => np(x, y, fx(i % 2 ? "white" : "mug2")));
    } else if (neck === "bell") {   // Halsband in Akzentfarbe mit Glöckchen
      for (let x = 35; x <= 48; x++) { np(x, 40, code(ACC, x === 35 || x === 48 ? 4 : 1)); np(x, 41, code(ACC, x === 35 || x === 48 ? 4 : 3)); }
      stamp(T, [".oo.", "ohgo", "ohgo", "ogso", "oooo", ".so."], 40, 42 + uy, { key: MEDAL_KEY });
    } else if (neck === "whistle") {   // Trillerpfeife am Band
      for (let i = 0; i <= 7; i++) { np(37 + Math.round(i * 0.4), 41 + i, code(ACC, 1)); np(45 - Math.round(i * 0.4), 41 + i, code(ACC, 2)); }
      stamp(T, ["ooooo..", "oaaaaoo", "oabbbao", "oooooo."], 38, 49 + uy, { key: WHISTLE_KEY });
    } else if (neck === "camera") {   // Kamera am Riemen
      for (let i = 0; i <= 6; i++) { np(36 + Math.round(i * 0.2), 41 + i, code(ACC, 1)); np(46 - Math.round(i * 0.2), 41 + i, code(ACC, 2)); }
      stamp(T, [".ooo.....", "ooooooooo", "oasoooaso", "oaoghoaao", "oaoggoaao", "oaaoooaao", "ooooooooo"], 37, 47 + uy, { key: CAMERA_KEY });
    }
    for (const [q, c] of beardLow) T[q] = c;

    // 7) Arme: naher Arm, dann ferner Arm mit Hand und Gegenstand
    let nearHand = [0, 0];
    const arm = (sh, ang, item) => {
      const s = [sh[0], sh[1] + uy], [el, wr, d2] = limb(s, ang[0], ang[1], UA, FA * (ang[2] ?? 1));
      const hand = [wr[0] + d2[0] * 2.5, wr[1] + d2[1] * 2.5], hxr = Math.round(hand[0]), hyr = Math.round(hand[1]);
      if (["tshirt", "dress", "gown", "polo", "croptop", "hawaii", "jersey", "maid", "tanktop"].includes(top)) {
        const sk = mk(); capsule(sk, s[0], s[1], el[0], el[1], 2.7); capsule(sk, el[0], el[1], wr[0], wr[1], 2.7); paint(T, sk, SKIN);
        const d1 = dir(ang[0]), m = mk();
        if (top === "gown" || top === "maid") { capsule(m, s[0], s[1], s[0] + d1[0] * 2.6, s[1] + d1[1] * 2.6, ARM_R + 1.3); paint(T, m, TOP, { hl: 1, merge: [s[0], s[1], 5.5] }); }   // Puffärmel
        else if (top !== "tanktop") { capsule(m, s[0], s[1], s[0] + d1[0] * 3.4, s[1] + d1[1] * 3.4, ARM_R + 0.2); paint(T, m, TOP, { merge: [s[0], s[1], 5.5] }); }
        if (top === "maid") {   // weiße Manschette am Puffärmel
          for (let p = 0; p < W * W; p++) if (m[p] && matOf(T[p]) === TOP && (p % W - s[0]) * d1[0] + (((p / W) | 0) - s[1]) * d1[1] > 2.6) T[p] = fx(toneOf(T[p]) === 4 ? "mug3" : "cord");
        }
        if (top === "hawaii") for (let p = 0; p < W * W; p++) if (m[p]) flowers(p);
        if (top === "jersey")   // Ärmelbündchen in Akzentfarbe
          for (let p = 0; p < W * W; p++) if (m[p] && matOf(T[p]) === TOP && toneOf(T[p]) !== 4 && (p % W - s[0]) * d1[0] + (((p / W) | 0) - s[1]) * d1[1] > 2.4) T[p] = code(ACC, toneOf(T[p]));
      } else {
        const m = mk(); capsule(m, s[0], s[1], el[0], el[1], ARM_R); capsule(m, el[0], el[1], wr[0], wr[1], ARM_R); paint(T, m, TOP, { stripe, merge: [s[0], s[1], 5.5] });
        if (top === "flannel") for (let p = 0; p < W * W; p++) if (m[p]) plaid(p);
        if (costume === "cow") spots([[el[0], el[1], 1.6]]);
      }
      if (hair.drape) stamp(T, hair.ref, OX + hx, OY + hy, { minRow: Math.max(DRAPE_ROW, clipY ? clipY - OY : 0), key: HAIR_KEY });   // Strähnen über der Schulter, Hand und Gegenstand davor
      const it0 = item && recipe.item !== "none" ? ITEMS[recipe.item] : null;
      if (!item) nearHand = [hxr, hyr];
      if (it0 && it0.tool) {   // die Hand umgreift den Griff, beim Zweihandgriff auch die nahe Hand weiter unten
        drawTool(T, recipe.item, hxr, hyr, P, uy, hx, hy, nearHand); stamp(T, REF_HAND, hxr - 4, hyr - 3);
        if (P.twoHand || P.cast === 6) stamp(T, REF_HAND, nearHand[0] - 4, nearHand[1] - 3);
        return;
      }
      if (!(it0 && it0.hideHand && P.itemT === 0 && !P.lowArm)) stamp(T, REF_HAND, hxr - 4, hyr - 3);
      if (it0) {
        const it = ITEMS[recipe.item], off = lerp(it.hold, it.mouth, P.itemT), ox = hxr + Math.round(off[0]), oy = hyr + Math.round(off[1]);
        stamp(T, it.grid, ox, oy, { key: it.key });
        if (info) info.item = { x: ox, y: oy, w: it.grid[0].length, h: it.grid.length, atMouth: P.itemT === 1 };
      }
    };
    arm(SH_N, P.near, false);
    arm(SH_F, P.far, true);
    if (P.gleam) {   // Mogg: die Jawline blitzt – großes Funkeln am Kinn, bei 2 ein kleines am Kieferwinkel
      const gx = 31 + hx, gy = 41 + hy;
      for (const k of [-2, -1, 1, 2]) { px(T, gx + k, gy, fx("gold")); px(T, gx, gy + k, fx("gold")); }
      px(T, gx, gy, fx("white"));
      if (P.gleam > 1) star(T, 45 + hx, 38 + hy, fx("gold"));
    }
    if (info) { info.mouth = [36 + hx, 36 + hy]; info.puff = P.puff; }
    if (P.dx || P.rot || P.flip || P.lean) {   // ganze Figur versetzen (dx), in Achteldrehungen um die Körpermitte drehen (rot, im Uhrzeigersinn), spiegeln (flip), Rumpf neigen (lean)
      // lean: Oberkörper ab der Hüfte zeilenweise scheren – so viele Pixel nach vorn (links), wie der Kopf 24 Zeilen über der Hüfte wandert
      const src = T.slice(), [c, s] = ROT8[P.rot & 7], cx = 41.5, cy = 50.5 + by, hip = 58 + by, shear = y => y < hip ? Math.round(P.lean * (hip - y) / 24) : 0;
      T.fill(0);
      for (let y = 0; y < W; y++) for (let x = 0; x < W; x++) {
        const u = (P.flip ? 83 - x : x) - P.dx - cx, v = y - cy, sx = Math.round(cx + c * u + s * v), sy = Math.round(cy - s * u + c * v);
        const lx = sx + shear(sy);
        if (inb(lx, sy)) T[y * W + x] = src[sy * W + lx];
      }
      if (info) {
        info.mouth[0] -= shear(info.mouth[1]);
        info.mouth = [P.flip ? 83 - P.dx - info.mouth[0] : info.mouth[0] + P.dx, info.mouth[1]];
        if (info.item) { if (P.rot || P.flip) info.item = null; else info.item.x += P.dx - shear(info.item.y); }
      }
    }
    if (P.tornado) tornado(T, P.tornado, P.swirl);
    return T;
  }

  // Wirbelsturm in Akzentfarbe: Trichter mit Spitze am Boden, der sich windet (WOB). Gebogene Ringe (k) steigen mit der Phase auf,
  // Licht und Schatten (sh) laufen seitwärts um den Trichter, das wirkt wie Drehen. swirl = Dicke der Ringe von 24: klein lässt
  // die Figur durchscheinen, 24 verhüllt sie ganz. Nur Ganzzahlen, damit der C#-Port Bit für Bit gleich rechnet.
  const WOB = [0, 1, 1, 1, 0, -1, -1, -1];
  function tornado(T, phase, swirl) {
    if (swirl >= 24) T.fill(0);   // ganz geschlossen: die Figur ist im Wirbel verschwunden
    for (let y = 6; y <= 76; y++) {
      const hw = 2 + ((((76 - y) * 2) / 5) | 0), cx = 41 + WOB[(phase + (y >> 3)) % 8];
      for (let x = cx - hw; x <= cx + hw; x++) {
        const u = x - cx + hw, d = u - hw, k = (y * 3 + (((d * d * 12) / (hw * hw + 1)) | 0) + phase * 7) % 24;
        if (k >= swirl) continue;
        const sh = (u * 3 + 240 - y * 2 + phase * 9) % 24, edge = u < 2 || u > 2 * hw - 2;   // schräge Spiralbänder, laufen seitwärts
        px(T, x, y, k === 0 && sh < 8 ? fx("white") : code(ACC, edge || sh >= 15 ? 3 : sh < 8 ? 1 : 2));
      }
    }
    if (swirl < 12) return;
    for (let s = 0; s < 6; s++) {   // Funken, die um den Wirbel fliegen
      const sx = 41 + ((phase * 7 + s * 13) % 56) - 28, sy = 8 + ((phase * 5 + s * 11) % 56);
      px(T, sx, sy, fx("white")); px(T, sx + 1, sy, fx("white")); px(T, sx + 2, sy, code(ACC, 1)); px(T, sx - 1, sy, code(ACC, 1));
    }
  }

  // ---------- Ausgabe ----------
  function palette(recipe) { const c = recipe.colors || {}; return MATS.map(m => ramp(m === "top" && COSTUMES[recipe.top] ? COSTUMES[recipe.top] : c[m] || DEFAULT.colors[m])); }
  const FXRGB = FXN.map(n => hexRgb(FX[n]));
  function renderFrame(recipe, anim, i, opts) {
    opts = opts || {};
    const T = drawFrame(recipe, anim, i, opts.info || null), pal = palette(recipe), data = new Uint8ClampedArray(W * W * 4);
    for (let p = 0; p < W * W; p++) {
      const c = T[p]; if (!c) continue;
      const rgb = c >= 64 ? FXRGB[c - 64] : pal[(c - 1) >> 3][(c - 1) & 7];
      data[p * 4] = rgb[0]; data[p * 4 + 1] = rgb[1]; data[p * 4 + 2] = rgb[2]; data[p * 4 + 3] = 255;
    }
    if (opts.sticker !== false) {
      const add = [];
      for (let y = 0; y < W; y++) for (let x = 0; x < W; x++) {
        if (T[y * W + x]) continue; let hit = false;
        for (let dy = -1; dy <= 1 && !hit; dy++) for (let dx = -1; dx <= 1; dx++) if ((dx || dy) && inb(x + dx, y + dy) && T[(y + dy) * W + x + dx]) { hit = true; break; }
        if (hit) add.push(y * W + x);
      }
      for (const p of add) { data[p * 4] = data[p * 4 + 1] = data[p * 4 + 2] = 255; data[p * 4 + 3] = 255; }
    }
    return data;
  }

  const DEFAULT = { name: "Ben", hair: "messy", beard: "none", glasses: "none", hat: "none", neck: "none", extra: "none", top: "sweater", pants: "long", legs: "none", item: "coffee", drink: "water",
    colors: { skin: "#fccc8c", hair: "#663d31", top: "#3c74a4", pants: "#62a6ba", shoes: "#335a86", accent: "#e9b949" } };
  const SWATCHES = {
    skin: ["#ffe2c6", "#fccc8c", "#eeb07a", "#d4915f", "#b0714a", "#84523a", "#5e3a2a"],
    hair: ["#663d31", "#2e2a33", "#8a5a3a", "#c98a4a", "#ecc66a", "#f4ead2", "#b9482e", "#e8804a", "#9a9aa6", "#e87a9c", "#5a7ed8", "#4aa88a", "#8a5ac8"],
    top: ["#3c74a4", "#c8504a", "#4c9a5c", "#e2a83a", "#8662b8", "#e07a9a", "#3aa39a", "#e8823c", "#ece6dc", "#8a8a96", "#3c3844", "#2f4a78"],
    pants: ["#62a6ba", "#3e5a8c", "#56505e", "#2e2c36", "#c4a674", "#7a5a40", "#6a8a56", "#b8b2ac"],
    shoes: ["#335a86", "#7a4a34", "#2e2a33", "#ece8e4", "#c8504a", "#4c9a5c", "#e2a83a"],
    accent: ["#e9b949", "#c8504a", "#ece6dc", "#3c3844", "#4c9a5c", "#e07a9a", "#3c74a4", "#8662b8", "#e8823c"],
  };
  const api = { SIZE, GROUND, MATS, ANIMS, FACE, bakeAnims, animInfo, HAIRSTYLES, HATS, NECK, EXTRAS, BEARDS, GLASSES, TOPS, PANTS_STYLES, LEGWEAR, ITEMS, DRINKS, SWATCHES, DEFAULT, renderFrame, ramp };
  if (typeof module !== "undefined" && module.exports) module.exports = api; else root.Rig = api;
})(this);
