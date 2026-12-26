// "Rank this spot" on /map (Rank my property, Pages/Map/Rank.cshtml): a right-click (or long press) on the map offers a report for 1 km round that spot.
// Loaded from _Layout for signed-in partners who may use Rank (window.obRankOK); does nothing on pages without window.obMap.
// 2026-12-24 (Graham: "Add a drop a rank on map"): a "Rank" button in the map rail; press it, click the map, and a pin drops there with
// the report links (0.5 / 1 / 2 km) in the side panel. Rank stays on after a drop, so each click ranks a new spot (2026-12-25, Graham: "click as many as they want and stay on rank"). A drag still pans; Esc or the button again stops it. The pin's click never reaches the claims or mines under it.
(function () {
  var map = window.obMap;
  if (!map || !window.L) return;
  function url(ll, r) { return '/map/rank?lat=' + ll.lat.toFixed(5) + '&lon=' + ll.lng.toFixed(5) + '&r=' + r; }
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
    '.ob-rank-tip { position:absolute; z-index:1001; display:none; pointer-events:none; max-width:300px; background:rgba(22,35,47,.95); color:#fff; font:500 12.5px/1.35 "Segoe UI",system-ui,sans-serif; padding:7px 10px; border-radius:6px; box-shadow:0 2px 8px rgba(0,0,0,.35); }' +
    '.ob-rank-tip .L { float:left; width:26px; height:26px; margin:1px 8px 0 0; border-radius:5px; display:grid; place-items:center; font:700 16px/1 "Segoe UI",sans-serif; color:#fff; } .ob-rank-tip small { display:block; color:#cfd8df; font-weight:400; margin-top:2px; }' +
    '.ob-rank-card .go { display:block; text-align:center; background:#16232f; color:#fff; font-weight:600; text-decoration:none; padding:8px 10px; border-radius:5px; margin:2px 0 6px; } .ob-rank-card .go:hover { background:#24394c; }';
  document.head.appendChild(css);

  var box = map.getContainer(), on = false, hint = null, pin = null, ring = null, down = null;
  function setMode(v) {
    on = v; btn.classList.toggle('on', v); rail.classList.toggle('ob-rank-mode', v); btn.setAttribute('aria-pressed', v); box.classList.toggle('ob-rank-drop', v);
    if (v && !hint) {
      hint = L.DomUtil.create('div', 'ob-rank-hint', box);
      hint.innerHTML = 'Click the map to rank a spot · click again for another · Esc or Rank to stop<span class="k">Squares = the letter Rank gives there:' +
        'ABCDE'.split('').map(function (g) { return '<i style="background:' + GC[g] + '"></i>' + g; }).join('') + ' · clear = nothing graded nearby</span>';
    }
    if (!v && hint) { hint.remove(); hint = null; }
    if (!v) tipHide();
    grades(v);
  }

  // ---- the Rank grades layer (2026-12-25, Graham: "heat map the whole of ontario if rank is selected", "match the heat map to the grade so they are the
  // same"): while Rank is on, every square of Ontario is painted in the letter the card would give a pin at its middle with the size picked: the best graded
  // record inside the ring, else within 1 km of it (RankProperty's rule; points from /api/geo/rankgrades, Services/RankGrades.cs). Zoomed out, where a square
  // is wider than that, it shows the best record anywhere in it. "Where to look" stays on under it (2026-12-25, Graham: "Both together"), so the squares are
  // see-through (40%, 55% when the heat map is off) and the Heat map rail button stays lit.
  var GC = { A: '#b42318', B: '#d4762c', C: '#c99a06', D: '#4c9a2a', E: '#1a7f37' };   // A red so it stands out, E green so it melts into the forest (Graham 2026-12-25)
  var gPts = null, gOf = 0, gBuckets = null, gLayer = null, gLoading = false, tip = null, tipAt = null, tipRaf = 0;
  function km(la1, lo1, la2, lo2) { var dx = (lo2 - lo1) * 111.32 * Math.cos((la1 + la2) * Math.PI / 360), dy = (la2 - la1) * 110.57; return Math.sqrt(dx * dx + dy * dy); }
  function near(la, lo, reach) {   // graded records within reach km, from 0.1-degree buckets
    var out = [], bl = Math.ceil(reach / 11) , bo = Math.ceil(reach / (11.1 * Math.cos(la * Math.PI / 180))), y = Math.floor(la * 10), x = Math.floor(lo * 10);
    for (var i = -bl; i <= bl; i++) for (var j = -bo; j <= bo; j++) { var b = gBuckets[(y + i) + ',' + (x + j)]; if (b) for (var k = 0; k < b.length; k++) out.push(b[k]); }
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
    tipRaf = 0; if (!tipAt || !on || !gPts) return;
    if (!tip) tip = L.DomUtil.create('div', 'ob-rank-tip', box);
    var b = bestAt(tipAt.ll), h;
    if (b) {
      var p = b.p, top = Math.max(0.1, Math.round(1000 * p[2] / (gOf || 1)) / 10);
      h = '<span class="L" style="background:' + (GC[p[3]] || '#6b7785') + '">' + esc(p[3]) + '</span><b>What\'s been found: ' + esc(p[3]) + '</b> · place ' + num(p[2]) + ' of ' + num(gOf) + ' (top ' + top + '%)' +
        '<small>' + esc(p[4] || 'Record') + (p[5] ? ', ' + esc(p[5]) : '') + ' · ' + (b.d < 0.05 ? 'right here' : (Math.round(b.d * 10) / 10) + ' km away') +
        ' · ' + (b.inside ? 'inside a ' + lastR + ' km ring' : 'within 1 km of a ' + lastR + ' km ring') + '</small>';
    } else h = '<b>Nothing graded within ' + (lastR + 1) + ' km</b><small>Click for the geology letter: what the ground could hold</small>';
    tip.innerHTML = h; tip.style.display = 'block';
    var w = box.clientWidth, x = tipAt.pt.x + 16, y = tipAt.pt.y + 18; if (x + tip.offsetWidth > w - 6) x = tipAt.pt.x - tip.offsetWidth - 12; if (y + tip.offsetHeight > box.clientHeight - 6) y = tipAt.pt.y - tip.offsetHeight - 12;
    tip.style.left = x + 'px'; tip.style.top = y + 'px';
  }
  function tipHide() { tipAt = null; if (tip) tip.style.display = 'none'; }
  map.on('mousemove', function (e) { if (!on || !gPts) return; tipAt = { ll: e.latlng, pt: e.containerPoint }; if (!tipRaf) tipRaf = requestAnimationFrame(tipShow); });
  map.on('mouseout movestart zoomstart', tipHide);
  map.on('overlayadd overlayremove', function () { if (gLayer && map.hasLayer(gLayer)) setTimeout(function () { gLayer.redraw(); }, 0); });
  function grades(v) {
    if (!v) { if (gLayer && map.hasLayer(gLayer)) map.removeLayer(gLayer); return; }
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
      '<small>Opens in a new tab, so this map stays as it is. Click the map again to rank another spot.</small></div>');
    // only this card's own pin goes with it: the next drop closes this card after its new pin is already down
    var myPin = pin, myRing = ring;
    pop.on('remove', function () { myPin.remove(); myRing.remove(); if (pin === myPin) { pin = ring = null; stop(); } });
    pop.openOn(map);
    size(ll, my, lastR);
  }
  function size(ll, my, r) {
    if (gLayer && r !== lastR) { lastR = r; gLayer.redraw(); }   // the squares follow the size picked, so they keep matching the card
    lastR = r;   // the next pin keeps the size picked (2026-12-25, Graham: "When we select .5 and pick another property it goes to 1km")
    var card = document.getElementById('ob-rank-card-' + my); if (!card) return;
    card.querySelectorAll('.sz').forEach(function (b) { var on = +b.getAttribute('data-r') === r; b.classList.toggle('on', on); b.setAttribute('aria-pressed', on); });
    document.getElementById('ob-rank-go-' + my).href = url(ll, r);
    if (ring) ring.setRadius(r * 1000);
    var el = document.getElementById('ob-rank-sum-' + my); el.innerHTML = '<p class="wait">Reading the public record for ' + r + ' km round it… (a few seconds, up to half a minute for new ground)</p>'; el.setAttribute('data-r', r);
    quick(ll, my, r);
  }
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
    if (e.target.closest('.leaflet-control, .ob-busy')) return;                        // zoom buttons etc. still work
    e.stopPropagation(); e.preventDefault();
    drop(map.mouseEventToLatLng(e));   // Rank stays on: click as many spots as you like (2026-12-25, Graham); Esc or the button stops it
  }, true);
})();
