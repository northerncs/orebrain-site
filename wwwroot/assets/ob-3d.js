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
    renderer.setPixelRatio(Math.min(2, window.devicePixelRatio || 1));
    var scene = new THREE.Scene(); scene.background = new THREE.Color(0x1b2430);
    var camera = new THREE.PerspectiveCamera(45, 1, SIZE / 2000, SIZE * 8), controls = new THREE.OrbitControls(camera, canvas);
    controls.enableDamping = true; controls.dampingFactor = .12; controls.minDistance = SIZE / 150; controls.maxDistance = SIZE * 4;
    var world = new THREE.Group(); world.scale.y = VEX; scene.add(world);   // everything in true metres; the height slider only stretches this

    // ---- the ground mesh: every k-th height, at most ~480 a side; the picture on it carries the finer detail
    var k = Math.max(1, Math.ceil(Math.max(COLS, ROWS) / 480)), mc = Math.ceil((COLS - 1) / k) + 1, mr = Math.ceil((ROWS - 1) / k) + 1;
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
    var look = 'relief', chosen = false, photo = null, bedrock = null, faults = null, heat = null, PX = pic.width / W;
    function trace(list, close) {
      ctx.beginPath();
      list.forEach(function (ring) {
        ring.forEach(function (ll, j) { var q = xz(ll), x = (q[0] + W / 2) * PX, y = (q[1] + D / 2) * PX; if (j) ctx.lineTo(x, y); else ctx.moveTo(x, y); });
        if (close) ctx.closePath();
      });
    }
    function grid(cv) { var hx = CELL / 2 * PX; ctx.drawImage(cv, -hx, -hx, pic.width + 2 * hx, pic.height + 2 * hx); }   // heights sit at cell centres
    function colour(g) { return g.nbr ? S.colours.neighbour : S.colours.accent; }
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
      if (faults && $('l-faults').checked) {
        trace([].concat.apply([], faults.map(function (f) { return rings(f.geometry); })));
        ctx.strokeStyle = 'rgba(255,255,255,.55)'; ctx.lineWidth = 2.6 * u; ctx.stroke(); ctx.strokeStyle = '#111'; ctx.lineWidth = 1.3 * u; ctx.stroke();
      }
      if ($('l-ground').checked) S.grounds.slice().sort(function (a, b) { return a.main - b.main; }).forEach(function (g) {
        trace(rings(g.geometry), true); ctx.strokeStyle = 'rgba(0,0,0,.5)'; ctx.lineWidth = (g.main ? 4 : 3) * u; ctx.stroke(); ctx.strokeStyle = colour(g); ctx.lineWidth = (g.main ? 2.4 : 1.6) * u; ctx.stroke();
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
    S.holes.forEach(function (h) {
      var q = xz([h[2], h[1]]), y = at(q[0], q[1]); if (y == null) return;
      col.push(q[0], y + 1, q[1]); colHole.push(h); if (h[6]) under++;
      if (h[3] == null) return;
      var dip = h[5] * Math.PI / 180, az = h[4] * Math.PI / 180, out = h[3] * Math.cos(dip);
      seg.push(q[0], y + 1, q[1], q[0] + out * Math.sin(az), y - h[3] * Math.sin(dip), q[1] - out * Math.cos(az)); segHole.push(h);
    });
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
    var queued = false;
    function draw() { if (queued) return; queued = true; requestAnimationFrame(function () { queued = false; controls.update(); tidy(); renderer.render(scene, camera); }); }
    function tidy() {   // names that would cover one already shown wait until you zoom in; mines before deposits
      var h = canvas.clientHeight, w = canvas.clientWidth, used = [], v = new THREE.Vector3(), f = .024 * h / 2 / Math.tan(camera.fov * Math.PI / 360);
      labels.forEach(function (s) {
        v.copy(s.position); v.y *= VEX; v.project(camera); var x = (v.x + 1) / 2 * w, y = (1 - v.y) / 2 * h, hw = f * s.userData.w / 2;
        s.visible = v.z < 1 && !used.some(function (u) { return Math.abs(u[0] - x) < u[2] + hw && Math.abs(u[1] - y) < f + 2; }); if (s.visible) used.push([x, y, hw]);
      });
    }
    controls.addEventListener('change', draw);
    function resize() { var b = canvas.parentElement.getBoundingClientRect(); if (!b.width) return; renderer.setSize(b.width, b.height, false); camera.aspect = b.width / b.height; camera.updateProjectionMatrix(); draw(); }
    new ResizeObserver(resize).observe(canvas.parentElement);
    function home(top) {
      var mid = (at(0, 0) || 0) * VEX, far = SIZE * (camera.aspect < 1 ? 1.5 : 1); controls.target.set(0, mid, 0);
      camera.position.set(0, mid + (top ? far * 1.15 : far * .55), top ? .01 : far * .85); controls.update(); draw();
    }
    $('ob3-home').onclick = function () { home(false); }; $('ob3-top').onclick = function () { home(true); };

    // ---- the side panel
    ['l-ground', 'l-faults'].forEach(function (id) { $(id).onchange = function () { walls.visible = $('l-ground').checked; paint(); }; });
    $('l-holes').onchange = function () { holesG.visible = this.checked; draw(); }; $('l-mdi').onchange = function () { mdiG.visible = this.checked; draw(); };
    $('ob3-vex').oninput = function () { VEX = +this.value; world.scale.y = VEX; $('ob3-vex-n').textContent = '×' + VEX; sizeLabels(); draw(); };
    document.querySelectorAll('input[name=look]').forEach(function (b) { b.onchange = function () { look = b.value; chosen = true; $('ob3-key').hidden = look !== 'geology'; paint(); }; b.onclick = function () { chosen = true; }; });
    var src = [flat ? 'The ground heights didn\'t load from Ontario just now, so the ground is flat. Reload the page later.'
      : 'Ground: ' + (lidar > 0 ? 'Ontario LiDAR' + (lidar < 100 ? ' (' + lidar + '% of this view), the rest the Provincial DEM (30 m)' : '') : 'Ontario Provincial DEM (30 m); no LiDAR here yet') + ', ' + Math.round(lo / 10) + ' to ' + Math.round(hi / 10) + ' m above sea level.'];
    src.push(segHole.length.toLocaleString() + ' of ' + colHole.length.toLocaleString() + ' drill holes have a recorded length and direction and are drawn as straight lines. The others show only where they start' + (under ? ', including ' + under.toLocaleString() + ' drilled from underground' : '') + '.');
    if (S.holesTotal > S.holes.length) src.push('Only the ' + S.holes.length.toLocaleString() + ' longest holes are drawn.');
    src.push('Geology, faults, mines and holes: Ontario Geological Survey. Outlines: Ontario MLAS. Photos: Ontario. Open Government Licence – Ontario.');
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
        if (/Mine|^Deposit/.test(f.properties.s || '') ) { var s = label(String(f.properties.n || f.properties.id).split(',')[0].slice(0, 26)); s.position.set(m[0], y + 2, m[1]); s.userData.rank = ['Producing Mine', 'Past Producing Mine', 'Deposit'].indexOf(f.properties.s); if (s.userData.rank < 0) s.userData.rank = 9; labels.push(s); mdiG.add(s); }
      });
      var mg = new THREE.BufferGeometry(); mg.setAttribute('position', new THREE.Float32BufferAttribute(mdiPos, 3)); mg.setAttribute('color', new THREE.Float32BufferAttribute(cs, 3));
      mdiG.add.apply(mdiG, dots(mg, 10, '#fff', { vertexColors: true }, 8));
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
        heat = { im: cut(im), base: im, t: [ax, ay, bx, by, o[0] - ax * c0 - bx * r0, o[1] - ay * c0 - by * r0], w: w, n: n, cw: cw, ch: ch, at: null, view: 'all', all: { all: im }, png: { geo: d.geoPng, gap: d.gapPng } };
        hb.disabled = false; hb.parentElement.classList.remove('off'); if (hb.checked) paint(); if (wanted() !== 'all') swap();
      });
    }).catch(function () { $('ob3-heat-note').textContent = '(not available)'; });
    hb.onchange = function () { $('ob3-heat-key').hidden = !hb.checked; if (heat) heat.at = null; paint(); };
    function swap() {   // all evidence, geology only, or strong geology with little drilling. heat.view says which picture is on the ground, so a click always explains what is shown
      if (!heat) return;
      var want = wanted(), im = heat.all[want]; $('ob3-geo-note').textContent = im ? '' : 'loading…';
      if (im) {
        heat.base = im; heat.im = cut(im); heat.view = want; $('ob3-key-rank').hidden = want === 'gap'; $('ob3-key-gap').hidden = want !== 'gap'; $('ob3-key-geo').hidden = want !== 'geo';
        if (heat.at) { heat.at = null; card.hidden = true; } paint(); return;
      }
      get(heat.png[want], 'blob').then(createImageBitmap).then(function (p) { heat.all[want] = p; swap(); })
        .catch(function () { if (wanted() !== want) return; views.forEach(function (v) { v.checked = v.value === heat.view; }); $('ob3-geo-note').textContent = '(didn\'t load, pick it to try again)'; });
    }
    views.forEach(function (v) { v.onchange = swap; });
    // each colour row is a tick box (as on /map): an unticked colour's squares are taken out of the picture here, and a click on one says so
    function cut(im) {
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
    [].slice.call(document.querySelectorAll('input.heat-c')).forEach(function (b) { b.onchange = function () { saveOff(); if (!heat) return; heat.im = cut(heat.base); if (heat.at) { heat.at = null; card.hidden = true; } paint(); }; });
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
        show('<b>' + (inGap ? (d.gap ? 'Strong geology, little drilling' : 'Not in this view') : 'Where to look: ' + rank + (d.geo ? ', geology only' : '')) + '</b> <span class="ob3-draft">FIRST DRAFT</span>' + (inGap ? '<p>Geology: ' + rank + '<br>' + esc(d.drill) + ' (public records)</p>' : '') +
          '<p>This ' + Math.round(d.cellM) + ' m square scores ' + d.score.toFixed(2) + '. Each line is one piece of public evidence: plus = more common around known gold deposits than in the rest of this belt.</p>' +
          '<table style="width:100%;font-size:12px">' + d.why.map(function (x) { return '<tr><td>' + esc(x.c) + '</td><td style="text-align:right;color:' + (x.w > 0 ? '#1a7f37' : '#b3261e') + '">' + (x.w > 0 ? '+' : '') + x.w.toFixed(2) + '</td></tr>'; }).join('') + '</table>' +
          '<p style="font-size:11px;color:#666">Learned from ' + d.deposits + ' known gold mines and deposits (MDI) using ' + (d.geo ? 'only the bedrock, faults and rock contacts. ' : 'the bedrock, faults, showings, drill holes and assessment-work layers. ') + esc(d.check) +
          (inGap ? ' Drilling only picks which squares show; it does not change the rank. Holes that were never reported to the province are not counted, and the ground may be held or closed to staking.' : d.geo ? ' Drilling, showings and past work are left out.' : ' Drilling and assessment work follow known mines, so they partly measure "already explored".') + ' A first draft to show the idea, not advice.</p>');
      }).catch(function () { show('That didn\'t load. Click the square to try again.'); });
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
      if (holesG.visible) {
        colHole.forEach(function (h, n) { if (!kept(col, n * 3)) return; var s = px(col, n * 3); if (s) offer(Math.hypot(s[0] - mx, s[1] - my), 7, { hole: h }); });
        segHole.forEach(function (h, n) {   // the nearest place on the hole's line
          if (!kept(seg, n * 6) && !kept(seg, n * 6 + 3)) return; var s = px(seg, n * 6), e = px(seg, n * 6 + 3); if (!s || !e) return;
          var bx = e[0] - s[0], by = e[1] - s[1], t = Math.max(0, Math.min(1, ((mx - s[0]) * bx + (my - s[1]) * by) / (bx * bx + by * by || 1))); offer(Math.hypot(s[0] + bx * t - mx, s[1] + by * t - my) + 1, 5, { hole: h });
        });
      }
      return best && best.what;
    }
    function show(html) { card.innerHTML = '<button type="button" class="x" aria-label="Close">×</button>' + html; card.hidden = false; card.querySelector('.x').onclick = function () { card.hidden = true; if (heat && heat.at) { heat.at = null; paint(); } }; }
    function link(u, t) { return /^https?:/.test(u || '') ? '<a href="' + esc(u) + '" target="_blank" rel="noopener">' + t + '</a>' : ''; }
    canvas.addEventListener('pointerdown', function (e) { downAt = [e.clientX, e.clientY]; });
    canvas.addEventListener('pointerup', function (e) {
      if (!downAt || e.button || Math.hypot(e.clientX - downAt[0], e.clientY - downAt[1]) > 5) return;
      if (cut.pick) { pickCut(e); return; }
      var w = hit(e); card.sc = null; if (!w) { heatAt(e); return; }   // card.sc: a showing card still filling in stops when anything else is clicked
      if (heat && heat.at) { heat.at = null; paint(); }
      if (w.mdi) { var m = w.mdi; var sc = card.sc = {}; obShowing(m.id, m.lat, m.lon, function (h) { if (card.sc !== sc || (card.hidden && h !== 'Loading…')) return; show(h); }); return; }   // the card: wwwroot/assets/ob-showing.js
      var h = w.hole; show('Loading…');
      get('/api/geo/drill/' + h[0]).then(function (d) {
        show('<b>Drill hole ' + esc(d.companyHoleId || d.id) + '</b>' + (d.year ? ' (' + d.year + ')' : '') + (d.company ? '<p>' + esc(d.company) + '</p>' : '') +
          '<p>' + esc([d.holeType, d.lengthM != null ? Math.round(d.lengthM) + ' m' : '', d.azimuth != null ? 'az ' + d.azimuth + '°' : '', d.dip != null ? 'dip ' + d.dip + '°' : ''].filter(Boolean).join(' · ')) + '</p>' +
          (h[3] == null ? '<p>' + (h[6] ? 'Drilled from underground. The record doesn\'t give its starting depth, so no path is drawn.' : 'The record doesn\'t give a usable length and direction, so no path is drawn.') + '</p>' : '') +
          (d.elements ? '<p>Assayed: ' + esc(d.elements) + '</p>' : '') +
          '<p>' + [d.techId ? '<a href="https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + encodeURIComponent(d.techId) + '.html" data-report="' + esc(d.techId) + '" target="_blank" rel="noopener">Read report ' + esc(d.techId) + '</a>' : '', link(d.infoLink, 'Drill-hole record')].filter(Boolean).join(' · ') + '</p>');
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
    function pickCut(ev) {
      var q = groundHit(ev); if (!q) return;
      cut.pick.push(q);
      var g = new THREE.BufferGeometry(); g.setAttribute('position', new THREE.Float32BufferAttribute([q[0], (at(q[0], q[1]) || 0) + 1, q[1]], 3));
      var m = new THREE.Points(g, new THREE.PointsMaterial(dot(11, '#fff', true, '#00b7ff'))); m.renderOrder = 14; cutG.add(m); draw();
      if (cut.pick.length < 2) { cutNote('Now click the other end.'); return; }
      var a = cut.pick[0], b = cut.pick[1]; cut.pick = null; canvas.style.cursor = '';
      if (Math.hypot(b[0] - a[0], b[1] - a[1]) < 100) { clearG(); cutNote('The two points were less than 100 m apart. Press <b>Cut a section</b> to try again.'); $('ob3-cut').textContent = 'Cut a section'; draw(); return; }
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
          var mid = prof[Math.round((d0 + d1) / 2 / L * steps)], tl = label('Target'); tl.position.set(mid[1], mid[3] + bh, mid[2]); tl.center.set(.5, -.9); tl.material.color.set(0xe6c4ff); cutLabels.push(tl); cutG.add(tl);
        }
      }
      var ea = lab('A', a[0], prof[0][3], a[1]), eb = lab('B', b[0], prof[steps][3], b[1]); ea.center.set(0, -.35); eb.center.set(1, -.35);
      sizeLabels();
      var look = Math.atan2(-s * n[0], s * n[1]) * 180 / Math.PI;   // the way the camera faces, as a bearing (scene x = east, z = south)
      var face = COMPASS[Math.round(((look % 360) + 360) % 360 / 45) % 8];
      cutNote('<b>Section A–B</b>, ' + (L >= 1000 ? (L / 1000).toFixed(1) + ' km' : Math.round(L) + ' m') + ' long, looking ' + face + '. Holes, mines and ground within ' + Math.round(half) + ' m of the line. Heights are metres above sea level' + (VEX > 1 ? ', stretched ×' + VEX + ' (the slider)' : ', true to scale') + '.' + (cut.mark ? ' The purple stretch is the target block.' : ''));
      $('ob3-cut').textContent = 'Turn the section off';
      if (aim) {
        var mid = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2], my = (top + bottom) / 2 * VEX, t = Math.tan(camera.fov * Math.PI / 360);
        var far = Math.max(L * 1.15 / 2 / (t * camera.aspect), (top - bottom) * VEX * 1.25 / 2 / t);
        controls.target.set(mid[0], my, mid[1]); camera.position.set(mid[0] + s * n[0] * far, my, mid[1] + s * n[1] * far); controls.update();
      }
      card.hidden = true; draw();
    }
    function offCut() { cut.pick = null; cut.ab = null; cut.mark = null; renderer.clippingPlanes = []; clearG(); canvas.style.cursor = ''; $('ob3-cut').textContent = 'Cut a section'; cutNote('Click two points on the ground. Only a slice along that line is kept, seen from the side, with the drill holes in it.'); draw(); }
    $('ob3-cut').onclick = function () {
      if (cut.pick || cut.ab) { offCut(); return; }
      clearG(); cut.pick = []; cut.mark = null; canvas.style.cursor = 'crosshair'; $('ob3-cut').textContent = 'Cancel'; cutNote('Click the first end of the line on the ground. Tip: <b>From above</b> makes it easier.'); draw();
    };
    $('ob3-slab').onchange = function () { if (cut.ab) makeCut(cut.ab[0], cut.ab[1], false); };
    $('ob3-vex').addEventListener('input', function () { if (cut.ab) makeCut(cut.ab[0], cut.ab[1], false); });

    // for screenshots and checks: where a hole sits on the screen, in page pixels
    window.ob3 = { cut: function (a, b) { makeCut(a, b, true); }, cutG: cutG, renderer: renderer, heat: function () { return heat; }, lonlat: lonlat, camera: camera, controls: controls, at: at, xz: xz, scene: S, draw: draw, holes: colHole, paths: segHole,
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
  }
})();
