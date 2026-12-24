// "Rank this spot" on /map (Rank my property, Pages/Map/Rank.cshtml): a right-click (or long press) on the map offers a report for 1 km round that spot.
// Loaded from _Layout for signed-in partners who may use Rank (window.obRankOK); does nothing on pages without window.obMap.
// 2026-12-24 (Graham: "Add a drop a rank on map"): a "Rank" button in the map rail; press it, click the map, and a pin drops there with
// the report links (0.5 / 1 / 2 km) in the side panel. A drag still pans; Esc or the button again cancels. The pin's click never reaches the claims or mines under it.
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
    'nav.ob-rail .ob-rail-rank.on { color:#f2b631; background:rgba(242,182,49,.12); box-shadow:inset 0 0 0 1px rgba(242,182,49,.6); }' +
    '.ob-rank-drop, .ob-rank-drop .leaflet-interactive { cursor:crosshair !important; }' +
    '.ob-rank-hint { position:absolute; top:10px; left:50%; transform:translateX(-50%); z-index:1000; background:rgba(22,35,47,.94); color:#fff; font:500 13px/1.3 "Segoe UI",system-ui,sans-serif; padding:7px 12px; border-radius:6px; box-shadow:0 2px 8px rgba(0,0,0,.35); pointer-events:none; white-space:nowrap; }' +
    '.ob-rank-card { font-size:13px; line-height:1.45; } .ob-rank-card .b { display:flex; gap:6px; flex-wrap:wrap; margin:8px 0 6px; }' +
    '.ob-rank-sum { margin:8px 0 10px; padding-top:8px; border-top:1px solid #e3e7eb; } .ob-rank-sum .wait { color:#5a6772; font-style:italic; margin:4px 0; }' +
    '.ob-rank-sum .g { display:flex; gap:10px; align-items:center; margin-bottom:8px; } .ob-rank-sum .L { flex:none; width:38px; height:38px; border-radius:8px; display:grid; place-items:center; font:700 22px/1 "Segoe UI",sans-serif; color:#fff; background:#6b7785; }' +
    '.ob-rank-sum .LA { background:#1a7f37; } .ob-rank-sum .LB { background:#4c9a2a; } .ob-rank-sum .LC { background:#c99a06; } .ob-rank-sum .LD { background:#d4762c; } .ob-rank-sum .LE { background:#b42318; }' +
    '.ob-rank-sum table { width:100%; border-collapse:collapse; font-size:12.5px; margin:4px 0 8px; } .ob-rank-sum th { text-align:left; font-weight:500; color:#5a6772; padding:3px 8px 3px 0; white-space:nowrap; vertical-align:top; } .ob-rank-sum td { padding:3px 0; }' +
    '.ob-rank-sum ul { margin:2px 0 8px 18px; padding:0; font-size:12.5px; } .ob-side .ob-rank-sum li { list-style:disc; display:list-item; border:0; background:none; padding:0; margin:0 0 3px; box-shadow:none; cursor:default; } .ob-rank-sum .p b { color:#1a7f37; } .ob-rank-sum .m b { color:#b42318; } .ob-rank-sum .src { display:block; color:#6b7785; }' +
    '.ob-rank-card .sz { border:0; cursor:pointer; background:#e6ebf0; color:#16232f; font:600 13px/1 "Segoe UI",sans-serif; padding:7px 12px; border-radius:5px; } .ob-rank-card .sz.on { background:#f2b631; }' +
    '.ob-rank-card .go { display:block; text-align:center; background:#16232f; color:#fff; font-weight:600; text-decoration:none; padding:8px 10px; border-radius:5px; margin:2px 0 6px; } .ob-rank-card .go:hover { background:#24394c; }';
  document.head.appendChild(css);

  var box = map.getContainer(), on = false, hint = null, pin = null, ring = null, down = null;
  function setMode(v) {
    on = v; btn.classList.toggle('on', v); btn.setAttribute('aria-pressed', v); box.classList.toggle('ob-rank-drop', v);
    if (v && !hint) { hint = L.DomUtil.create('div', 'ob-rank-hint', box); hint.textContent = 'Click the map to rank that spot · Esc to cancel'; }
    if (!v && hint) { hint.remove(); hint = null; }
  }
  btn.addEventListener('click', function () { setMode(!on); });
  document.addEventListener('keydown', function (e) { if (on && e.key === 'Escape') setMode(false); });

  function drop(ll) {
    if (pin) { pin.remove(); ring.remove(); }
    ring = L.circle(ll, { radius: 1000, color: '#f2b631', weight: 2, dashArray: '5 5', fill: true, fillOpacity: 0.06, interactive: false }).addTo(map);
    pin = L.circleMarker(ll, { radius: 7, color: '#fff', weight: 2, fillColor: '#e3262e', fillOpacity: 1, interactive: false }).addTo(map);
    var q = ll.lat.toFixed(5) + ', ' + ll.lng.toFixed(5), my = ++seq;
    // the three sizes switch the ring and the summary in place (2026-12-24, Graham: "0.5, 1, 2km"); the full report follows the size picked
    var pop = L.popup({ maxWidth: 280 }).setLatLng(ll).setContent(
      '<div class="ob-rank-card" id="ob-rank-card-' + my + '"><b>Rank this spot</b><br>' + q +
      '<div class="b" role="group" aria-label="Size round the pin">' + [0.5, 1, 2].map(function (r) { return '<button type="button" class="sz' + (r === 1 ? ' on' : '') + '" data-r="' + r + '" aria-pressed="' + (r === 1) + '">' + r + ' km</button>'; }).join('') + '</div>' +
      '<div class="ob-rank-sum" id="ob-rank-sum-' + my + '"></div>' +
      '<a class="go" id="ob-rank-go-' + my + '" href="' + url(ll, 1) + '" target="_blank" rel="noopener">Open the full report ›</a>' +
      '<small>Opens in a new tab, so this map stays as it is. Press Rank again to drop another pin.</small></div>');
    pop.on('remove', function () { if (pin) { pin.remove(); ring.remove(); pin = ring = null; } });
    pop.openOn(map);
    size(ll, my, 1);
  }
  function size(ll, my, r) {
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
  var seq = 0;
  function esc(t) { return String(t == null ? '' : t).replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); }
  function num(n) { return Number(n).toLocaleString('en-CA'); }
  function quick(ll, my, km, again) {
    function mine() { var el = document.getElementById('ob-rank-sum-' + my); return el && +el.getAttribute('data-r') === km ? el : null; }   // a later size click wins
    // a cold server (SQL Server waiting for memory) can fail the first ask or take 15-30 s; try once more before giving up
    fetch('/api/rank?q=' + ll.lat.toFixed(5) + ',' + ll.lng.toFixed(5) + '&r=' + km + '&quick=1', { credentials: 'same-origin' })
      .then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); })
      .then(function (d) { var el = mine(); if (el) el.innerHTML = summary(d); })
      .catch(function () { var el = mine(); if (!el) return; if (!again) return quick(ll, my, km, true); el.innerHTML = '<p class="wait">The summary could not be made just now; the full report may still work.</p>'; });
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
    setMode(false); drop(map.mouseEventToLatLng(e));
  }, true);
})();
