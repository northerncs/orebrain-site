// Rank my property (Pages/Map/Rank.cshtml): asks /api/rank (Services/RankProperty.cs) and draws the report. Every line says where it came from;
// report pages open in the PDF pop-up (data-report / data-page, kg-pdfview.js). The address bar holds ?q=&r= so a report can be shared as a link.
(function () {
  var form = document.getElementById('rk-form'), qIn = document.getElementById('rk-q'), rIn = document.getElementById('rk-r'), out = document.getElementById('rk-out');
  var map = null;
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function n(x) { return x == null ? '' : Number(x).toLocaleString('en-CA'); }
  function pl(k, one, many) { return k + ' ' + (k === 1 ? one : (many || one + 's')); }
  function day(d) { return d ? String(d).slice(0, 10) : ''; }
  // days from today to a claim's due date (2026-12-24, Graham: "Need days left"); negative = already past
  function daysTo(d) { if (!d) return null; var t = new Date(); t.setHours(0, 0, 0, 0); return Math.round((new Date(String(d).slice(0, 10) + 'T00:00:00') - t) / 864e5); }
  function daysLeft(d) { var k = daysTo(d); return k == null ? '' : k < 0 ? (-k).toLocaleString() + ' days ago' : k === 0 ? 'today' : k.toLocaleString() + ' day' + (k === 1 ? '' : 's') + ' left'; }
  function link(url, text) { return url ? '<a href="' + esc(url) + '" target="_blank" rel="noopener">' + esc(text) + '</a>' : esc(text); }
  function afri(id, text) { return window.OBFacts ? window.OBFacts.cite(id, 1, text || id) : esc(text || id); }
  var STATUS = { 'Past Producing Mine With Reserves': 'Past mine (reserves)', 'Past Producing Mine Without Reserves': 'Past mine', 'Past Producing Mine': 'Past mine',
    'Developed Prospect With Reserves': 'Developed prospect (reserves)', 'Developed Prospect Without Reserves': 'Developed prospect' };

  // the address a report can be pasted from (2026-12-24, Graham: "nicer to cut and paste", "why not lat,lon as params"):
  // a point is /map/rank?lat=48.0921&lon=-80.14784&r=0.5, claim numbers /map/rank?q=4281035,4281036 (q is for claim numbers only).
  function pageUrl(q, r) {
    var m = String(q).trim().match(/^(-?\d+(?:\.\d+)?)\s*[,\s]\s*(-?\d+(?:\.\d+)?)$/);
    if (m) return '/map/rank?lat=' + m[1] + '&lon=' + m[2] + '&r=' + r;
    return '/map/rank?q=' + encodeURIComponent(String(q).trim().replace(/\s*,\s*|\s+/g, ',')).replace(/%2C/gi, ',');
  }
  // progress bar from how long reports have taken lately (/api/rank/eta, Services/RankProperty.cs; 2026-12-24, Graham: "a status bar of the average time").
  // It fills to about 80% at the average and then creeps, so it never claims to be done before the report is.
  var eta = { full: 45, quick: 8, n: 0 }, t0 = 0;
  fetch('/api/rank/eta', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; }).then(function (x) { if (x) eta = x; }).catch(function () { });
  function progress(host, label) {
    if (!host) return;
    host.innerHTML = '<div class="rk-prog"><div class="rk-prog-t"></div><div class="rk-prog-bar"><i></i></div></div>';
    var t = host.querySelector('.rk-prog-t'), fill = host.querySelector('.rk-prog-bar i');
    (function tick() {
      if (!host.isConnected) return;
      var s = (Date.now() - t0) / 1000, avg = Math.max(5, eta.full), p = 1 - Math.exp(-1.6 * s / avg);
      fill.style.width = Math.min(99, p * 100).toFixed(1) + '%';
      t.innerHTML = esc(typeof label === 'function' ? label(s, avg) : label) + '<br><b>' + Math.round(s) + ' s</b> so far, ' + (eta.n ? 'usually about ' + Math.round(avg) + ' s' : 'often up to a minute') +
        (s > avg * 1.6 ? ' · <span class="rk-prog-slow">slower than usual today: MLAS is busy</span>' : '');
      setTimeout(tick, 250);
    })();
  }
  var goSeq = 0;
  function go(push) {
    var q = qIn.value.trim(); if (!q) return;
    if (push) history.replaceState(null, '', pageUrl(q, rIn.value));
    compact(q);
    out.innerHTML = '<div class="rk-wait" id="rk-prog-main"></div>';
    t0 = Date.now();
    // the step shown is worked out from the usual times (the server answers only when the whole report is done)
    var isPoint = /^-?\d+(\.\d+)?\s*[,\s]\s*-?\d+(\.\d+)?$/.test(q);
    progress(document.getElementById('rk-prog-main'), isPoint
      ? function (sec) { return sec < Math.max(3, eta.quick) ? 'Step 1 of 2: reading our tables (geology, mineral records, drilling, reports)…' : 'Step 2 of 2: asking the province\'s claims service (MLAS) who holds it…'; }
      : function (sec, avg) { return sec < avg * .55 ? 'Step 1 of 2: asking the province\'s claims service (MLAS) for the claims and their outlines…' : 'Step 2 of 2: reading our tables (geology, mineral records, drilling, reports)…'; });
    // a lat/long also asks for the quick part (no MLAS) at the same time: it is drawn first, and the full report replaces it in place
    var my = ++goSeq, done = false, base = '/api/rank?q=' + encodeURIComponent(q) + '&r=' + rIn.value;
    if (/^-?\d+(\.\d+)?\s*[,\s]\s*-?\d+(\.\d+)?$/.test(q)) fetch(base + '&quick=1', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; })
      .then(function (d) { if (d && !d.error && my === goSeq && !done) draw(d); }).catch(function (e) { console.error('Rank (quick part):', e); });
    fetch(base, { credentials: 'same-origin' })
      .then(function (r) { return r.json().catch(function () { return { error: 'Something went wrong (' + r.status + ').' }; }); })
      .then(function (d) {
        if (my !== goSeq) return; done = true;
        if (d.error) { if (out.querySelector('.rk-rep')) { var tk = document.getElementById('rk-hold-take'); if (tk) tk.textContent = d.error; } else out.innerHTML = '<p class="rk-err">' + esc(d.error) + '</p>'; return; }
        var y = window.scrollY, had = !!out.querySelector('.rk-rep'); draw(d); if (had) window.scrollTo(0, y);
      })
      .catch(function (e) { console.error('Rank:', e); if (my === goSeq && !out.querySelector('.rk-rep')) out.innerHTML = '<p class="rk-err">That didn\'t load. Check the connection and try again.</p>'; });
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
  // once a report is asked for, the box, its words and the pin map fold into one line ("Change" opens them again), so the report starts at the top
  var pickShow = null;
  function compact(q) {
    if (!form) return;
    var bar = document.getElementById('rk-bar');
    if (!bar) {
      form.insertAdjacentHTML('afterbegin', '<div id="rk-bar" class="rk-qbar"><span class="rk-qbar-t"></span><button type="button" class="btn" id="rk-change">Change</button></div>');
      bar = document.getElementById('rk-bar');
      document.getElementById('rk-change').addEventListener('click', function () { form.classList.remove('rk-compact'); if (pickShow) pickShow(); qIn.focus(); });
    }
    var point = /^-?\d+(\.\d+)?\s*[,\s]\s*-?\d+(\.\d+)?$/.test(q);
    bar.querySelector('.rk-qbar-t').innerHTML = 'Report for <b>' + esc(q) + '</b>' + (point ? ' · ' + esc(rIn.value) + ' km round it' : '');
    form.classList.add('rk-compact');
  }
  if (!form && out && out.dataset.src) ready(0);
  if (form) form.addEventListener('submit', function (e) { e.preventDefault(); go(true); });
  var u = new URLSearchParams(location.search);
  if (form && u.get('lat') && u.get('lon')) { qIn.value = u.get('lat') + ', ' + u.get('lon'); if (u.get('r')) rIn.value = u.get('r'); go(true); }
  else if (form && u.get('q')) { qIn.value = u.get('q'); go(false); }
  // a report made ahead for one of Ontario's properties (Services/AllReports.cs; the chart of them all is /map/ranks): ?unit=<key>
  else if (form && u.get('unit')) {
    out.innerHTML = '<p class="rk-wait">Opening the stored report…</p>';
    fetch('/api/ranks/r/' + encodeURIComponent(u.get('unit')), { credentials: 'same-origin' }).then(function (r) { return r.json(); })
      .then(function (d) {
        if (d.error) { out.innerHTML = '<p class="rk-err">' + esc(d.error) + ' <a href="/map/ranks">Back to the chart</a></p>'; return; }
        var bar = document.getElementById('rk-bar');
        if (!bar) { form.insertAdjacentHTML('afterbegin', '<div id="rk-bar" class="rk-qbar"><span class="rk-qbar-t"></span><a class="btn" href="/map/ranks">All properties</a> <button type="button" class="btn" id="rk-change">Rank somewhere else</button></div>'); bar = document.getElementById('rk-bar');
          document.getElementById('rk-change').addEventListener('click', function () { form.classList.remove('rk-compact'); if (pickShow) pickShow(); qIn.focus(); }); }
        bar.querySelector('.rk-qbar-t').innerHTML = 'Report for <b>' + esc(d.unit ? d.unit.name : d.asked) + '</b> · made ahead ' + day(d.made);
        form.classList.add('rk-compact');
        draw(d);
      }).catch(function () { out.innerHTML = '<p class="rk-err">The report did not load. Try again.</p>'; });
  }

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
    // (2026-12-25, Graham: "fix Rank page", as /map's blob fix): after a zoom Leaflet keeps the old level's tiles, stretched, so a highway
    // sign became a huge blurred blob. Roads and names hide while zooming and come back once the new tiles load (5 s at most); ob-rank.css
    // shows only the level in front (z-index 19 = maxZoom), so a leftover stretched level never shows.
    (function () {
      var pane = pick.getPane('roads'), timer = null, since = 0, moved = true;
      function check() {
        var busy = false; roads.eachLayer(function (t) { if (t.isLoading()) busy = true; });
        if ((moved && !busy) || Date.now() - since > 5000) { clearInterval(timer); timer = null; pane.style.opacity = ''; }
      }
      pick.on('zoomstart', function () { if (!pick.hasLayer(roads)) return; pane.style.opacity = 0; since = Date.now(); moved = false; if (!timer) timer = setInterval(check, 150); });
      pick.on('moveend', function () { setTimeout(function () { moved = true; }, 0); });
    })();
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
    // the map may have been made while folded away (a ?q= link): size and frame it when it is shown
    pickShow = function () { fit(); pick.invalidateSize(); if (ring) pick.fitBounds(ring.getBounds().pad(1.5)); };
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

  // ---------- report layout (2026-12-24, Graham: "Lots of data, hard to read" → "Do all eight") ----------
  // One screen of tiles first, a one-line takeaway under each heading, tables behind folds, a section menu that stays on screen,
  // and the read results as ONE table with the same figure printed in several reports shown once.
  var GRADE = { A: '#9a3a2a', B: '#c2621b', C: '#b58a00', D: '#4f8f2a', E: '#1b7a3a' };
  function chip(grade, score) { return grade ? '<span class="rk-chip" style="background:' + (GRADE[grade] || '#7b8794') + '">' + grade + '</span>' + (score != null ? ' <small>' + score + '</small>' : '') : ''; }
  function bar(pct, colour) { return '<span class="rk-bar"><i style="width:' + Math.max(0, Math.min(100, +pct || 0)) + '%;' + (colour ? 'background:' + colour : '') + '"></i></span>'; }
  function topPct(better) { var t = Math.round((100 - better) * 10) / 10; return t < 0.1 ? '0.1' : String(t); }
  function gptText(x) { x = +x; return x >= 10 ? x.toFixed(1) : x >= 0.1 ? x.toFixed(2) : x.toFixed(3); }
  function rockColour(name) {
    name = (name || '').toLowerCase();
    return /iron/.test(name) ? '#7a2f2f' : /volcanic|greenstone/.test(name) ? '#3f7f4f' : /ultramafic/.test(name) ? '#2f5f6f' : /mafic/.test(name) ? '#8a6a4a' :
      /felsic|granit/.test(name) ? '#d98c8c' : /sediment/.test(name) ? '#b9a27a' : '#9aa5b1';
  }

  // The read results, merged: a figure printed in several reports (later reports reprint old results) is one row with every report beside it.
  // Merged when the g/t matches to 2 decimals (also a figure a report prints on two of its own pages). Worded as "same figure", never as "same sample".
  function mergeAssays(reps, pick) {
    var groups = [];
    reps.forEach(function (r) {
      (pick(r) || []).forEach(function (g) {
        var k = g.gpt == null ? null : Number(g.gpt).toFixed(2), grp = null;
        if (k) for (var i = 0; i < groups.length; i++) if (groups[i].k === k) { grp = groups[i]; break; }
        if (!grp) { grp = { k: k, gpt: +g.gpt || 0, items: [], ids: {} }; groups.push(grp); }
        grp.items.push({ r: r, g: g }); grp.ids[r.id] = 1;
      });
    });
    groups.forEach(function (x) {
      // lead with the line a person checked, else a second read, else a place on the ground, else the oldest report
      x.items.sort(function (a, b) { return (b.g.person ? 4 : 0) + (b.g.ok ? 2 : 0) + (b.g.on != null ? 1 : 0) - ((a.g.person ? 4 : 0) + (a.g.ok ? 2 : 0) + (a.g.on != null ? 1 : 0)) || (+a.r.year || 9999) - (+b.r.year || 9999); });
      x.lead = x.items[0];
      x.on = x.items.some(function (i) { return i.g.on != null; });
      var ys = x.items.map(function (i) { return +i.r.year; }).filter(Boolean);
      x.years = ys.length ? (Math.min.apply(null, ys) === Math.max.apply(null, ys) ? String(ys[0]) : Math.min.apply(null, ys) + '–' + Math.max.apply(null, ys)) : '';
    });
    return groups.sort(function (a, b) { return b.gpt - a.gpt; });
  }
  // one row per figure per report, one line per cell (2026-12-24, Graham: "This chart can be better. One item per line" -> every report its own row).
  // The same figure in another report (or on another page) sits right under it, marked "same figure"; other figures a report prints get their own rows too.
  function assayTable(groups, show, id) {
    if (!groups.length) return '';
    var rows = [];
    groups.forEach(function (x) {
      x.items.forEach(function (it, k) {
        rows.push({ gpt: x.gpt, g: it.g, r: it.r, same: k > 0, on: it.g.on != null });
        if (k === 0 && it.g.others) it.g.others.forEach(function (o) { rows.push({ gpt: +o.gpt, g: { name: o.label ? o.label + ' (also printed)' : 'Also printed in this report', page: o.pages[0], pages: o.pages }, r: it.r, also: true }); });
      });
    });
    function flags(g, on) {
      var f = [];
      if (on) f.push('<span class="tag rk-ok" title="On this ground">on it</span>');
      if (g.person) f.push('<span class="tag rk-ok" title="Checked by a person">✓ person</span>'); else if (g.ok) f.push('<span class="tag rk-ok" title="A second read matched">✓ 2nd read</span>');
      if (g.whole) f.push('<span class="tag" title="Lab, whole sample">lab</span>');
      if (g.quoted) f.push('<span class="tag" title="Quoted from older work">quoted</span>');
      if (g.conf && g.conf !== 'high') f.push('<span class="tag" title="' + esc(g.conf) + ' confidence reading the page">' + esc(g.conf) + '</span>');
      return f.join('');
    }
    return '<table class="rk-assay rk-assay1' + (rows.length > show ? ' rk-cut' : '') + '"' + (id ? ' id="' + id + '"' : '') + '><tr><th>Gold</th><th>Sample, and where</th><th></th><th>Year</th><th>Report and page</th></tr>' + rows.map(function (x, i) {
      var g = x.g, r = x.r, at = g.from == null ? '' : (g.to == null ? 'at ' + g.from : g.from + '–' + g.to) + (g.iu ? ' ' + g.iu : '');
      var name = x.same ? '<span class="rk-same">same figure</span> ' + esc(g.name || '') : esc(g.name || '') + (at ? ' <small>' + esc(at) + '</small>' : '');
      var pages = (g.pages || [g.page]).map(function (p) { return afriPage(r.id, p); }).join(', ');
      return '<tr class="' + (x.same || x.also ? 'rk-rep2' : 'rk-rep1') + (i >= show ? ' rk-more' : '') + '"><td class="rk-gpt"' + (g.value != null ? ' title="As printed: ' + esc(g.value + ' ' + g.unit) + '"' : '') + '><b>' + gptText(x.gpt) + '</b> g/t</td>' +
        '<td class="rk-1l"' + (g.note ? ' title="' + esc(g.note) + '"' : '') + '>' + name + '</td><td class="rk-1l rk-fl">' + flags(g, x.on) + '</td><td class="nw">' + esc(r.year || '') + '</td>' +
        '<td class="nw">' + afri(r.id, r.id.replace(/-(\d+)$/, ', part $1')) + ' ' + pages + areaBtn(r.id) + '</td></tr>';
    }).join('') + '</table>' + (rows.length > show ? '<button type="button" class="btn rk-showall" data-for="' + id + '">Show all ' + rows.length + '</button>' : '');
  }
  function afriPage(id, page) { return window.OBFacts ? window.OBFacts.cite(id, page) : 'p. ' + esc(page); }

  // ---------- round 2 (2026-12-24, Graham: "Do all of them"): map switches + table links, heat picture, gaps, plain words, timeline, neighbours, sizes, cover, quick part ----------
  // rock colours as /map and 3D (Pages/Map/Index.cshtml, ob-3d.js GROUPS): keep alike
  var ROCK = { maficvolc: '#3f8f4f', felsicvolc: '#9bd27a', ultramafic: '#7a3e8f', ironfm: '#c0392b', maficintr: '#2f6f86', alkalic: '#d46fb0', granitic: '#f2b8a2', gneiss: '#e8d3c0',
    sediment: '#d6c36a', paleozoic: '#a9c9e8', cobalt: '#b9a27a', other: '#cfcfcf' };
  // heat colours as Prospect.Colour (Services/Prospect.cs): keep alike
  function heatColour(p) {
    return p >= 99.9 ? ['#1c0010', .98] : p >= 99 ? ['#800026', .92] : p >= 95 ? ['#d21e1e', .84] : p >= 90 ? ['#f56e1e', .76] : p >= 80 ? ['#faaf32', .63] : p >= 60 ? ['#ffeb78', .45] : ['#ffffff', 0];
  }
  // a small picture of the heat-map squares on the ground (beside the heat tiles)
  function heatPicture(d) {
    var sq = d.heat && d.heat.squares; if (!sq || !sq.length) return '';
    var dLat = d.heat.cellM / 2 / 111200, dLon = d.heat.cellM / 2 / (111320 * Math.cos(d.lat * Math.PI / 180));
    var pts = [].concat.apply([], d.outline.map(function (p) { return p[0]; }));
    var w = Math.min.apply(null, pts.map(function (x) { return x[1]; }).concat(sq.map(function (s) { return s[1] - dLon; }))),
      e = Math.max.apply(null, pts.map(function (x) { return x[1]; }).concat(sq.map(function (s) { return s[1] + dLon; }))),
      s0 = Math.min.apply(null, pts.map(function (x) { return x[0]; }).concat(sq.map(function (s) { return s[0] - dLat; }))),
      n0 = Math.max.apply(null, pts.map(function (x) { return x[0]; }).concat(sq.map(function (s) { return s[0] + dLat; })));
    var kx = Math.cos(d.lat * Math.PI / 180), W = (e - w) * kx, H = n0 - s0, S = 150 / Math.max(W, H);
    function X(lon) { return ((lon - w) * kx * S + 5).toFixed(1); } function Y(lat) { return ((n0 - lat) * S + 5).toFixed(1); }
    var svg = '<svg class="rk-heatpic" viewBox="0 0 ' + Math.ceil(W * S + 10) + ' ' + Math.ceil(H * S + 10) + '" role="img" aria-label="Heat-map squares on this ground">';
    sq.forEach(function (c) {
      var col = heatColour(c[2]);
      svg += '<rect x="' + X(c[1] - dLon) + '" y="' + Y(c[0] + dLat) + '" width="' + (2 * dLon * kx * S).toFixed(1) + '" height="' + (2 * dLat * S).toFixed(1) + '" fill="' + col[0] + '" fill-opacity="' + Math.max(col[1], .08) + '" stroke="#fff" stroke-width=".6"><title>Better than ' + c[2] + '% of the belt</title></rect>';
    });
    d.outline.forEach(function (p) { p.forEach(function (ring) { svg += '<path d="M' + ring.map(function (x) { return X(x[1]) + ',' + Y(x[0]); }).join('L') + 'Z" fill="none" stroke="#d9a441" stroke-width="2"/>'; }); });
    return svg + '</svg>';
  }

  // plain words for the trade terms (dotted underline; hover or tap shows the meaning). First use in each section only.
  var TERMS = [
    ['Discretionary Occurrence', 'A minor showing the province lists at its discretion: often one sample or an old note.'],
    ['Occurrence', 'The province\'s lowest class of mineral record: metal was found, but not enough is known to call it a deposit.'],
    ['Developed prospect', 'A showing tested enough to estimate tonnes and grade, but never mined.'],
    ['Past mine', 'A mine that produced metal in the past and is now closed.'],
    ['Past Producing Mine', 'A mine that produced metal in the past and is now closed.'],
    ['greenstone', 'Very old volcanic rock (about 2.7 billion years) that hosts most of Ontario\'s gold mines, Kirkland Lake\'s included.'],
    ['gabbro', 'A dark, coarse rock made from magma that cooled slowly underground.'],
    ['iron-formation', 'Layered rock rich in iron; in Ontario it often hosts gold.'],
    ['rock contact', 'The edge between two kinds of rock: a common trap for gold.'],
    ['fault', 'A break in the rock where the two sides have moved. Gold-bearing fluids often travelled along faults.'],
    ['g/t', 'Grams of metal per tonne of rock. About 1 g/t can pay in a big open pit; 5 g/t and up is high grade underground.'],
    ['ppb', 'Parts per billion. 1,000 ppb = 1 g/t.'],
    ['oz/ton', 'Troy ounces per short ton. 1 oz/ton is about 34.3 g/t.'],
    ['whole sample', 'A lab method (metallic screen) that tests all of a sample: more reliable where gold comes in coarse grains.'],
    ['assessment report', 'A report a claim holder must file with the province to show the work done. They become public.'],
    ['MLAS', 'Mining Lands Administration System: Ontario\'s live register of claims and who holds them.'],
    ['Mineral Deposit Inventory', 'The province\'s list of every known mine, deposit and showing in Ontario.'],
    ['heat map', 'Our first-draft model of where gold is likeliest, scored in 250 m squares against the known mines of the belt.'],
    ['tenure', 'Claims, leases, patents and licences: the legal right to explore or mine the ground.'],
    ['patent', 'Old mining land owned outright (surface, minerals or both), not a claim that must be renewed.'],
    ['lease', 'A mining lease: a claim converted to a 21-year right to mine, renewable.'],
  ];
  var TERM_RE = new RegExp('\\b(' + TERMS.map(function (t) { return t[0].replace(/[.*+?^${}()|[\]\\\/]/g, '\\$&'); }).join('|') + ')(?:s|es)?\\b', 'i');
  function termDef(word) { word = word.toLowerCase(); for (var i = 0; i < TERMS.length; i++) if (word.indexOf(TERMS[i][0].toLowerCase()) === 0) return TERMS[i]; return null; }
  function glossary(root) {
    root.querySelectorAll('.rk-sec').forEach(function (sec) {
      var used = {}, nodes = [], walk = document.createTreeWalker(sec, NodeFilter.SHOW_TEXT, {
        acceptNode: function (x) { return x.parentNode.closest('a,button,abbr,svg,.leaflet-container,.rk-src') ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT; } });
      while (walk.nextNode()) nodes.push(walk.currentNode);
      nodes.forEach(function (node) {
        var guard = 0;
        while (node && guard++ < 6) {
          var m = TERM_RE.exec(node.nodeValue); if (!m) return;
          var t = termDef(m[1]); if (!t || used[t[0]]) {
            // skip this word, look further along the same text
            var rest = node.splitText(m.index + m[0].length); node = rest; continue;
          }
          used[t[0]] = 1;
          var mid = node.splitText(m.index), after = mid.splitText(m[0].length);
          var ab = document.createElement('abbr'); ab.className = 'rk-term'; ab.tabIndex = 0; ab.setAttribute('data-def', t[1]); ab.textContent = mid.nodeValue;
          mid.parentNode.replaceChild(ab, mid); node = after;
        }
      });
    });
  }

  // what is missing, from the facts above it; each line says which section to look at. Facts, not advice.
  function gaps(d, best, lowCount) {
    var g = [], on = d.drilling.on, r = d.rating, w = d.work, today = new Date().toISOString().slice(0, 10), soon = new Date(Date.now() + 365 * 864e5).toISOString().slice(0, 10);
    if (!on.count) g.push(['No drill hole on the public record on this ground.', 'rk-s-drill']);
    else if (!on.since2000) g.push(['No drill hole on the ground since ' + on.last + (on.deepest ? '; the longest is ' + n(on.deepest) + ' m' + (on.deepest < 100 ? ', so nothing deep has been tested' : '') : '') + '.', 'rk-s-drill']);
    if (r && r.basis === 'near') {
      var holeWhy = (r.record.why || []).filter(function (x) { return /hole/i.test(x); }).map(function (x) { return x.charAt(0).toLowerCase() + x.slice(1); });
      g.push(['The grade comes from ' + (r.record.name || 'a record') + ', ' + r.record.km + ' km away, not from this ground' + (holeWhy.length ? '. At ' + (r.record.name || 'it') + ': ' + holeWhy.join('; ') : '') + '.', 'rk-s-sum']);
    }
    if (!d.rating && !d.records.on) g.push(['No graded mineral record on or near the ground: nothing found here on the public record yet' + (d.geoGrade ? ', so the only letter is for the geology' : '') + '.', 'rk-s-rec']);
    if (best && !best.on) g.push(['The best gold figure (about ' + gptText(best.gpt) + ' g/t) isn\'t placed on this ground: check ' + 'report ' + best.lead.r.id + ', p. ' + best.lead.g.page + '.', 'rk-s-read', best.lead.r.id, best.lead.g.page]);
    if (w.files && w.files > w.readCount) g.push([(w.files - w.readCount) + ' of the ' + w.files + ' reports on this ground haven\'t been read by Ore Brain yet.', 'rk-s-work']);
    if (lowCount) g.push([pl(lowCount, 'value') + ' in the reports were hard to read and are left out until a person checks them.', 'rk-s-read']);
    if (!d.heat || !d.heat.cells) g.push(['No heat map for this part of Ontario yet.', 'rk-s-heat']);
    var dueP = d.tenure.pieces.filter(function (p) { return p.due && day(p.due) >= today && day(p.due) <= soon; }), due = dueP.length;
    var first = dueP.reduce(function (m, p) { return !m || p.due < m ? p.due : m; }, null);
    if (due) g.push([pl(due, 'claim') + ' on this ground ' + (due === 1 ? 'is' : 'are') + ' due within a year' + (first ? ' (' + (due === 1 ? '' : 'first ') + day(first) + ', ' + daysLeft(first) + ')' : '') + ': the holder must file work or pay, or ' + (due === 1 ? 'it lapses' : 'they lapse') + '.', 'rk-s-hold']);
    if (!g.length) return '';
    return '<div class="rk-gaps"><h4>Gaps, and where to look</h4><ul>' + g.map(function (x) {
      return '<li>' + esc(x[0]).replace(/report (\S+), p\. (\d+)/, function () { return afri(x[2], 'report ' + x[2]) + ', ' + afriPage(x[2], x[3]); }) + ' <a href="#' + x[1] + '" data-to="' + x[1] + '" class="rk-see">see ›</a></li>';
    }).join('') + '</ul><p class="rk-note">Facts from the sections below, not advice.</p></div>';
  }

  // holes and reports by year on one line
  function timeline(d) {
    var hy = d.drilling.years || [], fy = d.work.years || [];
    if (!hy.length && !fy.length) return '';
    var ys = hy.map(function (x) { return x[0]; }).concat(fy.map(function (x) { return x[0]; }));
    var y0 = Math.floor(Math.min.apply(null, ys) / 10) * 10, y1 = Math.max(new Date().getFullYear(), Math.max.apply(null, ys)), span = y1 - y0 + 1;
    var W = 760, L0 = 70, bw = (W - L0 - 10) / span, maxH = Math.max.apply(null, hy.map(function (x) { return x[1] + x[2]; }).concat([1])), H = 70;
    function X(y) { return L0 + (y - y0) * bw; }
    var s = '<svg class="rk-time" viewBox="0 0 ' + W + ' 150" role="img" aria-label="Drill holes and reports by year">';
    s += '<text x="0" y="42" class="rk-tl">Drill holes</text><text x="0" y="112" class="rk-tl">Reports</text>';
    // a year with anything in it: its whole column (and its label strip) opens that year's holes and reports together
    var any = {}; hy.forEach(function (x) { any[x[0]] = 1; }); fy.forEach(function (x) { any[x[0]] = 1; });
    Object.keys(any).forEach(function (y) { s += '<rect class="rk-tl-hit rk-tl-col" data-year="' + y + '" data-kind="both" x="' + X(+y).toFixed(1) + '" y="4" width="' + Math.max(3, bw).toFixed(1) + '" height="140" fill="transparent"><title>' + y + ' · click for that year</title></rect>'; });
    hy.forEach(function (x) {
      var hOn = H * x[1] / maxH, hNr = H * x[2] / maxH, bx = X(x[0]).toFixed(1), wd = Math.max(1.5, bw - 1).toFixed(1);
      if (x[2]) s += '<rect class="rk-tl-hit" data-year="' + x[0] + '" data-kind="holes" x="' + bx + '" y="' + (80 - hOn - hNr).toFixed(1) + '" width="' + wd + '" height="' + hNr.toFixed(1) + '" fill="#aab4bf"><title>' + x[0] + ': ' + pl(x[2], 'hole') + ' within 1 km · click to show them on the map</title></rect>';
      if (x[1]) s += '<rect class="rk-tl-hit" data-year="' + x[0] + '" data-kind="holes" x="' + bx + '" y="' + (80 - hOn).toFixed(1) + '" width="' + wd + '" height="' + hOn.toFixed(1) + '" fill="#16232f"><title>' + x[0] + ': ' + pl(x[1], 'hole') + ' on the ground · click to show them on the map</title></rect>';
    });
    s += '<line x1="' + L0 + '" x2="' + (W - 10) + '" y1="80.5" y2="80.5" stroke="#c9d1d9"/>';
    var maxF = Math.max.apply(null, fy.map(function (x) { return x[1]; }).concat([1]));
    fy.forEach(function (x) { s += '<circle class="rk-tl-hit" data-year="' + x[0] + '" data-kind="reports" cx="' + (X(x[0]) + bw / 2).toFixed(1) + '" cy="108" r="' + (3 + 5 * Math.sqrt(x[1] / maxF)).toFixed(1) + '" fill="#d9a441" fill-opacity=".85"><title>' + x[0] + ': ' + pl(x[1], 'report') + ' · click for the list</title></circle>'; });
    for (var dec = y0; dec <= y1; dec += 10) s += '<line x1="' + X(dec).toFixed(1) + '" x2="' + X(dec).toFixed(1) + '" y1="84" y2="128" stroke="#e8ebee"/><text x="' + (X(dec) + 2).toFixed(1) + '" y="142" class="rk-tx">' + dec + '</text>';
    return s + '</svg><div id="rk-tl-box" class="rk-tl-box" hidden></div><p class="rk-note"><span class="rk-sw" style="background:#16232f"></span>holes on the ground <span class="rk-sw" style="background:#aab4bf"></span>holes within 1 km <span class="rk-sw rk-sw-dot"></span>reports filed (bigger = more). Click a bar to see that year\'s holes on the map, a dot for that year\'s reports, or anywhere in a year\'s column for both. Dates of staking aren\'t in the public claim layers we read, so claims are not on this line.</p>';
  }

  // what one year on the timeline holds: its holes (with a map button) and its reports (each a link, with ◎ for its work area)
  function yearBox(d, y, kind) {
    var box = document.getElementById('rk-tl-box'); if (!box) return;
    var hy = (d.drilling.years || []).filter(function (x) { return x[0] === y; })[0], reps = (d.work.list || []).filter(function (r) { return r.year === y; });
    var h = '<button type="button" class="rk-tl-x" aria-label="Close">×</button><h4>' + y + '</h4>';
    if (kind !== 'reports') h += hy ? '<p>' + (hy[1] ? pl(hy[1], 'hole') + ' on the ground' : 'No hole on the ground') + (hy[2] ? ', ' + pl(hy[2], 'hole') + ' within 1 km' : '') + '. <button type="button" class="btn rk-tl-holes" data-year="' + y + '">◎ Show them on the map</button></p>' : '<p>No drill holes dated ' + y + '.</p>';
    if (kind !== 'holes') h += reps.length ? '<ul class="rk-tl-reps">' + reps.map(function (r) { return '<li>' + afri(r.id, 'Report ' + r.id) + (r.work ? ' · ' + esc(r.work) : '') + (r.read ? ' <span class="tag rk-ok">read</span>' : '') + areaBtn(r.id) + '</li>'; }).join('') + '</ul>' : '<p>No reports filed ' + y + '.</p>';
    box.innerHTML = h; box.hidden = false;
  }

  // other holders round the ground, from the holder map (the same blocks as /map's Claims); area counted on a 100 m grid, so "about"
  var holderBook = null;
  function neighbours(d) {
    var box = document.getElementById('rk-near-body'); if (!box) return;
    var R = 2, lat = d.lat, kx = 111.32 * Math.cos(lat * Math.PI / 180), ky = 111.2;
    var b = d.bbox, W = b[0] - R / kx, E = b[2] + R / kx, S = b[1] - R / ky, N = b[3] + R / ky;
    function inside(pt, ring) { var c = false; for (var i = 0, j = ring.length - 1; i < ring.length; j = i++) { var a = ring[i], q = ring[j]; if ((a[1] > pt[1]) !== (q[1] > pt[1]) && pt[0] < (q[0] - a[0]) * (pt[1] - a[1]) / (q[1] - a[1]) + a[0]) c = !c; } return c; }
    function inPoly(pt, rings) { if (!inside(pt, rings[0])) return false; for (var i = 1; i < rings.length; i++) if (inside(pt, rings[i])) return false; return true; }
    // the ground as [lon, lat] rings, and its vertices for distance
    var ground = d.outline.map(function (p) { return p.map(function (r) { return r.map(function (x) { return [x[1], x[0]]; }); }); }), verts = [].concat.apply([], [].concat.apply([], ground));
    function kmTo(pt) {
      if (ground.some(function (p) { return inPoly(pt, p); })) return 0;
      var m = 1e9; verts.forEach(function (v) { var dx = (v[0] - pt[0]) * kx, dy = (v[1] - pt[1]) * ky, k = dx * dx + dy * dy; if (k < m) m = k; }); return Math.sqrt(m);
    }
    var list = holderBook ? Promise.resolve(holderBook) : fetch('/api/geo/holders/list', { credentials: 'same-origin' }).then(function (r) { if (r.status !== 200) throw 0; return r.json(); }).then(function (x) { holderBook = {}; holderBook.built = x.built; x.holders.forEach(function (h) { holderBook[h.i] = h; }); return holderBook; });
    list.then(function (book) {
      return fetch('/api/geo/holders?bbox=' + [W, S, E, N].map(function (v) { return v.toFixed(4); }).join(',') + '&z=14&v=' + encodeURIComponent(book.built), { credentials: 'same-origin' }).then(function (r) { if (r.status !== 200) throw 0; return r.json(); }).then(function (gj) { return [book, gj]; });
    }).then(function (x) {
      var book = x[0], feats = x[1].features.map(function (f) {
        var polys = f.geometry.type === 'Polygon' ? [f.geometry.coordinates] : f.geometry.coordinates, bb = [180, 90, -180, -90];
        polys.forEach(function (p) { p[0].forEach(function (c) { bb[0] = Math.min(bb[0], c[0]); bb[1] = Math.min(bb[1], c[1]); bb[2] = Math.max(bb[2], c[0]); bb[3] = Math.max(bb[3], c[1]); }); });
        return { h: f.properties.h, polys: polys, bb: bb };
      });
      var step = 0.1, nx = Math.ceil((E - W) * kx / step), ny = Math.ceil((N - S) * ky / step), cellHa = step * step * 100, by = {};
      for (var i = 0; i < nx; i++) for (var j = 0; j < ny; j++) {
        var pt = [W + (i + .5) * step / kx, S + (j + .5) * step / ky], km = kmTo(pt);
        if (km === 0 || km > R) continue;
        for (var k = 0; k < feats.length; k++) {
          var f = feats[k]; if (pt[0] < f.bb[0] || pt[0] > f.bb[2] || pt[1] < f.bb[1] || pt[1] > f.bb[3]) continue;
          if (f.polys.some(function (p) { return inPoly(pt, p); })) { var o = by[f.h] = by[f.h] || { h: f.h, ha: 0, km: 9 }; o.ha += cellHa; o.km = Math.min(o.km, km); break; }
        }
      }
      var rows = Object.keys(by).map(function (k) { return by[k]; }).sort(function (a, b) { return b.ha - a.ha; });
      var tk = document.getElementById('rk-near-take');
      if (!rows.length) { tk.textContent = 'No other held ground within 2 km on the holder map.'; box.innerHTML = ''; return; }
      function nm(o) { var h = book[o.h]; return h ? (h.type === 'private' ? 'Private holder' : h.name) : 'Holder not known'; }
      function col(o) { var h = book[o.h]; return h ? h.colour : '#888'; }
      var held = rows.reduce(function (s, o) { return s + o.ha; }, 0);
      tk.innerHTML = pl(rows.length, 'holder') + ' within 2 km, about ' + n(Math.round(held)) + ' ha in all. Largest: <b>' + esc(nm(rows[0])) + '</b> (about ' + n(Math.round(rows[0].ha)) + ' ha).';
      box.innerHTML = '<table><tr><th>Holder</th><th class="num">About ha within 2 km</th><th class="num">Nearest</th></tr>' + rows.slice(0, 12).map(function (o) {
        return '<tr><td><span class="rk-sw" style="background:' + esc(col(o)) + '"></span>' + esc(nm(o)) + '</td><td class="num">' + n(Math.round(o.ha)) + '</td><td class="num">' + (o.km < 0.1 ? 'touching' : o.km.toFixed(1) + ' km') + '</td></tr>';
      }).join('') + '</table>' + (rows.length > 12 ? '<p class="rk-note">and ' + (rows.length - 12) + ' more.</p>' : '') +
        '<p class="rk-note">From the holder map (MLAS, built ' + esc(day(book.built)) + '), not asked live; area counted on a 100 m grid, so it is about. Ground inside this report is left out. People are never named.</p>';
    }).catch(function () { var s = document.getElementById('rk-s-near'), l = out.querySelector('.rk-toc a[data-to="rk-s-near"]'); if (s) s.remove(); if (l) l.remove(); });
  }

  // the same point at 0.5, 1 and 2 km (rank page only; each size is a full report, so up to a minute)
  function compareSizes(d) {
    var box = document.getElementById('rk-cmp-body'); if (!box) return;
    var sizes = [0.5, 1, 2], q = d.query;
    box.innerHTML = '<p class="rk-wait">Making the other sizes… (up to a minute: MLAS is slow)</p>';
    Promise.all(sizes.map(function (km) {
      if (Math.abs(km - d.radiusKm) < 1e-9) return Promise.resolve(d);
      return fetch('/api/rank?q=' + encodeURIComponent(q) + '&r=' + km, { credentials: 'same-origin' }).then(function (r) { return r.json(); }).catch(function () { return { error: 'did not load' }; });
    })).then(function (reps) {
      function best(x) { var gs = mergeAssays(x.read.filter(function (y) { return !y.edge; }), function (y) { return y.gold; }); return gs[0]; }
      var rowsDef = [
        ['Area', function (x) { return n(x.ha) + ' ha'; }],
        ['What\'s been found', function (x) { return x.rating ? chip(x.rating.grade, x.rating.score) + ' <small>' + esc(x.rating.record.name || 'a record') + (x.rating.basis === 'near' ? ', ' + x.rating.record.km + ' km away' : ', on it') + '</small>' : '–'; }],
        ['What the geology offers', function (x) { return x.geoGrade ? '<b>' + x.geoGrade.grade + '</b> <small>top ' + x.geoGrade.top + '% for ' + esc(x.geoGrade.family.toLowerCase()) + '</small>' : '–'; }],
        ['Mineral records on it', function (x) { return String(x.records.on); }],
        ['Drill holes on it', function (x) { return n(x.drilling.on.count) + (x.drilling.on.last ? ' <small>last ' + x.drilling.on.last + '</small>' : ''); }],
        ['Best heat-map square', function (x) { return x.heat && x.heat.cells ? 'top ' + topPct(x.heat.best) + '%' : '–'; }],
        ['Reports touching it', function (x) { return n(x.work.files); }],
        ['Best gold figure read', function (x) { var b = best(x); return b ? '~' + gptText(b.gpt) + ' g/t' + (b.on ? '' : ' <small>place not confirmed</small>') : '–'; }],
        ['Pieces of tenure', function (x) { return n(x.tenure.count); }],
      ];
      box.innerHTML = '<table class="rk-cmp"><tr><th></th>' + sizes.map(function (km, i) { return '<th class="num">' + km + ' km' + (Math.abs(km - d.radiusKm) < 1e-9 ? ' <small>(this report)</small>' : ' <a href="' + pageUrl(q, km) + '">open</a>') + '</th>'; }).join('') + '</tr>' +
        rowsDef.map(function (rd) { return '<tr><td>' + rd[0] + '</td>' + reps.map(function (x) { return '<td class="num">' + (x.error ? '<small>' + esc(x.error) + '</small>' : rd[1](x)) + '</td>'; }).join('') + '</tr>'; }).join('') + '</table>' +
        '<p class="rk-note">A grade that holds as the circle grows means the good record is close by; one that only appears at 2 km comes from further away.</p>';
    });
  }
  var SHORT = { '"Where to look" heat map': 'Heat map', 'Mineral records on and around it': 'Mineral records', 'Work filed with the province': 'Work filed', 'Results read from those reports': 'Results read', 'How this report was made': 'Sources', 'Neighbours within 2 km': 'Neighbours', 'Compare sizes': 'Compare sizes' };
  // the report's ground in 3D (2026-12-24, Graham: "pre program 3d viewers for each of the properties tied to each report", "light weight"): only a link with the
  // box set (ground + 0.5 km, at most 10 km a side round its middle, Terrain.ParseBox's limit), nothing fetched or stored ahead. Signed-in rank page only:
  // /demo and /r/{token} visitors can't open 3D.
  function url3d(d) {
    if (!/^\/map\/rank/i.test(location.pathname) || !d.bbox) return '';
    var b = d.bbox, cx = (b[0] + b[2]) / 2, cy = (b[1] + b[3]) / 2, k = 111.2, cl = Math.cos(cy * Math.PI / 180);
    var hw = Math.min(4.95, (b[2] - b[0]) * k * cl / 2 + 0.5) / (k * cl), hh = Math.min(4.95, (b[3] - b[1]) * k / 2 + 0.5) / k;
    var name = d.unit ? d.unit.name : d.township ? d.township + (/township/i.test(d.township) ? '' : ' township') : 'Report ground';
    return '/map/3d?box=' + [cx - hw, cy - hh, cx + hw, cy + hh].map(function (v) { return v.toFixed(4); }).join(',') + '&t=' + encodeURIComponent(name + ' (Rank report)') + olParam(d.outline, cy);
  }
  // the report's outline for the 3D link (ob-rank3d.js draws it): rings as "lon,lat;…" split by "|", simplified (Douglas-Peucker) until the whole is
  // under ~400 points, so the link stays short. d.outline = polygons of rings of [lat, lon].
  function olParam(outline, lat) {
    if (!outline || !outline.length) return '';
    var kx = 111.32 * Math.cos(lat * Math.PI / 180), ky = 111.2;
    function dp(pts, tol) {
      if (pts.length < 3) return pts;
      var keep = new Array(pts.length); keep[0] = keep[pts.length - 1] = true;
      (function rec(i, j) {
        var ax = pts[i][1] * kx, ay = pts[i][0] * ky, bx = pts[j][1] * kx, by = pts[j][0] * ky, L = Math.hypot(bx - ax, by - ay), m = -1, at = -1;
        for (var k = i + 1; k < j; k++) {
          var px = pts[k][1] * kx, py = pts[k][0] * ky, dd = L === 0 ? Math.hypot(px - ax, py - ay) : Math.abs((bx - ax) * (ay - py) - (ax - px) * (by - ay)) / L;
          if (dd > m) { m = dd; at = k; }
        }
        if (m > tol) { keep[at] = true; rec(i, at); rec(at, j); }
      })(0, pts.length - 1);
      return pts.filter(function (p, i) { return keep[i]; });
    }
    var rings = [].concat.apply([], outline), out, tol = 0.005;   // km
    for (var t = 0; t < 12; t++, tol *= 2) {
      out = rings.map(function (r) { return dp(r, tol); }).filter(function (r) { return r.length >= 3; });
      if (out.reduce(function (s, r) { return s + r.length; }, 0) <= 400) break;
    }
    return '&ol=' + out.map(function (r) { return r.map(function (p) { return p[1].toFixed(5) + ',' + p[0].toFixed(5); }).join(';'); }).join('|');
  }
  function draw(d) {
    var toc = [];
    function sec(id, title, take) { toc.push([id, title]); return '<section id="' + id + '" class="rk-sec"><h3>' + title + '</h3>' + (take ? '<p class="rk-take">' + take + '</p>' : ''); }
    function tile(to, big, label, sub, tone, hint) { return '<a class="rk-tile' + (tone ? ' rk-t-' + tone : '') + '" href="#' + to + '" data-to="' + to + '"><b>' + big + '</b><span>' + label + '</span>' + (sub ? '<small>' + sub + '</small>' : '') + (hint ? '<em>' + hint + '</em>' : '') + '</a>'; }

    var r = d.rating, g = d.geology, t = d.tenure, hs = holdersOf(t.pieces), rec = d.records, on = d.drilling.on, nr = d.drilling.near, w = d.work;
    var mines = rec.list.filter(function (m) { return /mine/i.test(m.status || ''); });
    var main = d.read.filter(function (x) { return !x.edge; }), edge = d.read.filter(function (x) { return x.edge; });
    var gold = mergeAssays(main, function (x) { return x.gold; }), goldEdge = mergeAssays(edge, function (x) { return x.gold; }), low = mergeAssays(d.read, function (x) { return x.lowGold; });
    var lowCount = d.read.reduce(function (s, x) { return s + (x.lowCount || 0); }, 0);
    var repeats = gold.filter(function (x) { return x.items.length > 1; });
    var best = gold[0];

    var h = '<div class="rk-tools">' + (url3d(d) ? '<a class="btn" href="' + url3d(d) + '" target="_blank" rel="noopener" title="Opens this ground in 3D. Nothing is made ahead: a first visit to new ground fetches the terrain from Ontario (1-3 min).">3D view</a>' : '') +
      '<button class="btn" type="button" onclick="window.print()">Print / save as PDF</button><button class="btn" type="button" id="rk-copy">Copy link</button></div>';
    h += '<h2>' + esc(d.unit ? d.unit.name : d.township ? d.township + (/township/i.test(d.township) ? '' : ' township') : 'Property report') + '</h2>';
    if (d.unit) h += '<p class="rk-unit">' + (d.unit.kind === 'part' ? 'A ~20 km part (' + esc(d.unit.part) + ') of a bigger property: <a href="/map/ranks?whole=' + encodeURIComponent(d.unit.whole) + '">see every part and its letters</a> · ' : '') +
      (d.unit.kind === 'private' ? 'Ground held by a private person (never named). ' : '') + 'Made ahead from our tables and the daily claim list (no live MLAS question). <a href="/map/ranks">All properties ›</a></p>';
    h += '<p class="rk-sub">' + esc(d.asked) + ' · ' + n(d.ha) + ' ha · centre ' + d.lat + ', ' + d.lon + (d.district ? ' · ' + esc(d.district) + ' district' : '') +
      ' · made ' + day(d.made) + ' <span class="rk-draft">FIRST DRAFT</span></p>';
    if (d.missing && d.missing.length) h += '<p class="rk-warn">Not found in MLAS today, so left out: ' + esc(d.missing.join(', ')) + '.</p>';

    // ---------- 1. summary: grade badge, plain headline, tiles ----------
    toc.push(['rk-s-sum', 'Summary']);
    h += '<section id="rk-s-sum" class="rk-sec rk-first">';
    // two letters (2026-12-24, Graham: "one grade for what shows, and one for what could be"): what has been found, and what the geology offers
    var gg = d.geoGrade, far = d.far;
    var badge = r ? (r.basis === 'near' ? 'Top ' + r.top + '% of Ontario<br><em>from a record ' + r.record.km + ' km away</em>' : 'Top ' + r.top + '% of Ontario<br><em>from a record on the ground</em>')
      : 'None yet<br><em>' + (far ? 'nearest graded: ' + far.grade + ', ' + far.km + ' km away' : 'nothing graded within 5 km') + '</em>';
    var geoBadge = gg ? 'Top ' + gg.top + '% for ' + esc(gg.family.toLowerCase()) + '<br><em>on geology alone</em>' : 'Not read<br><em>no geology here yet</em>';
    h += '<div class="rk-head"><div class="rk-grades">' +
      '<div class="rk-grade rk-g' + (r ? r.grade : 'N') + '"><i>What\'s been found</i><b>' + (r ? r.grade : '–') + '</b><span>' + badge + '</span></div>' +
      '<div class="rk-grade rk-geo rk-g' + (gg ? gg.grade : 'N') + '"><i>What the geology offers</i><b>' + (gg ? gg.grade : '–') + '</b><span>' + geoBadge + '</span></div>' +
      '</div><div class="rk-sum">';
    var geoLine = gg ? '<p><b>What the geology offers: ' + gg.grade + '.</b> On geology alone it looks best for <b>' + esc(gg.family.toLowerCase()) + '</b>: as good as or better than <b>' + gg.pct + '%</b> of Ontario\'s ' + n(gg.of) +
      ' graded ' + esc(gg.family.toLowerCase()) + ' records on the same four lines (mines nearby, host rock, fault, rock contact).</p>' : '';
    var geoAbout = '<details class="rk-about"><summary>ⓘ About the geology letter</summary><p class="rk-note">It rates the ground, not a find: the four lines that need no showing, at the best of up to 49 points on the ground. ' +
      'Its letter is the one held by the record standing at the same place on Ontario\'s whole graded list, so the two letters use the same A–E bands. It is weaker than a found grade: most ground with good geology holds no deposit.</p></details>';
    if (r) {
      var what = esc(STATUS[r.record.status] || r.record.status) + (r.record.primary ? ', ' + esc(r.record.primary) : '');
      h += r.basis === 'near'
        ? '<p class="rk-lead">Grade <b>' + r.grade + '</b> comes from <b>' + esc(r.record.name || 'a record named after a person') + '</b>, the best graded record within 1 km (' + what + ', ' + r.record.km + ' km away). Nothing graded is on the ground itself.</p>'
        : '<p class="rk-lead">Grade <b>' + r.grade + '</b> comes from <b>' + esc(r.record.name || 'a record named after a person') + '</b>, the best graded record on this ground (' + what + ').</p>';
      h += '<p>Score ' + r.score + ' of 100 (potential ' + r.potential + ', practical ' + r.practical + ') · place <b>' + n(r.rank) + ' of ' + n(r.of) + '</b> graded spots in Ontario <span class="muted">(showings of the same metal within 500 m of each other count once)</span>.</p>';
      h += '<details class="rk-about"><summary>ⓘ About this grade</summary><p class="rk-note">Our first-draft grading table, built ' + day(r.built) + ' from public records. It has not been reviewed by a geologist.' +
        (r.basis === 'near' ? ' Because the record is next door, not on the ground, read it as a guide to the neighbourhood only.' : '') + '</p>' +
        (r.record.why && r.record.why.length ? '<p class="rk-note"><b>Why ' + esc(r.record.name || 'this record') + ' got its grade:</b></p><ul class="rk-note">' + r.record.why.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') + '</ul>' : '') + '</details>';
      h += geoLine + (gg ? geoAbout : '');
    } else {
      h += '<p class="rk-lead"><b>Nothing graded has been found on this ground or within 1 km yet.</b> ' +
        (far ? 'The nearest graded record is <b>' + esc(far.record.name || 'a record named after a person') + '</b>, ' + far.km + ' km away, grade <b>' + far.grade + '</b> (top ' + far.top + '% of Ontario): a guide to the neighbourhood, not to this ground.'
          : 'No graded record within 5 km either.') + '</p>' +
        (geoLine || '<p>The facts below still show what is on file.</p>') + (gg ? geoAbout : '');
    }
    h += '</div></div>';

    var tiles = [];
    var nextDue = hs.reduce(function (m, x) { return x.due && (!m || x.due < m) ? x.due : m; }, null);
    tiles.push(tile('rk-s-rec', mines.length ? String(mines.length) : String(rec.count), mines.length ? 'past or present mine' + (mines.length === 1 ? '' : 's') + ' within 5 km' : 'mineral records within 5 km', rec.on ? rec.on + ' on the ground' : 'none on the ground', mines.length ? 'good' : '', mines.length ? 'Mines nearby: these rocks have made ore before.' : 'No mine nearby on the record.'));
    if (g.fault) tiles.push(tile('rk-s-geo', g.fault.m === 0 ? 'Crosses' : n(g.fault.m) + ' m', g.fault.m === 0 ? 'a mapped fault crosses it' : 'to the nearest mapped fault', g.read && g.read[0] ? 'geology best for ' + esc(g.read[0].name.toLowerCase()) : '', g.fault.m < 1000 ? 'good' : '', g.fault.m <= 500 ? 'Close: gold often follows faults.' : g.fault.m < 2000 ? 'Fairly close.' : 'Far for a gold target.'));
    if (d.heat && d.heat.cells) tiles.push(tile('rk-s-heat', 'Top ' + topPct(d.heat.best) + '%', 'best heat-map square in its belt', d.heat.top10 + '% of its squares in the top 10%', d.heat.best >= 90 ? 'good' : '', 'Better than ' + d.heat.best + '% of the belt\'s squares.'));
    tiles.push(tile('rk-s-drill', String(on.count), 'drill hole' + (on.count === 1 ? '' : 's') + ' on the ground', on.count ? (on.last ? 'last in ' + on.last : '') + (on.since2000 ? ', ' + on.since2000 + ' since 2000' : '') : nr.count + ' within 1 km', on.count && !on.since2000 ? 'warn' : '', !on.count ? 'Untested on the public record.' : on.deepest && on.deepest < 100 ? 'Shallow and old: deeper is untested.' : on.since2000 ? 'Tested recently.' : 'Tested, but not since 2000.'));
    if (best) tiles.push(tile('rk-s-read', '~' + gptText(best.gpt) + ' g/t', 'best gold figure read', best.on ? 'on this ground' : 'place not confirmed', best.on ? 'good' : 'warn', best.gpt >= 5 ? 'High grade, if it is confirmed.' : best.gpt >= 1 ? 'Ore grade in bulk, if confirmed.' : 'Low grade.'));
    tiles.push(d.quick ? tile('rk-s-hold', '…', 'pieces of tenure', 'asking MLAS') : tile('rk-s-hold', String(t.count), 'piece' + (t.count === 1 ? '' : 's') + ' of tenure', t.count ? pl(hs.length, 'holder') + (nextDue ? ', next due ' + esc(day(nextDue)) + ' (' + daysLeft(nextDue) + ')' : '') : 'none on MLAS today', nextDue && daysTo(nextDue) <= 90 ? 'warn' : '', t.count ? 'Held ground must be bought or optioned.' : 'Not held today: check if it is open.'));
    // more cards (2026-12-24, Graham: "More bullet points. Cards ect"): all from data every report already carries, so stored reports get them too
    if (!d.quick && nextDue) { var dl = daysTo(nextDue); tiles.push(tile('rk-s-hold', dl < 0 ? 'Past' : n(dl), dl < 0 ? 'next claim was due ' + esc(day(nextDue)) : 'day' + (dl === 1 ? '' : 's') + ' until a claim is due', dl < 0 ? '' : esc(day(nextDue)), dl <= 90 ? 'warn' : '', dl <= 365 ? 'Holder must file work or pay, or it lapses.' : 'No claim due within a year.')); }
    if (nr.count || on.count) tiles.push(tile('rk-s-drill', n(nr.count), 'drill hole' + (nr.count === 1 ? '' : 's') + ' within 1 km', nr.count ? (nr.last ? 'last in ' + nr.last : '') + (nr.metres ? (nr.last ? ' · ' : '') + n(nr.metres) + ' m drilled' : '') : '', nr.count ? 'good' : '', nr.count ? 'Neighbours have drilled close by.' : 'Nobody has drilled close by.'));
    var workLast = w.years && w.years.length ? w.years[w.years.length - 1][0] : null;
    tiles.push(tile('rk-s-work', n(w.files), 'work report' + (w.files === 1 ? '' : 's') + ' filed on the ground', w.files ? (workLast ? 'latest ' + workLast + ' · ' : '') + n(w.readCount) + ' read by Ore Brain' : 'none on file', w.files && workLast && workLast < 2000 ? 'warn' : w.files ? 'good' : '', !w.files ? 'No exploration filed here.' : workLast >= 2015 ? 'Worked recently.' : workLast >= 2000 ? 'Worked since 2000.' : 'Not worked since ' + workLast + '.'));
    var rock0 = g.rocks && g.rocks[0];
    if (rock0) tiles.push(tile('rk-s-geo', Math.round(rock0.pct) + '%', esc((rock0.rock || rock0.name).toLowerCase()), esc(rock0.name) + (rock0.eon ? ' · ' + esc(rock0.eon) : ''), /maficvolc|ultramafic|ironfm|felsicvolc/.test(rock0.group) ? 'good' : '', g.rocks.length > 1 ? (g.rocks.length - 1) + ' other rock' + (g.rocks.length === 2 ? '' : 's') + ' on the ground.' : 'One rock across the ground.'));
    var nearRec = rec.list.filter(function (x) { return !x.on; })[0];
    if (nearRec && !rec.on) tiles.push(tile('rk-s-rec', nearRec.km + ' km', 'to the nearest mineral record', esc(nearRec.name || 'unnamed') + (nearRec.primary ? ' · ' + esc(nearRec.primary) : ''), nearRec.km <= 1 ? 'good' : '', esc(nearRec.status || '')));
    if (rec.on) tiles.push(tile('rk-s-rec', n(rec.on), 'mineral record' + (rec.on === 1 ? '' : 's') + ' on the ground', n(rec.count) + ' within 5 km', 'good', 'Something was found right here.'));
    tiles.push(tile('rk-s-sum', n(d.ha) + ' ha', 'ground in this report', d.district ? esc(d.district) + ' district' : '', '', d.ha < 50 ? 'Small: room for one target.' : d.ha < 500 ? 'Room for a few targets.' : 'Big: room for many targets.'));
    h += '<div class="rk-tiles">' + tiles.join('') + '</div>';

    // more bullets, the same way: the server's points first, then these
    var plus = d.plus.slice(), minus = d.minus.slice();
    if (rec.count) plus.push(pl(rec.count, 'mineral record') + ' within 5 km' + (rec.on ? ', ' + rec.on + ' on the ground' : ''));
    if (nr.count && !on.count) plus.push(n(nr.count) + ' drill holes within 1 km' + (nr.last ? ' (last in ' + nr.last + ')' : '') + ': the ground next door has been tested');
    if (nr.metals && nr.metals.length) plus.push('Holes nearby were logged for ' + nr.metals.slice(0, 4).map(function (m) { return m.name; }).join(', '));
    // one name per firm: the same firm is often spelt two ways in the drill-hole table (Metals Creek Resources Corp / Metal Creek Resc)
    var seenF = {}, firms = (nr.firms || []).filter(function (f) { var k = f.name.toLowerCase().replace(/[^a-z]/g, '').replace(/s/g, '').slice(0, 8); return seenF[k] ? false : (seenF[k] = true); });
    if (firms.length) plus.push('Drilled nearby by ' + firms.slice(0, 3).map(function (f) { return f.name; }).join(', '));
    if (w.files) plus.push(pl(w.files, 'work report') + ' filed on the ground' + (workLast ? ', the latest in ' + workLast : ''));
    if (best && best.on) plus.push('Gold figure of about ' + gptText(best.gpt) + ' g/t read from a report on this ground');
    if (d.heat && d.heat.cells && d.heat.top10 >= 50) plus.push(d.heat.top10 + '% of its heat-map squares are in the top 10% of the belt');
    if (g.faults > 1) plus.push(g.faults + ' mapped faults cross the ground');
    if (nextDue && daysTo(nextDue) >= 0 && daysTo(nextDue) <= 365) plus.push('A claim falls due in ' + n(daysTo(nextDue)) + ' days (' + day(nextDue) + '): if the holder lets it go, it opens');
    if (t.count) minus.push('Held by ' + pl(hs.length, 'holder') + ': it must be bought or optioned');
    if (!w.files) minus.push('No work report filed on the ground');
    else if (workLast && workLast < 2000) minus.push('No work filed on the ground since ' + workLast);
    if (w.files > w.readCount) minus.push((w.files - w.readCount) + ' of ' + w.files + ' reports not read by Ore Brain yet');
    if (!nr.count && !on.count) minus.push('No drill hole within 1 km either');
    if (!rec.count) minus.push('No mineral record within 5 km');
    if (d.ha < 50) minus.push('Small ground (' + n(d.ha) + ' ha): room for about one target');
    if (!d.heat || !d.heat.cells) minus.push('No heat map here yet');

    if (plus.length || minus.length) h += '<div class="rk-pm"><div class="rk-plus"><h4>In its favour</h4><ul>' + (plus.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') || '<li>Nothing stands out</li>') +
      '</ul></div><div class="rk-minus"><h4>Against, or still unknown</h4><ul>' + (minus.map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') || '<li>Nothing stands out</li>') + '</ul></div></div>';
    h += gaps(d, best, lowCount);
    h += '<div id="rk-map"></div><p class="rk-note">Yellow outline: the ground in this report. Switch layers at the top right: heat-map squares, report work areas, bedrock, drill holes (dark = on the ground), mineral records (diamonds, coloured by grade), claims today. The ◎ buttons in the tables below show a place here.</p>';
    h += '</section>';

    // ---------- who holds it ----------
    var holdTake = d.quick ? 'Asking the province\'s claims service (MLAS): this part fills in by itself.' : !t.count ? 'No claim, lease, patent or licence on MLAS here today.'
      : hs.length === 1 ? 'All ' + pl(t.count, 'piece') + ' held by one holder (' + esc(hs[0].name) + ')' + (hs[0].due ? '; next claim due ' + esc(day(hs[0].due)) + ', ' + daysLeft(hs[0].due) + '.' : '.')
      : pl(t.count, 'piece') + ' among ' + hs.length + ' holders; the largest is ' + esc(hs[0].name) + ' with ' + hs[0].pieces + '.';
    h += sec('rk-s-hold', 'Who holds it', '<span id="rk-hold-take">' + holdTake + '</span>');
    if (d.quick) h += '<div id="rk-prog-hold"></div>';
    else if (!t.count) h += '<p>That does not make it open for staking: check the province\'s staking grid and any withdrawal or park first.</p>';
    else h += '<table><tr><th>Holder</th><th class="num">Pieces</th><th>Kinds</th><th>Next claim due</th><th class="num">Days left</th></tr>' + hs.slice(0, 12).map(function (x) {
        return '<tr><td>' + esc(x.name) + '</td><td class="num">' + x.pieces + '</td><td>' + esc(Object.keys(x.kinds).map(function (k) { return x.kinds[k] + ' ' + k + (x.kinds[k] === 1 ? '' : 's'); }).join(', ')) + '</td><td>' + esc(day(x.due)) + '</td><td class="num">' + (x.due ? (daysTo(x.due) < 0 ? 'past' : daysTo(x.due).toLocaleString()) : '') + '</td></tr>';
      }).join('') + '</table>' + (hs.length > 12 ? '<p class="rk-note">and ' + (hs.length - 12) + ' more holders.</p>' : '') + '<p class="rk-note">Per MLAS read ' + day(t.read) + '. People are never named.</p>';
    h += '</section>';
    h += sec('rk-s-near', 'Neighbours within 2 km', '<span id="rk-near-take">Reading the holder map…</span>') + '<div id="rk-near-body"></div></section>';

    // ---------- mineral records: grade chips, split by distance, first 8 shown ----------
    var bestNear = rec.list.filter(function (m) { return m.grade; }).sort(function (a, b) { return (a.rank || 1e9) - (b.rank || 1e9); })[0];
    var recTake = (rec.on ? pl(rec.on, 'record') + ' on the ground' : 'Nothing on the ground') + ', ' + (rec.count - rec.on) + ' within 5 km' +
      (mines.length ? ', including ' + pl(mines.length, 'past or present mine') : '') + '.' + (bestNear ? ' Best graded: ' + esc(bestNear.name || 'a record named after a person') + ' (' + bestNear.grade + ', ' + (bestNear.on ? 'on it' : bestNear.km + ' km') + ').' : '');
    h += sec('rk-s-rec', 'Mineral records on and around it', recTake);
    if (rec.list.length) {
      var band = null, shown = 0;
      h += '<table class="rk-recs rk-cut" id="rk-rec-t"><tr><th>Name</th><th>Status</th><th>Metals</th><th class="num">Distance</th><th>Grade</th><th class="num">Ontario place</th></tr>' + rec.list.map(function (m, i) {
        var b = m.on ? 'On the ground' : m.km <= 1 ? 'Within 1 km' : m.km <= 2 ? '1 to 2 km' : '2 to 5 km', row = '';
        var more = i >= 8 ? ' rk-more' : '';
        if (b !== band) { band = b; row += '<tr class="rk-band' + more + '"><td colspan="6">' + b + '</td></tr>'; }
        return row + '<tr class="' + (m.on ? 'on' : '') + more + '"><td>' + (m.name ? link(m.link, m.name) : '<span class="muted">' + link(m.link, 'Named after a person') + '</span>') + fly(m.lat, m.lon, m.name || 'Named after a person') + (m.stop ? '<span class="tag">' + esc(m.stop) + '</span>' : '') + '</td><td>' + esc(STATUS[m.status] || m.status) +
          '</td><td>' + esc([m.primary, m.secondary].filter(Boolean).join('; ')) + '</td><td class="num">' + (m.on ? 'on it' : m.km < 0.05 ? 'at the edge' : m.km + ' km') + '</td><td class="nw">' + chip(m.grade, m.score) +
          '</td><td class="num">' + (m.rank ? n(m.rank) + (m.under ? '*' : '') : '') + '</td></tr>';
      }).join('') + '</table>' + (rec.list.length > 8 ? '<button type="button" class="btn rk-showall" data-for="rk-rec-t">Show all ' + rec.list.length + '</button>' : '') +
        (rec.list.some(function (m) { return m.under; }) ? '<p class="rk-note">* Ranked together with a better record of the same metal within 500 m.</p>' : '') +
        (rec.count > rec.list.length ? '<p class="rk-note">Nearest ' + rec.list.length + ' of ' + rec.count + ' listed. Source: Mineral Deposit Inventory.</p>' : '<p class="rk-note">Source: Mineral Deposit Inventory.</p>');
    }
    h += '</section>';

    // ---------- geology: one stacked bar for rock, bars per metal family ----------
    var gTop = g.read && g.read[0], rock0 = g.rocks[0];
    h += sec('rk-s-geo', 'Geology', (gTop ? 'Strongest for <b>' + esc(gTop.name.toLowerCase()) + '</b>: better than ' + gTop.pct + '% of Ontario on geology alone. ' : '') +
      (rock0 ? 'Mostly ' + esc((rock0.rock || rock0.name).toLowerCase()) + ' (' + rock0.pct + '%)' : 'No bedrock mapped here in our copy') + (g.fault ? (g.fault.m === 0 ? '; a mapped fault crosses it.' : '; nearest fault ' + n(g.fault.m) + ' m.') : '; no mapped fault within 5 km.'));
    if (g.rocks.length) h += '<div class="rk-stack">' + g.rocks.map(function (x) { return '<i style="width:' + x.pct + '%;background:' + (ROCK[x.group] || rockColour(x.name)) + '" title="' + esc((x.rock || '') + ' · ' + x.pct + '%') + '"></i>'; }).join('') + '</div>' +
      '<ul class="rk-key">' + g.rocks.map(function (x) { return '<li><i style="background:' + (ROCK[x.group] || rockColour(x.name)) + '"></i>' + esc(x.rock || x.name) + ' <small>' + esc(x.name) + '</small> <b>' + x.pct + '%</b></li>'; }).join('') + '</ul>' +
      '<p class="rk-note">OGS bedrock map, about 1:250,000: a map this scale shows only the larger rock units and faults.' + (g.fault && g.fault.label ? ' Nearest fault: ' + esc(g.fault.label) + '.' : '') + '</p>';
    if (g.read && g.read.length) h += '<h4 class="rk-h4">Geology alone, by metal <small>(better than this share of Ontario\'s graded records of that metal)</small></h4><div class="rk-metals">' + g.read.map(function (x) {
      return '<details><summary><span class="rk-mname">' + esc(x.name) + '</span>' + bar(x.pct, x.pct >= 90 ? '#1b7a3a' : x.pct >= 75 ? '#b58a00' : '#9aa5b1') + '<span class="rk-mpct">' + x.pct + '%</span><small class="rk-mscore">score ' + x.score + '</small></summary>' +
        '<p class="rk-note">Best point ' + x.lat + ', ' + x.lon + ': ' + esc(x.why.join('; ')) + '.</p></details>';
    }).join('') + '</div><p class="rk-note">The grading table\'s four geology lines (mines nearby, host rock, fault, rock contact) at the best point on the ground. Click a row for the point and why.</p>';
    h += '</section>';

    // ---------- heat map: takeaway first, the test behind a fold ----------
    if (d.heat && d.heat.cells) {
      h += sec('rk-s-heat', '"Where to look" heat map', 'Best ' + d.heat.cellM + ' m square: <b>top ' + topPct(d.heat.best) + '%</b> of the belt. Average square: top ' + topPct(d.heat.mean) + '%.');
      h += '<div class="rk-heatrow"><div class="rk-heatwrap"><div id="rk-heatmap" class="rk-heatmap" role="region" aria-label="Heat-map squares on this ground"></div>' + heatPicture(d) + '</div><div class="rk-tiles rk-tiles-sm">' + tile('rk-s-heat', String(d.heat.cells), 'squares on this ground') + tile('rk-s-heat', d.heat.top10 + '%', 'of them in the belt\'s top 10%') + tile('rk-s-heat', 'Top ' + topPct(d.heat.best) + '%', 'best square') + '</div></div>' +
        '<p class="rk-note">Darker = better: <span class="rk-sw" style="background:#1c0010"></span>top 0.1% <span class="rk-sw" style="background:#800026"></span>1% <span class="rk-sw" style="background:#d21e1e"></span>5% <span class="rk-sw" style="background:#f56e1e"></span>10% <span class="rk-sw" style="background:#faaf32"></span>20% <span class="rk-sw" style="background:#ffeb78"></span>40%. Gold outline: the ground. Click a square for its rank and the reasons behind it.</p>';
      h += '<details class="rk-about"><summary>ⓘ How we tested this</summary><p class="rk-note">First draft over ' + esc(d.heat.area) + ' only, trained on ' + d.heat.deposits + ' known gold mines and deposits. ' + esc(d.heat.check || '') + '</p></details>';
    } else if (d.heat) h += sec('rk-s-heat', '"Where to look" heat map', 'No square of the heat map falls on this ground.') + '<p class="rk-note">The heat map (' + esc(d.heat.area) + ') reaches near here but no square falls on this ground.</p>';
    else h += sec('rk-s-heat', '"Where to look" heat map', 'Not built for this part of Ontario yet.') + '<p class="rk-note">So far it covers only the Ontario part of the Abitibi belt (Timmins to Kirkland Lake and Larder Lake, down to Shining Tree).</p>';
    h += '</section>';

    // ---------- drilling: two tiles ----------
    function holeTile(x, where) {
      if (!x.count) return '<div class="rk-dtile"><b>0</b><span>holes ' + where + '</span><small>none on the public record</small></div>';
      return '<div class="rk-dtile"><b>' + n(x.count) + '</b><span>hole' + (x.count === 1 ? '' : 's') + ' ' + where + '</span><ul>' +
        '<li>' + (x.first ? (x.first === x.last ? 'In ' + x.first : x.first + '–' + x.last) : 'Years not given') + ' · ' + x.since2000 + ' since 2000</li>' +
        '<li>' + (x.metres ? n(x.metres) + ' m in all' : 'Lengths not on record') + (x.deepest ? ' · longest ' + n(x.deepest) + ' m' : '') + '</li>' +
        (x.firms.length ? '<li>Mostly ' + esc(x.firms.map(function (f) { return f.name + ' (' + f.holes + ')'; }).join(', ')) + '</li>' : '') +
        (x.metals.length ? '<li>Elements named: ' + esc(x.metals.map(function (m) { return m.name + ' (' + m.holes + ')'; }).join(', ')) + '</li>' : '') + '</ul></div>';
    }
    var drillTake = !on.count ? 'No drill hole on the public record on the ground' + (nr.count ? '; ' + pl(nr.count, 'hole') + ' within 1 km.' : ', nor within 1 km.')
      : pl(on.count, 'hole') + ' on the ground' + (on.since2000 ? ', ' + on.since2000 + ' since 2000' : on.last ? ', none since ' + on.last : '') + '; ' + nr.count + ' more within 1 km' + (nr.since2000 ? ' (' + nr.since2000 + ' since 2000).' : '.');
    h += sec('rk-s-drill', 'Drilling', drillTake) + '<div class="rk-dtiles">' + holeTile(on, 'on the ground') + holeTile(nr, 'within 1 km outside it') + '</div>' + (d.drilling.dots.length ? '<button type="button" class="btn rk-showall rk-fly" data-holes="1">◎ Show the holes on the map</button>' : '') +
      '<p class="rk-note">Ontario Drill Hole Database. Only holes filed with the province count; grades are not in this index.</p></section>';

    // ---------- work filed: decade strip, kinds as chips, newest list folded ----------
    if (!w.files) h += sec('rk-s-work', 'Work filed with the province', 'No assessment report\'s work area touches this ground.') + '</section>';
    else {
      var newest = w.recent[0], busiest = w.decades.slice().sort(function (a, b) { return b.files - a.files; })[0], maxDec = busiest ? busiest.files : 1;
      h += sec('rk-s-work', 'Work filed with the province', pl(w.files, 'assessment report') + ' touch this ground' + (newest && newest.year ? ', newest ' + esc(newest.year) : '') + (busiest ? '; busiest in the ' + busiest.decade + 's' : '') + '. ' +
        (w.readCount ? w.readCount + ' read by Ore Brain so far.' : 'None read by Ore Brain yet.'));
      h += '<div class="rk-decades">' + w.decades.map(function (x) { return '<div><i style="height:' + Math.max(6, Math.round(56 * x.files / maxDec)) + 'px"></i><b>' + x.files + '</b><span>' + x.decade + 's</span></div>'; }).join('') + '</div>';
      h += '<div class="rk-kinds">' + w.kinds.map(function (x) { return '<span class="tag">' + esc(x.name) + ' <b>' + x.files + '</b></span>'; }).join('') + '</div>';
      h += '<details class="rk-fold"><summary>Newest ' + w.recent.length + ' reports</summary><table><tr><th>Report</th><th>Year</th><th>Work</th><th>For</th></tr>' + w.recent.map(function (x) {
        return '<tr><td>' + afri(x.id) + (x.read ? '<span class="tag">read</span>' : '') + areaBtn(x.id) + '</td><td>' + esc(x.year || '') + '</td><td>' + esc(x.work || '') + '</td><td>' + esc(x.forWho || 'an individual or not given') + '</td></tr>';
      }).join('') + '</table></details></section>';
    }

    // ---------- timeline: holes and reports by year ----------
    var tl = timeline(d);
    if (tl) {
      var hy = d.drilling.years || [], onYears = hy.filter(function (x) { return x[1]; }).map(function (x) { return x[0]; });
      h += sec('rk-s-time', 'Timeline', (onYears.length ? 'Holes on the ground in ' + (onYears.length > 4 ? onYears[0] + '–' + onYears[onYears.length - 1] + ' (' + onYears.length + ' years)' : onYears.join(', ')) + '; ' : 'No hole on the ground; ') +
        (w.files ? 'reports filed ' + (w.years && w.years.length ? w.years[0][0] + '–' + w.years[w.years.length - 1][0] : '') + '.' : 'no reports filed.')) + tl + '</section>';
    }

    // ---------- read results: ONE table, g/t first, a figure in several reports shown once ----------
    var readTake = !d.read.length ? 'None of the reports on this ground has been read yet.'
      : best ? 'Best gold figure read: <b>about ' + gptText(best.gpt) + ' g/t</b> (' + esc(best.lead.g.name || 'sample') + ', ' + esc(best.years) + ')' + (best.on ? ', on this ground.' : '; where it was taken is not confirmed.')
      : 'No gold above trace read with confidence in ' + pl(main.length, 'report') + '.';
    h += sec('rk-s-read', 'Results read from those reports', readTake);
    if (!d.read.length) h += '<p>So there are no grades or drill results in this report yet. We can queue them for reading.</p>';
    else {
      h += '<div class="rk-warn">' + (d.test ? '<b>Test data.</b> ' : '') + 'Read by AI. Open the page before relying on a number. Unless a row says <b>on this ground</b>, where the sample was taken is not confirmed: it may be next door.' +
        (repeats.length ? ' Later reports often reprint older results: each report is its own row; a figure printed again in a later report (or on another page) sits right under the first, marked "same figure".' : '') + '</div>';
      h += gold.length ? assayTable(gold, 10, 'rk-gold-t') : '<p class="rk-note">No gold above trace read with confidence.</p>';
      if (goldEdge.length) h += '<details class="rk-fold"><summary>' + pl(edge.length, 'report') + ' that only touch the edge (' + pl(goldEdge.length, 'figure') + ')</summary><p class="rk-note">Less than 5% of their work area is on this ground, so these results are most likely from next door.</p>' + assayTable(goldEdge, 1000, 'rk-edge-t') + '</details>';
      if (lowCount) h += '<details class="rk-fold"><summary>' + pl(lowCount, 'value') + ' left out: low confidence</summary><p class="rk-note">Hard to read or doubtful on the page. Don\'t use without checking.</p>' + assayTable(low, 1000, 'rk-low-t') + '</details>';
      h += '<details class="rk-fold"><summary>Report by report: what each is about, drill holes named (' + d.read.length + ')</summary>' + d.read.map(function (x) {
        var left = (x.off ? [x.off + (x.off === 1 ? ' result' : ' results') + ' from drill holes that start outside this ground'] : []).concat(x.why || []);
        return '<div class="rk-rrep"><b>' + afri(x.id, 'Report ' + x.id.replace(/-(\d+)$/, ', part $1')) + '</b> <small>' + esc([x.year, x.work, x.pages ? x.pages + ' pages' : '', x.edge ? 'touches the edge only' : ''].filter(Boolean).join(' · ')) + ' · ' + (x.goldCount || 0) + ' gold results read</small>' +
          (x.summary ? '<p>' + esc(x.summary) + ' ' + afriPage(x.id, x.summaryPage) + '</p>' : '') +
          (x.holes && x.holes.length ? '<p><small><b>Drill holes</b> ' + x.holes.map(function (o) { return esc(o.name) + (o.length ? ' (' + esc(o.length) + (o.lu ? ' ' + esc(o.lu) : '') + ')' : '') + ' ' + afriPage(x.id, o.page); }).join(', ') + (x.holeCount > x.holes.length ? ' and ' + (x.holeCount - x.holes.length) + ' more' : '') + '</small></p>' : '') +
          (left.length ? '<p><small>Left out: ' + esc(left.join('; ')) + '.</small></p>' : '') + '</div>';
      }).join('') + '</details>';
    }
    h += '</section>';

    // ---------- the same point at other sizes (rank page, lat/long only) ----------
    if (form && d.radiusKm && !d.quick) h += sec('rk-s-cmp', 'Compare sizes', 'The same point at 0.5, 1 and 2 km: does the picture hold as the circle grows?') +
      '<div id="rk-cmp-body"><button type="button" class="btn rk-cmp-go">Make the 0.5, 1 and 2 km reports</button> <span class="rk-note">Up to a minute: each size asks MLAS.</span></div></section>';

    // ---------- method + sources ----------
    h += sec('rk-s-how', 'How this report was made') + '<p class="rk-note">Built automatically from Ontario\'s public records already loaded in Ore Brain; no AI was run to make it, and nothing private (no client\'s own documents) is used. ' +
      'Claims and holders are read live from MLAS. "In its favour" and "against" are plain rules over the facts below them, not a judgement. This is a first draft for evaluation only and is not a qualified person\'s opinion or advice to buy or sell.</p>';
    h += '<ul class="rk-src">' + d.sources.map(function (s) { return '<li>' + link(s.url, s.name) + (s.publisher ? ', ' + esc(s.publisher) : '') + (s.retrievedUtc ? ', read ' + day(s.retrievedUtc) : '') + '</li>'; }).join('') +
      '<li>Claims, leases, patents and holders: Mining Lands Administration System (MLAS), Ontario, read ' + day(t.read) + '</li></ul></section>';

    // ---------- 3. section menu (left on wide screens, a strip on top on narrow ones) ----------
    var nav = '<nav class="rk-toc" aria-label="Sections of this report">' + toc.map(function (x) { return '<a href="#' + x[0] + '" data-to="' + x[0] + '">' + (SHORT[x[1]] || x[1]) + '</a>'; }).join('') + '</nav>';
    var cover = '<div class="rk-cover"><b>Ore Brain</b> · property report · ' + esc(d.asked) + ' · made ' + day(d.made) + '</div>';
    out.innerHTML = '<article class="rk-rep' + (d.quick ? ' rk-quick' : '') + '">' + nav + '<div class="rk-main">' + cover + h + '</div></article>';
    document.getElementById('rk-copy').addEventListener('click', function () { navigator.clipboard && navigator.clipboard.writeText(location.href.replace(/#.*$/, '')); this.textContent = 'Link copied'; });
    wire(d);
    try { drawMap(d); } catch (e) { console.error('Rank map:', e); }
    try { drawHeatMap(d); } catch (e) { console.error('Rank heat map:', e); }
    try { glossary(out); } catch (e) { console.error('Rank plain words:', e); }
    if (!d.quick) neighbours(d); else { var nb = document.getElementById('rk-near-take'); if (nb) nb.textContent = 'Filled in with the claims part.'; progress(document.getElementById('rk-prog-hold'), 'Step 2 of 2: asking the province\'s claims service (MLAS) who holds it… the rest of the report is ready below.'); }
  }
  function fly(lat, lon, label) { return ' <button type="button" class="rk-fly" data-fly="' + lat + ',' + lon + '" data-label="' + esc(label) + '" title="Show on the map" aria-label="Show on the map">◎</button>'; }
  function areaBtn(id) { return ' <button type="button" class="rk-fly" data-area="' + esc(String(id).replace(/-\d+$/, '')) + '" title="Show its work area on the map" aria-label="Show its work area on the map">◎</button>'; }

  // menu + tile clicks scroll without touching the address (it holds ?q=&r= for sharing); the menu marks the section on screen; "Show all" opens a cut table
  var watch = null;
  function wire(d) {
    var art = out.querySelector('.rk-rep'); if (!art) return;
    art.addEventListener('click', function (e) {
      var f = e.target.closest('.rk-fly');
      if (f && rkMap) {
        if (f.dataset.fly) { var ll = f.dataset.fly.split(',').map(Number); rkMap.fly(ll[0], ll[1], f.dataset.label); }
        else if (f.dataset.area) rkMap.area(f.dataset.area);
        else if (f.dataset.holes) rkMap.holes();
        return;
      }
      if (e.target.closest('.rk-cmp-go')) { compareSizes(d); return; }
      var tl = e.target.closest('.rk-tl-hit');
      if (tl) { var ty = +tl.getAttribute('data-year'), tk = tl.getAttribute('data-kind'); if (tk === 'holes' && rkMap) { yearBox(d, ty, 'holes'); rkMap.holes(ty); } else yearBox(d, ty, tk); return; }
      var th = e.target.closest('.rk-tl-holes'); if (th && rkMap) { rkMap.holes(+th.getAttribute('data-year')); return; }
      if (e.target.closest('.rk-tl-x')) { document.getElementById('rk-tl-box').hidden = true; return; }
      var a = e.target.closest('[data-to]');
      if (a) { e.preventDefault(); var s = document.getElementById(a.getAttribute('data-to')); if (s) s.scrollIntoView({ behavior: 'smooth', block: 'start' }); return; }
      var b = e.target.closest('.rk-showall');
      if (b) { var tb = document.getElementById(b.getAttribute('data-for')); if (tb) { var open = tb.classList.toggle('rk-open'); b.textContent = open ? 'Show fewer' : b.getAttribute('data-label') || b.textContent; } }
    });
    art.querySelectorAll('.rk-showall').forEach(function (b) { b.setAttribute('data-label', b.textContent); });
    if (watch) watch.disconnect();
    if (!window.IntersectionObserver) return;
    var links = art.querySelectorAll('.rk-toc a');
    watch = new IntersectionObserver(function (es) {
      es.forEach(function (x) {
        if (!x.isIntersecting) return;
        links.forEach(function (l) { l.classList.toggle('on', l.getAttribute('data-to') === x.target.id); });
        var cur = art.querySelector('.rk-toc a.on'); if (cur && cur.parentNode.scrollWidth > cur.parentNode.clientWidth) cur.parentNode.scrollLeft = cur.offsetLeft - 40;
      });
    }, { rootMargin: '-15% 0px -75% 0px' });
    art.querySelectorAll('.rk-sec').forEach(function (s) { watch.observe(s); });
  }
  // printing shows everything: open the folds and cut tables, then put them back
  var opened = [];
  window.addEventListener('beforeprint', function () {
    opened = [];
    out.querySelectorAll('.rk-rep details:not([open])').forEach(function (x) { x.open = true; opened.push(x); });
    out.querySelectorAll('.rk-cut:not(.rk-open)').forEach(function (x) { x.classList.add('rk-open'); opened.push(x); });
  });
  window.addEventListener('afterprint', function () { opened.forEach(function (x) { if (x.tagName === 'DETAILS') x.open = false; else x.classList.remove('rk-open'); }); opened = []; });

  // the heat map beside the heat tiles (2026-12-24, Graham: "make the heat map clickable ... a slighter bigger map and have the property selected"):
  // a real map (roads or photo) with the squares and the ground's outline; a click on a square asks /api/geo/prospect/at for its rank and reasons, as /map does
  var heatMap = null;
  function drawHeatMap(d) {
    var el = document.getElementById('rk-heatmap'); if (!el || !d.heat || !d.heat.squares || !d.heat.squares.length) { if (el) el.remove(); return; }
    if (heatMap) { heatMap.remove(); heatMap = null; }
    var dLat = d.heat.cellM / 2 / 111200, dLon = d.heat.cellM / 2 / (111320 * Math.cos(d.lat * Math.PI / 180));
    var bounds = L.polygon(d.outline).getBounds();
    d.heat.squares.forEach(function (c) { bounds.extend([c[0] - dLat, c[1] - dLon]); bounds.extend([c[0] + dLat, c[1] + dLon]); });
    heatMap = L.map(el, { scrollWheelZoom: false, zoomSnap: .25 });
    heatMap.fitBounds(bounds.pad(.12));
    var road = L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 18, attribution: '© OpenStreetMap contributors' }).addTo(heatMap);
    var photo = L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', { maxZoom: 18, attribution: 'Imagery © Esri' });
    L.control.layers({ 'Map': road, 'Satellite': photo }, null, { position: 'topright', collapsed: false }).addTo(heatMap);
    d.heat.squares.forEach(function (c) {
      var col = heatColour(c[2]);
      L.rectangle([[c[0] - dLat, c[1] - dLon], [c[0] + dLat, c[1] + dLon]], { weight: 1, color: '#fff', fillColor: col[0], fillOpacity: Math.max(col[1] * .85, .12) })
        .bindTooltip('Top ' + topPct(c[2]) + '% of the belt · click for why').on('click', function () { heatWhy(c[0], c[1]); }).addTo(heatMap);
    });
    L.polygon(d.outline, { color: '#d9a441', weight: 3, fill: false, interactive: false }).addTo(heatMap);
    function heatWhy(lat, lon) {
      var pop = L.popup({ maxWidth: 320 }).setLatLng([lat, lon]).setContent('Loading…').openOn(heatMap);
      fetch('/api/geo/prospect/at?lat=' + lat.toFixed(5) + '&lon=' + lon.toFixed(5), { credentials: 'same-origin' }).then(function (r) { return r.status === 200 ? r.json() : null; }).then(function (c) {
        var big = '<a href="/map?at=' + lat.toFixed(5) + ',' + lon.toFixed(5) + '">Open on the big map ›</a>';
        if (!c) { pop.setContent('No reasons for this square.<br>' + big); return; }
        var top = Math.max(0.1, 100 - c.pct);
        var rows = (c.why || []).map(function (w) { var v = w.w == null ? w.s : w.w; return '<tr><td>' + esc(w.c) + '</td><td class="num" style="color:' + (v > 0 ? '#1a7f37' : '#b3261e') + '">' + (w.w == null ? (w.s > 0 ? 'in favour' : 'against') : (w.w > 0 ? '+' : '') + w.w.toFixed(2)) + '</td></tr>'; }).join('');
        pop.setContent('<div class="rk-hpop"><b>Top ' + (top < 1 ? top.toFixed(1) : Math.round(top)) + '% of the belt</b><br><small>This ' + Math.round(c.cellM || d.heat.cellM) + ' m square. Each line is one piece of public evidence; in favour = more common round known gold deposits than in the rest of the belt.</small>' +
          (rows ? '<table>' + rows + '</table>' : '') + '<small>Learned from ' + c.deposits + ' known gold mines and deposits. First draft.</small><br>' + big + '</div>');
      }).catch(function () { pop.setContent('Could not load the reasons. Try again.'); });
    }
  }

  var rkMap = null;
  function drawMap(d) {
    if (map) { map.remove(); map = null; }
    map = L.map('rk-map', { scrollWheelZoom: false });
    map.fitBounds(L.polygon(d.outline).getBounds().pad(0.6));   // the view first: layers added before it threw in Leaflet's clipping (2026-12-24)
    L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 18, attribution: '© OpenStreetMap contributors' }).addTo(map);
    var tenure = L.layerGroup().addTo(map);
    d.tenure.outlines.forEach(function (p) { L.polygon(p.g, { color: '#3a4d5e', weight: 1, fill: false, opacity: .7 }).bindTooltip(p.id).addTo(tenure); });
    // heat-map squares (on at first where there are any)
    var heat = L.layerGroup();
    if (d.heat && d.heat.squares) {
      var dLat = d.heat.cellM / 2 / 111200, dLon = d.heat.cellM / 2 / (111320 * Math.cos(d.lat * Math.PI / 180));
      d.heat.squares.forEach(function (c) { var col = heatColour(c[2]); L.rectangle([[c[0] - dLat, c[1] - dLon], [c[0] + dLat, c[1] + dLon]], { weight: .5, color: '#fff', fillColor: col[0], fillOpacity: Math.max(col[1] * .8, .05) }).bindTooltip('Heat map: better than ' + c[2] + '% of the belt').addTo(heat); });
      heat.addTo(map);
    }
    // report work areas (off at first): a ◎ next to a report turns them on and rings that one
    var areas = L.layerGroup(), byId = {};
    (d.work.areas || []).forEach(function (a) {
      byId[a.id] = L.polygon(a.g, { color: '#6a4fb3', weight: 1.2, dashArray: '4 3', fillOpacity: .03 }).bindTooltip('Report ' + esc(a.id) + (a.year ? ', ' + a.year : '') + (a.work ? ' · ' + esc(a.work) : '') + (a.read ? ' · read' : '')).addTo(areas);
    });
    // bedrock, loaded the first time it is switched on (/api/geo/bedrock, same colours as /map)
    var bed = L.geoJSON(null, { style: function (f) { return { color: '#fff', weight: .4, fillColor: ROCK[f.properties.g] || '#cfcfcf', fillOpacity: .5 }; }, interactive: false }), bedDone = false;
    map.on('overlayadd', function (e) {
      if (e.layer !== bed || bedDone) return; bedDone = true;
      var b = map.getBounds().pad(.5);
      fetch('/api/geo/bedrock?bbox=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(4); }).join(',') + '&z=14', { credentials: 'same-origin' })
        .then(function (r) { return r.ok ? r.json() : null; }).then(function (gj) { if (gj) { bed.addData(gj); bed.bringToBack(); } }).catch(function () { });
    });
    var ground = L.polygon(d.outline, { color: '#d9a441', weight: 3, fillOpacity: .08 }).addTo(map);
    var holes = L.layerGroup().addTo(map);
    d.drilling.dots.forEach(function (x) { L.circleMarker([x[0], x[1]], { radius: 2.5, weight: 0, fillOpacity: .9, fillColor: x[2] ? '#16232f' : '#8895a2' }).bindTooltip('Drill hole' + (x[3] ? ', ' + x[3] : '') + (x[2] ? ', on the ground' : ', within 1 km')).addTo(holes); });
    var recs = L.layerGroup().addTo(map);
    d.records.list.forEach(function (m) {
      var c = GRADE[m.grade] || '#7b8794';
      L.marker([m.lat, m.lon], { icon: L.divIcon({ className: '', html: '<div style="width:12px;height:12px;background:' + c + ';border:2px solid #fff;transform:rotate(45deg);box-shadow:0 0 2px #000"></div>', iconSize: [12, 12], iconAnchor: [6, 6] }) })
        .bindTooltip(esc(m.name || 'Named after a person') + (m.grade ? ' · grade ' + m.grade : '') + ' · ' + (m.on ? 'on the ground' : m.km + ' km')).addTo(recs);
    });
    var over = {};
    if (d.heat && d.heat.squares) over['Heat-map squares'] = heat;
    if (d.work.areas && d.work.areas.length) over['Report work areas'] = areas;
    over['Bedrock (OGS)'] = bed; over['Drill holes'] = holes; over['Mineral records'] = recs;
    if (d.tenure.outlines.length) over['Claims today'] = tenure;
    L.control.layers(null, over, { position: 'topright', collapsed: window.innerWidth < 900 }).addTo(map);
    // ◎ buttons: bring the map into view and point at the place
    var ring = null;
    function show() { document.getElementById('rk-map').scrollIntoView({ behavior: 'smooth', block: 'center' }); }
    function mark(layer) { if (ring) map.removeLayer(ring); ring = layer.addTo(map); setTimeout(function () { if (ring === layer) { map.removeLayer(layer); ring = null; } }, 6000); }
    rkMap = {
      fly: function (lat, lon, label) { show(); map.flyTo([lat, lon], Math.max(map.getZoom(), 15)); mark(L.circleMarker([lat, lon], { radius: 18, color: '#0b3d91', weight: 3, fill: false }).bindTooltip(esc(label || ''), { permanent: true, direction: 'top', offset: [0, -16] })); },
      area: function (id) {
        var p = byId[id]; show();
        if (!p) { return; }
        if (!map.hasLayer(areas)) map.addLayer(areas);
        map.flyToBounds(p.getBounds().pad(.3)); mark(L.polygon(p.getLatLngs(), { color: '#0b3d91', weight: 3, fill: false }).bindTooltip('Report ' + esc(id), { permanent: true }));
      },
      // holes(year): only that year's holes, ringed and labelled for a while (the timeline); holes(): all of them
      holes: function (year) {
        show(); if (!map.hasLayer(holes)) map.addLayer(holes);
        var dots = year ? d.drilling.dots.filter(function (x) { return x[3] === year; }) : d.drilling.dots, pts = dots.map(function (x) { return [x[0], x[1]]; });
        if (!pts.length) return;
        if (pts.length === 1) map.flyTo(pts[0], Math.max(map.getZoom(), 15)); else map.flyToBounds(L.latLngBounds(pts).pad(.3), { maxZoom: 16 });
        if (year) mark(L.layerGroup(dots.map(function (x, i) { var m = L.circleMarker([x[0], x[1]], { radius: 7, color: '#0b3d91', weight: 2.5, fill: false }); if (i === 0) m.bindTooltip(pl(dots.length, 'hole') + ' dated ' + year, { permanent: true, direction: 'top' }); return m; })));
      },
    };
  }
})();
