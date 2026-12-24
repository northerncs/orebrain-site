// Rank my property (Pages/Map/Rank.cshtml): asks /api/rank (Services/RankProperty.cs) and draws the report. Every line says where it came from;
// report pages open in the PDF pop-up (data-report / data-page, kg-pdfview.js). The address bar holds ?q=&r= so a report can be shared as a link.
(function () {
  var form = document.getElementById('rk-form'), qIn = document.getElementById('rk-q'), rIn = document.getElementById('rk-r'), out = document.getElementById('rk-out');
  var map = null;
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function n(x) { return x == null ? '' : Number(x).toLocaleString('en-CA'); }
  function pl(k, one, many) { return k + ' ' + (k === 1 ? one : (many || one + 's')); }
  function day(d) { return d ? String(d).slice(0, 10) : ''; }
  function link(url, text) { return url ? '<a href="' + esc(url) + '" target="_blank" rel="noopener">' + esc(text) + '</a>' : esc(text); }
  function afri(id, text) { return window.OBFacts ? window.OBFacts.cite(id, 1, text || id) : esc(text || id); }
  var STATUS = { 'Past Producing Mine With Reserves': 'Past mine (reserves)', 'Past Producing Mine Without Reserves': 'Past mine', 'Past Producing Mine': 'Past mine',
    'Developed Prospect With Reserves': 'Developed prospect (reserves)', 'Developed Prospect Without Reserves': 'Developed prospect' };

  function go(push) {
    var q = qIn.value.trim(); if (!q) return;
    if (push) history.replaceState(null, '', '/map/rank?q=' + encodeURIComponent(q) + '&r=' + rIn.value);
    out.innerHTML = '<p class="rk-wait">Asking the province\'s claims service and reading our tables… (up to a minute: MLAS is slow)</p>';
    fetch('/api/rank?q=' + encodeURIComponent(q) + '&r=' + rIn.value, { credentials: 'same-origin' })
      .then(function (r) { return r.json().catch(function () { return { error: 'Something went wrong (' + r.status + ').' }; }); })
      .then(function (d) { if (d.error) { out.innerHTML = '<p class="rk-err">' + esc(d.error) + '</p>'; return; } draw(d); })
      .catch(function () { out.innerHTML = '<p class="rk-err">That didn\'t load. Check the connection and try again.</p>'; });
  }
  // the public demo (/demo, Services/Demo.cs) has no box: #rk-out data-src names a ready-made report to draw
  // a free report (/r/{token}, Services/FreeReport.cs) answers 202 while it is still being made: wait and ask again
  function ready(tries) {
    fetch(out.dataset.src).then(function (r) {
      if (r.status === 202 && tries < 60) { out.innerHTML = '<p class="rk-wait">Your report is being made: reading the province\'s claims service and our tables. This page fills in by itself (up to a minute or two)…</p>'; setTimeout(function () { ready(tries + 1); }, 4000); return null; }
      return r.json();
    }).then(function (d) { if (!d) return; if (d.error) { out.innerHTML = '<p class="rk-err">' + esc(d.error) + '</p>'; return; } draw(d); })
      .catch(function () { out.innerHTML = '<p class="rk-err">The report did not load. Try again.</p>'; });
  }
  if (!form && out && out.dataset.src) ready(0);
  if (form) form.addEventListener('submit', function (e) { e.preventDefault(); go(true); });
  var u = new URLSearchParams(location.search);
  if (form && u.get('q')) { qIn.value = u.get('q'); if (u.get('r')) rIn.value = u.get('r'); go(false); }

  // ---------- drop-a-pin map (#rk-pick): a click or drag writes "lat, lon" into the box; a typed lat/long moves the pin; the circle = the "Around a point" km ----------
  (function () {
    if (!window.L || !form) return;
    form.insertAdjacentHTML('beforeend', '<p class="rk-pick-hint muted">Or click the map to drop a pin (drag it to move it). The circle is the "Around a point" distance.</p><div id="rk-pick" aria-label="Map: click to drop a pin"></div>');
    var el = document.getElementById('rk-pick');
    // fill the window below the map's top edge (Graham 2026-12-23: "map fill spot"); never under 340 px
    var pick = null;
    function fit() {
      var top = el.getBoundingClientRect().top + window.scrollY, h = Math.max(340, Math.floor(window.innerHeight - top - 24));
      if (el.style.height !== h + 'px') { el.style.height = h + 'px'; if (pick) pick.invalidateSize(); }
    }
    fit();
    pick = L.map(el, { scrollWheelZoom: true }).setView([48.6, -82.5], 6);
    window.addEventListener('resize', fit);
    var street = L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 18, attribution: '© OpenStreetMap contributors' }).addTo(pick);
    var sat = L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', { maxZoom: 18, attribution: 'Imagery © Esri' });
    // claim blocks from the holder map (Services/Holders.cs, same data and colours as /map's Claims row); hover = holder, click still drops the pin
    var book = null, seq = 0, timer = 0;
    var claims = L.geoJSON(null, {
      style: function (f) { var h = book && book[f.properties.h], c = h ? h.colour : '#888'; return { color: c, weight: 1.4, opacity: .95, fillColor: c, fillOpacity: h && h.type === 'private' ? .2 : .3 }; },
      onEachFeature: function (f, l) {
        l.bindTooltip(function () { var h = book && book[f.properties.h]; return esc(h ? (h.type === 'private' ? 'Private holder' : h.name) : 'Holder not known') + ' · ' + n(Math.round(f.properties.ha)) + ' ha here'; }, { sticky: true });
        l.on('click', function (e) { L.DomEvent.stopPropagation(e); put(e.latlng.lat, e.latlng.lng); });
      }
    }).addTo(pick);
    // roads and place names over the claims and the satellite (Graham 2026-12-23: "put roads"); same Esri reference tiles as /map's "Roads and places"
    pick.createPane('roads'); pick.getPane('roads').style.zIndex = 630; pick.getPane('roads').style.pointerEvents = 'none';
    var roads = L.layerGroup([
      L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/Reference/World_Transportation/MapServer/tile/{z}/{y}/{x}', { pane: 'roads', maxZoom: 19, maxNativeZoom: 17, opacity: .9 }),
      L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/Reference/World_Boundaries_and_Places/MapServer/tile/{z}/{y}/{x}', { pane: 'roads', maxZoom: 19, maxNativeZoom: 17, attribution: 'Roads and places &copy; Esri and its sources' }) ]).addTo(pick);
    L.control.layers({ 'Map': street, 'Satellite': sat }, { 'Roads and places': roads, 'Claims (who holds what)': claims }, { position: 'topright' }).addTo(pick);
    var zoomNote = L.control({ position: 'bottomleft' });
    zoomNote.onAdd = function () { var d = L.DomUtil.create('div', 'rk-pick-note'); d.textContent = 'Zoom in to see the claims'; return d; };
    function refresh() {
      clearTimeout(timer);
      var far = pick.getZoom() < 10, on = pick.hasLayer(claims);
      if (far && on) zoomNote.addTo(pick); else zoomNote.remove();
      if (far || !on || !book) { claims.clearLayers(); return; }
      timer = setTimeout(function () {
        var b = pick.getBounds().pad(0.15), my = ++seq;
        fetch('/api/geo/holders?bbox=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(3); }).join(',') + '&z=' + Math.round(pick.getZoom()) + '&v=' + encodeURIComponent(book.built), { credentials: 'same-origin' })
          .then(function (r) { return r.status === 200 ? r.json() : null; })
          .then(function (d) { if (my !== seq || !d) return; claims.clearLayers(); claims.addData(d); if (ring) ring.bringToFront(); })
          .catch(function () { });
      }, 250);
    }
    fetch('/api/geo/holders/list', { credentials: 'same-origin' }).then(function (r) { return r.status === 200 ? r.json() : null; }).then(function (d) {
      if (!d) return; book = {}; book.built = d.built; d.holders.forEach(function (h) { book[h.i] = h; }); refresh();
    }).catch(function () { });
    pick.on('moveend overlayadd overlayremove', refresh);
    var pin = null, ring = null;
    function km() { return (parseFloat(rIn.value) || 1) * 1000; }
    function put(lat, lon, fromBox) {
      var ll = L.latLng(lat, lon);
      if (!pin) {
        pin = L.marker(ll, { draggable: true }).addTo(pick);
        pin.on('drag', function () { ring.setLatLng(pin.getLatLng()); });
        pin.on('dragend', function () { var p = pin.getLatLng(); put(p.lat, p.lng); });
        ring = L.circle(ll, { radius: km(), color: '#0b3d91', weight: 3, dashArray: '7 5', fillOpacity: .06, interactive: false }).addTo(pick);
      } else { pin.setLatLng(ll); ring.setLatLng(ll); }
      if (!fromBox) qIn.value = lat.toFixed(5) + ', ' + lon.toFixed(5);
    }
    function fromBox(fit) {
      var m = qIn.value.trim().match(/^(-?\d+(?:\.\d+)?)\s*[,\s]\s*(-?\d+(?:\.\d+)?)$/); if (!m) return;
      var lat = +m[1], lon = +m[2]; if (Math.abs(lat) > 90 || Math.abs(lon) > 180 || lat < 40) return; // claim numbers are not points
      put(lat, lon, true); if (fit) pick.fitBounds(ring.getBounds().pad(1.5));
    }
    pick.on('click', function (e) { put(e.latlng.lat, e.latlng.lng); if (pick.getZoom() < 12) pick.setView(e.latlng, 13); });
    rIn.addEventListener('change', function () { if (ring) ring.setRadius(km()); });
    qIn.addEventListener('change', function () { fromBox(true); });
    fromBox(true);
  })();

  function holdersOf(pieces) {
    var by = {};
    pieces.forEach(function (p) {
      (p.holders.length ? p.holders : [{ name: 'Holder not given' }]).forEach(function (h) {
        var k = h.name; by[k] = by[k] || { name: k, pieces: 0, kinds: {}, due: null };
        by[k].pieces++; by[k].kinds[p.kind] = (by[k].kinds[p.kind] || 0) + 1;
        if (p.due && (!by[k].due || p.due < by[k].due)) by[k].due = p.due;
      });
    });
    return Object.keys(by).map(function (k) { return by[k]; }).sort(function (a, b) { return b.pieces - a.pieces; });
  }

  function draw(d) {
    var h = '<article class="rk-rep">';
    h += '<div class="rk-tools"><button class="btn" type="button" onclick="window.print()">Print / save as PDF</button><button class="btn" type="button" id="rk-copy">Copy link</button></div>';
    h += '<h2>' + esc(d.township ? d.township + (/township/i.test(d.township) ? '' : ' township') : 'Property report') + '</h2>';
    h += '<p class="rk-sub">' + esc(d.asked) + ' · ' + n(d.ha) + ' ha · centre ' + d.lat + ', ' + d.lon + (d.district ? ' · ' + esc(d.district) + ' district' : '') +
      ' · made ' + day(d.made) + ' <span class="rk-draft">FIRST DRAFT</span></p>';
    if (d.missing && d.missing.length) h += '<p class="rk-warn">Not found in MLAS today, so left out: ' + esc(d.missing.join(', ')) + '.</p>';

    // ---------- headline ----------
    var r = d.rating;
    h += '<div class="rk-head"><div class="rk-grade rk-g' + (r ? r.grade : 'N') + '"><b>' + (r ? r.grade : '–') + '</b><span>' + (r ? 'Top ' + r.top + '% of Ontario' : (d.geology.read && d.geology.read[0] ? 'Not graded · geology beats ' + Math.round(d.geology.read[0].pct) + '%' : 'Not rated')) + '</span></div><div class="rk-sum">';
    if (r) {
      h += '<p><b>' + (r.basis === 'on' ? 'Best record on this ground: ' : 'No graded record on the ground. Best within 1 km: ') + esc(r.record.name || 'a record named after a person') + '</b> (' + esc(STATUS[r.record.status] || r.record.status) +
        (r.record.primary ? ', ' + esc(r.record.primary) : '') + (r.basis === 'near' ? ', ' + r.record.km + ' km away' : '') + ').</p>';
      h += '<p>Grade <b>' + r.grade + '</b>, score ' + r.score + ' of 100 (potential ' + r.potential + ', practical ' + r.practical + '). Place <b>' + n(r.rank) + ' of ' + n(r.of) + '</b> graded mineral records in Ontario.</p>';
      h += '<p class="rk-note">The grade is our first-draft grading table, built ' + day(r.built) + ' from public records. It has not been reviewed by a geologist. ' +
        (r.basis === 'near' ? 'Because the record is next door, not on the ground, read it as a guide to the neighbourhood only.' : '') + '</p>';
    } else {
      var gr = d.geology.read && d.geology.read[0];
      h += '<p><b>No graded mineral record on this ground or within 1 km</b>, so it gets no grade. ' + (gr ? 'On geology alone it looks best for <b>' + esc(gr.name.toLowerCase()) + '</b>: as good as or better than <b>' + gr.pct + '%</b> of Ontario\'s ' + n(gr.of) +
        ' graded ' + esc(gr.name.toLowerCase()) + ' records on the same four lines (mines nearby, host rock, fault, rock contact).' : 'The facts below still show what is on file.') + '</p>' +
        '<p class="rk-note">A geology-only reading is weaker than a grade: nothing has been found here on the public record, and most ground with good geology holds no deposit.</p>';
    }
    h += '</div></div>';
    if (d.plus.length || d.minus.length) h += '<div class="rk-pm"><div class="rk-plus"><h4>In its favour</h4><ul>' + (d.plus.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') || '<li>Nothing stands out</li>') +
      '</ul></div><div class="rk-minus"><h4>Against, or still unknown</h4><ul>' + (d.minus.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') || '<li>Nothing stands out</li>') + '</ul></div></div>';
    if (r && r.record.why && r.record.why.length) h += '<details><summary>Why ' + esc(r.record.name || 'this record') + ' got its grade</summary><ul class="rk-note">' + r.record.why.map(function (w) { return '<li>' + esc(w) + '</li>'; }).join('') + '</ul></details>';

    h += '<div id="rk-map"></div><p class="rk-note">Yellow outline: the ground in this report. Thin lines: claims and other tenure there today (MLAS). Dots: drill holes (dark = on the ground). Diamonds: mineral records, coloured by grade.</p>';

    // ---------- tenure ----------
    var t = d.tenure, hs = holdersOf(t.pieces);
    h += '<h3>Who holds it</h3>';
    if (!t.count) h += '<p>MLAS shows no claim, lease, patent or licence here today. That does not make it open for staking: check the province\'s staking grid and any withdrawal or park first.</p>';
    else {
      h += '<p>' + pl(t.count, 'piece') + ' of tenure ' + (d.radiusKm ? 'touch this circle' : 'make up this ground') + ', per MLAS read ' + day(t.read) + '. People are never named.</p><table><tr><th>Holder</th><th class="num">Pieces</th><th>Kinds</th><th>Next claim due</th></tr>' +
        hs.slice(0, 12).map(function (x) {
          return '<tr><td>' + esc(x.name) + '</td><td class="num">' + x.pieces + '</td><td>' + esc(Object.keys(x.kinds).map(function (k) { return x.kinds[k] + ' ' + k + (x.kinds[k] === 1 ? '' : 's'); }).join(', ')) + '</td><td>' + esc(x.due || '') + '</td></tr>';
        }).join('') + '</table>' + (hs.length > 12 ? '<p class="rk-note">and ' + (hs.length - 12) + ' more holders.</p>' : '');
    }

    // ---------- mineral records ----------
    var rec = d.records;
    h += '<h3>Mineral records on and around it</h3><p>' + pl(rec.on, 'record') + ' on the ground, ' + (rec.count - rec.on) + ' more' + ' within 5 km (Mineral Deposit Inventory).</p>';
    if (rec.list.length) h += '<table><tr><th>Name</th><th>Status</th><th>Metals</th><th class="num">Distance</th><th class="num">Grade</th><th class="num">Ontario place</th></tr>' + rec.list.slice(0, 25).map(function (m) {
      return '<tr class="' + (m.on ? 'on' : '') + '"><td>' + link(m.link, m.name || 'Named after a person') + (m.stop ? '<span class="tag">' + esc(m.stop) + '</span>' : '') + '</td><td>' + esc(STATUS[m.status] || m.status) + '</td><td>' + esc([m.primary, m.secondary].filter(Boolean).join('; ')) +
        '</td><td class="num">' + (m.on ? 'on it' : m.km < 0.05 ? 'at the edge' : m.km + ' km') + '</td><td class="num">' + (m.grade ? m.grade + ' (' + m.score + ')' : '') + '</td><td class="num">' + (m.rank ? n(m.rank) + (m.under ? '*' : '') : '') + '</td></tr>';
    }).join('') + '</table>' + (rec.list.some(function (m) { return m.under; }) ? '<p class="rk-note">* Ranked together with a better record of the same metal within 500 m.</p>' : '') +
      (rec.count > 25 ? '<p class="rk-note">Nearest 25 shown.</p>' : '');

    // ---------- geology ----------
    var g = d.geology;
    h += '<h3>Geology</h3>';
    h += g.rocks.length ? '<table><tr><th>Rock (OGS bedrock map, about 1:250,000)</th><th>Group</th><th class="num">Share of the ground</th></tr>' + g.rocks.map(function (x) {
      return '<tr><td>' + esc(x.rock || '') + '</td><td>' + esc(x.name) + '</td><td class="num">' + x.pct + '%</td></tr>'; }).join('') + '</table>' : '<p>No bedrock mapped here in our copy.</p>';
    h += '<p>' + (!g.fault ? 'No mapped fault within 5 km.' : g.fault.m === 0 ? 'A mapped fault crosses the ground' + (g.fault.label ? ' (' + esc(g.fault.label) + ')' : '') + '.' : 'Nearest mapped fault: ' + n(g.fault.m) + ' m away' + (g.fault.label ? ' (' + esc(g.fault.label) + ')' : '') + '.') +
      ' <span class="rk-note">A map this scale shows only the larger rock units and faults.</span></p>';
    if (g.read && g.read.length) h += '<p style="margin-top:12px"><b>Geology alone, by metal</b> <span class="rk-note">(the grading table\'s four geology lines at the best point on the ground, against every graded record of that metal in Ontario)</span></p>' +
      '<table><tr><th>Metal family</th><th class="num">Score</th><th class="num">Better than</th><th>Best point and why</th></tr>' + g.read.map(function (x) {
        return '<tr><td>' + esc(x.name) + '</td><td class="num">' + x.score + '</td><td class="num">' + x.pct + '%</td><td>' + x.lat + ', ' + x.lon + '<br><span class="rk-note">' + esc(x.why.join('; ')) + '</span></td></tr>';
      }).join('') + '</table>';

    // ---------- heat map ----------
    if (d.heat) {
      h += '<h3>"Where to look" heat map</h3>';
      if (!d.heat.cells) h += '<p>The heat map (' + esc(d.heat.area) + ') reaches near here but no square falls on this ground.</p>';
      else h += '<p>' + pl(d.heat.cells, 'square') + ' of ' + d.heat.cellM + ' m on this ground. Best square: <b>higher than ' + d.heat.best + '%</b> of the belt; average ' + d.heat.mean + '%; ' + d.heat.top10 + '% of the squares are in the belt\'s top 10%.</p>' +
        '<p class="rk-note">First draft over ' + esc(d.heat.area) + ' only, trained on ' + d.heat.deposits + ' known gold mines and deposits. ' + esc(d.heat.check || '') + '</p>';
    } else h += '<h3>"Where to look" heat map</h3><p class="rk-note">Not built for this part of Ontario yet (today it covers the Kirkland Lake–Larder Lake belt only).</p>';

    // ---------- drilling ----------
    var on = d.drilling.on, nr = d.drilling.near;
    function holes(x, where) {
      if (!x.count) return '<p>No drill hole on the public record ' + where + '.</p>';
      return '<p><b>' + pl(x.count, 'hole') + '</b> ' + where + ', ' + (x.first ? (x.first === x.last ? 'in ' + x.first : x.first + '–' + x.last) : 'years not given') + (x.metres ? ', ' + n(x.metres) + ' m in all' : ', lengths not on record') + (x.deepest ? ', longest ' + n(x.deepest) + ' m' : '') +
        ', ' + x.since2000 + ' since 2000.' + (x.firms.length ? ' Mostly by ' + esc(x.firms.map(function (f) { return f.name + ' (' + f.holes + ')'; }).join(', ')) + '.' : '') +
        (x.metals.length ? ' Elements named in the records: ' + esc(x.metals.map(function (m) { return m.name + ' (' + m.holes + ')'; }).join(', ')) + '.' : '') + '</p>';
    }
    h += '<h3>Drilling</h3>' + holes(on, 'on the ground') + holes(nr, 'within 1 km outside it') + '<p class="rk-note">Ontario Drill Hole Database. Only holes filed with the province count; grades are not in this index.</p>';

    // ---------- assessment work ----------
    var w = d.work;
    h += '<h3>Work filed with the province</h3>';
    if (!w.files) h += '<p>No assessment report\'s work area touches this ground.</p>';
    else {
      h += '<p>' + pl(w.files, 'assessment report') + ' have a work area touching this ground' + (w.readCount ? '; ' + w.readCount + ' of them read by Ore Brain so far' : '; none read by Ore Brain yet') + '.</p>';
      h += '<p class="rk-note">By decade: ' + w.decades.map(function (x) { return x.decade + 's ' + x.files; }).join(' · ') + '<br>Kinds of work: ' + esc(w.kinds.map(function (x) { return x.name + ' ' + x.files; }).join(' · ')) + '</p>';
      h += '<table><tr><th>Newest reports</th><th>Year</th><th>Work</th><th>For</th></tr>' + w.recent.map(function (x) {
        return '<tr><td>' + afri(x.id) + (x.read ? '<span class="tag">read</span>' : '') + '</td><td>' + esc(x.year || '') + '</td><td>' + esc(x.work || '') + '</td><td>' + esc(x.forWho || 'an individual or not given') + '</td></tr>';
      }).join('') + '</table>';
    }

    // ---------- read results ----------
    h += '<h3>Results read from those reports</h3>';
    var main = d.read.filter(function (x) { return !x.edge; }), edge = d.read.filter(function (x) { return x.edge; });
    if (!d.read.length) h += '<p>None of the reports on this ground has been read yet, so there are no grades or drill results in this report. We can queue them for reading.</p>';
    else h += '<div class="rk-warn">' + (d.test ? '<b>Test data.</b> ' : '') + 'Read by AI and not checked by a person. Open the page before relying on a number.</div><div class="ob-facts">' +
      main.map(window.OBFacts.report).join('') + (edge.length ? '<details class="rep"><summary><b>' + pl(edge.length, 'report') + ' that only touch the edge</b></summary>' + edge.map(window.OBFacts.report).join('') + '</details>' : '') + '</div>';

    // ---------- method + sources ----------
    h += '<h3>How this report was made</h3><p class="rk-note">Built automatically from Ontario\'s public records already loaded in Ore Brain; no AI was run to make it, and nothing private (no client\'s own documents) is used. ' +
      'Claims and holders are read live from MLAS. "In its favour" and "against" are plain rules over the facts below them, not a judgement. This is a first draft for evaluation only and is not a qualified person\'s opinion or advice to buy or sell.</p>';
    h += '<ul class="rk-src">' + d.sources.map(function (s) { return '<li>' + link(s.url, s.name) + (s.publisher ? ', ' + esc(s.publisher) : '') + (s.retrievedUtc ? ', read ' + day(s.retrievedUtc) : '') + '</li>'; }).join('') +
      '<li>Claims, leases, patents and holders: Mining Lands Administration System (MLAS), Ontario, read ' + day(t.read) + '</li></ul>';
    h += '</article>';
    out.innerHTML = h;
    document.getElementById('rk-copy').addEventListener('click', function () { navigator.clipboard && navigator.clipboard.writeText(location.href); this.textContent = 'Link copied'; });
    drawMap(d);
  }

  var GRADE = { A: '#1b7a3a', B: '#4f8f2a', C: '#b58a00', D: '#c2621b', E: '#9a3a2a' };
  function drawMap(d) {
    if (map) { map.remove(); map = null; }
    map = L.map('rk-map', { scrollWheelZoom: false });
    L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 18, attribution: '© OpenStreetMap contributors' }).addTo(map);
    d.tenure.outlines.forEach(function (p) { L.polygon(p.g, { color: '#3a4d5e', weight: 1, fill: false, opacity: .7 }).bindTooltip(p.id).addTo(map); });
    var ground = L.polygon(d.outline, { color: '#d9a441', weight: 3, fillOpacity: .12 }).addTo(map);
    var holes = L.layerGroup().addTo(map);
    d.drilling.dots.forEach(function (x) { L.circleMarker([x[0], x[1]], { radius: 2.5, weight: 0, fillOpacity: .9, fillColor: x[2] ? '#16232f' : '#8895a2' }).addTo(holes); });
    d.records.list.forEach(function (m) {
      var c = GRADE[m.grade] || '#7b8794';
      L.marker([m.lat, m.lon], { icon: L.divIcon({ className: '', html: '<div style="width:12px;height:12px;background:' + c + ';border:2px solid #fff;transform:rotate(45deg);box-shadow:0 0 2px #000"></div>', iconSize: [12, 12], iconAnchor: [6, 6] }) })
        .bindTooltip(esc(m.name || 'Named after a person') + (m.grade ? ' · grade ' + m.grade : '') + ' · ' + (m.on ? 'on the ground' : m.km + ' km')).addTo(map);
    });
    map.fitBounds(ground.getBounds().pad(0.6));
  }
})();
