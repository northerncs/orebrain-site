// A property on its real ground in 3D (/map/3d, Services/Terrain.cs). One ground mesh with one picture on it: the photo, the shaded relief
// or the bedrock geology, with outlines and faults painted on, so lines follow the ground at any thickness. Drill holes, mines and a low
// wall round each property stand on top. Metres, centred on the box; x = east, y = up, z = south.
(function () {
  'use strict';
  var root = document.getElementById('ob3-root'); if (!root) return;
  var $ = function (id) { return document.getElementById(id); }, NAME = root.dataset.name;
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function msg(t) { $('ob3-msg').hidden = !t; $('ob3-msg').textContent = t || ''; }
  function get(u, kind) {
    return fetch(u, { credentials: 'same-origin' }).then(function (r) {
      if (!r.ok) { var e = new Error(r.status); e.status = r.status; throw e; }
      return kind === 'bin' ? r.arrayBuffer() : kind === 'blob' ? r.blob() : r.json();
    });
  }
  $('ob3-prop').addEventListener('change', function () { if (this.value) location.href = '/map/3d?p=' + encodeURIComponent(this.value); });
  if (!window.THREE || !THREE.OrbitControls) { msg('The 3D library didn\'t load. Check the internet connection and reload the page.'); return; }

  // same colours as /map
  var GROUPS = {
    maficvolc: ['#3f8f4f', 'Mafic-intermediate volcanic (greenstone)'], felsicvolc: ['#9bd27a', 'Felsic volcanic'], ultramafic: ['#7a3e8f', 'Ultramafic'],
    ironfm: ['#c0392b', 'Iron formation'], maficintr: ['#2f6f86', 'Mafic-intermediate intrusive, sills'], alkalic: ['#d46fb0', 'Alkalic, carbonatite'],
    granitic: ['#f2b8a2', 'Granitic intrusive'], gneiss: ['#e8d3c0', 'Gneiss, migmatite'], sediment: ['#d6c36a', 'Sedimentary (Precambrian)'],
    paleozoic: ['#a9c9e8', 'Paleozoic and younger'], other: ['#cfcfcf', 'Other']
  };
  var MDI = { 'Producing Mine': '#d62728', 'Past Producing Mine': '#8c2d04', 'Past Producing Mine (Low Tonnage)': '#b35806', 'Deposit': '#ff7f0e', 'Prospect': '#1f77b4', 'Occurrence': '#555', 'Discretionary Occurrence': '#888' };

  // the same sum as Terrain.Utm in C#
  function utm(lat, lon, zone) {
    var a = 6378137, f = 1 / 298.257222101, n = f / (2 - f), A = a / (1 + n) * (1 + n * n / 4 + n * n * n * n / 64);
    var al = [n / 2 - 2 * n * n / 3 + 5 * n * n * n / 16, 13 * n * n / 48 - 3 * n * n * n / 5, 61 * n * n * n / 240];
    var p = lat * Math.PI / 180, l = (lon - (zone * 6 - 183)) * Math.PI / 180, e = 2 * Math.sqrt(n) / (1 + n);
    var t = Math.sinh(Math.atanh(Math.sin(p)) - e * Math.atanh(e * Math.sin(p))), x = Math.atan2(t, Math.cos(l)), y = Math.atanh(Math.sin(l) / Math.sqrt(1 + t * t)), E = y, N = x;
    for (var j = 1; j <= 3; j++) { E += al[j - 1] * Math.cos(2 * j * x) * Math.sinh(2 * j * y); N += al[j - 1] * Math.sin(2 * j * x) * Math.cosh(2 * j * y); }
    return [500000 + 0.9996 * A * E, 0.9996 * A * N];
  }
  function rings(g) {   // every ring or line of a GeoJSON geometry
    return !g ? [] : g.type === 'LineString' ? [g.coordinates] : g.type === 'MultiLineString' || g.type === 'Polygon' ? g.coordinates
      : g.type === 'MultiPolygon' ? [].concat.apply([], g.coordinates) : g.type === 'GeometryCollection' ? [].concat.apply([], g.geometries.map(rings)) : [];
  }

  var p = root.dataset.box ? 'box=' + root.dataset.box : 'p=' + encodeURIComponent(NAME);   // a drawn box or a target block, else a property
  get('/api/3d/scene?' + p).then(function (S) {
    return get('/api/3d/ground?' + p, 'bin').then(function (b) { return new Uint16Array(b); }, function () { return null; }).then(function (H) { build(S, H); });
  }).catch(function (e) { console.error(e); msg('The 3D view didn\'t load. Reload the page to try again.'); });

  function build(S, H) {
    var COLS = S.cols, ROWS = S.rows, CELL = S.cell, W = (COLS - 1) * CELL, D = (ROWS - 1) * CELL, SIZE = Math.max(W, D), VEX = 3;
    var flat = !H, lidar = flat ? 0 : H[COLS * ROWS], lo = 65535, hi = 0, i;
    if (flat) lo = hi = 0;
    else {
      for (i = 0; i < COLS * ROWS; i++) if (H[i]) { if (H[i] < lo) lo = H[i]; if (H[i] > hi) hi = H[i]; }
      for (i = 0; i < COLS * ROWS; i++) if (!H[i]) H[i] = lo;
    }
    var base = lo / 10;
    function at(x, z) {   // ground height (m above the lowest point) at scene x, z; null outside
      var c = (x + W / 2) / CELL, r = (z + D / 2) / CELL; if (!(c >= 0 && r >= 0 && c <= COLS - 1 && r <= ROWS - 1)) return null; if (flat) return 0;
      var c0 = Math.min(c | 0, COLS - 2), r0 = Math.min(r | 0, ROWS - 2), fc = c - c0, fr = r - r0, k = r0 * COLS + c0;
      return ((H[k] * (1 - fc) + H[k + 1] * fc) * (1 - fr) + (H[k + COLS] * (1 - fc) + H[k + COLS + 1] * fc) * fr) / 10 - base;
    }
    function xz(lonlat) { var q = utm(lonlat[1], lonlat[0], S.zone); return [q[0] - S.e0 - W / 2, S.n0 + D / 2 - q[1]]; }

    var canvas = $('ob3'), renderer;
    try { renderer = new THREE.WebGLRenderer({ canvas: canvas, antialias: true, preserveDrawingBuffer: true }); }   // (kept so "? Ask" can take its picture)
    catch (e) { msg('This browser can\'t show 3D. Try Chrome or Edge on a computer.'); return; }
    // at most 1.5x, as on Kirkland Gold (2026-12-24, Graham: "still a little clunky" next to KG): 2x drew ~1.8x the pixels on a 2.25 screen for little gain
    renderer.setPixelRatio(Math.min(1.5, window.devicePixelRatio || 1));
    var scene = new THREE.Scene(); scene.background = new THREE.Color(0x1b2430);
    var camera = new THREE.PerspectiveCamera(45, 1, SIZE / 2000, SIZE * 8), controls = new THREE.OrbitControls(camera, canvas);
    controls.enableDamping = true; controls.minDistance = SIZE / 150; controls.maxDistance = SIZE * 4;
    // handled as on Kirkland Gold's 3D view: calm turning, little coasting, a left drag on the ground moves it (slides over the ground),
    // a right drag (or Ctrl / Shift + left, or a left drag on the space around the ground) turns and tilts; never below the ground
    controls.dampingFactor = .25; controls.rotateSpeed = .4; controls.panSpeed = .9; controls.screenSpacePanning = false; controls.maxPolarAngle = Math.PI / 2;
    controls.mouseButtons = { LEFT: THREE.MOUSE.PAN, MIDDLE: THREE.MOUSE.DOLLY, RIGHT: THREE.MOUSE.ROTATE };
    controls.touches = { ONE: THREE.TOUCH.PAN, TWO: THREE.TOUCH.DOLLY_ROTATE };
    var world = new THREE.Group(); world.scale.y = VEX; scene.add(world);   // everything in true metres; the height slider only stretches this

    // ---- the ground mesh: every k-th height, at most ~320 a side (was 480 until 2026-12-24, Graham: "Lighten the ground" - moving was clunky
    // next to KG's flat ground); the picture on it carries the finer detail. Heights for holes, clicks and zoom still use the full grid (at())
    var k = Math.max(1, Math.ceil(Math.max(COLS, ROWS) / 320)), mc = Math.ceil((COLS - 1) / k) + 1, mr = Math.ceil((ROWS - 1) / k) + 1;
    var pos = new Float32Array(mc * mr * 3), uv = new Float32Array(mc * mr * 2), idx = new Uint32Array((mc - 1) * (mr - 1) * 6), o = 0, r, c;
    for (r = 0; r < mr; r++) for (c = 0; c < mc; c++) {
      i = r * mc + c; var gc = Math.min(COLS - 1, c * k), gr = Math.min(ROWS - 1, r * k);
      pos[i * 3] = gc * CELL - W / 2; pos[i * 3 + 1] = flat ? 0 : H[gr * COLS + gc] / 10 - base; pos[i * 3 + 2] = gr * CELL - D / 2;
      uv[i * 2] = gc / (COLS - 1); uv[i * 2 + 1] = 1 - gr / (ROWS - 1);
    }
    for (r = 0; r < mr - 1; r++) for (c = 0; c < mc - 1; c++) { i = r * mc + c; idx[o++] = i; idx[o++] = i + mc; idx[o++] = i + 1; idx[o++] = i + 1; idx[o++] = i + mc; idx[o++] = i + mc + 1; }
    var geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.BufferAttribute(pos, 3)); geo.setAttribute('uv', new THREE.BufferAttribute(uv, 2)); geo.setIndex(new THREE.BufferAttribute(idx, 1));
    var side = Math.min(window.innerWidth < 760 ? 2048 : 4096, renderer.capabilities.maxTextureSize), pic = document.createElement('canvas');
    pic.width = Math.round(side * W / SIZE); pic.height = Math.round(side * D / SIZE);
    var ctx = pic.getContext('2d'), tex = new THREE.CanvasTexture(pic); tex.anisotropy = Math.min(8, renderer.capabilities.getMaxAnisotropy());
    var ground = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ map: tex, side: THREE.DoubleSide })); world.add(ground);

    // ---- roads, rail and place names (2026-12-22, Graham: "so we know where we are looking"): Esri's see-through reference tiles (web map squares, the
    // same provider as /map's satellite) stitched into one picture and pinned to the ground point by point, so they sit on the right spot in this UTM box.
    // Drawn on a copy of the ground a hair above it; "Roads and places" in Show turns it off.
    var rgeo = new THREE.BufferGeometry(), ruv = new Float32Array(mc * mr * 2);
    rgeo.setAttribute('position', geo.getAttribute('position')); rgeo.setIndex(geo.getIndex()); rgeo.setAttribute('uv', new THREE.BufferAttribute(ruv, 2));
    var roads = new THREE.Mesh(rgeo, new THREE.MeshBasicMaterial({ transparent: true, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2, side: THREE.DoubleSide }));
    roads.visible = false; roads.renderOrder = 1; world.add(roads);
    (function () {
      var box = $('l-roads'); if (!box) return;   // a page built before the tick existed
      box.onchange = function () { roads.visible = box.checked && !!roads.material.map; draw(); };
      function unutm(E, N) {   // back from UTM to lat/lon: a few Newton steps on utm(), from the middle of the box
        var lat = (S.box[1] + S.box[3]) / 2, lon = (S.box[0] + S.box[2]) / 2, h = 1e-4;
        for (var it = 0; it < 4; it++) {
          var q = utm(lat, lon, S.zone), a = utm(lat + h, lon, S.zone), b = utm(lat, lon + h, S.zone), j11 = (a[0] - q[0]) / h, j21 = (a[1] - q[1]) / h, j12 = (b[0] - q[0]) / h, j22 = (b[1] - q[1]) / h, det = j11 * j22 - j12 * j21;
          lat += (j22 * (E - q[0]) - j12 * (N - q[1])) / det; lon += (j11 * (N - q[1]) - j21 * (E - q[0])) / det;
        }
        return [lat, lon];
      }
      function merc(ll) { var r = ll[0] * Math.PI / 180; return [(ll[1] + 180) / 360, (1 - Math.log(Math.tan(r) + 1 / Math.cos(r)) / Math.PI) / 2]; }   // 0-1 across the world
      var G = 24, node = [], gx, gy, x0 = 1, y0 = 1, x1 = 0, y1 = 0;   // a coarse grid worked out exactly, the rest in between by straight lines
      for (gy = 0; gy <= G; gy++) for (gx = 0; gx <= G; gx++) {
        var m = merc(unutm(S.e0 + gx / G * W, S.n0 + D - gy / G * D)); node.push(m);
        x0 = Math.min(x0, m[0]); x1 = Math.max(x1, m[0]); y0 = Math.min(y0, m[1]); y1 = Math.max(y1, m[1]);
      }
      var lim = window.innerWidth < 760 ? 1536 : 3072, z = 15; while (z > 8 && Math.max(x1 - x0, y1 - y0) * 256 * Math.pow(2, z) > lim) z--;
      var n2 = Math.pow(2, z), tx0 = Math.floor(x0 * n2), ty0 = Math.floor(y0 * n2), tx1 = Math.floor(x1 * n2), ty1 = Math.floor(y1 * n2);
      var cw = (tx1 - tx0 + 1) * 256, ch = (ty1 - ty0 + 1) * 256;
      for (var vr = 0; vr < mr; vr++) for (var vc = 0; vc < mc; vc++) {
        var fx = Math.min(COLS - 1, vc * k) / (COLS - 1) * G, fy = Math.min(ROWS - 1, vr * k) / (ROWS - 1) * G, ix = Math.min(G - 1, fx | 0), iy = Math.min(G - 1, fy | 0), ax = fx - ix, ay = fy - iy;
        var p00 = node[iy * (G + 1) + ix], p01 = node[iy * (G + 1) + ix + 1], p10 = node[(iy + 1) * (G + 1) + ix], p11 = node[(iy + 1) * (G + 1) + ix + 1], j = (vr * mc + vc) * 2;
        var mx = (p00[0] * (1 - ax) + p01[0] * ax) * (1 - ay) + (p10[0] * (1 - ax) + p11[0] * ax) * ay, my = (p00[1] * (1 - ax) + p01[1] * ax) * (1 - ay) + (p10[1] * (1 - ax) + p11[1] * ax) * ay;
        ruv[j] = (mx * n2 - tx0) * 256 / cw; ruv[j + 1] = 1 - (my * n2 - ty0) * 256 / ch;
      }
      var cv = document.createElement('canvas'); cv.width = cw; cv.height = ch; var cx = cv.getContext('2d'), jobs = [];
      ['World_Transportation', 'World_Boundaries_and_Places'].forEach(function (s, li) {   // roads first, names on top
        for (var ty = ty0; ty <= ty1; ty++) for (var tx = tx0; tx <= tx1; tx++) jobs.push(new Promise(function (ok) {
          var im = new Image(), px = (tx - tx0) * 256, py = (ty - ty0) * 256; im.crossOrigin = 'anonymous';
          im.onload = function () { ok([li, im, px, py]); }; im.onerror = function () { ok(null); };
          im.src = 'https://server.arcgisonline.com/ArcGIS/rest/services/Reference/' + s + '/MapServer/tile/' + z + '/' + ty + '/' + tx;
        }));
      });
      Promise.all(jobs).then(function (got) {
        got = got.filter(Boolean); if (!got.length) { box.disabled = true; box.parentNode.classList.add('off'); box.parentNode.title = 'The road map did not load'; return; }
        got.sort(function (a, b) { return a[0] - b[0]; }).forEach(function (g) { cx.drawImage(g[1], g[2], g[3]); });
        var t = new THREE.CanvasTexture(cv); t.anisotropy = tex.anisotropy; roads.material.map = t; roads.material.needsUpdate = true; roads.visible = box.checked; draw();
      });
    })();

    // ---- the shading (light from the north-west) and the height colours, one pixel per height
    function image(fill) { var cv = document.createElement('canvas'); cv.width = COLS; cv.height = ROWS; var x = cv.getContext('2d'), im = x.createImageData(COLS, ROWS); fill(im.data); x.putImageData(im, 0, 0); return cv; }
    var shade = flat ? null : image(function (d) {
      var f = 2.2 / (2 * CELL * 10), n = 0;
      for (var r = 0; r < ROWS; r++) for (var c = 0; c < COLS; c++) {
        var q = r * COLS + c, dx = (H[c < COLS - 1 ? q + 1 : q] - H[c ? q - 1 : q]) * f, dz = (H[r < ROWS - 1 ? q + COLS : q] - H[r ? q - COLS : q]) * f;
        var l = Math.max(0, (dx * .5 + dz * .5 + .7071) / Math.sqrt(dx * dx + dz * dz + 1)), v = Math.min(255, 60 + l * 235); d[n++] = v; d[n++] = v; d[n++] = v; d[n++] = 255;
      }
    });
    var tint = flat ? null : image(function (d) {
      var ST = [[102, 138, 108], [160, 172, 122], [206, 190, 146], [190, 160, 128], [232, 228, 222]], n = 0;
      for (var q = 0; q < COLS * ROWS; q++) {
        var t = Math.max(0, Math.min(.9999, (H[q] - lo) / Math.max(1, hi - lo))) * 4, j = t | 0, u = t - j;
        for (var m = 0; m < 3; m++) d[n++] = ST[j][m] + (ST[j + 1][m] - ST[j][m]) * u;
        d[n++] = 255;
      }
    });

    // ---- painting the picture
    var look = 'relief', chosen = false, photo = null, bedrock = null, faults = null, heat = null, PX = pic.width / W, claims = null, claimBook = null;
    function trace(list, close) {
      ctx.beginPath();
      list.forEach(function (ring) {
        ring.forEach(function (ll, j) { var q = xz(ll), x = (q[0] + W / 2) * PX, y = (q[1] + D / 2) * PX; if (j) ctx.lineTo(x, y); else ctx.moveTo(x, y); });
        if (close) ctx.closePath();
      });
    }
    function grid(cv) { var hx = CELL / 2 * PX; ctx.drawImage(cv, -hx, -hx, pic.width + 2 * hx, pic.height + 2 * hx); }   // heights sit at cell centres
    function colour(g) { return g.nbr ? S.colours.neighbour : '#e3262e'; }   // own ground = the red line, as on /map (2026-12-23, Graham: "Its our land...make it stand out")
    function paint() {
      ctx.globalCompositeOperation = 'source-over'; ctx.globalAlpha = 1; ctx.fillStyle = '#8f9a86'; ctx.fillRect(0, 0, pic.width, pic.height);
      if (look === 'photo' && photo) { if (tint) grid(tint); ctx.drawImage(photo, 0, 0, pic.width, pic.height); }
      else if (look === 'geology' && bedrock) bedrock.forEach(function (f) { ctx.fillStyle = (GROUPS[f.properties.g] || GROUPS.other)[0]; trace(rings(f.geometry), true); ctx.fill('evenodd'); });
      else if (tint) grid(tint);
      if (heat && $('l-heat').checked) {   // under the shading, so the shape of the ground still shows through
        ctx.save(); ctx.imageSmoothingEnabled = false; ctx.globalAlpha = look === 'geology' ? .9 : .75; ctx.setTransform.apply(ctx, heat.t); ctx.drawImage(heat.im, 0, 0); ctx.restore();
      }
      if (shade) { ctx.globalCompositeOperation = 'multiply'; ctx.globalAlpha = look === 'photo' ? .35 : 1; grid(shade); ctx.globalCompositeOperation = 'source-over'; ctx.globalAlpha = 1; }
      var u = Math.max(pic.width, pic.height) / 1000; ctx.lineJoin = 'round';
      if (claims && $('l-claims') && $('l-claims').checked) paintClaims(u);
      if (faults && $('l-faults').checked) {
        trace([].concat.apply([], faults.map(function (f) { return rings(f.geometry); })));
        ctx.strokeStyle = 'rgba(255,255,255,.55)'; ctx.lineWidth = 2.6 * u; ctx.stroke(); ctx.strokeStyle = '#111'; ctx.lineWidth = 1.3 * u; ctx.stroke();
      }
      if ($('l-ground').checked) S.grounds.slice().sort(function (a, b) { return a.main - b.main; }).forEach(function (g) {
        trace(rings(g.geometry), true);
        if (g.nbr) { ctx.strokeStyle = 'rgba(0,0,0,.5)'; ctx.lineWidth = 3 * u; ctx.stroke(); ctx.strokeStyle = colour(g); ctx.lineWidth = 1.6 * u; ctx.stroke(); return; }
        // own ground, as /map's .ob-redline: a light red fill, a soft red glow, a white edge, then the red line
        ctx.fillStyle = 'rgba(227,38,46,.12)'; ctx.fill('evenodd');
        ctx.save(); ctx.shadowColor = 'rgba(227,38,46,.8)'; ctx.shadowBlur = 8 * u; ctx.strokeStyle = '#fff'; ctx.lineWidth = (g.main ? 6 : 4.6) * u; ctx.stroke(); ctx.restore();
        ctx.strokeStyle = colour(g); ctx.lineWidth = (g.main ? 3.6 : 2.6) * u; ctx.stroke();
      });
      if (heat && heat.at && $('l-heat').checked) { ctx.save(); ctx.setTransform.apply(ctx, heat.t); ctx.beginPath(); ctx.rect(heat.at[0], heat.at[1], 1, 1); ctx.restore(); ctx.strokeStyle = '#000'; ctx.lineWidth = 4 * u; ctx.stroke(); ctx.strokeStyle = '#fff'; ctx.lineWidth = 2 * u; ctx.stroke(); }
      tex.needsUpdate = true; draw();
    }

    // ---- a low see-through wall round each property
    var walls = new THREE.Group(); world.add(walls);
    S.grounds.forEach(function (g) {
      var v = [], top = SIZE * (g.main ? .008 : .004) / 3, step = SIZE / 300;
      rings(g.geometry).forEach(function (ring) {
        for (var j = 0; j + 1 < ring.length; j++) {
          var a = xz(ring[j]), b = xz(ring[j + 1]), n = Math.max(1, Math.ceil(Math.hypot(b[0] - a[0], b[1] - a[1]) / step));
          for (var m = 0; m < n; m++) {
            var x0 = a[0] + (b[0] - a[0]) * m / n, z0 = a[1] + (b[1] - a[1]) * m / n, x1 = a[0] + (b[0] - a[0]) * (m + 1) / n, z1 = a[1] + (b[1] - a[1]) * (m + 1) / n, y0 = at(x0, z0), y1 = at(x1, z1);
            if (y0 == null || y1 == null) continue;
            v.push(x0, y0, z0, x1, y1, z1, x1, y1 + top, z1, x0, y0, z0, x1, y1 + top, z1, x0, y0 + top, z0);
          }
        }
      });
      var w = new THREE.BufferGeometry(); w.setAttribute('position', new THREE.Float32BufferAttribute(v, 3));
      walls.add(new THREE.Mesh(w, new THREE.MeshBasicMaterial({ color: colour(g), transparent: true, opacity: .45, side: THREE.DoubleSide, depthWrite: false })));
    });

    // ---- drill holes: a collar on the ground and, where the record gives length, dip and bearing, the path below (faint through the ground)
    var holesG = new THREE.Group(), seg = [], col = [], segHole = [], colHole = [], under = 0; world.add(holesG);
    // (rebuilt in place by the Drill holes filters: the hover, the depth bar, the tour and ob-pack.js read these same arrays)
    function buildHoles(keep) {
      seg.length = col.length = segHole.length = colHole.length = 0; under = 0;
      S.holes.forEach(function (h) {
        if (keep && !keep(h)) return;
        var q = xz([h[2], h[1]]), y = at(q[0], q[1]); if (y == null) return;
        col.push(q[0], y + 1, q[1]); colHole.push(h); if (h[6]) under++;
        if (h[3] == null) return;
        var dip = h[5] * Math.PI / 180, az = h[4] * Math.PI / 180, out = h[3] * Math.cos(dip);
        seg.push(q[0], y + 1, q[1], q[0] + out * Math.sin(az), y - h[3] * Math.sin(dip), q[1] - out * Math.cos(az)); segHole.push(h);
      });
    }
    buildHoles();
    var sg = new THREE.BufferGeometry(); sg.setAttribute('position', new THREE.Float32BufferAttribute(seg, 3));
    var lines = new THREE.LineSegments(sg, new THREE.LineBasicMaterial({ color: 0xff3df2 }));
    var ghost = new THREE.LineSegments(sg, new THREE.LineBasicMaterial({ color: 0xff3df2, transparent: true, opacity: .45, depthFunc: THREE.GreaterDepth, depthWrite: false }));
    ghost.renderOrder = 5; holesG.add(lines, ghost);
    var cg = new THREE.BufferGeometry(); cg.setAttribute('position', new THREE.Float32BufferAttribute(col, 3));
    // round dots, drawn over the ground (half of each would sink into it otherwise); a dark or white rim comes with the picture
    function dot(px, rim, more, inside) {
      var cv = document.createElement('canvas'), x = cv.getContext('2d'); cv.width = cv.height = 32; x.beginPath(); x.arc(16, 16, 14, 0, 7); x.fillStyle = rim; x.fill();
      if (more) { x.beginPath(); x.arc(16, 16, 9, 0, 7); if (inside) x.fillStyle = inside; else x.globalCompositeOperation = 'destination-out'; x.fill(); }
      return { size: px * renderer.getPixelRatio(), sizeAttenuation: false, map: new THREE.CanvasTexture(cv), transparent: true, alphaTest: .3, depthTest: false };
    }
    function dots(geom, px, rim, fill, order) {
      var a = new THREE.Points(geom, new THREE.PointsMaterial(Object.assign(dot(px, '#fff'), fill))), b = new THREE.Points(geom, new THREE.PointsMaterial(dot(px + 1, rim, true)));
      a.renderOrder = order; b.renderOrder = order + 1; return [a, b];
    }
    var collars = new THREE.Points(cg, new THREE.PointsMaterial(dot(7, '#222', true, '#ffe600'))); collars.renderOrder = 6; holesG.add(collars);   // one picture, so crowded ones stay yellow
    $('ob3-holes-n').textContent = '(' + S.holesTotal.toLocaleString() + ')';
    // ---- Drill holes: summary, Decade / Company filters and the minerals on record here (2026-12-24, Graham: "Can the drill holes (221) have
    // additional drop downs and maybe a summary or minerals"). From the scene's own rows only (no extra request). The record has no metal per
    // hole, so the minerals come from the mines and showings (MDI) in the same area, said so.
    // (the box and its style are made here, so the page itself needs no rebuild)
    var holesMore = document.createElement('div'); holesMore.id = 'ob3-holes-more'; holesMore.setAttribute('data-m', 'drilling');
    $('l-holes').closest('label').insertAdjacentElement('afterend', holesMore);
    // ---- colour keys (2026-12-25, Graham: "why are some blue and some yellow" → "Add the key", "on the left white section"): under the
    // Drill holes and Mines and showings switches, and at the foot of a hole or showing card. Colours = collars / lines above and MDI (top of file).
    var KEYW = { 'Producing Mine': 'producing mine', 'Past Producing Mine': 'past-producing mine', 'Past Producing Mine (Low Tonnage)': 'past-producing mine, small', 'Deposit': 'deposit (a measured body of ore)', 'Prospect': 'prospect (promising results)', 'Occurrence': 'occurrence (mineral seen)', 'Discretionary Occurrence': 'occurrence, minor' };
    function kDot(c, rim) { return '<i style="display:inline-block;width:11px;height:11px;border-radius:50%;background:' + c + ';box-shadow:0 0 0 2px ' + (rim || '#fff') + ', 0 0 0 3px #888;margin:0 8px 0 3px;vertical-align:-1px"></i>'; }
    function keyHoles() {
      return '<div>' + kDot('#ffe600', '#222') + 'drill hole, where it starts at the surface</div>' +
        '<div><i style="display:inline-block;width:16px;height:3px;background:#ff3df2;margin:0 6px 0 0;vertical-align:3px"></i>its path underground (only where the record gives length, dip and direction)</div>' +
        '<div><i style="display:inline-block;width:12px;height:12px;border-radius:50%;border:2px solid #e3b23c;margin:0 6px 0 1px;vertical-align:-2px"></i>the hole you picked</div>';
    }
    function keyMdi() {
      return Object.keys(MDI).map(function (k) { return '<div>' + kDot(MDI[k]) + KEYW[k] + '</div>'; }).join('');
    }
    var kcss = document.createElement('style'); kcss.textContent = '.ob3-key { font-size:12.5px; color:var(--muted, #5b6168); margin:2px 0 8px 26px; line-height:1.75; } .ob3-key-c { font-size:12.5px; color:#5b6168; line-height:1.75; margin-top:14px; padding-top:8px; border-top:1px solid rgba(128,128,128,.25); } .ob3-key-c b { color:#1d1d1b; font-weight:600; }' +
      // the panel on its own layer (2026-12-25, Graham: "some screen sizes go wonky": on a scaled screen Chrome left the old menu's heading
      // painted under the new one after a menu switch). Not on phones: there the card inside is position:fixed, which a layer would trap.
      ' @media (min-width:761px) { .ob3-side { will-change:transform; } }'; document.head.appendChild(kcss);
    [['l-holes', 'drilling', keyHoles], ['l-mdi', 'minerals', keyMdi]].forEach(function (k) {
      var d = document.createElement('div'); d.className = 'ob3-key'; d.setAttribute('data-m', k[1]); d.innerHTML = k[2]();
      $(k[0]).closest('label').insertAdjacentElement('afterend', d);
    });
    function keyCard() {
      return '<div class="ob3-key-c"><b>What the dots mean</b>' + keyHoles() + '<div style="margin-top:4px">Mines and showings (Ontario\'s mineral records), by rank:</div>' + keyMdi() + '</div>';
    }
    var hcss = document.createElement('style'); hcss.textContent = '#ob3-holes-more { font-size:13px; margin:2px 0 8px 4px; } #ob3-holes-more summary { cursor:pointer; color:var(--muted); font-size:12px; } #ob3-holes-more > details > div > div { padding:2px 0; } .ob3-hf { display:flex; flex-direction:column; gap:6px; margin:8px 0; } .ob3-hf select { font:inherit; padding:4px 6px; border:1px solid #c8ced4; border-radius:5px; background:#fff; max-width:100%; } #ob3-hmin, #ob3-hgold { margin-top:6px; } .ob3-hgl { border-collapse:collapse; width:100%; margin:4px 0; font-size:12.5px; } .ob3-hgl th { text-align:left; font-weight:600; color:var(--muted); font-size:11px; padding:0 6px 2px 0; } .ob3-hgl td { padding:2px 6px 2px 0; white-space:nowrap; border-top:1px solid rgba(128,128,128,.18); } .ob3-hgl td:nth-child(3) { white-space:normal; } .ob3-ok { color:#1f8a3b; font-weight:700; } .ob3-hc-t { font-size:17px; } .ob3-hc { border-collapse:collapse; margin:8px 0; font-size:13.5px; } .ob3-hc th { text-align:left; font-weight:600; color:var(--muted); padding:2px 10px 2px 0; vertical-align:top; white-space:nowrap; } .ob3-hc td { padding:2px 0; } .ob3-hc-h { font-weight:700; margin:12px 0 2px; } .ob3-hc-cut { font-size:12.5px; background:#fff6dd; border-left:3px solid #e3b23c; padding:5px 8px; margin:4px 0 6px; border-radius:3px; } .ob3-hc-b { font:inherit; padding:5px 12px; border:1px solid #c8ced4; border-radius:6px; background:#fff; cursor:pointer; }'; document.head.appendChild(hcss);
    function holeDecade(h) { return h[8] ? Math.floor(h[8] / 10) * 10 : null; }
    // one name per company (2026-12-25, partner run-through): the province spells one firm several ways (Queenston Mng Inc / Queenston Mining Inc,
    // Westminer Can Ltd / Westminer Canada Ltd, Mary Ellen Resc Ltd / Resources Inc). Same words once short forms and the Inc / Ltd ending are put
    // aside = one company, shown by its most spelled-out spelling, then the most used, then the longest.
    var firmAs = null, FIRM_SHORT = { resc: 'resources', res: 'resources', mng: 'mining', mngs: 'mines', expl: 'exploration', explor: 'exploration', can: 'canada', cdn: 'canadian', corp: 'corporation', co: 'company', mtls: 'metals', dev: 'development', ltd: 'limited' };
    function firmWords(n) { return String(n).toLowerCase().replace(/[().,']/g, ' ').split(/\s+/).filter(Boolean); }
    function firmShort(n) { return firmWords(n).filter(function (x) { return x !== 'ltd' && x !== 'corp' && x !== 'co' && FIRM_SHORT[x]; }).length; }
    function firmKey(n) {
      var w = firmWords(n).map(function (x) { return FIRM_SHORT[x] || x; });
      while (w.length > 1 && /^(inc|incorporated|limited|corporation|company)$/.test(w[w.length - 1])) w.pop();
      return w.join(' ');
    }
    function holeFirm(h) {
      if (!h[9]) return '';
      if (!firmAs) {
        var by = {}; firmAs = {};
        S.holes.forEach(function (x) { if (!x[9]) return; var n = String(x[9]).replace(/\s+/g, ' ').trim(), k = firmKey(n); (by[k] = by[k] || {})[n] = ((by[k] || {})[n] || 0) + 1; });
        Object.keys(by).forEach(function (k) {
          var best = Object.keys(by[k]).sort(function (a, b) { return firmShort(a) - firmShort(b) || by[k][b] - by[k][a] || b.length - a.length; })[0];
          Object.keys(by[k]).forEach(function (n) { firmAs[n] = best; });
        });
      }
      var n = String(h[9]).replace(/\s+/g, ' ').trim(); return firmAs[n] || n;
    }
    function tally(list, f) { var m = {}; list.forEach(function (h) { var k = f(h); m[k] = (m[k] || 0) + 1; }); return Object.keys(m).map(function (k) { return [k, m[k]]; }).sort(function (a, b) { return b[1] - a[1]; }); }
    function holeName(h) { return h[7] || 'Hole ' + h[0]; }
    function flyHole(h) {
      var q = xz([h[2], h[1]]), y = (at(q[0], q[1]) || 0) * VEX, to = new THREE.Vector3(q[0], y, q[1]), off = camera.position.clone().sub(controls.target);
      var r = Math.min(off.length(), SIZE / 4); off.setLength(r); controls.target.copy(to); camera.position.copy(to).add(off); spin(false); anim++;
      setPick(h); draw();
    }
    function setPick(h) {
      var q = xz([h[2], h[1]]); pick = { p: new THREE.Vector3(q[0], at(q[0], q[1]) || 0, q[1]), id: String(h[0]) };
      pickTag.firstChild.textContent = holeName(h); pickEl.style.display = 'block';
      pickEl.classList.remove('go'); void pickEl.offsetWidth; pickEl.classList.add('go');   // (restart the pulse on every pick)
      markPickRow(); draw();
    }
    // the hole picked from a list: a pulsing gold ring with its name, kept on it while you move around (2026-12-25, Graham: "make the selected
    // hole more obvious... a circle around the hole"); its row in the list stays marked too. Esc or the ring's x clears it
    var pick = null, pickEl = document.createElement('div'), pickTag = document.createElement('span'), pickX = document.createElement('button');
    pickEl.className = 'ob3-pick'; pickEl.innerHTML = '<i></i><i></i>'; pickTag.className = 'ob3-pick-tag'; pickX.type = 'button'; pickX.textContent = '×'; pickX.title = 'Clear';
    pickTag.appendChild(document.createTextNode('')); pickTag.appendChild(pickX); pickEl.appendChild(pickTag); canvas.parentElement.appendChild(pickEl);
    (function () { var c = document.createElement('style'); c.textContent = '.ob3-pick { position:absolute; z-index:5; left:0; top:0; width:0; height:0; display:none; pointer-events:none; } ' +
      '.ob3-pick i { position:absolute; left:-17px; top:-17px; width:34px; height:34px; border-radius:50%; border:3px solid #ffcc33; box-shadow:0 0 0 2px rgba(0,0,0,.55), inset 0 0 0 2px rgba(0,0,0,.55); box-sizing:border-box; } ' +
      '.ob3-pick i + i { border-width:2px; box-shadow:none; opacity:0; } .ob3-pick.go i + i { animation:ob3pulse 1.6s ease-out 3; } ' +
      '@keyframes ob3pulse { 0% { transform:scale(1); opacity:.9; } 100% { transform:scale(3.2); opacity:0; } } ' +
      '.ob3-pick-tag { position:absolute; left:22px; top:-34px; white-space:nowrap; background:rgba(22,35,47,.88); color:#fff; font:600 13px system-ui,sans-serif; padding:3px 4px 3px 8px; border-radius:5px; border-left:3px solid #ffcc33; pointer-events:auto; } ' +
      '.ob3-pick-tag button { margin-left:6px; border:0; background:none; color:#cfd6dc; font:inherit; cursor:pointer; padding:0 3px; } .ob3-pick-tag button:hover { color:#fff; } ' +
      '[data-fly].ob3-on { outline:2px solid #ffcc33; outline-offset:1px; border-radius:3px; background:rgba(255,204,51,.22); font-weight:600; }'; document.head.appendChild(c); })();
    function placePick() {
      if (!pick) return; var v = pick.p.clone(); v.y *= VEX; v.project(camera);
      if (v.z > 1 || Math.abs(v.x) > 1.05 || Math.abs(v.y) > 1.05) { pickEl.style.visibility = 'hidden'; return; }
      pickEl.style.visibility = ''; pickEl.style.transform = 'translate(' + ((v.x + 1) / 2 * canvas.clientWidth + canvas.offsetLeft) + 'px,' + ((1 - v.y) / 2 * canvas.clientHeight + canvas.offsetTop) + 'px)';
    }
    function markPickRow() { document.querySelectorAll('[data-fly]').forEach(function (a) { a.classList.toggle('ob3-on', !!pick && a.getAttribute('data-fly') === pick.id); }); }
    function clearPick() { if (!pick) return; pick = null; pickEl.style.display = 'none'; markPickRow(); draw(); }
    pickX.onclick = clearPick; document.addEventListener('keydown', function (e) { if (e.key === 'Escape') clearPick(); });
    function holeFilter() {
      var dc = $('ob3-hf-dec').value, fm = $('ob3-hf-firm').value, pth = $('ob3-hf-path').checked;
      var cov = window.obSetDataCovered;   // public holes the set's own holes already carry (ob-setdata.js holeCover, 2026-12-25): left out while those are ticked
      buildHoles(dc || fm || pth || cov ? function (h) {
        return (!cov || !cov(h[0], h[1], h[2], h[8], h[3])) && (!dc || String(holeDecade(h)) === dc) && (!fm || holeFirm(h) === fm) && (!pth || h[3] != null);
      } : null);
      sg.setAttribute('position', new THREE.Float32BufferAttribute(seg, 3)); sg.computeBoundingSphere();
      cg.setAttribute('position', new THREE.Float32BufferAttribute(col, 3)); cg.computeBoundingSphere();
      if (depth.m) setDepth(depth.m);
      holeSummary(); draw();
    }
    function holeSummary() {
      var list = colHole, all = S.holes.length, shown = list.length, paths = segHole.length, m = 0, deep = null, y0 = 9999, y1 = 0;
      list.forEach(function (h) { if (h[3] != null) { m += h[3]; if (!deep || h[3] > deep[3]) deep = h; } if (h[8]) { y0 = Math.min(y0, h[8]); y1 = Math.max(y1, h[8]); } });
      var dec = tally(list.filter(holeDecade), holeDecade)[0], firms = tally(list.filter(holeFirm), holeFirm).slice(0, 3);
      var x = '<div><b>' + shown.toLocaleString() + '</b>' + (shown < all ? ' of ' + all.toLocaleString() : '') + ' holes · ' + paths.toLocaleString() + ' with a path · <b>' + Math.round(m).toLocaleString() + ' m</b> drilled (recorded lengths)</div>';
      if (y1) x += '<div>Years ' + y0 + (y1 > y0 ? '–' + y1 : '') + (dec ? ' · busiest: the ' + dec[0] + 's (' + dec[1] + ')' : '') + '</div>';
      if (deep) x += '<div>Longest: <a href="#" data-fly="' + deep[0] + '">' + esc(holeName(deep)) + '</a>, ' + Math.round(deep[3]).toLocaleString() + ' m' + (deep[8] ? ', ' + deep[8] : '') + (deep[9] ? ', ' + esc(deep[9]) : '') + '</div>';
      if (firms.length) x += '<div>Most holes: ' + firms.map(function (f) { return esc(f[0]) + ' (' + f[1] + ')'; }).join(' · ') + '</div>';   // (· : some names hold a comma)
      var cov = window.obSetDataCovered, hid = cov ? S.holes.filter(function (h) { return cov(h[0], h[1], h[2], h[8], h[3]); }).length : 0;
      if (hid) x += '<div>' + hid.toLocaleString() + ' public hole' + (hid === 1 ? '' : 's') + ' hidden: in this set\'s own holes. Untick those to see ' + (hid === 1 ? 'it' : 'them') + '.</div>';
      x += '<div class="fine">Source: Ontario Drill Hole Database (Ontario Geological Survey)</div>';
      $('ob3-hsum').innerHTML = x; if (typeof markPickRow === 'function') markPickRow();
      var mr = mdiRec || [], mins = mr.length ? tally(mr.filter(function (r) { return r.c; }), function (r) { return String(r.c).split(',')[0].trim(); }).slice(0, 6) : [];
      var big = mr.filter(function (r) { return ['Producing Mine', 'Past Producing Mine', 'Deposit'].indexOf(r.s) >= 0; }).length;
      $('ob3-hmin').innerHTML = mr.length ? '<div><b>Minerals on record in this area</b></div><div>' + (mins.length ? mins.map(function (f) { return esc(f[0]) + ' ' + f[1]; }).join(' · ') : 'none named') + '</div>' +
        '<div class="fine">' + mr.length + ' mines and showings' + (big ? ', ' + big + ' of them mines or deposits' : '') + ', by main mineral. Source: Ontario MDI. The drill-hole record gives no mineral per hole.</div>' : '';
    }
    (function () {
      if (!holesMore || !S.holes.length) return;
      var decs = tally(S.holes.filter(holeDecade), holeDecade).sort(function (a, b) { return a[0] - b[0]; }), firms = tally(S.holes.filter(holeFirm), holeFirm);
      holesMore.innerHTML = '<details open><summary>Summary and filters</summary><div id="ob3-hsum"></div>' +
        '<div class="ob3-hf"><select id="ob3-hf-dec" aria-label="Decade"><option value="">All decades</option>' + decs.map(function (d) { return '<option value="' + d[0] + '">' + d[0] + 's (' + d[1] + ')</option>'; }).join('') + '</select>' +
        '<select id="ob3-hf-firm" aria-label="Company"><option value="">All companies</option>' + firms.slice(0, 60).map(function (f) { return '<option value="' + esc(f[0]) + '">' + esc(f[0]) + ' (' + f[1] + ')</option>'; }).join('') + '</select>' +
        '<label><input type="checkbox" id="ob3-hf-path"> Only holes with a path</label></div><div id="ob3-hgold"></div><div id="ob3-hmin"></div></details>';
      $('ob3-hf-dec').onchange = $('ob3-hf-firm').onchange = $('ob3-hf-path').onchange = holeFilter;
      holesMore.addEventListener('click', function (e) {
        var a = e.target.closest('[data-fly]'); if (!a) return; e.preventDefault();
        var h = S.holes.find(function (x) { return String(x[0]) === a.getAttribute('data-fly'); }); if (h) flyHole(h);
      });
      holeSummary(); holeGold();
    })();
    // best gold: the best interval of each hole, best 10 (/api/3d/gold = a property pack's reading rules over the holes in this block), each
    // linked to its report at its page (kg-pdfview.js opens the PDF there); a click on the hole's name flies to it
    function holeGold() {
      var box = $('ob3-hgold'), q = root.dataset.box ? 'box=' + root.dataset.box : 'p=' + encodeURIComponent(NAME);
      box.innerHTML = '<div class="fine">Best gold assays: loading…</div>';
      get('/api/3d/gold?' + q).then(function (g) {
        var seen = {};   // 0.1 g/t and up, as a pack's Best gold (nil results are most rows); one line per hole name (the province lists some holes twice)
        g.best = g.best.filter(function (b) { var k = String(b.name).toUpperCase(); if (b.gpt < .1 || seen[k]) return false; seen[k] = 1; return true; });
        if (!g.best.length) { box.innerHTML = '<div><b>Best gold assays</b></div><div class="fine">' + (g.samples ? g.samples.toLocaleString() + ' gold samples read from the reports of these holes, none of 0.1 g/t or more.' : esc(g.note || 'None read from the reports of these holes yet.')) + '</div>'; return; }
        var gpt = function (v) { return v >= 10 ? v.toFixed(1) : v >= 1 ? v.toFixed(2) : v.toFixed(3); }, m = function (v) { return (Math.round(v * 10) / 10).toLocaleString(); };
        var has = {}; S.holes.forEach(function (h) { has[h[0]] = 1; });
        // one line each (2026-12-24, Graham: "Do top 10, one per line"): g/t · length · hole · depth · report page (the report number on hover)
        box.innerHTML = '<div><b>Best gold assays</b> <span class="fine">(' + g.samples.toLocaleString() + ' samples in ' + g.holes + ' holes)</span></div><table class="ob3-hgl"><thead><tr><th>g/t</th><th>over</th><th>hole</th><th>depth</th><th>source</th></tr></thead><tbody>' +
          g.best.slice(0, 10).map(function (b) {
            var nm = has[b.id] ? '<a href="#" data-fly="' + b.id + '">' + esc(b.name) + '</a>' : esc(b.name);
            return '<tr><td><b>' + gpt(b.gpt) + '</b>' + (b.checked ? '<span class="ob3-ok" title="read a second time off its page and matched">✓</span>' : '') + '</td><td>' + m(b.to - b.from) + ' m</td><td>' + nm + '</td><td>' + Math.round(b.from).toLocaleString() + ' m</td>' +
              '<td><a href="https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + encodeURIComponent(b.report) + '.html" data-report="' + esc(b.report) + '" data-page="' + b.page + '" target="_blank" rel="noopener" title="Report ' + esc(b.report) + ', page ' + b.page + '">p. ' + b.page + '</a></td></tr>';
          }).join('') + '</tbody></table><div class="fine">Best sample of each hole, as printed in the assessment reports; depth = down the hole; source = the report page (point at it for the report number)' + (g.checkedOnly ? '. Only values a second read matched' : '. ✓ = a second read matched, the rest are AI readings not yet checked') + '. Not NI 43-101.</div>';
        markPickRow();
      }, function () { box.innerHTML = ''; });   // (an older server without /api/3d/gold: nothing shown)
    }

    // ---- mines and showings, names on the mines and deposits
    var mdiG = new THREE.Group(), mdiPos = [], mdiRec = [], labels = [], cutLabels = []; world.add(mdiG);
    function label(text) {
      var cv = document.createElement('canvas'), x = cv.getContext('2d'), font = '600 26px system-ui,sans-serif'; x.font = font; cv.width = Math.ceil(x.measureText(text).width) + 18; cv.height = 38;
      x.font = font; x.fillStyle = 'rgba(22,35,47,.82)'; x.fillRect(0, 0, cv.width, 38); x.fillStyle = '#fff'; x.fillText(text, 9, 28);
      var t = new THREE.CanvasTexture(cv); t.minFilter = THREE.LinearFilter;
      var s = new THREE.Sprite(new THREE.SpriteMaterial({ map: t, sizeAttenuation: false, depthTest: false })); s.center.set(.5, -.35); s.userData.w = cv.width / 38; s.renderOrder = 12; return s;
    }
    function sizeLabels() { labels.concat(cutLabels).forEach(function (s) { s.scale.set(.024 * s.userData.w, .024 / VEX, 1); }); }   // (undo the height stretch)

    // ---- camera, drawing only when something moved
    var labelsOn = true, queued = false, urlSoon = function () { };   // (urlSoon: the link follows the view, set near the end)
    function draw() { if (queued) return; queued = true; requestAnimationFrame(function () { queued = false; controls.update(); if (corners && !cDrag) placeCorners(); tidy(); placePick(); renderer.render(scene, camera); compass(); urlSoon(); }); }
    function tidy() {   // names that would cover one already shown wait until you zoom in; mines before deposits
      var h = canvas.clientHeight, w = canvas.clientWidth, used = [], v = new THREE.Vector3(), f = .024 * h / 2 / Math.tan(camera.fov * Math.PI / 360);
      // a section's labels first (2026-12-22: zoomed out, the "N m" height labels ran into each other): A, B and Target always, then the
      // heights from the bottom up, each only if it clears those already shown, so a crowded scale shows every 2nd or 5th line
      cutLabels.slice().sort(function (a, b) { return (a.userData.pri === 0 ? 0 : 1) - (b.userData.pri === 0 ? 0 : 1); }).forEach(function (s) {
        v.copy(s.position); v.y *= VEX; v.project(camera); var hw = f * s.userData.w / 2;
        var x = (v.x + 1) / 2 * w + (.5 - s.center.x) * 2 * hw, y = (1 - v.y) / 2 * h - (.5 - s.center.y) * f;   // (the label's middle, from its anchor)
        s.visible = v.z < 1 && (s.userData.pri === 0 || !used.some(function (u) { return Math.abs(u[0] - x) < u[2] + hw + 2 && Math.abs(u[1] - y) < f + 2; })); if (s.visible) used.push([x, y, hw]);
      });
      labels.forEach(function (s) {
        v.copy(s.position); v.y *= VEX; v.project(camera); var x = (v.x + 1) / 2 * w, y = (1 - v.y) / 2 * h, hw = f * s.userData.w / 2;
        s.visible = labelsOn && v.z < 1 && !used.some(function (u) { return Math.abs(u[0] - x) < u[2] + hw && Math.abs(u[1] - y) < f + 2; }); if (s.visible) used.push([x, y, hw]);
      });
    }
    controls.addEventListener('change', draw);
    function resize() { var b = canvas.getBoundingClientRect(); if (!b.width) return; renderer.setSize(b.width, b.height, false); camera.aspect = b.width / b.height; camera.updateProjectionMatrix(); draw(); }
    new ResizeObserver(resize).observe(canvas.parentElement);
    function home(top) {
      var mid = (at(0, 0) || 0) * VEX, far = SIZE * (camera.aspect < 1 ? 1.5 : 1); controls.target.set(0, mid, 0);
      camera.position.set(0, mid + (top ? far * 1.15 : far * .55), top ? .01 : far * .85); controls.update(); draw();
    }
    // Reset = the starting view, after stopping everything that moves the camera (fly around, a glide, the tour: the tour's next stop used to take the view
    // away again). Center = keep the angle and the zoom, bring the middle of the ground back to the middle of the screen. (2026-12-24, Graham: "Have Reset and Center")
    function still() { spin(false); if (typeof tour !== 'undefined' && tour && tour.on) endTour(); anim++; }
    $('ob3-home').onclick = function () {
      still(); var mid = (at(0, 0) || 0) * VEX, far = SIZE * (camera.aspect < 1 ? 1.5 : 1);
      glide(new THREE.Vector3(0, mid, 0), 0, Math.atan2(.85, .55) / D2R, far * Math.sqrt(.55 * .55 + .85 * .85), 700);
    };
    $('ob3-center').onclick = function () { still(); var s = state(); glide(new THREE.Vector3(0, (at(0, 0) || 0) * VEX, 0), s.b, s.t, s.r, 600); };
    $('ob3-top').onclick = function () { still(); home(true); };

    // ---- turn, tilt, zoom and fly around, as on Kirkland Gold's 3D view (2026-12-21). Bearing = the way the camera faces, from north;
    // tilt = 0 from above, 90 level from the side; r = distance to the point it looks at.
    var D2R = Math.PI / 180, anim = 0;
    function state() {
      var o = camera.position.clone().sub(controls.target), r = o.length();
      return { b: (Math.atan2(-o.x, o.z) / D2R + 360) % 360, t: Math.acos(Math.max(-1, Math.min(1, o.y / r))) / D2R, r: r };
    }
    function put(b, t, r) {
      t = Math.max(.2, Math.min(90, t)) * D2R; b *= D2R; r = Math.max(controls.minDistance, Math.min(controls.maxDistance, r));
      var s = Math.sin(t) * r; camera.position.set(controls.target.x - Math.sin(b) * s, controls.target.y + Math.cos(t) * r, controls.target.z + Math.cos(b) * s);
      camera.lookAt(controls.target); draw();
    }
    function go(b, t, r, ms, whole) {   // glide there; the turn goes the short way round (whole: exactly b - now, e.g. 270° the long way)
      var s = state(), db = ((b - s.b) % 360 + 540) % 360 - 180, t0 = performance.now(), me = ++anim; ms = ms || 600;
      if (whole || Math.abs(b - s.b) >= 359) db = b - s.b;   // (a full circle asked for)
      (function step() {
        if (me !== anim) return; var k = Math.min(1, (performance.now() - t0) / ms), e = k < .5 ? 2 * k * k : 1 - Math.pow(-2 * k + 2, 2) / 2;
        put(s.b + db * e, s.t + (t - s.t) * e, s.r * Math.pow(r / s.r, e)); if (k < 1) requestAnimationFrame(step);
      })();
    }
    function spin(on) { controls.autoRotate = on; controls.autoRotateSpeed = 1.5; $('ob3-spin').textContent = on ? 'Stop' : 'Fly around'; if (on) { anim++; draw(); } }
    $('ob3-spin').onclick = function () { spin(!controls.autoRotate); };
    function sideView() { spin(false); var s = state(); go(s.b, 86, s.r, 800); }
    // the side panel's View buttons, as on Kirkland Gold: turn by 90, 180, 270 or a full 360°, and side view
    document.querySelectorAll('.ob3-turns [data-turn]').forEach(function (bt) { bt.onclick = function () { spin(false); var s = state(), d = +bt.dataset.turn; go(s.b + d, s.t, s.r, 450 + d * 2.5, true); }; });
    document.querySelector('.ob3-turns [data-side]').onclick = sideView;
    $('ob3-zin').onclick = function () { reanchor(); var s = state(); go(s.b, s.t, s.r * .75, 300); };
    $('ob3-zout').onclick = function () { reanchor(); var s = state(); go(s.b, s.t, s.r / .75, 300); };

    // ---- where a line of sight meets the ground: stepped along the height grid (no need to test every triangle), then narrowed down
    function groundRay(ray) {
      var o = ray.origin, d = ray.direction, step = Math.max(SIZE / 1500, CELL / 2), tMax = SIZE * 10, ph = null, pt = 0, t, h;
      function above(t) { var g = at(o.x + d.x * t, o.z + d.z * t); return g == null ? null : o.y + d.y * t - g * VEX; }
      if (d.y >= 0 && o.y > (hi - lo) / 10 * VEX + 1) return null;
      for (t = 0; t <= tMax; t += step) {
        h = above(t);
        if (h != null && h <= 0) {
          if (ph == null) return t ? { distance: t, point: ray.at(t, new THREE.Vector3()) } : null;   // (came in through the edge of the ground, or starts under it)
          var a = pt, b = t; for (var j = 0; j < 24; j++) { var m = (a + b) / 2, hm = above(m); if (hm != null && hm > 0) a = m; else b = m; }
          return { distance: b, point: ray.at(b, new THREE.Vector3()) };
        }
        ph = h; pt = t;
        if (d.y >= 0 && h == null && t > SIZE * 3) break;
      }
      return null;
    }
    var zray = new THREE.Raycaster();
    function rayAt(cx, cy) {
      camera.updateMatrixWorld(); var b = canvas.getBoundingClientRect(); zray.setFromCamera(cx == null ? new THREE.Vector2(0, 0) : new THREE.Vector2((cx - b.left) / b.width * 2 - 1, 1 - (cy - b.top) / b.height * 2), camera); return zray.ray;
    }
    // the point the view turns and zooms about is kept on the ground in the middle of the screen (the camera doesn't move), so a
    // turn, a drag or a zoom is never too quick or too slow after moving about. With no ground there, it keeps its distance.
    function reanchor() {
      var ray = rayAt(), h = groundRay(ray), cur = camera.position.distanceTo(controls.target);
      if (cut.ab && h) {   // a section on: only ground inside the slice counts (the rest is cut away), else the section's middle plane
        var hx = h.point.x - cut.a[0], hz = h.point.z - cut.a[1], al = hx * cut.u[0] + hz * cut.u[1];
        if (Math.abs(hx * cut.n[0] + hz * cut.n[1]) > cut.half || al < -5 || al > cut.L + 5) h = null;
      }
      if (cut.ab && !h) { var dn = ray.direction.x * cut.n[0] + ray.direction.z * cut.n[1], tp = Math.abs(dn) > 1e-6 ? ((cut.a[0] - ray.origin.x) * cut.n[0] + (cut.a[1] - ray.origin.z) * cut.n[1]) / dn : -1; if (tp > 0) h = { distance: tp }; }
      var dd = h && h.distance < cur * 4 + SIZE ? h.distance : Math.min(cur, SIZE * 1.5);
      dd = Math.max(controls.minDistance, Math.min(controls.maxDistance, dd));
      controls.target.copy(camera.position).addScaledVector(ray.direction, dd);
    }
    controls.addEventListener('start', reanchor);
    // zoom toward what is under the pointer (in), straight back from the middle (out), smoothly, instead of the controls' own jumpy steps
    function zoomAt(factor, cx, cy) {
      anim++; reanchor();
      var dist = camera.position.distanceTo(controls.target), f = Math.max(controls.minDistance, Math.min(controls.maxDistance, dist * factor)) / dist, p = controls.target.clone();
      if (Math.abs(f - 1) < 1e-4) {   // closest already: carry on a little toward the ground under the pointer
        if (factor >= 1) return; var hh = groundRay(rayAt(cx, cy)); if (!hh || hh.distance < controls.minDistance * .6) return;
        var mv = rayAt(cx, cy).direction.clone().multiplyScalar(Math.min(hh.distance - controls.minDistance * .5, SIZE / 20) * (1 - factor));
        camera.position.add(mv); controls.target.add(mv); draw(); return;
      }
      if (cx != null && f < 1) { var h = groundRay(rayAt(cx, cy)); if (h) p = h.point; }
      camera.position.sub(p).multiplyScalar(f).add(p); controls.target.sub(p).multiplyScalar(f).add(p); draw();
    }
    canvas.parentElement.addEventListener('wheel', function (e) {
      if (e.target !== canvas) return; e.preventDefault(); e.stopPropagation();   // (capture: the controls' own wheel zoom never sees it)
      tourPause(); var d = e.deltaMode === 1 ? e.deltaY * 33 : e.deltaMode === 2 ? e.deltaY * 400 : e.deltaY;
      spin(false); zoomAt(Math.exp(Math.max(-200, Math.min(200, d)) * .00075), e.clientX, e.clientY);
    }, { capture: true, passive: false });
    // ---- drag corners (2026-12-24, Graham: "draggable corners to make the 3D bigger/smaller"): a gold dot on each corner of the block; drag one
    // and an outline shows the new area (the far corner stays put); let go and the page opens that area. Same 10 km cap as ?box= (Terrain.ParseBox).
    // The server pads a box (Terrain.AreaOf: 8%, at least 500 m, each side; at least 3 km across), so the outline here is the padded block and
    // the box sent is that block less the pad (unpad), which comes back as the same block. CMAX = a 9.9 km box padded.
    var CMAX = 11480, CMIN = 3000, corners = [], cDrag = null, cTop = (hi - lo) / 10, mat, matHot, cHot = null;
    (function () {
      // handles as a picture in Word, kept subtle (2026-12-24, Graham: "The circles don't seem like industry standard drag marks", "Think an image
      // in Word", "Subtle"): small squares, thin white edge, see-through dark fill, faint until pointed at; a thin frame round the block
      var cv = document.createElement('canvas'); cv.width = cv.height = 64; var x = cv.getContext('2d');
      x.fillStyle = 'rgba(20,26,36,.55)'; x.fillRect(14, 14, 36, 36); x.lineWidth = 4; x.strokeStyle = '#fff'; x.strokeRect(14, 14, 36, 36);
      var tx = new THREE.CanvasTexture(cv);
      mat = new THREE.SpriteMaterial({ map: tx, sizeAttenuation: false, depthTest: false, transparent: true, opacity: .55 });
      matHot = new THREE.SpriteMaterial({ map: tx, sizeAttenuation: false, depthTest: false, transparent: true, opacity: 1 });
      // corners, then (2026-12-24, Graham: "there should be drags on the sides and not just corners") the middle of each side: moves that edge only
      [[-1, -1], [1, -1], [1, 1], [-1, 1], [0, -1], [1, 0], [0, 1], [-1, 0]].forEach(function (s) { var sp = new THREE.Sprite(mat); sp.scale.set(.026, .026, 1); sp.renderOrder = 10; sp.userData.s = s; scene.add(sp); corners.push(sp); });
    })();
    var cLine = new THREE.LineLoop(new THREE.BufferGeometry().setFromPoints([0, 1, 2, 3].map(function () { return new THREE.Vector3(); })),
      new THREE.LineBasicMaterial({ color: 0xffffff, depthTest: false, transparent: true, opacity: .9 }));   // the new area while dragging (white, as the handles)
    cLine.renderOrder = 9; cLine.visible = false; scene.add(cLine);
    // the frame: a thin line along the block's edges on the ground, redrawn when the height slider changes
    var FN = 48, cFrame = new THREE.LineLoop(new THREE.BufferGeometry().setAttribute('position', new THREE.Float32BufferAttribute(new Float32Array(FN * 4 * 3), 3)),
      new THREE.LineBasicMaterial({ color: 0xffffff, depthTest: false, transparent: true, opacity: .35 })), cFrameV = -1;
    cFrame.renderOrder = 9; scene.add(cFrame);
    function placeCorners() {   // (called each frame: follows the height slider)
      corners.forEach(function (sp) { var x = sp.userData.s[0] * W / 2, z = sp.userData.s[1] * D / 2; sp.position.set(x, (at(x, z) || 0) * VEX + 2, z); });
      if (cFrameV === VEX) return; cFrameV = VEX;
      var fp = cFrame.geometry.attributes.position, j = 0, ed = [[-1, -1, 1, -1], [1, -1, 1, 1], [1, 1, -1, 1], [-1, 1, -1, -1]];
      ed.forEach(function (e) { for (var q = 0; q < FN; q++) { var f = q / FN, x = (e[0] + (e[2] - e[0]) * f) * W / 2 * .999, z = (e[1] + (e[3] - e[1]) * f) * D / 2 * .999; fp.setXYZ(j++, x, (at(x, z) || 0) * VEX + 2, z); } });
      fp.needsUpdate = true; cFrame.geometry.computeBoundingSphere();
    }
    function cornerHot(sp) { if (cHot === sp) return; if (cHot) cHot.material = mat; cHot = sp; if (sp) sp.material = matHot; draw(); }
    function cornerAt(e) {   // the corner dot under the pointer, if any
      var b = canvas.getBoundingClientRect(), r = e.pointerType === 'touch' ? 26 : 14, best = null;
      corners.forEach(function (sp) {
        var v = sp.position.clone().project(camera); if (v.z > 1) return;
        var d = Math.hypot((v.x + 1) / 2 * b.width - (e.clientX - b.left), (1 - v.y) / 2 * b.height - (e.clientY - b.top)); if (d < r) { r = d; best = sp; }
      });
      return best;
    }
    function handleCursor(sp) {   // which way the handle pulls on the screen: a side handle moves out from the middle of the block
      if (sp.userData.s[0] && sp.userData.s[1]) return 'nwse-resize';
      var a = sp.position.clone().project(camera), m = new THREE.Vector3(0, sp.position.y, 0).project(camera), b = canvas.getBoundingClientRect();
      return Math.abs((a.x - m.x) * b.width) >= Math.abs((a.y - m.y) * b.height) ? 'ew-resize' : 'ns-resize';
    }
    function cornerRect(e) {   // the new block in scene metres while dragging: the far corner fixed, sizes kept between CMIN and CMAX
      var ray = rayAt(e.clientX, e.clientY), y = cDrag.y; if (Math.abs(ray.direction.y) < 1e-6) return cDrag.rect;
      var t = (y - ray.origin.y) / ray.direction.y; if (t <= 0) return cDrag.rect;
      var px = ray.origin.x + ray.direction.x * t, pz = ray.origin.z + ray.direction.z * t, fx = cDrag.fx, fz = cDrag.fz, sx = cDrag.s[0], sz = cDrag.s[1];
      var w = Math.max(CMIN, Math.min(CMAX, (px - fx) * sx)), d = Math.max(CMIN, Math.min(CMAX, (pz - fz) * sz));
      var x0 = sx ? Math.min(fx, fx + sx * w) : -W / 2, x1 = sx ? Math.max(fx, fx + sx * w) : W / 2;   // a side handle leaves the other way as it is
      var z0 = sz ? Math.min(fz, fz + sz * d) : -D / 2, z1 = sz ? Math.max(fz, fz + sz * d) : D / 2;
      return [x0, z0, x1, z1];
    }
    function cornerShow(rc, e) {
      var p = cLine.geometry.attributes.position, y = cDrag.y;
      [[rc[0], rc[1]], [rc[2], rc[1]], [rc[2], rc[3]], [rc[0], rc[3]]].forEach(function (q, j) { p.setXYZ(j, q[0], y, q[1]); }); p.needsUpdate = true; cLine.visible = true;
      corners.forEach(function (sp) { sp.visible = sp === cDrag.sp; }); cFrame.visible = false; cornerHot(cDrag.sp); cDrag.sp.position.set(cDrag.s[0] > 0 ? rc[2] : cDrag.s[0] < 0 ? rc[0] : (rc[0] + rc[2]) / 2, y, cDrag.s[1] > 0 ? rc[3] : cDrag.s[1] < 0 ? rc[1] : (rc[1] + rc[3]) / 2);
      var km = function (m) { return (m / 1000).toFixed(m < 10000 ? 1 : 0); }, wd = rc[2] - rc[0], dp = rc[3] - rc[1];
      tip.innerHTML = '<b>' + km(wd) + ' × ' + km(dp) + ' km</b><br><small>' + (wd >= CMAX || dp >= CMAX ? 'the largest it can be · ' : '') + 'let go to open this area</small>' +
        (function (r) { return r === false ? '<br><small style="color:#a15c00">new ground: about 1-3 min the first time</small>' : r ? '<br><small>ground ready: opens in seconds</small>' : ''; })(cornerReady(rc));
      cDrag.lastE = { clientX: e.clientX, clientY: e.clientY };
      tip.hidden = false; var b = canvas.getBoundingClientRect(); tip.style.left = Math.min(b.width - tip.offsetWidth - 6, e.clientX - b.left + 16) + 'px'; tip.style.top = Math.max(4, e.clientY - b.top - 44) + 'px';
      draw();
    }
    canvas.parentElement.addEventListener('pointerdown', function (e) {
      if (e.target !== canvas || e.button !== 0 || cut.pick || cLoad) return;
      var sp = cornerAt(e); if (!sp) return;
      e.stopImmediatePropagation(); e.preventDefault(); tourPause(); spin(false); anim++; downAt = null;
      var s = sp.userData.s;
      cDrag = { sp: sp, s: s, id: e.pointerId, fx: -s[0] * W / 2, fz: -s[1] * D / 2, y: Math.max(cTop, sp.position.y / VEX) * VEX + 4, x0: e.clientX, y0: e.clientY, rect: [-W / 2, -D / 2, W / 2, D / 2] };
      try { canvas.setPointerCapture(e.pointerId); } catch (x) { } canvas.style.cursor = 'grabbing';
    }, { capture: true });
    canvas.parentElement.addEventListener('pointermove', function (e) {
      if (cDrag) { if (e.pointerId === cDrag.id) { e.stopImmediatePropagation(); cDrag.rect = cornerRect(e); cornerShow(cDrag.rect, e); } return; }
      var hv = e.target === canvas && !e.buttons && !tumble && !cut.pick && !cLoad ? cornerAt(e) : null;
      cornerHot(hv);
      if (hv) {
        e.stopImmediatePropagation(); clearTimeout(curW); curW = 0; canvas.style.cursor = handleCursor(hv);
        tip.innerHTML = '<b>' + (hv.userData.s[0] && hv.userData.s[1] ? 'Drag to make the 3D area bigger or smaller' : 'Drag to move this side') + '</b><br><small>3 to 11 km a side</small>'; tip.hidden = false;
        var b = canvas.getBoundingClientRect(); tip.style.left = Math.min(b.width - tip.offsetWidth - 6, e.clientX - b.left + 16) + 'px'; tip.style.top = Math.max(4, e.clientY - b.top + 16) + 'px';
      }
    }, { capture: true });
    function cornerEnd(e) {
      if (!cDrag || e.pointerId !== cDrag.id) return;
      var rc = cDrag.rect, moved = Math.hypot(e.clientX - cDrag.x0, e.clientY - cDrag.y0) > 4 && (Math.abs(rc[2] - rc[0] - W) > 50 || Math.abs(rc[3] - rc[1] - D) > 50);
      cDrag = null; tip.hidden = true; canvas.style.cursor = '';
      if (moved && e.type !== 'pointercancel') { cornerGo(rc); return; }
      cLine.visible = false; cFrame.visible = true; cornerHot(null); corners.forEach(function (sp) { sp.visible = true; }); draw();
    }
    // Let go: the view stays as it is with the outline on it while the new area's ground and photos are made ready on the server (the slow part,
    // 1-3 min the first time), then the page opens it from the cache with the same angle, zoom, depth and section where they still fit (cornerUrl).
    // Status card with a progress bar: the server gives no progress, so step 1 (the scene, where Ontario's LiDAR and photos are fetched: the slow part)
    // creeps toward 50% by the last first-load's time, then step 2 runs by time to 99% (photos fill half until the ground, then the ground's 12 s cap sets an even pace).
    var cLoad = null, cBusy = null, cTick = 0;
    function cornerBusy(text, cancel, bar) {
      if (!cBusy) {
        cBusy = document.createElement('div'); cBusy.setAttribute('role', 'status');
        cBusy.style.cssText = 'position:absolute;z-index:7;top:56px;left:50%;transform:translateX(-50%);background:#fff;color:#1d1d1b;border-left:4px solid #d9a23b;border-radius:8px;box-shadow:0 2px 10px rgba(0,0,0,.35);padding:14px 18px;font-size:16px;width:520px;max-width:90%';
        canvas.parentElement.appendChild(cBusy);
      }
      clearInterval(cTick);
      cBusy.innerHTML = '<div style="display:flex;align-items:center;gap:8px"><b style="flex:1;font-weight:600;font-size:18px"></b>' +
        '<button type="button" style="font:inherit;font-size:14px;border:1px solid #c8ced4;background:#f4f6f8;border-radius:5px;cursor:pointer;padding:4px 14px"></button></div>' +
        (bar ? '<div class="pg" role="progressbar" aria-valuemin="0" aria-valuemax="100" style="margin-top:12px;height:16px;background:#e8ebee;border-radius:8px;overflow:hidden">' +
          '<i style="display:block;height:100%;width:0;background:#d9a23b;border-radius:8px;transition:width .4s"></i></div>' +
          '<div style="display:flex;justify-content:space-between;gap:12px;margin-top:8px;font-size:14px;color:#5b6168"><span class="st"></span><span class="pc" style="white-space:nowrap;font-weight:600;color:#1d1d1b"></span></div>' : '');
      cBusy.querySelector('b').textContent = text; cBusy.querySelector('button').textContent = cancel ? 'Cancel' : 'Close';
      cBusy.querySelector('button').onclick = cornerStop; cBusy.hidden = false;
    }
    function cornerProg(pct, step, t0) {   // pct 0-100; step = the line under the bar
      if (!cBusy || cBusy.hidden) return; var pg = cBusy.querySelector('.pg'); if (!pg) return;
      pct = Math.max(0, Math.min(100, pct)); pg.firstChild.style.width = pct.toFixed(1) + '%'; pg.setAttribute('aria-valuenow', Math.round(pct));
      var s = Math.round((Date.now() - t0) / 1000);
      cBusy.querySelector('.st').textContent = step; cBusy.querySelector('.pc').textContent = Math.floor(pct) + '% · ' + (s >= 60 ? Math.floor(s / 60) + ' min ' + (s % 60) + ' s' : s + ' s');
    }
    function cornerStop() {
      clearInterval(cTick); if (cLoad) cLoad.abort(); cLoad = null; if (cBusy) cBusy.hidden = true;
      cLine.visible = false; cFrame.visible = true; cornerHot(null); corners.forEach(function (sp) { sp.visible = true; }); draw();
    }
    function areaKey(search) { var q = new URLSearchParams(search); return q.get('box') ? 'box=' + q.get('box') : q.get('prop') ? 'prop=' + q.get('prop') : 'p=' + (q.get('p') || NAME); }
    function cornerBox(rc) {   // the ?box= for a block rc (scene metres)
      var M = Math.max(rc[2] - rc[0], rc[3] - rc[1]), m = M >= 7250 ? M / 1.16 : M - 1000, pd = Math.max(500, m * .08);   // undo AreaOf's pad
      var xc = (rc[0] + rc[2]) / 2, zc = (rc[1] + rc[3]) / 2, f = function (v) { return v.toFixed(4); };
      var bx = [lonlat(rc[0] + pd, zc)[0], lonlat(xc, rc[3] - pd)[1], lonlat(rc[2] - pd, zc)[0], lonlat(xc, rc[1] + pd)[1]];   // edge middles (x east, z south): no growth from the grid's turn
      return bx.map(f).join(',');
    }
    // while dragging: is the new block's ground already on our server? (/api/3d/ready, asked once the pointer rests 300 ms; files only)
    var cReady = {}, cReadyT = 0;
    function cornerReady(rc) {
      var box = cornerBox(rc); if (box in cReady) return cReady[box];
      clearTimeout(cReadyT); cReadyT = setTimeout(function () {
        fetch('/api/3d/ready?box=' + box, { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; }).then(function (d) {
          if (!d) return; cReady[box] = d.ground; if (cDrag && cornerBox(cDrag.rect) === box && cDrag.lastE) cornerShow(cDrag.rect, cDrag.lastE);
        }).catch(function () { });
      }, 300);
      return null;
    }
    function cornerGo(rc) {
      var box = cornerBox(rc), ac = new AbortController(), o = { credentials: 'same-origin', signal: ac.signal };
      if (cLoad) cLoad.abort();   // a load still running from an earlier drag must not keep writing on the card
      corners.forEach(function (sp) { sp.visible = false; }); draw(); cLoad = ac;
      // Step 1 moves at a steady pace: straight to 50% at the time the last first-load took here (60 s if none yet), then on slowly toward 60%.
      var exp = +localStorage.getItem('ob3-load1') || 60000, t0 = Date.now(), pct = 0, inStep1 = true, gotG = false, tg = 0, pg = 0, base = 0, step = 'Step 1 of 2: getting ground and photos from Ontario';
      cornerBusy('Loading the new area', true, true); cornerProg(0, step, t0);
      var tick = cTick = setInterval(function () {
        if (cLoad !== ac) { clearInterval(tick); return; }
        if (inStep1) { var t = (Date.now() - t0) / exp; pct = t <= 1 ? 50 * t : 60 - 10 * Math.exp(-(t - 1) * 1.5); }
        else if (!gotG) pct += (base + (99 - base) * .5 - pct) * .006;   // waiting on the ground: creep, never stall
        else pct = Math.max(pct, pg + (99 - pg) * Math.min(1, (Date.now() - tg) / 12000));   // after the ground: even pace to the 12 s cap
        cornerProg(pct, step, t0);
      }, 250);
      fetch('/api/3d/scene?box=' + box, o).then(function (r) { if (!r.ok) throw new Error('scene ' + r.status); return r.json(); }).then(function (N) {
        if (cLoad !== ac) return;
        var t1 = Date.now() - t0; if (t1 > 5000) localStorage.setItem('ob3-load1', Math.min(t1, 300000));   // a cached area (fast) doesn't set the pace
        var total = 1 + N.photos, done = 0, pdone = 0; base = pct; inStep1 = false;
        // Step 2 by time, not by count (2026-12-25, Graham: "goes very fast to 90 and then slow for the last 10": 3 of 4 = 91% and the
        // last, slow photo waited up to 12 s). Photos before the ground fill only half; the ground sets the pace for an even run to 99%.
        var one = function (v, isG) {
          if (cLoad !== ac) return v; done = Math.min(done + 1, total);
          if (isG) { gotG = true; tg = Date.now(); pg = pct; }
          else { pdone++; pct = Math.max(pct, gotG ? pg + (99 - pg) * pdone / Math.max(1, N.photos) * .8 : base + (99 - base) * .5 * pdone / total); }
          step = 'Step 2 of 2: downloading ' + done + ' of ' + total; cornerProg(pct, step, t0); return v;
        };
        step = 'Step 2 of 2: downloading 0 of ' + total; pct = base; cornerProg(pct, step, t0);
        var photos = []; for (var j = 0; j < N.photos; j++) photos.push(fetch('/api/3d/photo/' + j + '?box=' + box, o).then(function (r) { return r.blob(); }).catch(function () { }).then(function (b) { return one(b); }));
        // Open once the ground is in and the photos too, or at most 12 s after the ground (2026-12-24, Graham: "Drag does not work": one of
        // Ontario's photo services can take minutes, and the page sat at "3 of 4"). The photos only dress the ground: a slow one carries on
        // on the server (it isn't cancelled there), lands in the cache, and the new page asks for it itself.
        var gp = fetch('/api/3d/ground?box=' + box, o).then(function (r) { return r.ok ? r.arrayBuffer() : null; }).then(function (b) { return one(b, true); });
        var late = gp.then(function () { return new Promise(function (ok) { setTimeout(ok, 12000); }); });
        return Promise.race([Promise.all([gp].concat(photos)), late]).then(function () { return gp; }).then(function (buf) {
          if (cLoad !== ac) return; clearInterval(cTick); cornerProg(100, 'Done', t0);
          writeUrl(); sessionStorage.setItem('ob3-prev', JSON.stringify({ to: 'box=' + box, url: location.href }));
          cornerBusy('Opening the new area…', false); location.href = cornerUrl(N, buf, box);
        });
      }).catch(function (err) {
        if (ac.signal.aborted) return; console.error(err); cLoad = null;
        cornerBusy('The new area didn\'t load. Try again, or a smaller area.', false);
      });
    }
    function cornerUrl(N, buf, box) {   // the new page's address: this view moved into the new area's own scene metres
      var q = new URLSearchParams(location.search), n = new URLSearchParams(); if (q.get('prop')) n.set('prop', q.get('prop')); n.set('box', box); if (NAME) n.set('t', NAME);   // a pack keeps its gold and panel
      ['look', 'vex', 'heat', 'hv', 'd'].forEach(function (k) { if (q.get(k)) n.set(k, q.get(k)); });
      if (N.zone === S.zone) {
        var W1 = (N.cols - 1) * N.cell, D1 = (N.rows - 1) * N.cell, nb = 0, s = state(), tg = controls.target;
        if (buf) { var H1 = new Uint16Array(buf), lo1 = 65535; for (var j = 0; j < N.cols * N.rows; j++) if (H1[j] && H1[j] < lo1) lo1 = H1[j]; nb = lo1 < 65535 ? lo1 / 10 : 0; }
        var dx = N.e0 + W1 / 2 - S.e0 - W / 2, dz = N.n0 + D1 / 2 - S.n0 - D / 2, f1 = function (x) { return Math.round(x * 10) / 10; };
        n.set('cam', [f1(s.b), f1(s.t), Math.round(s.r), Math.round(tg.x - dx), Math.round(tg.y + (base - (buf ? nb : 0)) * VEX), Math.round(tg.z + dz)].join(','));
      }
      var inside = function (v) { for (var j = 0; j + 1 < v.length; j += 2) if (!(v[j] > N.box[0] && v[j] < N.box[2] && v[j + 1] > N.box[1] && v[j + 1] < N.box[3])) return false; return v.length === 4; };
      var c = (q.get('cut') || '').split(',').map(Number);
      if (inside(c)) { n.set('cut', q.get('cut')); if (q.get('cw')) n.set('cw', q.get('cw')); if (inside((q.get('mark') || '').split(',').map(Number))) n.set('mark', q.get('mark')); }
      return location.pathname + '?' + n.toString().replace(/%2C/g, ',');
    }
    // "↶ Previous area": after a resize, one click back to the area (and view) you came from; again = forward. Only on the area a resize opened.
    (function () {
      var pv = null; try { pv = JSON.parse(sessionStorage.getItem('ob3-prev') || 'null'); } catch (x) { }
      var bar = document.querySelector('.ob3-btns'); if (!pv || !bar || pv.to !== areaKey(location.search)) return;
      var bt = document.createElement('button'); bt.type = 'button'; bt.textContent = '↶ Previous area'; bt.title = 'Back to the area and view you had before the last resize';
      bt.onclick = function () { writeUrl(); sessionStorage.setItem('ob3-prev', JSON.stringify({ to: areaKey(new URL(pv.url, location.href).search), url: location.href })); location.href = pv.url; };
      bar.appendChild(bt);
    })();
    window.addEventListener('pointerup', cornerEnd); window.addEventListener('pointercancel', cornerEnd);

    // a left drag on the dark space around the ground turns (sideways) and tilts (up and down), level, never upside down
    var tumble = null;
    canvas.parentElement.addEventListener('pointerdown', function (e) {
      if (e.target !== canvas || e.button !== 0 || e.shiftKey || e.ctrlKey || e.metaKey || e.pointerType === 'touch' || cut.pick) return;
      if (groundRay(rayAt(e.clientX, e.clientY))) return;   // on the ground: the controls move it
      e.stopPropagation(); e.preventDefault(); tourPause(); spin(false); anim++; downAt = null; reanchor();
      tumble = { x: e.clientX, y: e.clientY, id: e.pointerId }; try { canvas.setPointerCapture(e.pointerId); } catch (x) { } canvas.style.cursor = 'grabbing';
    }, { capture: true });
    window.addEventListener('pointermove', function (e) {
      if (!tumble || e.pointerId !== tumble.id) return;
      var s = state(), dx = e.clientX - tumble.x, dy = e.clientY - tumble.y; tumble.x = e.clientX; tumble.y = e.clientY;
      put(s.b - dx * .34, s.t - dy * .34, s.r);
    });
    function endTumble(e) { if (tumble && e.pointerId === tumble.id) { tumble = null; canvas.style.cursor = ''; } }
    window.addEventListener('pointerup', endTumble); window.addEventListener('pointercancel', endTumble);
    // the cursor: a hand over a hole or a mine a click opens, a move cross over the ground, a grab hand over the space around it
    var curT = 0, curW = 0, curE = null;
    function curSet() {
      curW = 0; if (!curE || tumble || cut.pick) return; curT = performance.now();
      var w = hit(curE); canvas.style.cursor = w ? 'pointer' : groundRay(rayAt(curE.clientX, curE.clientY)) ? 'move' : 'grab'; tipShow(w, curE);
    }
    // the hover label: a hole's name, year, company and path, or a mine's name, status and metals; a click still opens the full record
    var tip = $('ob3-tip');
    function tipShow(w, e) {
      if (!w) { tip.hidden = true; return; }
      var t;
      if (w.hole) {
        var h = w.hole;
        t = '<b>Drill hole ' + esc(h[7] || h[0]) + '</b>' + (h[8] ? ' (' + h[8] + ')' : '') + (h[9] ? '<br>' + esc(h[9]) : '') +
          '<br><small>' + (h[3] != null ? Math.round(h[3]) + ' m · dip -' + Math.round(h[5]) + '°' + (h[5] < 89.5 ? ' · az ' + Math.round(h[4]) + '°' : '') : h[6] ? 'drilled from underground' : 'no recorded path') +
          (w.dep ? ' · crosses ' + w.dep + ' m deep here' : '') + ' · click for the record</small>';
      } else {
        var m = w.mdi; t = '<b>' + esc(m.n || 'Named after a person') + '</b>' + (m.s ? '<br>' + esc(m.s) : '') + (m.c ? ' · ' + esc(m.c) : '') + '<br><small>Ontario MDI · click for the record</small>';
      }
      tip.innerHTML = t; tip.hidden = false;
      var b = canvas.getBoundingClientRect(), x = e.clientX - b.left + 14, y = e.clientY - b.top + 16;
      if (x + tip.offsetWidth > b.width - 6) x = e.clientX - b.left - tip.offsetWidth - 10;
      if (y + tip.offsetHeight > b.height - 6) y = e.clientY - b.top - tip.offsetHeight - 10;
      tip.style.left = Math.max(4, x) + 'px'; tip.style.top = Math.max(4, y) + 'px';
    }
    canvas.addEventListener('pointermove', function (e) {
      if (tumble || e.buttons || cut.pick) { clearTimeout(curW); curW = 0; tip.hidden = true; return; }
      curE = { clientX: e.clientX, clientY: e.clientY }; var wait = 120 - (performance.now() - curT);
      if (wait <= 0) { clearTimeout(curW); curSet(); } else if (!curW) curW = setTimeout(curSet, wait);
    });
    canvas.addEventListener('pointerleave', function () { clearTimeout(curW); curW = 0; curE = null; tip.hidden = true; });
    canvas.addEventListener('pointerdown', function () { tip.hidden = true; });
    canvas.addEventListener('pointerdown', function () { anim++; spin(false); });
    canvas.addEventListener('wheel', function () { anim++; }, { passive: true });
    // Ctrl or Shift + arrows: turn and tilt 5° (Alt: 0.5°); + and -: zoom
    document.addEventListener('keydown', function (e) {
      var tg = e.target, tn = tg && tg.tagName; if (tn === 'TEXTAREA' || tn === 'SELECT' || (tn === 'INPUT' && !/^(checkbox|radio|button)$/.test(tg.type)) || (tg && tg.isContentEditable)) return;
      var s = state(), st = e.altKey ? .5 : 5, k = e.key;
      if ((e.ctrlKey || e.shiftKey || e.altKey) && /^Arrow/.test(k)) {
        e.preventDefault(); spin(false); anim++;
        if (k === 'ArrowLeft') put(s.b - st, s.t, s.r); if (k === 'ArrowRight') put(s.b + st, s.t, s.r);
        if (k === 'ArrowUp') put(s.b, s.t + st, s.r); if (k === 'ArrowDown') put(s.b, s.t - st, s.r);
      } else if (!e.ctrlKey && (k === '+' || k === '=' || k === '-' || k === '_')) {
        e.preventDefault(); var down = k === '+' || k === '=';
        if (e.altKey) depthStep(down ? 1 : -1); else { reanchor(); s = state(); go(s.b, s.t, down ? s.r * .75 : s.r / .75, 300); }   // Alt: the depth bar
      }
    });
    // the compass: north and the rest where they lie on the screen. Drag it to turn (sideways) and tilt (up and down); click a letter to
    // look that way; click the middle to put north at the top.
    var gz = $('ob3-compass'), gx = gz.getContext('2d'), gzHit = [], gzDown = null;
    function compass() {
      var px = gz.clientWidth; if (!px) return; var dpr = window.devicePixelRatio || 1; if (gz.width !== Math.round(px * dpr)) { gz.width = gz.height = Math.round(px * dpr); }
      var s = state(), R = px / 2, x = gx; x.setTransform(dpr, 0, 0, dpr, 0, 0); x.clearRect(0, 0, px, px);
      x.beginPath(); x.arc(R, R, R - 1, 0, 7); x.fillStyle = 'rgba(255,255,255,.92)'; x.fill();
      x.beginPath(); x.arc(R, R, R * .62, 0, 7); x.strokeStyle = 'rgba(0,0,0,.15)'; x.lineWidth = 1; x.stroke();
      gzHit = [];
      [['N', 0], ['NE', 45], ['E', 90], ['SE', 135], ['S', 180], ['SW', 225], ['W', 270], ['NW', 315]].forEach(function (d) {
        var a = (d[1] - s.b) * D2R, big = d[0].length === 1, rr = big ? R * .78 : R * .8, cx = R + Math.sin(a) * rr, cy = R - Math.cos(a) * rr;
        x.font = (big ? '700 ' + Math.round(R * .26) : '500 ' + Math.round(R * .16)) + 'px system-ui,sans-serif'; x.textAlign = 'center'; x.textBaseline = 'middle';
        x.fillStyle = d[0] === 'N' ? '#c62828' : big ? '#222' : '#777'; x.fillText(d[0], cx, cy); gzHit.push([cx, cy, d[1], big ? R * .2 : R * .14]);
      });
      var a = -s.b * D2R, w = R * .13, L = R * .5;   // the needle: red half to north
      x.save(); x.translate(R, R); x.rotate(a);
      x.beginPath(); x.moveTo(0, -L); x.lineTo(w, 0); x.lineTo(-w, 0); x.closePath(); x.fillStyle = '#c62828'; x.fill();
      x.beginPath(); x.moveTo(0, L); x.lineTo(w, 0); x.lineTo(-w, 0); x.closePath(); x.fillStyle = '#9aa3ad'; x.fill(); x.restore();
      x.beginPath(); x.arc(R, R, R * .07, 0, 7); x.fillStyle = '#222'; x.fill();
      $('ob3-tilt').textContent = s.t > 80 ? 'side on' : s.t < 3 ? 'from above' : 'tilt ' + Math.round(s.t) + '°';
    }
    gz.addEventListener('pointerdown', function (e) { e.preventDefault(); gz.setPointerCapture(e.pointerId); spin(false); anim++; gzDown = { x: e.clientX, y: e.clientY, s: state(), moved: false }; gz.style.cursor = 'grabbing'; });
    gz.addEventListener('pointermove', function (e) {
      var b = gz.getBoundingClientRect(), mx = e.clientX - b.left, my = e.clientY - b.top;
      if (!gzDown) { gz.style.cursor = gzHit.some(function (h) { return Math.hypot(h[0] - mx, h[1] - my) < h[3]; }) ? 'pointer' : 'grab'; return; }
      var dx = e.clientX - gzDown.x, dy = e.clientY - gzDown.y; if (Math.hypot(dx, dy) > 3) gzDown.moved = true;
      if (gzDown.moved) put(gzDown.s.b - dx * .6, gzDown.s.t - dy * .4, gzDown.s.r);
    });
    gz.addEventListener('pointerup', function (e) {
      var d = gzDown; gzDown = null; gz.style.cursor = 'grab'; if (!d || d.moved) return;
      var b = gz.getBoundingClientRect(), mx = e.clientX - b.left, my = e.clientY - b.top, h = gzHit.filter(function (h) { return Math.hypot(h[0] - mx, h[1] - my) < h[3]; })[0];
      go(h ? h[2] : 0, d.s.t, d.s.r, 700);
    });

    // ---- the side panel
    ['l-ground', 'l-faults'].forEach(function (id) { $(id).onchange = function () { walls.visible = $('l-ground').checked; paint(); }; });
    $('l-holes').onchange = function () { holesG.visible = this.checked; draw(); }; $('l-mdi').onchange = function () { mdiG.visible = this.checked; draw(); };
    $('ob3-vex').oninput = function () { VEX = +this.value; world.scale.y = VEX; $('ob3-vex-n').textContent = '×' + VEX; sizeLabels(); draw(); };
    document.querySelectorAll('input[name=look]').forEach(function (b) { b.onchange = function () { look = b.value; chosen = true; $('ob3-key').hidden = look !== 'geology'; paint(); }; b.onclick = function () { chosen = true; }; });
    var src = [flat ? 'The ground heights didn\'t load from Ontario just now, so the ground is flat. Reload the page later.'
      : 'Ground: ' + (lidar > 0 ? 'Ontario LiDAR' + (lidar < 100 ? ' (' + lidar + '% of this view), the rest the Provincial DEM (30 m)' : '') : 'Ontario Provincial DEM (30 m); no LiDAR here yet') + ', ' + Math.round(lo / 10) + ' to ' + Math.round(hi / 10) + ' m above sea level.'];
    src.push(segHole.length.toLocaleString() + ' of ' + colHole.length.toLocaleString() + ' drill holes have a recorded length and direction and are drawn as straight lines. The others show only where they start' + (under ? ', including ' + under.toLocaleString() + ' drilled from underground' : '') + '.');
    if (S.holesTotal > S.holes.length) src.push('Only the ' + S.holes.length.toLocaleString() + ' longest holes are drawn.');
    src.push('Geology, faults, mines and holes: Ontario Geological Survey. Outlines: Ontario MLAS. Photos: Ontario. © King\'s Printer for Ontario.');
    $('ob3-src').textContent = src.join(' ');

    // ---- the public layers, as they come in
    var q = '?bbox=' + S.box.map(function (v) { return v.toFixed(5); }).join(',') + '&z=13';
    get('/api/geo/bedrock' + q).then(function (g) {
      bedrock = g.features; var seen = {}; bedrock.forEach(function (f) { seen[GROUPS[f.properties.g] ? f.properties.g : 'other'] = 1; });
      $('ob3-key').innerHTML = Object.keys(GROUPS).filter(function (x) { return seen[x]; }).map(function (x) { return '<div><i style="background:' + GROUPS[x][0] + '"></i>' + GROUPS[x][1] + '</div>'; }).join('');
      if (look === 'geology') paint();
    }).catch(function () { var b = document.querySelector('input[value=geology]'); b.disabled = true; b.parentElement.classList.add('off'); });
    get('/api/geo/faults' + q).then(function (g) { faults = g.features; paint(); }).catch(function () { });
    get('/api/geo/mdi' + q).then(function (g) {
      var cs = [];
      g.features.forEach(function (f) {
        var m = xz(f.geometry.coordinates), y = at(m[0], m[1]); if (y == null) return;
        var cc = new THREE.Color(MDI[f.properties.s] || '#555'); mdiPos.push(m[0], y + 2, m[1]); cs.push(cc.r, cc.g, cc.b); mdiRec.push(Object.assign({ lon: f.geometry.coordinates[0], lat: f.geometry.coordinates[1] }, f.properties));
        if (/Mine|^Deposit/.test(f.properties.s || '') && f.properties.n) {   // (no name = a person's name, left out: no label)
          var s = label(String(f.properties.n || f.properties.id).split(',')[0].slice(0, 26)); s.position.set(m[0], y + 2, m[1]); s.userData.rank = ['Producing Mine', 'Past Producing Mine', 'Deposit'].indexOf(f.properties.s); if (s.userData.rank < 0) s.userData.rank = 9; labels.push(s); mdiG.add(s); }
      });
      var mg = new THREE.BufferGeometry(); mg.setAttribute('position', new THREE.Float32BufferAttribute(mdiPos, 3)); mg.setAttribute('color', new THREE.Float32BufferAttribute(cs, 3));
      mdiG.add.apply(mdiG, dots(mg, 10, '#fff', { vertexColors: true }, 8));
      if ($('ob3-hsum')) holeSummary();
      labels.sort(function (a, b) { return a.userData.rank - b.userData.rank; }); sizeLabels(); draw();
    }).catch(function () { });

    // ---- the first-draft "where to look" heat map (Services/Prospect.cs): one pixel per 250 m cell on a latitude / longitude grid. Over one
    // property that grid is a straight stretch and turn of ours to within about 15 m, so the picture goes on in one piece.
    var hb = $('l-heat'), views = [].slice.call(document.querySelectorAll('input[name=heatview]'));
    function wanted() { return views.filter(function (v) { return v.checked; })[0].value; }
    get('/api/geo/prospect').then(function (d) {
      var w = d.bounds[0][1], s = d.bounds[0][0], e = d.bounds[1][1], n = d.bounds[1][0];
      if (S.box[0] > e || S.box[2] < w || S.box[1] > n || S.box[3] < s) { $('ob3-heat-note').textContent = '(not built for this area yet)'; return; }
      return get(d.png, 'blob').then(createImageBitmap).then(function (im) {
        var lon = (S.box[0] + S.box[2]) / 2, lat = (S.box[1] + S.box[3]) / 2, cw = (e - w) / im.width, ch = (n - s) / im.height;
        function pt(x, y) { var m = xz([x, y]); return [(m[0] + W / 2) * PX, (m[1] + D / 2) * PX]; }
        var o = pt(lon, lat), a = pt(lon + cw * 20, lat), b = pt(lon, lat - ch * 20), ax = (a[0] - o[0]) / 20, ay = (a[1] - o[1]) / 20, bx = (b[0] - o[0]) / 20, by = (b[1] - o[1]) / 20, c0 = (lon - w) / cw, r0 = (n - lat) / ch;
        heat = { im: unticked(im), base: im, t: [ax, ay, bx, by, o[0] - ax * c0 - bx * r0, o[1] - ay * c0 - by * r0], w: w, n: n, cw: cw, ch: ch, at: null, view: 'all', all: { all: im }, png: { geo: d.geoPng, geos: d.geosPng, gap: d.gapPng } };
        hb.disabled = false; hb.parentElement.classList.remove('off'); if (hb.checked) paint(); if (wanted() !== 'all') swap();
      });
    }).catch(function () { $('ob3-heat-note').textContent = '(not available)'; });
    hb.onchange = function () { $('ob3-heat-key').hidden = !hb.checked; if (heat) heat.at = null; paint(); };
    function swap() {   // all evidence, geology only, or strong geology with little drilling. heat.view says which picture is on the ground, so a click always explains what is shown
      if (!heat) return;
      var want = wanted(), im = heat.all[want]; $('ob3-geo-note').textContent = im ? '' : 'loading…';
      if (im) {
        heat.base = im; heat.im = unticked(im); heat.view = want; $('ob3-key-rank').hidden = want === 'gap'; $('ob3-key-gap').hidden = want !== 'gap'; $('ob3-key-geo').hidden = want !== 'geo'; $('ob3-key-geos').hidden = want !== 'geos';
        if (heat.at) { heat.at = null; card.hidden = true; } paint(); return;
      }
      get(heat.png[want], 'blob').then(createImageBitmap).then(function (p) { heat.all[want] = p; swap(); })
        .catch(function () { if (wanted() !== want) return; views.forEach(function (v) { v.checked = v.value === heat.view; }); $('ob3-geo-note').textContent = '(didn\'t load, pick it to try again)'; });
    }
    views.forEach(function (v) { v.onchange = swap; });
    // each colour row is a tick box (as on /map): an unticked colour's squares are taken out of the picture here, and a click on one says so
    function unticked(im) {
      var off = [].slice.call(document.querySelectorAll('input.heat-c')).filter(function (b) { return !b.checked; }).map(function (b) { var n = parseInt(b.getAttribute('data-c').slice(1), 16); return [n >> 16, (n >> 8) & 255, n & 255]; });
      if (!off.length) return im;
      var c = document.createElement('canvas'); c.width = im.width; c.height = im.height; var g = c.getContext('2d'); g.drawImage(im, 0, 0);
      var d = g.getImageData(0, 0, c.width, c.height), p = d.data; c.hid = new Uint8Array(c.width * c.height);   // c.hid: the pixels taken out, so a click there gives no reasons
      for (var i = 0; i < p.length; i += 4) if (p[i + 3] && off.some(function (o) { return Math.abs(p[i] - o[0]) < 8 && Math.abs(p[i + 1] - o[1]) < 8 && Math.abs(p[i + 2] - o[2]) < 8; })) { p[i + 3] = 0; c.hid[i / 4] = 1; }   // < 8: the canvas rounds see-through colours a little
      g.putImageData(d, 0, 0); return c;
    }
    // the ticks are remembered, shared with /map (localStorage 'ob-heat-off' = the unticked colours)
    try { var offSaved = JSON.parse(localStorage.getItem('ob-heat-off') || '[]'); [].slice.call(document.querySelectorAll('input.heat-c')).forEach(function (b) { b.checked = offSaved.indexOf(b.getAttribute('data-c')) < 0; }); } catch (e) { }
    function saveOff() { try { var o = []; [].slice.call(document.querySelectorAll('input.heat-c')).forEach(function (b) { if (!b.checked) o.push(b.getAttribute('data-c')); }); localStorage.setItem('ob-heat-off', JSON.stringify(o)); } catch (e) { } }
    // click a band's name: show only that band (in the shown key); click it again when it is the only one on: show all
    [].slice.call(document.querySelectorAll('[data-only]')).forEach(function (sp) { sp.onclick = function (e) {
      e.preventDefault(); var mine = sp.parentNode.querySelector('input.heat-c'), box = sp.closest('#ob3-key-gap') || sp.closest('#ob3-key-rank');
      var all = [].slice.call(box.querySelectorAll('input.heat-c')), alone = mine.checked && all.every(function (b) { return b === mine || !b.checked; });
      all.forEach(function (b) { b.checked = alone || b === mine; }); mine.onchange();
    }; });
    [].slice.call(document.querySelectorAll('input.heat-c')).forEach(function (b) { b.onchange = function () { saveOff(); if (!heat) return; heat.im = unticked(heat.base); if (heat.at) { heat.at = null; card.hidden = true; } paint(); }; });
    function lonlat(x, z) {   // scene metres back to longitude / latitude, by closing in on it
      var q = [(S.box[0] + S.box[2]) / 2, (S.box[1] + S.box[3]) / 2];
      for (var j = 0; j < 8; j++) { var m = xz(q); q = [q[0] + (x - m[0]) / (111320 * Math.cos(q[1] * Math.PI / 180)), q[1] - (z - m[1]) / 111200]; }
      return q;
    }
    function heatAt(ev) {   // why the cell under the click scores: the same answer as on /map
      if (!heat || !hb.checked) return;
      var b = canvas.getBoundingClientRect(), ray = new THREE.Raycaster();
      ray.setFromCamera(new THREE.Vector2((ev.clientX - b.left) / b.width * 2 - 1, 1 - (ev.clientY - b.top) / b.height * 2), camera);
      var h = ray.intersectObject(ground)[0]; if (!h) return;
      var q = lonlat(h.point.x, h.point.z), c = Math.floor((q[0] - heat.w) / heat.cw), r = Math.floor((heat.n - q[1]) / heat.ch);
      if (c < 0 || r < 0 || c >= heat.im.width || r >= heat.im.height) { show('<p>Outside the heat-map area.</p>'); return; }
      if (heat.im.hid && heat.im.hid[r * heat.im.width + c]) { show('<p>This square\'s colour is unticked in the legend. Tick it to see the square and why it scores.</p>'); return; }
      heat.at = [c, r]; paint(); show('Loading…'); var mine = heat.at;
      fetch('/api/geo/prospect/at?lat=' + (heat.n - (r + .5) * heat.ch).toFixed(6) + '&lon=' + (heat.w + (c + .5) * heat.cw).toFixed(6) + '&view=' + heat.view, { credentials: 'same-origin' }).then(function (x) { if (!x.ok) throw 0; return x.status === 200 ? x.json() : null; }).then(function (d) {
        if (heat.at !== mine) return; if (!d) { show('<p>Outside the heat-map area.</p>'); return; }
        var top = Math.max(.1, 100 - d.pct);
        var rank = d.pct >= 60 ? 'top ' + (top < 1 ? top.toFixed(1) : Math.round(top)) + '% of the belt' : 'not in the top 40% of the belt', inGap = d.gap != null;
        show('<b>' + (inGap ? (d.gap ? 'Strong geology, little drilling' : 'Not in this view') : 'Where to look: ' + rank + (d.geo ? ', geology only' : d.geos ? ', geology + showings' : '')) + '</b> <span class="ob3-draft">FIRST DRAFT</span>' + (inGap ? '<p>Geology: ' + rank + '<br>' + esc(d.drill) + ' (public records)</p>' : '') +
          '<p>This ' + Math.round(d.cellM) + ' m square' + (d.score == null ? '' : ' scores ' + d.score.toFixed(2)) + '. Each line is one piece of public evidence: ' + (d.score == null ? 'in favour' : 'plus') + ' = more common around known gold deposits than in the rest of this belt.</p>' +
          '<table style="width:100%;font-size:12px">' + d.why.map(function (x) { return '<tr><td>' + esc(x.c) + '</td><td style="text-align:right;color:' + ((x.w == null ? x.s : x.w) > 0 ? '#1a7f37' : '#b3261e') + '">' + (x.w == null ? (x.s > 0 ? 'in favour' : 'against') : (x.w > 0 ? '+' : '') + x.w.toFixed(2)) + '</td></tr>'; }).join('') + '</table>' +
          '<p style="font-size:11px;color:#666">Learned from ' + d.deposits + ' known gold mines and deposits (MDI) using ' + (d.geo ? 'only the bedrock, faults and rock contacts. ' : d.geos ? 'only the bedrock, faults, rock contacts and other showings. ' : 'the bedrock, faults, showings, drill holes and assessment-work layers. ') + esc(d.check) +
          (inGap ? ' Drilling only picks which squares show; it does not change the rank. Holes that were never reported to the province are not counted, and the ground may be held or closed to staking.' : d.geo ? ' Drilling, showings and past work are left out.' : d.geos ? ' Drilling and past work are left out.' : ' Drilling and assessment work follow known mines, so they partly measure "already explored".') + ' A first draft to show the idea, not advice.</p>');
      }).catch(function () { show('That didn\'t load. Click the square to try again.'); });
    }

    // ---- claims, who holds what (2026-12-22, Graham: "give the 3D page roads and claims too"): the same holder blocks and colours as /map's claims layer
    // (/api/geo/holders for this box, names and colours from /api/geo/holders/list), painted on the ground picture with each big block's holder name;
    // a click on held ground opens its card: the holder, this block, Ontario totals and the claims at that spot read live from the province. People are never named.
    function shortName(n) { return n.replace(/[,.]?\s+(ltd|limited|inc|incorporated|corp|corporation|ulc|llc|lp)\b\.?/ig, '').replace(/[\s,.]+$/, ''); }
    function darker(hex) { return '#' + [1, 3, 5].map(function (k) { return ('0' + Math.round(parseInt(hex.substr(k, 2), 16) * .6).toString(16)).slice(-2); }).join(''); }
    function paintClaims(u) {
      var put = [];
      claims.forEach(function (f) {
        var h = claimBook.holders[f.properties.h], c = h ? h.colour : '#888';
        trace(rings(f.geometry), true); ctx.globalAlpha = h && h.type === 'private' ? .3 : .45; ctx.fillStyle = c; ctx.fill('evenodd');
        ctx.globalAlpha = 1; ctx.strokeStyle = darker(c); ctx.lineWidth = 1.4 * u; ctx.stroke();
      });
      // names: subtle, as kirklandgold.com (2026-12-25, Graham: "land labels look wonky": big outlined capitals, the same name again and
      // again, cut by the red lines). Now small white text with a soft dark edge, blocks of 80 ha+, one per holder within ~2.5 km.
      ctx.textAlign = 'center'; ctx.textBaseline = 'middle'; ctx.font = '600 ' + Math.round(11 * u) + 'px "Segoe UI",system-ui,sans-serif';
      var seen = {}, gap = 2500 * PX;
      claims.slice().sort(function (a, b) { return b.properties.ha - a.properties.ha; }).forEach(function (f) {   // biggest blocks first, never on top of each other
        var h = claimBook.holders[f.properties.h]; if (!h || h.type === 'private' || f.properties.ha < 80) return;
        var q = xz([f.properties.at[1], f.properties.at[0]]), x = (q[0] + W / 2) * PX, y = (q[1] + D / 2) * PX, t = shortName(h.name), w = ctx.measureText(t).width + 10 * u, hh = 18 * u;
        if (x < 0 || y < 0 || x > pic.width || y > pic.height) return;
        if ((seen[t] || []).some(function (p) { return Math.hypot(p[0] - x, p[1] - y) < gap; })) return;
        var r = [x - w / 2, y - hh / 2, x + w / 2, y + hh / 2]; if (put.some(function (p) { return r[0] < p[2] && r[2] > p[0] && r[1] < p[3] && r[3] > p[1]; })) return; put.push(r);
        (seen[t] = seen[t] || []).push([x, y]);
        ctx.lineJoin = 'round'; ctx.lineWidth = 3 * u; ctx.strokeStyle = 'rgba(10,14,20,.7)'; ctx.strokeText(t, x, y); ctx.fillStyle = 'rgba(255,255,255,.95)'; ctx.fillText(t, x, y);
      });
    }
    (function () {
      var box = $('l-claims'); if (!box) return;
      var heatWas = false;
      box.onchange = function () {
        if (box.checked && hb && hb.checked) { heatWas = true; hb.checked = false; hb.dispatchEvent(new Event('change')); }   // the heat colours and the holder colours look alike
        else if (!box.checked && heatWas) { heatWas = false; if (hb && !hb.disabled) { hb.checked = true; hb.dispatchEvent(new Event('change')); } }
        if (!box.checked || claims) { paint(); return; }
        var n = $('ob3-claims-note'); n.textContent = 'loading…';
        Promise.all([claimBook ? claimBook : get('/api/geo/holders/list'), get('/api/geo/holders?bbox=' + S.box.map(function (v) { return v.toFixed(4); }).join(',') + '&z=14')]).then(function (d) {
          claimBook = d[0]; claims = d[1].features || [];
          n.textContent = claims.length ? '' : 'none here'; paint();
        }).catch(function () { n.textContent = 'not built yet, or did not load'; box.checked = false; });
      };
    })();
    function claimAt(ev) {   // true when the click landed on a holder's block (and its card is opening)
      if (!claims || !$('l-claims').checked) return false;
      var b = canvas.getBoundingClientRect(), ray = new THREE.Raycaster();
      ray.setFromCamera(new THREE.Vector2((ev.clientX - b.left) / b.width * 2 - 1, 1 - (ev.clientY - b.top) / b.height * 2), camera);
      var g = ray.intersectObject(ground)[0]; if (!g) return false;
      var px = (g.point.x + W / 2) * PX, py = (g.point.z + D / 2) * PX, f = null;
      for (var j = claims.length - 1; j >= 0 && !f; j--) { trace(rings(claims[j].geometry), true); if (ctx.isPointInPath(px, py, 'evenodd')) f = claims[j]; }
      if (!f) return false;
      var h = claimBook.holders[f.properties.h], q = lonlat(g.point.x, g.point.z), nice = function (v) { return Number(v || 0).toLocaleString('en-CA', { maximumFractionDigits: v < 10 ? 1 : 0 }); };
      var kinds = ['claim', 'lease', 'patent', 'licence'].filter(function (k) { return h.pieces[k]; }).map(function (k) { return nice(h.pieces[k]) + ' ' + k + (h.pieces[k] === 1 ? '' : 's'); }).join(', ');
      var head = '<b>' + esc(h.type === 'private' ? 'Private holder' : h.name) + '</b><p>This group: ' + nice(f.properties.ha) + ' ha.<br>In all of Ontario: ' + nice(h.ha) + ' ha' + (h.type === 'private' ? '' : ', ' + esc(kinds)) + '.' +
        (h.due ? '<br>' + nice(h.due) + ' claim' + (h.due === 1 ? '' : 's') + ' due within 6 months.' : '') + '</p><p style="margin:10px 0 4px"><b>At this spot</b></p>';
      var tail = '<span class="src">Ontario MLAS: the blocks from the holder map (read ' + esc(String(claimBook.built).slice(0, 10)) + '), the claims at this spot read live. Not a title search. Private people are not named.</span>';
      show(head + '<p>Asking the province which claim this is…</p>' + tail);
      get('/api/geo/holders/at?lat=' + q[1].toFixed(6) + '&lon=' + q[0].toFixed(6)).then(function (d) {
        var t = d.pieces.map(function (p) {
          return '<p><b>' + esc(p.kind.charAt(0).toUpperCase() + p.kind.slice(1) + ' ' + p.id) + '</b>' + (p.due ? ' · due ' + esc(p.due) : '') + (p.status && p.status !== 'Active' ? ' · ' + esc(p.status) : '') +
            (/^surface/i.test(p.right) ? ' · surface rights only' : '') + '<br><small>' + p.holders.map(function (w) { return esc(w.name) + (w.pct !== null && p.holders.length > 1 ? ' ' + w.pct + '%' : ''); }).join(', ') + '</small>' +
            (p.part ? '<br><small><b>Part of ' + esc(p.part) + '</b></small>' : '') + '</p>';
        }).join('');
        show(head + (t || '<p>The province shows no claim at this exact spot today.</p>') + tail);
      }).catch(function () { show(head + '<p>The province\'s claims service did not answer. Try again in a minute.</p>' + tail); });
      return true;
    }

    // ---- the aerial photo: the sharpest flight on top, its black gaps filled from the next; redrawn as each one arrives
    var flights = [], left = S.photos, failed = 0, btn = document.querySelector('input[value=photo]'), note = $('ob3-photo-note');
    function stack() {
      photo = photo || document.createElement('canvas'); photo.width = pic.width; photo.height = pic.height;
      var x = photo.getContext('2d'); x.imageSmoothingQuality = 'high';
      for (var n = flights.length - 1; n >= 0; n--) if (flights[n]) x.drawImage(flights[n], 0, 0, photo.width, photo.height);
    }
    function photoNote() { note.textContent = flights[0] || flights[1] ? (left ? 'loading more…' : '') : flights[2] ? (left ? 'loading more…' : '(low detail here)') : left ? 'loading…' : failed ? '(didn\'t load)' : '(none here)'; }
    function load(n) {
      get('/api/3d/photo/' + n + '?' + p, 'blob').then(createImageBitmap).then(function (im) {
        var t = document.createElement('canvas'); t.width = im.width; t.height = im.height; var x = t.getContext('2d'), lit = 0; x.drawImage(im, 0, 0); im.close();
        var px = x.getImageData(0, 0, t.width, t.height), d = px.data;
        for (var j = 0; j < d.length; j += 4) if (d[j] + d[j + 1] + d[j + 2] > 12) lit++; else d[j + 3] = 0;
        if (lit < d.length / 4 * .02) return;
        x.putImageData(px, 0, 0); flights[n] = t; stack(); btn.disabled = false;
        if (!chosen) { btn.checked = true; look = 'photo'; }
        if (look === 'photo') paint();
      }).catch(function (e) { if (e.status !== 404) failed++; }).then(function () { left--; photoNote(); if (!left && !photo) btn.parentElement.classList.add('off'); });
    }
    for (i = 0; i < S.photos; i++) load(i);

    // ---- a click (not a drag) on a hole or a mine opens its record
    var downAt = null, card = $('ob3-card');
    function hit(ev) {
      var b = canvas.getBoundingClientRect(), mx = ev.clientX - b.left, my = ev.clientY - b.top, best = null, v = new THREE.Vector3();
      function px(a, n) { v.set(a[n], a[n + 1] * VEX, a[n + 2]).project(camera); return v.z > 1 ? null : [(v.x + 1) / 2 * b.width, (1 - v.y) / 2 * b.height]; }
      function offer(dd, reach, what) { if (dd <= reach && (!best || dd < best.dd)) best = { dd: dd, what: what }; }
      if (mdiG.visible) mdiRec.forEach(function (m, n) { if (!kept(mdiPos, n * 3)) return; var s = px(mdiPos, n * 3); if (s) offer(Math.hypot(s[0] - mx, s[1] - my), 9, { mdi: m }); });
      if (holesG.visible && depth.m > 0) depth.hole.forEach(function (h, n) { var s = px(depth.pos, n * 3); if (s) offer(Math.hypot(s[0] - mx, s[1] - my), 8, { hole: h, dep: depth.m }); });
      if (holesG.visible) {
        colHole.forEach(function (h, n) { if (!kept(col, n * 3)) return; var s = px(col, n * 3); if (s) offer(Math.hypot(s[0] - mx, s[1] - my), 7, { hole: h }); });
        segHole.forEach(function (h, n) {   // the nearest place on the hole's line
          if (!kept(seg, n * 6) && !kept(seg, n * 6 + 3)) return; var s = px(seg, n * 6), e = px(seg, n * 6 + 3); if (!s || !e) return;
          var bx = e[0] - s[0], by = e[1] - s[1], t = Math.max(0, Math.min(1, ((mx - s[0]) * bx + (my - s[1]) * by) / (bx * bx + by * by || 1))); offer(Math.hypot(s[0] + bx * t - mx, s[1] + by * t - my) + 1, 5, { hole: h });
        });
      }
      return best && best.what;
    }
    // the card fills the side panel (ThreeD.cshtml #ob3-card, 2026-12-22, as on /map): nothing covers the ground; "‹ Back" (or Esc) returns to the panel
    var side = card.parentNode;
    new MutationObserver(function () { side.classList.toggle('has-card', !card.hidden); }).observe(card, { attributes: true, attributeFilter: ['hidden'] });
    function show(html) {
      if (card.hidden) { card.style.top = side.scrollTop + 'px'; card.style.height = side.clientHeight + 'px'; }
      card.innerHTML = '<button type="button" class="x" aria-label="Back to the panel">‹ Back</button>' + html; card.hidden = false; card.scrollTop = 0;
      card.querySelector('.x').onclick = function () { card.hidden = true; if (heat && heat.at) { heat.at = null; paint(); } };
    }
    window.addEventListener('resize', function () { if (!card.hidden) { card.style.top = side.scrollTop + 'px'; card.style.height = side.clientHeight + 'px'; } });
    function link(u, t) { return /^https?:/.test(u || '') ? '<a href="' + esc(u) + '" target="_blank" rel="noopener">' + t + '</a>' : ''; }
    canvas.addEventListener('pointerdown', function (e) { downAt = [e.clientX, e.clientY]; });
    canvas.addEventListener('pointerup', function (e) {
      if (!downAt || e.button || Math.hypot(e.clientX - downAt[0], e.clientY - downAt[1]) > 5) return;
      if (cut.pick) { pickCut(e); return; }
      var w = hit(e); card.sc = null; if (!w) { if (window.obSetDataClick && obSetDataClick(e, show)) return; if (!claimAt(e)) heatAt(e); return; }   // (obSetDataClick: a set's 3D model or slice opens its card, ob-setdata.js)   // card.sc: a showing card still filling in stops when anything else is clicked
      if (heat && heat.at) { heat.at = null; paint(); }
      if (w.mdi) { var m = w.mdi; var sc = card.sc = {}; obShowing(m.id, m.lat, m.lon, function (h) { if (card.sc !== sc || (card.hidden && h !== 'Loading…')) return; show(h === 'Loading…' ? h : h + keyCard()); }); return; }   // the card: wwwroot/assets/ob-showing.js
      var h = w.hole; setPick(h); show('Loading…');
      // the hole card (2026-12-25, Graham: "Selected drill hole needs more information"): what the record says, where it is, and the gold
      // read from its reports (best intervals with their report pages), plus buttons to fly to it and to show it in the list
      var row = function (k, v) { return v == null || v === '' ? '' : '<tr><th>' + k + '</th><td>' + v + '</td></tr>'; };
      Promise.all([get('/api/geo/drill/' + h[0]), get('/api/3d/gold/hole/' + h[0]).catch(function () { return null; })]).then(function (r) {
        var d = r[0], g = r[1], q = xz([h[2], h[1]]), el = at(q[0], q[1]);
        var gpt = function (v) { return v >= 10 ? v.toFixed(1) : v >= 1 ? v.toFixed(2) : v.toFixed(3); }, m1 = function (v) { return (Math.round(v * 10) / 10).toLocaleString(); };
        var rep = function (id, page, t) { return '<a href="https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + encodeURIComponent(id) + '.html" data-report="' + esc(id) + '"' + (page ? ' data-page="' + page + '"' : '') + ' target="_blank" rel="noopener" title="Report ' + esc(id) + (page ? ', page ' + page : '') + '">' + t + '</a>'; };
        var gold = '';
        if (g && g.best && g.best.length) {
          gold = '<div class="ob3-hc-h">Gold read from the reports</div><table class="ob3-hgl"><thead><tr><th>g/t</th><th>over</th><th>from</th><th>source</th></tr></thead><tbody>' +
            g.best.map(function (b) { return '<tr><td><b>' + gpt(b.gpt) + '</b>' + (b.cut != null ? '<sup title="the company used ' + gpt(b.cut) + ' g/t in its averages">*</sup>' : '') + (b.checked ? '<span class="ob3-ok" title="read a second time off its page and matched">✓</span>' : '') + '</td><td>' + m1(b.to - b.from) + ' m</td><td>' + Math.round(b.from).toLocaleString() + ' m</td><td>' + rep(b.report, b.page, 'p. ' + b.page) + '</td></tr>'; }).join('') +
            '</tbody></table>' +
            // a sample the company itself cut (2026-12-25, Graham: "Add the note"): one very rich piece, not a wide zone
            g.best.filter(function (b) { return b.cut != null; }).map(function (b) {
              return '<div class="ob3-hc-cut">* ' + gpt(b.gpt) + ' g/t over ' + m1(b.to - b.from) + ' m is one very rich piece (uncut, as the lab gave it). The company used <b>' + gpt(b.cut) + ' g/t</b> for it in its averages' +
                (b.cutPage ? ' (' + rep(b.report, b.cutPage, 'report p. ' + b.cutPage) + ')' : '') + ', so the zone around it is much lower grade.</div>';
            }).join('') +
            '<div class="fine">' + g.samples.toLocaleString() + ' gold sample' + (g.samples === 1 ? '' : 's') + ' read' + (g.over1 ? ', ' + g.over1 + ' of 1 g/t or more' : '') + (g.best.length > 1 ? '. Best ' + g.best.length + ' shown' : '') + '; from = depth down the hole. ' + (g.checkedOnly ? 'Only values a second read matched.' : '✓ = a second read matched, the rest are AI readings not yet checked.') + ' Not NI 43-101.</div>';
        } else if (g) gold = '<div class="ob3-hc-h">Gold read from the reports</div><div class="fine">' + esc(g.samples ? g.samples + ' samples read, none with gold.' : (g.note || 'No gold assays read from this hole\'s reports yet.')) + '</div>';
        show('<b class="ob3-hc-t">' + esc(d.companyHoleId || ('Hole ' + d.id)) + '</b>' + (d.company ? '<div>' + esc(d.company) + '</div>' : '') +
          '<table class="ob3-hc">' +
          row('Drilled', d.year) + row('Type', esc(d.holeType || '')) + row('Length', d.lengthM != null ? Math.round(d.lengthM).toLocaleString() + ' m' : '') +
          row('Direction', [d.azimuth != null ? 'az ' + d.azimuth + '°' : '', d.dip != null ? 'dip ' + d.dip + '°' : ''].filter(Boolean).join(' · ')) +
          row('Property', esc(d.property || '')) + row('Township', esc(d.township || '')) +
          row('Collar', (+h[1]).toFixed(5) + ', ' + (+h[2]).toFixed(5) + (el != null ? ' · ground ' + Math.round(el) + ' m' : '')) +
          row('Assayed for', esc(d.elements || '')) + row('Record no.', d.id) + '</table>' +
          (h[3] == null ? '<p class="fine">' + (h[6] ? 'Drilled from underground. The record doesn\'t give its starting depth, so no path is drawn.' : 'The record doesn\'t give a usable length and direction, so no path is drawn.') + '</p>' : '') +
          gold +
          '<p>' + [d.techId ? rep(d.techId, 0, 'Read report ' + esc(d.techId)) : '', link(d.infoLink, 'Drill-hole record')].filter(Boolean).join(' · ') + '</p>' +
          '<p><button type="button" class="ob3-hc-b" data-go>Fly to it</button></p>' + keyCard());
        var go = card.querySelector('[data-go]'); if (go) go.onclick = function () { flyHole(h); };
      }).catch(function () { show('That record didn\'t load. Click the hole to try again.'); });
    });
    // ---- a vertical section: two clicks on the ground; then only a slice that wide is kept, seen from the side, with the ground line and a height grid
    var cut = { pick: null, ab: null }, cutG = new THREE.Group(); world.add(cutG);
    function kept(a, n) {   // is this point inside the slice (always, when there is none)
      if (!cut.ab) return true; var x = a[n] - cut.a[0], z = a[n + 2] - cut.a[1], along = x * cut.u[0] + z * cut.u[1], off = x * cut.n[0] + z * cut.n[1];
      return along >= -1 && along <= cut.L + 1 && Math.abs(off) <= cut.half + 1;
    }
    function groundHit(ev) {
      var b = canvas.getBoundingClientRect(), ray = new THREE.Raycaster();
      ray.setFromCamera(new THREE.Vector2((ev.clientX - b.left) / b.width * 2 - 1, 1 - (ev.clientY - b.top) / b.height * 2), camera);
      var h = ray.intersectObject(ground)[0]; return h ? [h.point.x, h.point.z] : null;
    }
    function clearG() { while (cutG.children.length) { var o = cutG.children.pop(); if (o.geometry) o.geometry.dispose(); if (o.material) { if (o.material.map) o.material.map.dispose(); o.material.dispose(); } } cutLabels = []; }
    function cutNote(t) { $('ob3-cut-note').innerHTML = t; }
    function cutUI() { $('ob3-cuts').classList.toggle('cutting', !!cut.ab); $('ob3-cut-note').hidden = !cut.pick && !cut.ab && !/less than/.test($('ob3-cut-note').textContent); }
    function pickCut(ev) {
      var q = groundHit(ev); if (!q) return;
      cut.pick.push(q);
      var g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.Float32BufferAttribute([q[0], (at(q[0], q[1]) || 0) + 1, q[1]], 3));
      var m = new THREE.Points(g, new THREE.PointsMaterial(dot(11, '#fff', true, '#00b7ff'))); m.renderOrder = 14; cutG.add(m); draw();
      if (cut.pick.length < 2) { cutNote('Now click the other end.'); return; }
      var a = cut.pick[0], b = cut.pick[1]; cut.pick = null; canvas.style.cursor = '';
      if (Math.hypot(b[0] - a[0], b[1] - a[1]) < 100) { clearG(); cutNote('The two points were less than 100 m apart. Press <b>Cut a section</b> to try again.'); $('ob3-cut').textContent = 'Cut a section'; cutUI(); draw(); return; }
      makeCut(a, b, true);
    }
    var COMPASS = ['north', 'north-east', 'east', 'south-east', 'south', 'south-west', 'west', 'north-west'];
    function makeCut(a, b, aim, mark) {
      if (mark !== undefined) cut.mark = mark;
      clearG();
      if (aim && VEX !== 1) { $('ob3-vex').value = 1; VEX = 1; world.scale.y = 1; $('ob3-vex-n').textContent = '×1'; sizeLabels(); }   // a section opens true to scale
      var L = Math.hypot(b[0] - a[0], b[1] - a[1]), u = [(b[0] - a[0]) / L, (b[1] - a[1]) / L], n = [-u[1], u[0]], half = +$('ob3-slab').value / 2;
      var cp = camera.position, s = (cp.x - a[0]) * n[0] + (cp.z - a[1]) * n[1] >= 0 ? 1 : -1;   // look from the side the camera is on
      cut.ab = [a, b]; cut.a = a; cut.u = u; cut.n = n; cut.L = L; cut.half = half;
      function P(nx, nz, c) { return new THREE.Plane(new THREE.Vector3(nx, 0, nz), c); }
      var na = n[0] * a[0] + n[1] * a[1], ua = u[0] * a[0] + u[1] * a[1];
      renderer.clippingPlanes = [P(n[0], n[1], half - na), P(-n[0], -n[1], half + na), P(u[0], u[1], 5 - ua), P(-u[0], -u[1], ua + L + 5)];
      // the ground along the line, and how deep the holes in the slice go
      var steps = Math.max(2, Math.ceil(L / Math.max(CELL, L / 600))), prof = [], top = -1e9, low = 1e9, j;
      for (j = 0; j <= steps; j++) { var x = a[0] + u[0] * L * j / steps, z = a[1] + u[1] * L * j / steps, y = at(x, z); if (y == null) y = 0; prof.push([L * j / steps, x, z, y]); top = Math.max(top, y); low = Math.min(low, y); }
      var deep = low - Math.max(100, L * .15);   // some earth under the ground even with no holes
      for (j = 0; j < seg.length; j += 3) if (kept(seg, j)) deep = Math.min(deep, seg[j + 1]);
      if (window.obSetDataDeep) { var md = obSetDataDeep(); if (md != null) deep = Math.min(deep, md - 20); }   // down to the deepest 3D model on show (ob-setdata.js)
      var span = Math.max(top - deep, 50), step = [10, 20, 25, 50, 100, 200, 250, 500, 1000].filter(function (v) { return span / v <= 8; })[0] || 1000;
      var bottom = Math.floor((deep + base - step * .3) / step) * step - base;   // grid lines sit on round heights above sea level
      var back = -s * half * .96;   // the earth fill sits at the far edge of the slice, so holes are in front of it
      function at3(d, off) { return [a[0] + u[0] * d + n[0] * off, a[1] + u[1] * d + n[1] * off]; }
      var fill = [], line = [], grid = [];
      for (j = 0; j < steps; j++) {
        var p0 = prof[j], p1 = prof[j + 1], q0 = at3(p0[0], back), q1 = at3(p1[0], back);
        fill.push(q0[0], bottom, q0[1], q1[0], bottom, q1[1], q1[0], p1[3], q1[1], q0[0], bottom, q0[1], q1[0], p1[3], q1[1], q0[0], p0[3], q0[1]);
        line.push(p0[1], p0[3] + 1, p0[2], p1[1], p1[3] + 1, p1[2]);
      }
      var g1 = new THREE.BufferGeometry(); g1.setAttribute('position', new THREE.Float32BufferAttribute(fill, 3));
      cutG.add(new THREE.Mesh(g1, new THREE.MeshBasicMaterial({ color: 0x5a4632, transparent: true, opacity: .5, side: THREE.DoubleSide, depthWrite: false })));
      var g2 = new THREE.BufferGeometry(); g2.setAttribute('position', new THREE.Float32BufferAttribute(line, 3));
      var gl = new THREE.LineSegments(g2, new THREE.LineBasicMaterial({ color: 0xffffff })); gl.renderOrder = 8; cutG.add(gl);
      function lab(t, x, y, z) { var sp = label(t); sp.position.set(x, y, z); sp.center.set(-.08, .5); cutLabels.push(sp); cutG.add(sp); return sp; }
      for (var e = bottom; e <= top + step * .01; e += step) {   // a line every step, only under the ground
        for (j = 0; j < steps; j++) if (prof[j][3] > e && prof[j + 1][3] > e) { var r0 = at3(prof[j][0], back * .99), r1 = at3(prof[j + 1][0], back * .99); grid.push(r0[0], e, r0[1], r1[0], e, r1[1]); }
        var la = at3(0, back); lab(Math.round(e + base) + ' m', la[0], e, la[1]);
      }
      for (var d = 0; d <= L + 1; d += step * (L / step > 12 ? Math.ceil(L / step / 12) : 1)) { var pg = prof[Math.round(d / L * steps)], r = at3(d, back * .99); grid.push(r[0], bottom, r[1], r[0], pg[3], r[1]); }
      var g3 = new THREE.BufferGeometry(); g3.setAttribute('position', new THREE.Float32BufferAttribute(grid, 3));
      cutG.add(new THREE.LineSegments(g3, new THREE.LineBasicMaterial({ color: 0xffffff, transparent: true, opacity: .28, depthWrite: false })));
      if (cut.mark) {   // the part of the line that is the target, as the distance along it of each end
        var d0 = Math.max(0, Math.min(L, (cut.mark[0][0] - a[0]) * u[0] + (cut.mark[0][1] - a[1]) * u[1])), d1 = Math.max(0, Math.min(L, (cut.mark[1][0] - a[0]) * u[0] + (cut.mark[1][1] - a[1]) * u[1]));
        if (d1 < d0) { var t0 = d0; d0 = d1; d1 = t0; }
        var band = [], bh = Math.max(6, L * .008);
        for (j = 0; j < steps; j++) if (prof[j + 1][0] > d0 && prof[j][0] < d1) { var m0 = prof[j], m1 = prof[j + 1]; band.push(m0[1], m0[3] + 1, m0[2], m1[1], m1[3] + 1, m1[2], m1[1], m1[3] + bh, m1[2], m0[1], m0[3] + 1, m0[2], m1[1], m1[3] + bh, m1[2], m0[1], m0[3] + bh, m0[2]); }
        if (band.length) {
          var g4 = new THREE.BufferGeometry(); g4.setAttribute('position', new THREE.Float32BufferAttribute(band, 3));
          var bl = new THREE.Mesh(g4, new THREE.MeshBasicMaterial({ color: 0xb04ef0, side: THREE.DoubleSide, depthTest: false })); bl.renderOrder = 9; cutG.add(bl);
          var mid = prof[Math.round((d0 + d1) / 2 / L * steps)], tl = label('Target'); tl.position.set(mid[1], mid[3] + bh, mid[2]); tl.center.set(.5, -.9); tl.material.color.set(0xe6c4ff); tl.userData.pri = 0; cutLabels.push(tl); cutG.add(tl);
        }
      }
      var ea = lab('A', a[0], prof[0][3], a[1]), eb = lab('B', b[0], prof[steps][3], b[1]); ea.center.set(0, -.35); eb.center.set(1, -.35); ea.userData.pri = eb.userData.pri = 0;
      sizeLabels();
      var look = Math.atan2(-s * n[0], s * n[1]) * 180 / Math.PI;   // the way the camera faces, as a bearing (scene x = east, z = south)
      var face = COMPASS[Math.round(((look % 360) + 360) % 360 / 45) % 8];
      cutNote('<b>Section A–B</b>, ' + (L >= 1000 ? (L / 1000).toFixed(1) + ' km' : Math.round(L) + ' m') + ' long, looking ' + face + '. Holes, mines and ground within ' + Math.round(half) + ' m of the line. Heights are metres above sea level' + (VEX > 1 ? ', stretched ×' + VEX + ' (the slider)' : ', true to scale') + '.' + (cut.mark ? ' The purple stretch is the target block.' : ''));
      $('ob3-cut').textContent = 'New section'; cutUI();
      if (aim) {
        var mid = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2], my = (top + bottom) / 2 * VEX, t = Math.tan(camera.fov * Math.PI / 360);
        var far = Math.max(L * 1.15 / 2 / (t * camera.aspect), (top - bottom) * VEX * 1.25 / 2 / t);
        controls.target.set(mid[0], my, mid[1]); camera.position.set(mid[0] + s * n[0] * far, my, mid[1] + s * n[1] * far); controls.update();
      }
      if (window.obSetDataSection) obSetDataSection({ a: a, n: n, half: half });   // a set's 3D models outlined on the section (ob-setdata.js)
      card.hidden = true; draw();
    }
    function offCut() { if (window.obSetDataSection) obSetDataSection(null); cut.pick = null; cut.ab = null; cut.mark = null; renderer.clippingPlanes = []; clearG(); canvas.style.cursor = ''; $('ob3-cut').textContent = 'Cut a section'; cutNote('Click two points on the ground. Only a slice along that line is kept, seen from the side, with the drill holes in it.'); cutUI(); draw(); }
    $('ob3-cut').onclick = function () {
      if (cut.pick) { offCut(); return; }
      if (cut.ab) offCut();   // (a section on: "New section" starts another)
      clearG(); cut.pick = []; cut.mark = null; canvas.style.cursor = 'crosshair'; $('ob3-cut').textContent = 'Cancel'; cutNote('Click the first end of the line on the ground. Tip: <b>From above</b> makes it easier.'); cutUI(); draw();
    };
    $('ob3-cclear').onclick = offCut;
    // Flip side: the camera goes to the mirror place on the other side of the line, and the section is drawn again from there
    $('ob3-flip').onclick = function () {
      if (!cut.ab) return; var a = cut.a, n = cut.n, cp = camera.position, o = (cp.x - a[0]) * n[0] + (cp.z - a[1]) * n[1], tg = controls.target, ot = (tg.x - a[0]) * n[0] + (tg.z - a[1]) * n[1];
      cp.x -= 2 * o * n[0]; cp.z -= 2 * o * n[1]; tg.x -= 2 * ot * n[0]; tg.z -= 2 * ot * n[1]; camera.lookAt(tg);
      makeCut(cut.ab[0], cut.ab[1], false); controls.update(); draw();
    };
    // ‹ ›: move the section sideways by its own width; the camera moves with it, so the view stays the same
    document.querySelectorAll('.ob3-cuts [data-cstep]').forEach(function (bt) { bt.onclick = function () {
      if (!cut.ab) return; var k = +bt.dataset.cstep * cut.half * 2, dx = cut.n[0] * k, dz = cut.n[1] * k, a = cut.ab[0], b = cut.ab[1], mid = [(a[0] + b[0]) / 2 + dx, (a[1] + b[1]) / 2 + dz];
      if (at(mid[0], mid[1]) == null) return;   // (off the ground)
      camera.position.x += dx; camera.position.z += dz; controls.target.x += dx; controls.target.z += dz;
      makeCut([a[0] + dx, a[1] + dz], [b[0] + dx, b[1] + dz], false); controls.update(); draw();
    }; });
    $('ob3-slab').onchange = function () { if (cut.ab) makeCut(cut.ab[0], cut.ab[1], false); };
    $('ob3-vex').addEventListener('input', function () { if (cut.ab) makeCut(cut.ab[0], cut.ab[1], false); });

    // ---- the depth bar, as on Kirkland Gold (2026-12-21): a depth below the ground, 0 = off. The ground picture (photo, relief, geology,
    // heat map) drops to that depth as a sheet that follows the ground's shape, the real ground goes see-through, and a bright dot marks
    // where each drawn hole crosses that depth. It only shows where things are: the rock down there is not measured, the picture is the
    // surface one moved down. Depths are true metres below each hole's collar, stretched by the height slider like everything else.
    var depth = { m: 0, pos: [], hole: [], play: 0 }, dz = $('ob3-dz'), deepest = 0;
    for (i = 0; i + 5 < seg.length; i += 6) deepest = Math.max(deepest, seg[i + 1] - seg[i + 4]);
    dz.max = Math.min(3000, Math.max(500, Math.ceil(deepest / 100) * 100));
    $('ob3-dband').style.height = 'calc((100% - 16px) * ' + Math.min(1, deepest / +dz.max).toFixed(3) + ')'; $('ob3-dband').hidden = !deepest;
    var sheet = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ map: tex, side: THREE.DoubleSide, transparent: true, opacity: .9 })); sheet.visible = false; world.add(sheet);
    var crossG = new THREE.BufferGeometry(), cross = new THREE.Points(crossG, new THREE.PointsMaterial(dot(11, '#111', true, '#00e5ff'))); cross.renderOrder = 7; cross.visible = false; holesG.add(cross);
    function setDepth(m) {
      m = Math.max(0, Math.min(+dz.max, Math.round(m / 10) * 10)); depth.m = m; dz.value = m;
      var on = m > 0, gm = ground.material;
      // (2026-12-24, Graham: "Not sure the repeat of the ground is the best idea of the depth slider": no copy of the ground picture any more.
      // As kirklandgold.com: the set's 3D models answer the depth (a depth slice follows it, shells are outlined where they meet it, ob-setdata.js)
      // and the holes are marked where they cross it.)
      sheet.visible = false; cross.visible = on; if (window.obSetDataDepth) obSetDataDepth(m);
      $('ob3-cdep').hidden = !on; $('ob3-cdepv').textContent = m + ' m';
      groundLook();
      depth.pos = []; depth.hole = [];
      if (on) for (var j = 0; j + 5 < seg.length; j += 6) {
        var drop = seg[j + 1] - seg[j + 4]; if (drop < m) continue; var t = m / drop;
        depth.pos.push(seg[j] + (seg[j + 3] - seg[j]) * t, seg[j + 1] - m, seg[j + 2] + (seg[j + 5] - seg[j + 2]) * t); depth.hole.push(segHole[j / 6]);
      }
      crossG.setAttribute('position', new THREE.Float32BufferAttribute(depth.pos, 3)); crossG.computeBoundingSphere();
      $('ob3-dlab').innerHTML = on ? m + ' m deep<small>' + depth.hole.length.toLocaleString() + (depth.hole.length === 1 ? ' public hole reaches' : ' public holes reach') + ' it</small>' : '<small>Drag down to look below the ground</small>';
      draw();
    }
    function depthStep(n) { stopPlay(); setDepth(depth.m + n * +dz.step); }
    function stopPlay() { if (depth.play) { clearInterval(depth.play); depth.play = 0; $('ob3-dplay').textContent = '▶'; } }
    dz.oninput = function () { stopPlay(); setDepth(+dz.value); };
    $('ob3-fade').parentNode.style.display = 'none';   // (Fade below dimmed the ground-picture sheet, which is gone: 2026-12-24)
    $('ob3-fade').onchange = function () { setDepth(depth.m); }; $('ob3-dclear').onclick = function () { stopPlay(); setDepth(0); };
    $('ob3-dplay').onclick = function () {
      if (depth.play) { stopPlay(); return; }
      var end = Math.min(+dz.max, Math.max(100, Math.ceil(deepest / 10) * 10)); if (depth.m >= end) setDepth(0);
      $('ob3-dplay').textContent = '■'; depth.play = setInterval(function () { if (depth.m >= end) { stopPlay(); return; } setDepth(depth.m + 10); }, 150);
    };
    setDepth(0);

    // for screenshots and checks: where a hole sits on the screen, in page pixels
    window.ob3 = { cut: function (a, b) { makeCut(a, b, true); }, groundRay: groundRay, rayAt: rayAt, reanchor: reanchor, cutG: cutG, renderer: renderer, heat: function () { return heat; }, lonlat: lonlat, camera: camera, controls: controls, at: at, xz: xz, scene: S, draw: draw, holes: colHole, paths: segHole, world: world, vex: function () { return VEX; }, size: SIZE, label: label, labels: labels, sizeLabels: sizeLabels, base: base, zone: S.zone, utmXZ: function (e, n) { return [e - S.e0 - W / 2, S.n0 + D / 2 - n]; },   /* base..utmXZ: a set's 3D models (ob-setdata.js, stage D) */   /* label..sizeLabels: for ob-setdata.js (a set's own grid line names, 2026-12-23) */   // world/vex/size: for ob-pack.js (property packs, 2026-12-23)
     
      screen: function (n) { var b = canvas.getBoundingClientRect(), v = new THREE.Vector3(col[n * 3], col[n * 3 + 1] * VEX, col[n * 3 + 2]).project(camera); return [b.left + (v.x + 1) / 2 * b.width, b.top + (1 - v.y) / 2 * b.height]; } };
    resize(); home(false); paint(); msg('');
    (function () {   // ?cut=lon,lat,lon,lat (&cw= width in m): open with that section, e.g. from a best target's "Section" link (ob-targets.js)
      var qs = new URLSearchParams(location.search), c = (qs.get('cut') || '').split(',').map(Number), cw = qs.get('cw');
      if (c.length !== 4 || c.some(isNaN)) return;
      if (cw && $('ob3-slab').querySelector('option[value="' + +cw + '"]')) $('ob3-slab').value = +cw;
      function inside(q) { return [Math.max(-W / 2, Math.min(W / 2, q[0])), Math.max(-D / 2, Math.min(D / 2, q[1]))]; }
      var a = inside(xz([c[0], c[1]])), b = inside(xz([c[2], c[3]]));
      var mk = (qs.get('mark') || '').split(',').map(Number);
      if (Math.hypot(b[0] - a[0], b[1] - a[1]) >= 100) makeCut(a, b, true, mk.length === 4 && !mk.some(isNaN) ? [xz([mk[0], mk[1]]), xz([mk[2], mk[3]])] : null);
    })();

    // ---- KG's smaller extras (2026-12-22): Labels on / off, ground see-through, a keyboard-shortcuts box
    function groundLook() {   // the ground's own see-through (the slider) and the depth bar's (the ground goes see-through over a depth sheet)
      var gm = ground.material, op = Math.min(1 - +$('ob3-gop').value, depth.m > 0 ? .35 : 1), see = op < 1;
      gm.transparent = see; gm.opacity = op; gm.depthWrite = !see; gm.needsUpdate = true; roads.material.opacity = op; draw();
    }
    $('ob3-gop').oninput = groundLook;
    function setLabels(on) { labelsOn = on; var b = $('ob3-labels'); b.classList.toggle('on', on); b.setAttribute('aria-pressed', on); draw(); }
    $('ob3-labels').onclick = function () { setLabels(!labelsOn); };
    var KEYS = [['Drag the ground', 'move it'], ['Right-drag, or drag the dark space', 'turn and tilt'], ['Scroll', 'zoom toward the pointer'], ['+ / −', 'zoom in / out'],
      ['Ctrl or Shift + ← →', 'turn 5°'], ['Ctrl or Shift + ↑ ↓', 'tilt 5°'], ['Alt + arrows', 'turn / tilt 0.5°'], ['Alt + / Alt −', 'depth bar: deeper / shallower'],
      ['L', 'mine names on / off'], ['T', 'start or end the tour'], ['Esc', 'close the card, end the tour or cancel a section'], ['?', 'this list']];
    function keysHelp() { show('<b>Keyboard shortcuts</b><table style="width:100%;font-size:12px;margin-top:6px">' + KEYS.map(function (k) { return '<tr><td style="padding:2px 8px 2px 0;white-space:nowrap"><kbd>' + esc(k[0]) + '</kbd></td><td>' + esc(k[1]) + '</td></tr>'; }).join('') + '</table>'); }
    $('ob3-keys').onclick = function (e) { e.preventDefault(); keysHelp(); };
    document.addEventListener('keydown', function (e) {
      var tg = e.target, tn = tg && tg.tagName; if (e.ctrlKey || e.metaKey || e.altKey || tn === 'TEXTAREA' || tn === 'SELECT' || (tn === 'INPUT' && !/^(checkbox|radio|button|range)$/.test(tg.type))) return;
      if (e.key === '?') { e.preventDefault(); if (card.hidden) keysHelp(); else card.hidden = true; }
      else if (e.key === 'l' || e.key === 'L') setLabels(!labelsOn);
      else if (e.key === 't' || e.key === 'T') { if (tour.on) endTour(); else startTour(); }
      else if (e.key === 'Escape') { if (tour.on) endTour(); else if (!card.hidden) card.hidden = true; else if (cut.pick) offCut(); }
    });

    // ---- the guided tour (2026-12-22, as KG's "Guided tour", but made for any ground from what is on the record): the whole area from above,
    // tilted, the named mines and deposits closest first by rank, the deepest drawn hole, a turn round, and home. Each stop says where its
    // facts come from. Moves glide; after each one the tour waits 7 s and goes on. A drag, a scroll or a key stops the waiting.
    var tour = { on: false, i: 0, steps: [], t: 0 }, capEl = $('ob3-cap');
    function glide(to, b, t, r, ms, done) {   // like go(), and the point looked at moves too
      var s = state(), from = controls.target.clone(), db = ((b - s.b) % 360 + 540) % 360 - 180, t0 = performance.now(), me = ++anim; spin(false);
      (function step() {
        if (me !== anim) return; var k = Math.min(1, (performance.now() - t0) / ms), e = k < .5 ? 2 * k * k : 1 - Math.pow(-2 * k + 2, 2) / 2;
        controls.target.lerpVectors(from, to, e); put(s.b + db * e, s.t + (t - s.t) * e, s.r * Math.pow(r / s.r, e));
        if (k < 1) requestAnimationFrame(step); else if (done) done();
      })();
    }
    function tourSteps() {
      var st = [], mid = (at(0, 0) || 0) * VEX, far = SIZE * (camera.aspect < 1 ? 1.5 : 1), src = $('ob3-src').textContent.split('. ')[0];
      st.push({ to: new THREE.Vector3(0, mid, 0), b: 0, t: 1, r: far * 1.15, h: NAME, p: 'The whole area from above, north at the top. ' + src + '.',
        s: 'Outlines: Ontario MLAS (mining lands). Photos and ground: Ontario.' });
      st.push({ to: new THREE.Vector3(0, mid, 0), b: 20, t: 58, r: far * 1.05, h: 'The lie of the land', p: 'Heights are stretched ×' + VEX + ' so the shape shows. ' + colHole.length.toLocaleString() + ' drill holes are on the public record here; the pink lines are their paths underground.',
        s: 'Drill holes: Ontario Geological Survey, Ontario Drill Hole Database.' });
      // named mines and deposits first (up to 4); ground with none gets its 2 best showings instead (prospects, then occurrences)
      var RK = function (t) { t = t || ''; var i = ['Producing Mine', 'Past Producing Mine', 'Deposit'].indexOf(t); return i >= 0 ? i : /Developed Prospect/.test(t) ? 3 : /Prospect/.test(t) ? 4 : /Discretionary/.test(t) ? 5.5 : /Occurrence/.test(t) ? 5 : 6; };
      var recs = mdiRec.map(function (m, q) { return { m: m, q: q, k: RK(m.s) }; }).sort(function (a, b) { return a.k - b.k; });
      var pick = recs.filter(function (r) { return r.k < 3; }).slice(0, 4); if (!pick.length) pick = recs.filter(function (r) { return r.k < 6; }).slice(0, 2);   // showings are often named after a person ("Angus Johnson", "M. Fishkin"): never name them, see h below
      pick.forEach(function (r, n) {
        var m = r.m, q = r.q;
        st.push({ to: new THREE.Vector3(mdiPos[q * 3], mdiPos[q * 3 + 1] * VEX, mdiPos[q * 3 + 2]), b: 30 + n * 70, t: 55, r: SIZE / 5, h: r.k < 3 ? String(m.n || 'Named after a person').split(',')[0] : 'A recorded ' + (m.c ? String(m.c).split(',')[0].toLowerCase() + ' ' : '') + 'showing',
          p: [m.s ? m.s.charAt(0) + m.s.slice(1).toLowerCase() : '', m.c ? (/,/.test(m.c) ? 'metals ' : 'main metal ') + m.c : '', m.tw ? (/ area$/i.test(m.tw) ? m.tw.replace(/ area$/i, ' area') : m.tw + ' township') : ''].filter(Boolean).join(' · ') + '. Click its dot for the full record.', s: 'Ontario Mineral Deposit Inventory (MDI) record ' + esc(m.id) + '.' });
      });
      if (segHole.length) {
        var dI = 0, dd = 0; for (var q = 0; q < segHole.length; q++) { var drop = seg[q * 6 + 1] - seg[q * 6 + 4]; if (drop > dd) { dd = drop; dI = q; } }
        var h = segHole[dI], my = (seg[dI * 6 + 1] + seg[dI * 6 + 4]) / 2 * VEX;
        st.push({ to: new THREE.Vector3((seg[dI * 6] + seg[dI * 6 + 3]) / 2, my, (seg[dI * 6 + 2] + seg[dI * 6 + 5]) / 2), b: (h[4] || 0) + 90, t: 80, r: Math.max(SIZE / 6, dd * VEX * 1.6),
          h: 'The deepest drawn hole: ' + (h[7] || h[0]), p: [h[8], h[9], Math.round(h[3]) + ' m long', 'about ' + Math.round(dd) + ' m below its collar at the bottom'].filter(Boolean).join(' · ') + '. Seen from the side.',
          s: 'Ontario Geological Survey, Ontario Drill Hole Database (hole ' + h[0] + ').' });
      }
      st.push({ to: new THREE.Vector3(0, mid, 0), b: 0, t: 57, r: far, spin: true, h: 'Round the whole area', p: 'One turn round. Drag at any time to take over; press <b>Reset</b> to come back here.', s: '' });
      return st;
    }
    function tourShow() {
      clearTimeout(tour.t); var st = tour.steps[tour.i];
      capEl.querySelector('h3').textContent = st.h; capEl.querySelector('p').innerHTML = esc(st.p).replace(/&lt;b&gt;|&lt;\/b&gt;/g, '') + (st.s ? '<br><span class="src">Source: ' + st.s + '</span>' : '');
      capEl.querySelector('.nav span').textContent = (tour.i + 1) + ' / ' + tour.steps.length; capEl.querySelector('[data-tour="-1"]').disabled = !tour.i;
      capEl.querySelector('[data-tour="1"]').textContent = tour.i === tour.steps.length - 1 ? 'Finish' : 'Next ›'; capEl.hidden = false; card.hidden = true;
      glide(st.to, st.b, st.t, st.r, 2200, function () {
        if (!tour.on) return;
        if (st.spin) { var s0 = state(); go(s0.b + 360, s0.t, s0.r, 9000, true); tour.t = setTimeout(function () { if (tour.on) endTour(); }, 9600); return; }
        tour.t = setTimeout(function () { if (tour.on) tourGo(1); }, 7000);
      });
    }
    function tourGo(n) { if (!n) { endTour(); return; } var i = tour.i + n; if (i < 0) return; if (i >= tour.steps.length) { endTour(); return; } tour.i = i; tourShow(); }
    function startTour() { if (cut.ab || cut.pick) offCut(); tour = { on: true, i: 0, steps: tourSteps(), t: 0 }; $('ob3-tour').innerHTML = '<span class="ic" aria-hidden="true">■</span>End tour'; tourShow(); }
    function endTour() { clearTimeout(tour.t); tour.on = false; anim++; capEl.hidden = true; $('ob3-tour').innerHTML = '<span class="ic" aria-hidden="true">▶</span>Tour'; }
    $('ob3-tour').onclick = function () { if (tour.on) endTour(); else startTour(); };
    capEl.querySelectorAll('[data-tour]').forEach(function (b) { b.onclick = function () { tourGo(+b.dataset.tour); }; });
    function tourPause() { if (tour.on) { clearTimeout(tour.t); anim++; capEl.querySelector('.nav span').textContent = (tour.i + 1) + ' / ' + tour.steps.length + ' · paused'; } }
    canvas.addEventListener('pointerdown', tourPause); canvas.addEventListener('wheel', tourPause, { passive: true });

    // ---- the view in the link (2026-12-22, as on Kirkland Gold): cam=bearing,tilt,distance,x,y,z (the point looked at, scene metres),
    // d= depth, vex= height stretch, look= ground picture, heat=1 / hv= heat map view; the section is cut= / cw= / mark= as above.
    // Written into the address bar half a second after the view stops moving, so the address is always a link to what is on screen.
    var qs0 = new URLSearchParams(location.search), urlReady = false, urlT = 0;
    (function () {
      var v = +qs0.get('vex'); if (v >= 1 && v <= 6 && v !== VEX) { $('ob3-vex').value = v; $('ob3-vex').oninput(); }
      var lk = qs0.get('look'), rb = lk && document.querySelector('input[name=look][value="' + lk + '"]');
      if (rb) { rb.checked = true; look = lk; chosen = true; $('ob3-key').hidden = look !== 'geology'; paint(); }
      var hv = qs0.get('hv'), hr = hv && document.querySelector('input[name=heatview][value="' + hv + '"]'); if (hr) hr.checked = true;
      if (qs0.get('heat') === '1') { hb.checked = true; $('ob3-heat-key').hidden = false; if (heat) { paint(); if (wanted() !== heat.view) swap(); } }
      var m = +qs0.get('d'); if (m > 0) setDepth(m);
      var c = (qs0.get('cam') || '').split(',').map(Number);
      if (c.length === 6 && !c.some(isNaN)) { controls.target.set(c[3], c[4], c[5]); put(c[0], c[1], c[2]); controls.update(); }
      urlReady = true;
    })();
    function writeUrl() {
      if (!urlReady) return; var q = new URLSearchParams(location.search), s = state(), tg = controls.target, f1 = function (x) { return Math.round(x * 10) / 10; };
      q.set('cam', [f1(s.b), f1(s.t), Math.round(s.r), Math.round(tg.x), Math.round(tg.y), Math.round(tg.z)].join(','));
      function opt(k, v, dflt) { if (v === dflt || v == null) q.delete(k); else q.set(k, v); }
      opt('d', depth.m || null); opt('vex', VEX === 3 ? null : VEX); opt('look', chosen ? look : null);
      opt('heat', hb.checked ? '1' : null); opt('hv', hb.checked && wanted() !== 'all' ? wanted() : null);
      if (cut.ab) {
        var A = lonlat(cut.ab[0][0], cut.ab[0][1]), B = lonlat(cut.ab[1][0], cut.ab[1][1]), f5 = function (x) { return x.toFixed(5); };
        q.set('cut', [A[0], A[1], B[0], B[1]].map(f5).join(',')); q.set('cw', $('ob3-slab').value);
        if (cut.mark) { var M0 = lonlat(cut.mark[0][0], cut.mark[0][1]), M1 = lonlat(cut.mark[1][0], cut.mark[1][1]); q.set('mark', [M0[0], M0[1], M1[0], M1[1]].map(f5).join(',')); } else q.delete('mark');
      } else { q.delete('cut'); q.delete('cw'); q.delete('mark'); }
      var u = location.pathname + '?' + q.toString().replace(/%2C/g, ','); if (u !== location.pathname + location.search) history.replaceState(history.state, '', u);
    }
    urlSoon = function () { clearTimeout(urlT); urlT = setTimeout(writeUrl, 500); };
    document.querySelectorAll('.ob3-side input').forEach(function (x) { x.addEventListener('change', urlSoon); });
    $('ob3-link').onclick = function () {
      writeUrl(); var bt = this.querySelector('.t') || this, done = function (t) { bt.textContent = t; setTimeout(function () { bt.textContent = 'Link'; }, 1600); };
      if (navigator.clipboard) navigator.clipboard.writeText(location.href).then(function () { done('Copied'); }, function () { done('Failed'); }); else done('Failed');
    };
    window.ob3.refilterHoles = holeFilter;   // ob-setdata.js calls it when the set's own holes are ticked on or off (public holes they carry are left out)

    // ---- Save picture: the view as it is, with the compass, a caption (place, depth, section) and the sources under it
    $('ob3-shot').onclick = function () {
      renderer.render(scene, camera);   // (drawn now, so the picture is the current frame)
      var w = canvas.width, h = canvas.height, k = w / canvas.clientWidth, foot = Math.round(54 * k), out = document.createElement('canvas'); out.width = w; out.height = h + foot;
      var x = out.getContext('2d'); x.fillStyle = '#1b2430'; x.fillRect(0, 0, w, h); x.drawImage(canvas, 0, 0);
      var g = Math.round(96 * k); try { x.drawImage(gz, Math.round(12 * k), h - g - Math.round(12 * k), g, g); } catch (e) { }
      x.fillStyle = '#fff'; x.fillRect(0, h, w, foot);
      var what = [NAME]; if (depth.m) what.push(depth.m + ' m below the ground'); if (cut.ab) what.push('section ' + Math.round(cut.L) + ' m long, ' + Math.round(cut.half * 2) + ' m wide');
      what.push('heights ×' + VEX); what.push(new Date().toISOString().slice(0, 10));
      x.fillStyle = '#16232f'; x.font = '600 ' + Math.round(14 * k) + 'px system-ui,sans-serif'; x.fillText('Ore Brain 3D – ' + what.join(' · '), Math.round(12 * k), h + Math.round(21 * k));
      x.fillStyle = '#5b6670'; x.font = Math.round(11 * k) + 'px system-ui,sans-serif';
      x.fillText('Geology, faults, mines and holes: Ontario Geological Survey. Outlines: Ontario MLAS. Ground and photos: Ontario. © King\'s Printer for Ontario.', Math.round(12 * k), h + Math.round(41 * k));
      out.toBlob(function (b) {
        var a = document.createElement('a'); a.href = URL.createObjectURL(b); a.download = (NAME.replace(/[^\w\- ]+/g, '').trim() || 'view') + ' 3D ' + new Date().toISOString().slice(0, 10) + '.png';
        document.body.appendChild(a); a.click(); setTimeout(function () { URL.revokeObjectURL(a.href); a.remove(); }, 1000);
      }, 'image/png');
    };
  }
})();
