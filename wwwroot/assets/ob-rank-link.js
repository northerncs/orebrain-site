// "Rank this spot" on /map (Rank my property, Pages/Map/Rank.cshtml): a right-click (or long press) on the map offers a report for 1 km round that spot.
// Loaded from _Layout for signed-in partners who may use Rank (window.obRankOK); does nothing on pages without window.obMap.
// 2026-12-24 (Graham: "Add a drop a rank on map"): a "Rank" button in the map rail; press it, click the map, and a pin drops there with
// the report links (0.5 / 1 / 2 km) in the side panel. Rank stays on after a drop, so each click ranks a new spot (2026-12-25, Graham: "click as many as they want and stay on rank"). A drag still pans; Esc or the button again stops it. The pin's click never reaches the claims or mines under it.
(function () {
  var map = window.obMap;
  if (!map || !window.L) return;
  function url(ll, r) { return '/map/rank?lat=' + ll.lat.toFixed(5) + '&lon=' + ll.lng.toFixed(5) + '&r=' + r; }
  // the pin's 3D view (2026-12-25, Graham: "1-5"): a plain /map/3d?box= link, the ring + 0.5 km each side, the ring drawn on the ground (ob-rank3d.js);
  // nothing is fetched until it is opened. Same box rule as url3d() in ob-rank.js: keep alike.
  function url3d(ll, r) {
    var h = Math.min(r + 0.5, 4.95), dy = h / 110.57, dx = h / (111.32 * Math.cos(ll.lat * Math.PI / 180)), f = function (v) { return v.toFixed(5); }, pts = [];
    for (var i = 0; i <= 48; i++) { var a = i / 48 * 2 * Math.PI; pts.push(f(ll.lng + Math.cos(a) * r / (111.32 * Math.cos(ll.lat * Math.PI / 180))) + ',' + f(ll.lat + Math.sin(a) * r / 110.57)); }
    return '/map/3d?box=' + [f(ll.lng - dx), f(ll.lat - dy), f(ll.lng + dx), f(ll.lat + dy)].join(',') + '&t=' + encodeURIComponent('Rank pin ' + ll.lat.toFixed(4) + ', ' + ll.lng.toFixed(4) + ' (' + r + ' km)') + '&ol=' + pts.join(';');
  }
  map.on('contextmenu', function (e) {
    var q = e.latlng.lat.toFixed(5) + ',' + e.latlng.lng.toFixed(5);
    L.popup({ maxWidth: 260 }).setLatLng(e.latlng).setContent('<div style="font-size:13px"><b>' + q + '</b><br><a href="' + url(e.latlng, 1) + '">Rank 1 km round this spot</a> · <a href="' + url(e.latlng, 0.5) + '">0.5 km</a></div>').openOn(map);
  });

  // ---- the rail button and drop-a-pin mode ----
  var rail = document.querySelector('nav.ob-rail'); if (!rail) return;
  var btn = document.createElement('button');
  btn.type = 'button'; btn.className = 'ob-rail-rank'; btn.title = 'Drop a pin on the map to rank that spot';
  btn.innerHTML = '<span class="ic" aria-hidden="true">⌖</span>Rank';
  var ask = rail.querySelector('[data-v="ask"]'), fold = rail.querySelector('.ob-rail-fold');
  rail.insertBefore(btn, ask ? ask.nextSibling : fold);

  var css = document.createElement('style');
  css.textContent =
    'nav.ob-rail .ob-rail-rank .ic { --ic:#ff8a65; --im:url("data:image/svg+xml,%3Csvg xmlns=\'http://www.w3.org/2000/svg\' viewBox=\'0 0 24 24\' fill=\'none\' stroke=\'%23000\' stroke-width=\'2\' stroke-linecap=\'round\' stroke-linejoin=\'round\'%3E%3Cpath d=\'M12 22s7-6.2 7-12a7 7 0 1 0-14 0c0 5.8 7 12 7 12z\'/%3E%3Ccircle cx=\'12\' cy=\'10\' r=\'2.5\'/%3E%3C/svg%3E"); }' +
    'nav.ob-rail.ob-rank-mode button[data-v].on:not([data-v="m:heat"]) { color:inherit; border-color:transparent; background:none; box-shadow:none; }' +
    'nav.ob-rail .ob-rail-rank.on { color:#f2b631; background:rgba(242,182,49,.12); box-shadow:inset 0 0 0 1px rgba(242,182,49,.6); }' +
    '.ob-rank-drop, .ob-rank-drop .leaflet-interactive { cursor:crosshair !important; }' +
    '.ob-rank-hint { position:absolute; top:10px; left:50%; transform:translateX(-50%); z-index:1000; background:rgba(22,35,47,.94); color:#fff; font:500 13px/1.3 "Segoe UI",system-ui,sans-serif; padding:7px 12px; border-radius:6px; box-shadow:0 2px 8px rgba(0,0,0,.35); pointer-events:none; white-space:nowrap; }' +
    '.ob-rank-card { font-size:13px; line-height:1.45; } .ob-rank-card .b { display:flex; gap:6px; flex-wrap:wrap; margin:8px 0 6px; }' +
    '.ob-rank-sum { margin:8px 0 10px; padding-top:8px; border-top:1px solid #e3e7eb; } .ob-rank-sum .wait { color:#5a6772; font-style:italic; margin:4px 0; }' +
    '.ob-rank-sum .g { display:flex; gap:10px; align-items:center; margin-bottom:8px; } .ob-rank-sum .L { flex:none; width:38px; height:38px; border-radius:8px; display:grid; place-items:center; font:700 22px/1 "Segoe UI",sans-serif; color:#fff; background:#6b7785; }' +
    '.ob-rank-sum .LA { background:#b42318; } .ob-rank-sum .LB { background:#d4762c; } .ob-rank-sum .LC { background:#c99a06; } .ob-rank-sum .LD { background:#4c9a2a; } .ob-rank-sum .LE { background:#1a7f37; }' +
    '.ob-rank-sum table { width:100%; border-collapse:collapse; font-size:12.5px; margin:4px 0 8px; } .ob-rank-sum th { text-align:left; font-weight:500; color:#5a6772; padding:3px 8px 3px 0; white-space:nowrap; vertical-align:top; } .ob-rank-sum td { padding:3px 0; }' +
    '.ob-rank-sum ul { margin:2px 0 8px 18px; padding:0; font-size:12.5px; } .ob-side .ob-rank-sum li { list-style:disc; display:list-item; border:0; background:none; padding:0; margin:0 0 3px; box-shadow:none; cursor:default; } .ob-rank-sum .p b { color:#1a7f37; } .ob-rank-sum .m b { color:#b42318; } .ob-rank-sum .src { display:block; color:#6b7785; }' +
    '.ob-rank-card .sz { border:0; cursor:pointer; background:#e6ebf0; color:#16232f; font:600 13px/1 "Segoe UI",sans-serif; padding:7px 12px; border-radius:5px; } .ob-rank-card .sz.on { background:#f2b631; }' +
    '.ob-rank-hint .k { display:block; margin-top:4px; font-weight:400; font-size:12px; color:#d5dde4; } .ob-rank-hint .k i { display:inline-block; width:15px; height:12px; margin:0 3px 0 6px; vertical-align:-1px; border-radius:2px; font-style:normal; }' +
    '.ob-rank-hint .m { display:block; margin-top:5px; pointer-events:auto; } .ob-rank-hint .m button { font:500 12px "Segoe UI",sans-serif; color:#d5dde4; background:rgba(255,255,255,.08); border:1px solid rgba(255,255,255,.25); border-radius:11px; padding:1px 8px; margin:0 3px 0 0; cursor:pointer; }' +
    '.ob-rank-hint .m button:hover { background:rgba(255,255,255,.18); } .ob-rank-hint .m button.on { background:#f2b631; border-color:#f2b631; color:#16232f; font-weight:600; }' +
    '.ob-rank-tip .mm { color:#f2b631; } .ob-rank-card .cpm { display:block; width:100%; margin:4px 0 6px; font:500 12.5px "Segoe UI",sans-serif; background:#fff; border:1px solid #b8c2cc; border-radius:5px; padding:5px; cursor:pointer; } .ob-rank-card .cpm.ok { border-color:#1a7f37; color:#1a7f37; }' +
    '.ob-rank-tip { position:absolute; z-index:1001; display:none; pointer-events:none; max-width:300px; background:rgba(22,35,47,.95); color:#fff; font:500 12.5px/1.35 "Segoe UI",system-ui,sans-serif; padding:7px 10px; border-radius:6px; box-shadow:0 2px 8px rgba(0,0,0,.35); }' +
    '.ob-rank-tip .L { float:left; width:26px; height:26px; margin:1px 8px 0 0; border-radius:5px; display:grid; place-items:center; font:700 16px/1 "Segoe UI",sans-serif; color:#fff; } .ob-rank-tip small { display:block; color:#cfd8df; font-weight:400; margin-top:2px; }' +
    '.ob-rank-card .cp { display:block; width:100%; border:1px solid #c9d2db; background:#fff; color:#16232f; font:600 13px/1 "Segoe UI",sans-serif; padding:7px 10px; border-radius:5px; margin:0 0 6px; cursor:pointer; } .ob-rank-card .cp:hover { background:#f2f5f8; } .ob-rank-card .cpbox { display:block; width:100%; box-sizing:border-box; font:12px/1.3 Consolas,monospace; padding:5px; margin:-2px 0 6px; border:1px solid #f2b631; border-radius:4px; } .ob-rank-card .cp.ok { background:#2ea043; border-color:#2ea043; color:#fff; }' +
    '.ob-rank-card .go3 { display:block; text-align:center; background:#fff; color:#16232f; border:1px solid #16232f; font-weight:600; text-decoration:none; padding:7px 10px; border-radius:5px; margin:0 0 6px; } .ob-rank-card .go3:hover { background:#f2f5f8; }' +
    '.ob-rank-hint .sw { display:flex; gap:4px; margin-top:6px; pointer-events:auto; } .ob-rank-hint .sw button { border:1px solid rgba(255,255,255,.3); background:none; color:#d5dde4; font:500 12px/1 "Segoe UI",system-ui,sans-serif; padding:5px 9px; border-radius:4px; cursor:pointer; }' +
    '.ob-rank-hint .sw button:hover { background:rgba(255,255,255,.18); } .ob-rank-hint .sw button.on { background:#f2b631; border-color:#f2b631; color:#16232f; font-weight:600; } .ob-rank-hint .sw .z { align-self:center; color:#f2b631; font-size:12px; margin-left:4px; }' +
    '.ob-rank-hint.geo .m { display:none; }' +
    '.ob-rank-card .go { display:block; text-align:center; background:#16232f; color:#fff; font-weight:600; text-decoration:none; padding:8px 10px; border-radius:5px; margin:2px 0 6px; } .ob-rank-card .go:hover { background:#24394c; }';
  document.head.appendChild(css);

  var box = map.getContainer(), on = false, hint = null, pin = null, ring = null, down = null;
  function setMode(v) {
    on = v; btn.classList.toggle('on', v); rail.classList.toggle('ob-rank-mode', v); btn.setAttribute('aria-pressed', v); box.classList.toggle('ob-rank-drop', v);
    if (v && !hint) {
      hint = L.DomUtil.create('div', 'ob-rank-hint', box);
      hint.innerHTML = 'Click the map to rank a spot · click again for another · Esc or Rank to stop<span class="k"></span>' +
        // which letter the squares show (2026-12-25, Graham: "1-5"): what's been found (graded records) or what the geology offers (Services/RankGeoGrid.cs)
        '<span class="sw" role="group" aria-label="What the squares show"><button type="button" data-g="found">What\'s been found</button><button type="button" data-g="geo">What the geology offers</button><span class="z"></span></span>' +
        '<span class="m" role="group" aria-label="Which metal the squares show">' + FAM.map(function (f) { return '<button type="button" data-m="' + f[0] + '" aria-pressed="' + (f[0] === gMetal) + '"' + (f[0] === gMetal ? ' class="on"' : '') + '>' + f[1] + '</button>'; }).join('') + '</span>';
      L.DomEvent.disableClickPropagation(hint); L.DomEvent.disableScrollPropagation(hint);
      hint.querySelector('.m').addEventListener('click', function (e) { var b = e.target.closest('button'); if (b) metal(b.getAttribute('data-m')); });
      hint.querySelector('.sw').addEventListener('click', function (e) { var b = e.target.closest('button'); if (b && b.getAttribute('data-g') !== gMode) { gMode = b.getAttribute('data-g'); grades(false); grades(true); } swSync(); });
      swSync();
    }
    if (!v && hint) { hint.remove(); hint = null; }
    if (!v) { tipHide(); share(null); }
    grades(v);
  }

  // ---- the Rank grades layer (2026-12-25, Graham: "heat map the whole of ontario if rank is selected", "match the heat map to the grade so they are the
  // same"): while Rank is on, every square of Ontario is painted in the letter the card would give a pin at its middle with the size picked: the best graded
  // record inside the ring, else within 1 km of it (RankProperty's rule; points from /api/geo/rankgrades, Services/RankGrades.cs). Zoomed out, where a square
  // is wider than that, it shows the best record anywhere in it. "Where to look" stays on under it (2026-12-25, Graham: "Both together"), so the squares are
  // see-through (40%, 55% when the heat map is off) and the Heat map rail button stays lit.
  // ---- geology mode: each ~1 km square in the geology letter of that very spot (RankGeoGrid.cs), in 1-degree squares of 100 x 100 cells, rows from the south,
  // '.' = no bedrock mapped. A pin's card takes the best spot in its ring, so it can read a letter higher. Zoom 8+ only (a 1-degree square takes 2-8 s the first time).
  var gMode = 'found', geoTiles = {}, geoDone = {}, geoLayer = null;
  function swSync() {
    if (!hint) return;
    hint.classList.toggle('geo', gMode === 'geo');
    hint.querySelectorAll('.sw button').forEach(function (b) { var o = b.getAttribute('data-g') === gMode; b.classList.toggle('on', o); b.setAttribute('aria-pressed', o); });
    hint.querySelector('.sw .z').textContent = gMode === 'geo' && map.getZoom() < 8 ? 'Zoom in to see it' : '';
    hint.querySelector('.k').innerHTML = (gMode === 'geo' ? 'Squares = the geology letter of that spot:' : 'Squares = the letter Rank gives there:') +
      'ABCDE'.split('').map(function (g) { return '<i style="background:' + GC[g] + '"></i>' + g; }).join('') + (gMode === 'geo' ? ' · on geology alone; a pin\'s ring takes its best spot' : ' · clear = nothing graded nearby');
  }
  map.on('zoomend', swSync);
  function geoTile(lo, la) {
    var k = lo + ',' + la;
    if (!geoTiles[k]) geoTiles[k] = fetch('/api/geo/rankgeo?lon=' + lo + '&lat=' + la, { credentials: 'same-origin' })
      .then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); }).then(function (d) { geoDone[k] = d.g || ''; return geoDone[k]; })
      .catch(function (st) { if (st === 404 || st === 403) { geoDone[k] = ''; return ''; } delete geoTiles[k]; return ''; });   // a server without the layer: ask once, show nothing
    return geoTiles[k];
  }
  function geoAt(lat, lng) {   // undefined = not loaded yet, null = nothing there, else the letter
    var lo = Math.floor(lng), la = Math.floor(lat), g = geoDone[lo + ',' + la]; if (g === undefined) return undefined; if (!g) return null;
    var c = g.charAt(Math.min(99, Math.floor((lat - la) * 100)) * 100 + Math.min(99, Math.floor((lng - lo) * 100))); return c && c !== '.' ? c : null;
  }
  function makeGeoLayer() {
    if (!map.getPane('obRankGrades')) { var pn = map.createPane('obRankGrades'); pn.style.zIndex = 390; pn.style.pointerEvents = 'none'; }
    var G = L.GridLayer.extend({
      createTile: function (c, done) {
        var t = document.createElement('canvas'), sz = this.getTileSize(); t.width = sz.x; t.height = sz.y;
        var nw = map.unproject(c.scaleBy(sz), c.z), se = map.unproject(c.add([1, 1]).scaleBy(sz), c.z), ask = [];
        for (var lo = Math.floor(nw.lng); lo <= Math.floor(se.lng - 1e-9); lo++) for (var la = Math.floor(se.lat); la <= Math.floor(nw.lat - 1e-9); la++) ask.push(geoTile(lo, la));
        Promise.all(ask).then(function () {
          var g = t.getContext('2d'), cell = 4, org = c.scaleBy(sz), dLng = (se.lng - nw.lng) / sz.x;
          g.globalAlpha = heatLayers().length ? 0.4 : 0.55;
          for (var py = 0; py < sz.y; py += cell) {
            var lat = map.unproject(org.add([0, py + cell / 2]), c.z).lat;
            for (var px = 0; px < sz.x; px += cell) { var l1 = geoAt(lat, nw.lng + (px + cell / 2) * dLng); if (!l1) continue; g.fillStyle = GC[l1] || '#6b7785'; g.fillRect(px, py, cell, cell); }
          }
          done(null, t);
        });
        return t;
      }
    });
    return new G({ pane: 'obRankGrades', minZoom: 8, maxNativeZoom: 18, keepBuffer: 1 });
  }
  var GC = { A: '#b42318', B: '#d4762c', C: '#c99a06', D: '#4c9a2a', E: '#1a7f37' };   // A red so it stands out, E green so it melts into the forest (Graham 2026-12-25)
  // ---- metal choice (2026-12-25, Graham: "Build both"): the squares and the label can show one metal group only (Grading's five families). The letter is
  // still the record's place on the whole table, so a gold square says what the card would say if the gold record were the best one there; the card itself
  // still takes every metal (RankProperty), and the label says so when they differ. Kept in localStorage and in the shared link (&metal=).
  var FAM = [['', 'All metals'], ['gold', 'Gold'], ['base', 'Base metals'], ['nickel', 'Nickel'], ['lithium', 'Lithium'], ['silver', 'Silver']];
  function famOk(m) { return FAM.some(function (f) { return f[0] === m; }) ? m : ''; }
  var qMetal = /[?&]metal=([a-z]+)/.exec(location.search), gMetal = famOk(qMetal ? qMetal[1] : (function () { try { return localStorage.getItem('ob-rank-metal') || ''; } catch (x) { return ''; } })());
  function metal(m) {
    gMetal = famOk(m); try { localStorage.setItem('ob-rank-metal', gMetal); } catch (x) { }
    if (hint) hint.querySelectorAll('.m button').forEach(function (b) { var o = b.getAttribute('data-m') === gMetal; b.classList.toggle('on', o); b.setAttribute('aria-pressed', o); });
    if (gLayer && map.hasLayer(gLayer)) gLayer.redraw();
    if (pin) share(pin.getLatLng());
  }
  var gPts = null, gOf = 0, gBuckets = null, gLayer = null, gLoading = false, tip = null, tipAt = null, tipRaf = 0;
  function km(la1, lo1, la2, lo2) { var dx = (lo2 - lo1) * 111.32 * Math.cos((la1 + la2) * Math.PI / 360), dy = (la2 - la1) * 110.57; return Math.sqrt(dx * dx + dy * dy); }
  function near(la, lo, reach) {   // graded records within reach km, from 0.1-degree buckets
    var out = [], bl = Math.ceil(reach / 11) , bo = Math.ceil(reach / (11.1 * Math.cos(la * Math.PI / 180))), y = Math.floor(la * 10), x = Math.floor(lo * 10);
    for (var i = -bl; i <= bl; i++) for (var j = -bo; j <= bo; j++) { var b = gBuckets[(y + i) + ',' + (x + j)]; if (b) for (var k = 0; k < b.length; k++) if (!gMetal || b[k][6] === gMetal) out.push(b[k]); }
    return out;
  }
  function makeLayer() {
    if (!map.getPane('obRankGrades')) { var pn = map.createPane('obRankGrades'); pn.style.zIndex = 390; pn.style.pointerEvents = 'none'; }
    var G = L.GridLayer.extend({
      createTile: function (c) {
        var t = document.createElement('canvas'), sz = this.getTileSize(); t.width = sz.x; t.height = sz.y;
        var g = t.getContext('2d'), nw = map.unproject(c.scaleBy(sz), c.z), se = map.unproject(c.add([1, 1]).scaleBy(sz), c.z);
        var kmPx = km(nw.lat, nw.lng, nw.lat, se.lng) / sz.x, cell = 4, half = cell * kmPx * 0.71;   // 4 px steps: 500 m squares put a pin near a square's edge on the wrong letter (seen in testing), so the colour follows the exact edge
        var rOn = Math.max(lastR, half), rNear = Math.max(lastR + 1, half), pool = near((nw.lat + se.lat) / 2, (nw.lng + se.lng) / 2, km(nw.lat, nw.lng, se.lat, se.lng) / 2 + rNear);
        if (!pool.length) return t;
        g.globalAlpha = heatLayers().length ? 0.4 : 0.55;
        // faster (2026-12-25, Graham picked "labels + faster painting"): one unproject per row (longitude is straight across a tile), only the records
        // within reach of that row's latitude, and squared distances with the row's cosine; same answer as km() to a few metres
        var org = c.scaleBy(sz), lng0 = nw.lng, dLng = (se.lng - nw.lng) / sz.x, rOn2 = rOn * rOn, rNear2 = rNear * rNear;
        for (var py = 0; py < sz.y; py += cell) {
          var lat = map.unproject(org.add([0, py + cell / 2]), c.z).lat, kx = 111.32 * Math.cos(lat * Math.PI / 180), band = [];
          for (var k = 0; k < pool.length; k++) if (Math.abs(pool[k][0] - lat) * 110.57 <= rNear) band.push(pool[k]);
          if (!band.length) continue;
          for (var px = 0; px < sz.x; px += cell) {
            var lng = lng0 + (px + cell / 2) * dLng, on = null, nr = null;
            for (var j = 0; j < band.length; j++) {
              var p = band[j], dy = (p[0] - lat) * 110.57, dx = (p[1] - lng) * kx, d2 = dx * dx + dy * dy; if (d2 > rNear2) continue;
              if (d2 <= rOn2) { if (!on || p[2] < on[2]) on = p; } else if (!nr || p[2] < nr[2]) nr = p;
            }
            var best = on || nr; if (!best) continue;
            g.fillStyle = GC[best[3]] || '#6b7785'; g.fillRect(px, py, cell, cell);
          }
        }
        return t;
      }
    });
    return new G({ pane: 'obRankGrades', minZoom: 4, maxNativeZoom: 18, keepBuffer: 1 });
  }
  // is "Where to look" on? (a layer group holding the heat picture): the squares are more see-through over it
  function heatLayers() {
    var pics = [], groups = [];
    map.eachLayer(function (l) { if (l instanceof L.ImageOverlay && /\/api\/geo\/prospect\//.test(l._url || '')) pics.push(l); });
    map.eachLayer(function (l) { if (l instanceof L.LayerGroup && pics.some(function (p) { return l.hasLayer(p); })) groups.push(l); });
    return groups.length ? groups : pics;
  }
  // ---- the pointer label (2026-12-25, Graham: "Start with labels"): while Rank is on, pointing at the map says what the card would say there, by the same rule
  // as the squares: the letter, its place, what the record is and how far, inside the ring or within 1 km of it. No names: the layer's data carries none.
  function bestAt(ll) {
    var rOn = lastR, rNear = lastR + 1, on = null, nr = null, dOn = 0, dNr = 0, pool = near(ll.lat, ll.lng, rNear);
    for (var k = 0; k < pool.length; k++) {
      var p = pool[k], d = km(ll.lat, ll.lng, p[0], p[1]); if (d > rNear) continue;
      if (d <= rOn) { if (!on || p[2] < on[2]) { on = p; dOn = d; } } else if (!nr || p[2] < nr[2]) { nr = p; dNr = d; }
    }
    return on ? { p: on, d: dOn, inside: true } : nr ? { p: nr, d: dNr, inside: false } : null;
  }
  function tipShow() {
    tipRaf = 0; if (!tipAt || !on || !gPts && gMode !== 'geo') return;
    if (!tip) tip = L.DomUtil.create('div', 'ob-rank-tip', box);
    var b = gMode === 'geo' ? null : bestAt(tipAt.ll), h, gl = gMode === 'geo' ? geoAt(tipAt.ll.lat, tipAt.ll.lng) : null;
    if (gMode === 'geo') {
      h = map.getZoom() < 8 ? '<b>Zoom in to see the geology letter</b>' : gl === undefined ? '<b>Working out the geology here…</b>' : !gl ? '<b>No bedrock mapped here</b><small>A lake, or outside the province\'s bedrock map</small>'
        : '<span class="L" style="background:' + (GC[gl] || '#6b7785') + '">' + esc(gl) + '</span><b>What the geology offers here: ' + esc(gl) + '</b><small>On geology alone: mines of the kind 1-10 km away, host rock, nearest fault, nearest rock contact. A pin\'s card takes the best spot in its ring.</small>';
    } else if (b) {
      var p = b.p, top = Math.max(0.1, Math.round(1000 * p[2] / (gOf || 1)) / 10);
      h = '<span class="L" style="background:' + (GC[p[3]] || '#6b7785') + '">' + esc(p[3]) + '</span><b>What\'s been found: ' + esc(p[3]) + '</b> · place ' + num(p[2]) + ' of ' + num(gOf) + ' (top ' + top + '%)' +
        '<small>' + esc(p[4] || 'Record') + (p[5] ? ', ' + esc(p[5]) : '') + ' · ' + (b.d < 0.05 ? 'right here' : (Math.round(b.d * 10) / 10) + ' km away') +
        ' · ' + (b.inside ? 'inside a ' + lastR + ' km ring' : 'within 1 km of a ' + lastR + ' km ring') + '</small>';
      if (gMetal) h += '<small class="mm">' + famName() + ' only. The card takes every metal, so it can show a better letter here.</small>';
    } else h = '<b>Nothing graded' + (gMetal ? ' for ' + famName().toLowerCase() : '') + ' within ' + (lastR + 1) + ' km</b><small>Click for the geology letter: what the ground could hold</small>';
    tip.innerHTML = h; tip.style.display = 'block';
    var w = box.clientWidth, x = tipAt.pt.x + 16, y = tipAt.pt.y + 18; if (x + tip.offsetWidth > w - 6) x = tipAt.pt.x - tip.offsetWidth - 12; if (y + tip.offsetHeight > box.clientHeight - 6) y = tipAt.pt.y - tip.offsetHeight - 12;
    tip.style.left = x + 'px'; tip.style.top = y + 'px';
  }
  function famName() { var f = FAM.filter(function (x) { return x[0] === gMetal; })[0]; return f ? f[1] : ''; }
  function tipHide() { tipAt = null; if (tip) tip.style.display = 'none'; }
  map.on('mousemove', function (e) { if (!on || !gPts && gMode !== 'geo') return; tipAt = { ll: e.latlng, pt: e.containerPoint }; if (!tipRaf) tipRaf = requestAnimationFrame(tipShow); });
  map.on('mouseout movestart zoomstart', tipHide);
  map.on('overlayadd overlayremove', function () { [gLayer, geoLayer].forEach(function (l) { if (l && map.hasLayer(l)) setTimeout(function () { l.redraw(); }, 0); }); });
  function grades(v) {
    if (!v) { if (gLayer && map.hasLayer(gLayer)) map.removeLayer(gLayer); if (geoLayer && map.hasLayer(geoLayer)) map.removeLayer(geoLayer); return; }
    if (gMode === 'geo') { if (!geoLayer) geoLayer = makeGeoLayer(); geoLayer.addTo(map); return; }
    if (gPts) { if (!gLayer) gLayer = makeLayer(); gLayer.addTo(map); return; }
    if (gLoading) return; gLoading = true;
    fetch('/api/geo/rankgrades', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); }).then(function (d) {
      gPts = d.pts || []; gOf = d.of || 0; gBuckets = {};
      gPts.forEach(function (p) { var k = Math.floor(p[0] * 10) + ',' + Math.floor(p[1] * 10); (gBuckets[k] = gBuckets[k] || []).push(p); });
      gLoading = false; if (on) { gLayer = makeLayer(); gLayer.addTo(map); }
    }).catch(function () { gLoading = false; });
  }
  btn.addEventListener('click', function () { setMode(!on); });
  document.addEventListener('keydown', function (e) { if (on && e.key === 'Escape') setMode(false); });

  function drop(ll) {
    if (pin) { pin.remove(); ring.remove(); pin = ring = null; }
    ring = L.circle(ll, { radius: lastR * 1000, color: '#f2b631', weight: 2, dashArray: '5 5', fill: true, fillOpacity: 0.06, interactive: false }).addTo(map);
    pin = L.circleMarker(ll, { radius: 7, color: '#fff', weight: 2, fillColor: '#e3262e', fillOpacity: 1, interactive: false }).addTo(map);
    var q = ll.lat.toFixed(5) + ', ' + ll.lng.toFixed(5), my = ++seq;
    // the three sizes switch the ring and the summary in place (2026-12-24, Graham: "0.5, 1, 2km"); the full report follows the size picked
    var pop = L.popup({ maxWidth: 280 }).setLatLng(ll).setContent(
      '<div class="ob-rank-card" id="ob-rank-card-' + my + '"><b>Rank this spot</b><br>' + q +
      '<div class="b" role="group" aria-label="Size round the pin">' + [0.5, 1, 2].map(function (r) { return '<button type="button" class="sz' + (r === lastR ? ' on' : '') + '" data-r="' + r + '" aria-pressed="' + (r === lastR) + '">' + r + ' km</button>'; }).join('') + '</div>' +
      '<div class="ob-rank-sum" id="ob-rank-sum-' + my + '"></div>' +
      '<a class="go" id="ob-rank-go-' + my + '" href="' + url(ll, lastR) + '" target="_blank" rel="noopener">Open the full report ›</a>' +
      '<a class="go3" id="ob-rank-3d-' + my + '" href="' + url3d(ll, lastR) + '" target="_blank" rel="noopener" title="New tab. New ground takes 1-3 minutes to load the first time">3D view of this ring ›</a>' +
      // Copy link (2026-12-25, Graham: "Add Copy link"): the full report's address at the size picked, to paste into an email
      '<button type="button" class="cp" id="ob-rank-cp-' + my + '">Copy link</button>' +
      // map link (2026-12-25, Graham: "Build both"): this map with Rank on, the pin, the size and the metal (the address bar holds it too)
      '<button type="button" class="cpm" id="ob-rank-cpm-' + my + '">Copy link to this map spot</button>' +
      '<small>Opens in a new tab, so this map stays as it is. Click the map again to rank another spot.</small></div>');
    // only this card's own pin goes with it: the next drop closes this card after its new pin is already down
    var myPin = pin, myRing = ring;
    pop.on('remove', function () { myPin.remove(); myRing.remove(); if (pin === myPin) { pin = ring = null; stop(); } });
    pop.openOn(map);
    size(ll, my, lastR);
    share(ll);
  }
  // ---- shareable map links (2026-12-25, Graham: "Build both"): /map?at=lat,lon&rank=1&r=0.5&metal=gold opens the map there with Rank on, the pin dropped
  // and its card open. at= is the map page's own "go to this spot" (it also stops the set's own fly-to); the address bar follows each pin.
  function mapLink(ll) { return location.origin + location.pathname + '?at=' + ll.lat.toFixed(5) + ',' + ll.lng.toFixed(5) + '&rank=1&r=' + lastR + (gMetal ? '&metal=' + gMetal : ''); }
  function share(ll) {
    if (!window.history || !history.replaceState) return;
    var q = location.search.replace(/[?&](at|rank|r|metal|unit)=[^&]*/g, '').replace(/^&/, '?');
    try { history.replaceState(history.state, '', ll ? mapLink(ll).replace(location.origin, '') : location.pathname + q); } catch (x) { }
  }
  document.addEventListener('click', function (e) {
    var c = e.target.closest && e.target.closest('.ob-rank-card .cpm'); if (!c || !pin) return;
    var link = mapLink(pin.getLatLng());
    function done(ok) {
      if (!ok) { var bx = document.getElementById(c.id + '-box') || c.insertAdjacentElement('afterend', Object.assign(document.createElement('input'), { id: c.id + '-box', readOnly: true, className: 'cpbox' })); bx.value = link; bx.focus(); bx.select(); return; }
      c.textContent = 'Copied ✓'; c.classList.add('ok'); clearTimeout(c._t); c._t = setTimeout(function () { c.textContent = 'Copy link to this map spot'; c.classList.remove('ok'); }, 2000);
    }
    function old() { var t = document.createElement('textarea'); t.value = link; t.style.position = 'fixed'; t.style.opacity = '0'; document.body.appendChild(t); t.select(); var ok = false; try { ok = document.execCommand('copy'); } catch (x) { } t.remove(); done(ok); }
    if (navigator.clipboard && window.isSecureContext) navigator.clipboard.writeText(link).then(function () { done(true); }, old); else old();
  });
  function size(ll, my, r) {
    if (gLayer && r !== lastR) { lastR = r; gLayer.redraw(); }   // the squares follow the size picked, so they keep matching the card
    lastR = r;   // the next pin keeps the size picked (2026-12-25, Graham: "When we select .5 and pick another property it goes to 1km")
    var card = document.getElementById('ob-rank-card-' + my); if (!card) return;
    card.querySelectorAll('.sz').forEach(function (b) { var on = +b.getAttribute('data-r') === r; b.classList.toggle('on', on); b.setAttribute('aria-pressed', on); });
    document.getElementById('ob-rank-go-' + my).href = url(ll, r);
    var g3 = document.getElementById('ob-rank-3d-' + my); if (g3) g3.href = url3d(ll, r);
    if (ring) ring.setRadius(r * 1000);
    var el = document.getElementById('ob-rank-sum-' + my); el.innerHTML = '<p class="wait">Reading the public record for ' + r + ' km round it… (a few seconds, up to half a minute for new ground)</p>'; el.setAttribute('data-r', r);
    quick(ll, my, r);
    if (pin) share(pin.getLatLng());
  }
  document.addEventListener('click', function (e) {
    var c = e.target.closest && e.target.closest('.ob-rank-card .cp'); if (!c) return;
    var go = document.getElementById(c.id.replace('-cp-', '-go-')); if (!go) return;
    var link = go.href;   // already absolute and follows the size picked
    function done(ok) {
      if (!ok) {   // the browser refused: show the link picked out, ready for Ctrl+C
        var box = document.getElementById(c.id + '-box') || c.insertAdjacentElement('afterend', Object.assign(document.createElement('input'), { id: c.id + '-box', readOnly: true, className: 'cpbox' }));
        box.value = link; box.focus(); box.select(); return;
      }
      c.textContent = 'Copied ✓'; c.classList.add('ok'); clearTimeout(c._t); c._t = setTimeout(function () { c.textContent = 'Copy link'; c.classList.remove('ok'); }, 2000);
    }
    function old() { var t = document.createElement('textarea'); t.value = link; t.style.position = 'fixed'; t.style.opacity = '0'; document.body.appendChild(t); t.select(); var ok = false; try { ok = document.execCommand('copy'); } catch (x) { } t.remove(); done(ok); }
    if (navigator.clipboard && window.isSecureContext) navigator.clipboard.writeText(link).then(function () { done(true); }, old); else old();
  });
  document.addEventListener('click', function (e) {
    var b = e.target.closest && e.target.closest('.ob-rank-card .sz'); if (!b) return;
    var card = b.closest('.ob-rank-card'), my = +card.id.replace('ob-rank-card-', ''); if (my !== seq || !pin) return;
    size(pin.getLatLng(), my, +b.getAttribute('data-r'));
  });

  // the quick summary under the links (2026-12-24, Graham: "Can the rank on the map have a quick summary pop up? or fill white space?"):
  // /api/rank?quick=1 = the report without the two slow MLAS questions (about 2-3 s), the same facts and wording as the full report's top
  // quick=2 = "lite" (2026-12-25, Graham: "Make it lighter"): also leaves out the read results and work-area outlines the card never shows; same card facts, 0.3-0.6 s
  var seq = 0, lastR = 1;
  function esc(t) { return String(t == null ? '' : t).replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); }
  function num(n) { return Number(n).toLocaleString('en-CA'); }
  // 2026-12-25 (Graham: "sometimes shows sometimes doesn't"): with Rank staying on, every click used to leave its summary running on the server,
  // and on a PC short of memory SQL Server queues them (RESOURCE_SEMAPHORE) until they time out at 30 s. Now a new pin or size cancels the
  // one before (the API stops on the browser's cancel), the card counts the seconds, and a failure says so with a Try again button.
  var busy = null, tick = null;
  function stop() { if (busy) { busy.abort(); busy = null; } if (tick) { clearInterval(tick); tick = null; } }
  function quick(ll, my, km, again) {
    function mine() { var el = document.getElementById('ob-rank-sum-' + my); return el && +el.getAttribute('data-r') === km ? el : null; }   // a later size click wins
    stop();
    var ac = window.AbortController ? new AbortController() : null, t0 = Date.now(); busy = ac;
    tick = setInterval(function () {
      var el = mine(), w = el && el.querySelector('.wait'); if (!w) return;
      var s = Math.round((Date.now() - t0) / 1000); if (s >= 8) w.textContent = 'Still reading the public record for ' + km + ' km round it… ' + s + ' s' + (again ? ' (second try)' : '') + '. The server is busy; it can take up to half a minute.';
    }, 1000);
    // a cold server (SQL Server waiting for memory) can fail the first ask or take 15-30 s; try once more before giving up
    fetch('/api/rank?q=' + ll.lat.toFixed(5) + ',' + ll.lng.toFixed(5) + '&r=' + km + '&quick=2', { credentials: 'same-origin', signal: ac ? ac.signal : undefined })
      .then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); })
      .then(function (d) { if (busy === ac) stop(); var el = mine(); if (el) el.innerHTML = summary(d); })
      .catch(function (err) {
        if (err && err.name === 'AbortError') return;   // a newer pin or size took over
        if (busy === ac) stop();
        var el = mine(); if (!el) return; if (!again) return quick(ll, my, km, true);
        el.innerHTML = '<p class="wait">The summary could not be made just now (the server is busy). The full report may still work.</p><button type="button" class="sz ob-rank-again">Try again</button>';
        el.querySelector('.ob-rank-again').onclick = function () { el.innerHTML = '<p class="wait">Reading the public record for ' + km + ' km round it…</p>'; quick(ll, my, km); };
      });
  }
  function summary(d) {
    var h = '', g = d.rating, rocks = (d.geology && d.geology.rocks) || [], dr = d.drilling || {}, on = dr.on || {}, near = dr.near || {};
    if (g) {
      var rec = g.record || {};
      h += '<div class="g"><span class="L L' + esc(g.grade) + '">' + esc(g.grade) + '</span><div><b>' + g.score + ' / 100</b> · place ' + num(g.rank) + ' of ' + num(g.of) + ' (top ' + g.top + '%)<br><small>' +
        (g.basis === 'near' ? 'From the best graded record within 1 km: ' : 'From the best graded record on the ground: ') +
        esc(rec.name || 'Named after a person') + ' (' + esc(rec.status || 'record') + (rec.primary ? ', ' + esc(rec.primary) : '') + (rec.km != null ? ', ' + rec.km + ' km' : '') + ')</small></div></div>';
    } else h += '<p class="wait">What\'s been found: nothing graded on or within 1 km of this spot' + (d.far ? ' (nearest: ' + esc(d.far.grade) + ', ' + d.far.km + ' km away)' : '') + '.</p>';
    if (d.geoGrade) h += '<div class="g"><span class="L L' + esc(d.geoGrade.grade) + '">' + esc(d.geoGrade.grade) + '</span><div><b>What the geology offers</b><br><small>Top ' + d.geoGrade.top + '% for ' + esc(d.geoGrade.family.toLowerCase()) + ' on geology alone (mines nearby, host rock, fault, rock contact)</small></div></div>';
    var t = [];
    if (rocks.length) t.push(['Main rock', esc(rocks[0].name) + ' <small>' + Math.round(rocks[0].pct) + '%</small>']);
    t.push(['Drill holes', (on.count || 0) + ' inside the ring · ' + (near.count || 0) + ' within 1 km of it' + (near.deepest ? ' <small>(deepest ' + num(near.deepest) + ' m)</small>' : '')]);
    if (d.records) t.push(['Mineral records', d.records.count + ' within 5 km']);
    if (d.work) t.push(['Assessment reports', d.work.files + (d.work.readCount ? ' <small>(' + d.work.readCount + ' read)</small>' : '')]);
    if (d.heat) t.push(['Heat map', 'best square top ' + Math.max(0.1, Math.round((100 - d.heat.best) * 10) / 10) + '% of its belt']);
    h += '<table>' + t.map(function (r) { return '<tr><th>' + r[0] + '</th><td>' + r[1] + '</td></tr>'; }).join('') + '</table>';
    function list(a, cls, head) { return a && a.length ? '<div class="' + cls + '"><b>' + head + '</b><ul>' + a.slice(0, 4).map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') + '</ul></div>' : ''; }
    h += list(d.plus, 'p', 'In its favour') + list(d.minus, 'm', 'Against');
    h += '<small class="src">Public records only, no claims check yet (the full report asks MLAS). First draft: not advice.</small>';
    return h;
  }
  // capture phase on the map box, so the click never reaches a claim, mine or property underneath; a drag (pan) is let through
  box.addEventListener('pointerdown', function (e) { down = on ? [e.clientX, e.clientY] : null; }, true);
  box.addEventListener('click', function (e) {
    if (!on || !down) return;
    if (Math.abs(e.clientX - down[0]) + Math.abs(e.clientY - down[1]) > 5) return;   // was a pan
    if (e.target.closest('.leaflet-control, .ob-busy, .ob-rank-hint')) return;         // zoom buttons and the metal choice still work
    e.stopPropagation(); e.preventDefault();
    drop(map.mouseEventToLatLng(e));   // Rank stays on: click as many spots as you like (2026-12-25, Graham); Esc or the button stops it
  }, true);
  // a shared link: ?at=lat,lon&rank=1[&r=0.5][&metal=gold]. The map page goes to the spot (setView twice, 0 and 1.5 s); the pin drops after that, then the ring is fitted
  (function () {
    var m = /[?&]at=(-?[\d.]+),(-?[\d.]+)/.exec(location.search); if (!m || !/[?&]rank=1/.test(location.search)) return;
    var ll = L.latLng(+m[1], +m[2]); if (!(ll.lat > 41 && ll.lat < 57.5 && ll.lng > -96 && ll.lng < -73)) return;
    var r = /[?&]r=([\d.]+)/.exec(location.search); r = r ? +r[1] : 1; lastR = [0.5, 1, 2].indexOf(r) >= 0 ? r : 1;
    setTimeout(function () {
      if (!on) setMode(true);
      drop(ll);
      var mine = pin, fit = function () { if (pin === mine) map.fitBounds(ll.toBounds(lastR * 2000 * 1.6)); };
      fit(); setTimeout(fit, 2500);   // again once a slow first load has finished its own moves (seen once: the map ended on all Ontario)
    }, 1800);
  })();
})();
