// The claims page (/claims, 2026-12-22): who holds which claims, after kirklandgold.com's /kirkland-lake-claims, for any highlight set and all
// of Ontario. Its own Leaflet map (none of /map's shell). Holder blocks for the view from /api/geo/holders, totals and names once from
// /api/geo/holders/list (Services/Holders.cs); the set's own ground from /api/set/map, always on top in red; open grid cells live from
// /api/claims/open (Services/OpenGround.cs) when zoomed in to a camp. A click on held ground asks the province live. People are never named.
(function () {
  var el = document.getElementById('cp-map'); if (!el || !window.L) return;
  function $(id) { return document.getElementById(id); }
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function num(v) { return Number(v || 0).toLocaleString('en-CA', { maximumFractionDigits: v < 10 ? 1 : 0 }); }
  function short(n) { return n.replace(/[,.]?\s+(ltd|limited|inc|incorporated|corp|corporation|ulc|llc|lp)\b\.?/ig, '').replace(/[\s,.]+$/, ''); }
  function dark(hex) { return '#' + [1, 3, 5].map(function (k) { return ('0' + Math.round(parseInt(hex.substr(k, 2), 16) * .6).toString(16)).slice(-2); }).join(''); }
  function pieces(p) { return ['claim', 'lease', 'patent', 'licence'].filter(function (k) { return p[k]; }).map(function (k) { return num(p[k]) + ' ' + k + (p[k] === 1 ? '' : 's'); }).join(', '); }
  function cap(s) { return s.charAt(0).toUpperCase() + s.slice(1); }

  var map = L.map(el, { zoomControl: true, minZoom: 5, maxZoom: 17, preferCanvas: false }).setView([49.5, -84.5], 6);
  var street = L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 19, attribution: '&copy; OpenStreetMap contributors' });
  var photo = L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', { maxZoom: 17, attribution: 'Imagery &copy; Esri and its sources' });
  street.addTo(map);
  L.control.layers({ 'Street map': street, 'Satellite': photo }, null, { position: 'topright' }).addTo(map);
  L.control.scale({ imperial: false }).addTo(map);
  map.createPane('open'); map.getPane('open').style.zIndex = 420;
  map.createPane('ours'); map.getPane('ours').style.zIndex = 450; map.getPane('ours').style.pointerEvents = 'none';
  map.createPane('labels'); map.getPane('labels').style.zIndex = 610; map.getPane('labels').style.pointerEvents = 'none';
  var canvas = L.canvas({ padding: .3 }), openCanvas = L.canvas({ padding: .3, pane: 'open' });

  var book = null, hidden = {}, focus = null, inView = [], seq = 0, timer = null, showN = 40, openSeq = 0, openData = null;
  function H(i) { return book && book.holders[i]; }

  // ---- held ground ----
  var blocks = L.geoJSON(null, { renderer: canvas, style: style }).addTo(map);
  var labels = L.layerGroup().addTo(map);
  function style(f) {
    var i = f.properties.h, h = H(i), c = h ? h.colour : '#888';
    if (hidden[i]) return { stroke: false, fill: false };
    var off = focus !== null && focus !== i, priv = h && h.type !== 'company';
    return { color: off ? '#8a8f96' : map.hasLayer(photo) ? c : dark(c), weight: off ? .5 : focus === i ? 3 : 1.4, opacity: off ? .5 : .95,
      fillColor: off ? '#b8bdc4' : c, fillOpacity: off ? .1 : priv ? .35 : .55 };
  }
  function refresh() {
    clearTimeout(timer);
    if (!book) return;
    timer = setTimeout(function () {
      var b = map.getBounds().pad(0.15), my = ++seq;
      fetch('/api/geo/holders?bbox=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(3); }).join(',') + '&z=' + Math.round(map.getZoom()) + '&v=' + encodeURIComponent(book.built), { credentials: 'same-origin' })
        .then(function (r) { return r.status === 200 ? r.json() : null; }).then(function (d) {
          if (my !== seq || !d) return;
          blocks.clearLayers(); blocks.addData(d);
          tally(d.features); drawList(); label();
        }).catch(function () { $('cp-note').textContent = 'The claims did not load. Move the map to try again.'; });
    }, 250);
    openRefresh();
  }
  function tally(features) {
    var by = {}, v = map.getBounds();
    features.forEach(function (f) {
      var cs = f.geometry.coordinates[0], w = 999, s = 999, e = -999, n = -999;
      if (f.geometry.type === 'MultiPolygon') cs = [].concat.apply([], f.geometry.coordinates.map(function (p) { return p[0]; }));
      cs.forEach(function (c) { if (c[0] < w) w = c[0]; if (c[0] > e) e = c[0]; if (c[1] < s) s = c[1]; if (c[1] > n) n = c[1]; });
      f.box = [w, s, e, n];
      if (w > v.getEast() || e < v.getWest() || s > v.getNorth() || n < v.getSouth()) return;
      var t = by[f.properties.h] || (by[f.properties.h] = { i: f.properties.h, ha: 0, f: [] });
      t.ha += f.properties.ha; t.f.push(f);
    });
    inView = Object.keys(by).map(function (k) { return by[k]; }).sort(function (a, b) { return (H(a.i).type === 'private') - (H(b.i).type === 'private') || b.ha - a.ha; });
  }
  function label() {
    labels.clearLayers();
    var taken = [], size = map.getSize(), all = [], m = el.getBoundingClientRect();
    el.querySelectorAll('.cp-ours-label, .leaflet-control').forEach(function (x) { var r = x.getBoundingClientRect(); taken.push([r.left - m.left, r.top - m.top, r.right - m.left, r.bottom - m.top]); });
    inView.forEach(function (t) { var h = H(t.i); if (h.type !== 'private' && !hidden[t.i]) t.f.forEach(function (f) { all.push({ t: t, f: f, h: h }); }); });
    all.sort(function (a, b) { return (b.t.i === focus) - (a.t.i === focus) || (b.h.type === 'company') - (a.h.type === 'company') || b.f.properties.ha - a.f.properties.ha; });
    var seen = {}, put = 0;
    all.forEach(function (x) {
      if (put >= 60 || (focus !== null && x.t.i !== focus)) return;
      var a = map.latLngToContainerPoint([x.f.box[3], x.f.box[0]]), b = map.latLngToContainerPoint([x.f.box[1], x.f.box[2]]);
      if (Math.max(b.x - a.x, b.y - a.y) < 34) return;
      var p = map.latLngToContainerPoint(x.f.properties.at), txt = short(x.h.name).toUpperCase(), w = txt.length * 7.6 + 8, r = [p.x - w / 2, p.y - 9, p.x + w / 2, p.y + 9];
      if (p.x < 0 || p.y < 0 || p.x > size.x || p.y > size.y) return;
      if (taken.some(function (q) { return r[0] < q[2] && r[2] > q[0] && r[1] < q[3] && r[3] > q[1]; })) return;
      if ((seen[x.t.i] || []).some(function (q) { return Math.abs(q.x - p.x) < 320 && Math.abs(q.y - p.y) < 220; })) return;
      (seen[x.t.i] = seen[x.t.i] || []).push(p); taken.push(r); put++;
      L.marker(x.f.properties.at, { pane: 'labels', interactive: false, keyboard: false,
        icon: L.divIcon({ className: 'cp-label', iconSize: [w, 18], html: '<span style="color:' + dark(x.h.colour) + '">' + esc(txt) + '</span>' }) }).addTo(labels);
    });
  }

  // ---- the side list: holders in view (or what the search finds in all of Ontario), each with its own tick ----
  function drawList() {
    if (!book) return;
    var q = $('cp-q').value.trim().toLowerCase(), rows, list = $('cp-list');
    if (q.length > 1) {
      rows = book.holders.filter(function (h) { return h.type !== 'private' && h.name.toLowerCase().indexOf(q) >= 0; }).map(function (h) { return { i: h.i, ha: h.ha, all: true }; });
      $('cp-note').textContent = rows.length ? rows.length + ' found in all of Ontario. Click a name to see its ground.' : 'No company by that name holds ground in Ontario.';
    } else {
      rows = inView;
      $('cp-note').textContent = rows.length ? rows.length + ' holder' + (rows.length === 1 ? '' : 's') + ' in this view, largest first. Click a name to single it out.' : 'No held ground in this view.';
    }
    list.textContent = '';
    rows.slice(0, showN).forEach(function (t) {
      var h = H(t.i), row = document.createElement('div');
      row.className = 'cp-row' + (focus === t.i ? ' on' : ''); row.setAttribute('role', 'listitem');
      var claims = h.pieces.claim || 0;
      row.innerHTML = '<input type="checkbox"' + (hidden[t.i] ? '' : ' checked') + ' aria-label="Show ' + esc(h.name) + '"><span class="cp-sw" style="background:' + h.colour + '"></span>' +
        '<span class="cp-nm"><a href="#" role="button">' + esc(h.type === 'private' ? 'Private holders (all)' : h.name) + '</a><small>' + num(t.ha) + ' ha' + (t.all ? ' in Ontario' : ' on the map') +
        (h.type === 'private' ? '' : ' · ' + num(claims) + ' claim' + (claims === 1 ? '' : 's') + ' in Ontario') + '</small></span>';
      row.querySelector('input').addEventListener('change', function (e) { if (e.target.checked) delete hidden[t.i]; else hidden[t.i] = 1; restyle(); });
      row.querySelector('a').addEventListener('click', function (e) { e.preventDefault(); single(focus === t.i && !t.all ? null : t.i, t.all); });
      list.appendChild(row);
    });
    if (rows.length > showN) {
      var m = document.createElement('button'); m.type = 'button'; m.className = 'btn sm'; m.textContent = 'Show more (' + num(rows.length - showN) + ')';
      m.addEventListener('click', function () { showN += 60; drawList(); }); list.appendChild(m);
    }
  }
  function restyle() { blocks.setStyle(style); label(); }
  function single(i, zoom) {
    focus = i; map.closePopup();
    if (i !== null) delete hidden[i];
    restyle(); drawList();
    var h = i === null ? null : H(i);
    if (h && zoom && h.box) map.fitBounds([[h.box[0], h.box[1]], [h.box[2], h.box[3]]], { maxZoom: 12, padding: [30, 30] });
  }
  $('cp-q').addEventListener('input', function () { showN = 40; drawList(); });
  $('cp-all').addEventListener('click', function () { hidden = {}; focus = null; restyle(); drawList(); });
  $('cp-none').addEventListener('click', function () { focus = null; inView.forEach(function (t) { hidden[t.i] = 1; }); restyle(); drawList(); });

  // ---- a click on held ground: the exact pieces at that spot, from the province, live ----
  blocks.on('click', function (e) {
    L.DomEvent.stopPropagation(e);
    var i = e.layer.feature.properties.h, h = H(i);
    var head = '<b>' + esc(h.name) + '</b><br><small>This block: ' + num(e.layer.feature.properties.ha) + ' ha' + (h.type === 'private' ? '' : '. All of Ontario: ' + num(h.ha) + ' ha, ' + esc(pieces(h.pieces))) + '</small>';
    var pop = L.popup({ maxWidth: 330 }).setLatLng(e.latlng).setContent(body('<small>Asking the province which claim this is…</small>')).openOn(map);
    function body(mid) { return '<div class="cp-pop">' + head + '<div style="margin-top:5px">' + mid + '</div><span class="src">Ontario MLAS, read live. Not a title search.</span></div>'; }
    fetch('/api/geo/holders/at?lat=' + e.latlng.lat.toFixed(6) + '&lon=' + e.latlng.lng.toFixed(6), { credentials: 'same-origin' }).then(function (r) { if (!r.ok) throw 0; return r.json(); }).then(function (d) {
      var t = d.pieces.map(function (p) {
        return '<div style="margin-bottom:4px"><b>' + esc(cap(p.kind) + ' ' + p.id) + '</b>' + (p.due ? ' · due ' + esc(p.due) : '') + (p.status && p.status !== 'Active' ? ' · ' + esc(p.status) : '') +
          (/^surface/i.test(p.right) ? ' · surface rights only' : '') + ' · <a href="/map/rank?q=' + encodeURIComponent(p.id) + '">Rank it</a><br><small>' + p.holders.map(function (w) { return esc(w.name) + (w.pct !== null && p.holders.length > 1 ? ' ' + w.pct + '%' : ''); }).join(', ') + '</small></div>';
      }).join('');
      var spot = '<div style="margin-top:4px"><a href="/map/rank?q=' + e.latlng.lat.toFixed(5) + ',' + e.latlng.lng.toFixed(5) + '&r=1">Rank 1 km round this spot</a></div>';
      pop.setContent(body((t || '<small>The province shows no claim at this exact spot today.</small>') + spot));
    }).catch(function () { pop.setContent(body('<small>The province\'s claims service did not answer. Try again in a minute.</small>')); });
  });
  map.on('baselayerchange', function () { blocks.setStyle(style); });

  // ---- open ground: grid cells MLAS marks Available, live, camp-sized views only ----
  var open = L.layerGroup().addTo(map);
  function openRefresh() {
    var on = $('cp-open').checked, b = map.getBounds(), my = ++openSeq;
    if (!on) { open.clearLayers(); $('cp-open-ct').textContent = ''; return; }
    if (b.getEast() - b.getWest() > 0.55 || b.getNorth() - b.getSouth() > 0.40) {
      open.clearLayers(); openData = null; $('cp-open-ct').textContent = ''; $('cp-open-note').textContent = 'zoom in to a camp to see it';
      $('cp-twp').innerHTML = '<tr><td colspan="4" class="muted">Zoom in to a camp (about 40 km across) to see open ground.</td></tr>';
      return;
    }
    $('cp-open-note').textContent = 'asking the province…';
    fetch('/api/claims/open?bbox=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(4); }).join(','), { credentials: 'same-origin' })
      .then(function (r) { if (!r.ok) throw 0; return r.json(); }).then(function (d) {
        if (my !== openSeq || d.tooBig) return;
        openData = d; open.clearLayers();
        d.cells.forEach(function (c) {
          L.polygon(c.r.map(function (ring) { return ring.map(function (p) { return [p[1], p[0]]; }); }), { renderer: openCanvas, pane: 'open', color: '#1e7b34', weight: .8, fillColor: '#2ea043', fillOpacity: .4 })
            .bindPopup('<div class="cp-pop"><b>Open grid cell ' + esc(c.l) + '</b><br><small>' + (c.tw ? esc(c.tw) + ' Township · ' : '') + num(c.ha) + ' ha</small><br>The province shows this cell as available: likely open for staking. ' +
              '<span class="src">Ontario MLAS, read ' + esc(d.read.slice(0, 10)) + '. Check the cell in MLAS before staking.</span></div>').addTo(open);
        });
        $('cp-open-ct').textContent = d.cells.length ? num(d.cells.length) + ' cells' : 'none here';
        $('cp-open-note').textContent = 'check MLAS before staking';
        townships(d);
      }).catch(function () { if (my === openSeq) $('cp-open-note').textContent = 'the province did not answer; move the map to try again'; });
  }
  function townships(d) {
    var by = {};
    d.cells.forEach(function (c) {
      var k = c.tw || '(no township)', t = by[k] || (by[k] = { name: k, n: 0, ha: 0, b: L.latLngBounds([]) });
      t.n++; t.ha += c.ha; c.r[0].forEach(function (p) { t.b.extend([p[1], p[0]]); });
    });
    var rows = Object.keys(by).map(function (k) { return by[k]; }).sort(function (a, b) { return b.n - a.n; }), tb = $('cp-twp');
    tb.textContent = '';
    if (!rows.length) { tb.innerHTML = '<tr><td colspan="4" class="muted">The province shows no open cells in this view.</td></tr>'; return; }
    rows.forEach(function (t) {
      var tr = document.createElement('tr');
      tr.innerHTML = '<td>' + esc(t.name === '(no township)' ? t.name : t.name + ' Township') + '</td><td class="n">' + num(t.n) + '</td><td class="n">' + num(t.ha) + '</td><td><a href="#cp-app">Show on map</a></td>';
      tr.querySelector('a').addEventListener('click', function () { map.fitBounds(t.b, { padding: [30, 30], maxZoom: 14 }); });
      tb.appendChild(tr);
    });
  }
  $('cp-open').addEventListener('change', openRefresh);

  // ---- the set's own ground: always shown, always on top, red ----
  function ours(d) {
    var own = { type: 'FeatureCollection', features: d.geo.features.filter(function (f) { return !f.properties.nbr && f.geometry; }) };
    var layer = L.geoJSON(own, { pane: 'ours', interactive: false, className: 'cp-ours-glow',
      style: { color: '#e53935', weight: 3, opacity: 1, fillColor: '#e53935', fillOpacity: .18 },
      pointToLayer: function (f, ll) { return L.circleMarker(ll, { pane: 'ours', radius: 7, color: '#fff', weight: 2, fillColor: '#e53935', fillOpacity: 1, interactive: false }); },
      onEachFeature: function (f, l) { l.bindTooltip(esc(f.properties.name), { permanent: true, direction: 'center', className: 'cp-ours-label', pane: 'labels' }); } }).addTo(map);
    var chips = $('cp-props');
    if (chips) own.features.forEach(function (f, k) {
      var btn = document.createElement('button'); btn.type = 'button'; btn.textContent = f.properties.name;
      btn.addEventListener('click', function () {
        var l = layer.getLayers()[k];
        if (l.getBounds) map.fitBounds(l.getBounds(), { padding: [40, 40], maxZoom: 13 }); else map.setView(l.getLatLng(), 13);
      });
      chips.appendChild(btn);
    });
    if (own.features.length && !/[?&]all=1/.test(location.search)) map.fitBounds(layer.getBounds(), { padding: [40, 40], maxZoom: 12 });
  }

  // ---- the Ontario table: every holder, sortable, filterable ----
  var sortBy = 'claim', tblN = 100;
  function val(h, k) { return k === 'ha' ? h.ha : k === 'due' ? h.due : (h.pieces[k] || 0); }
  function drawTable() {
    var q = $('cp-tq').value.trim().toLowerCase();
    var rows = book.holders.filter(function (h) { return h.type !== 'private' && (q.length < 2 || h.name.toLowerCase().indexOf(q) >= 0); })
      .sort(function (a, b) { return val(b, sortBy) - val(a, sortBy) || b.ha - a.ha; });
    var priv = book.holders.filter(function (h) { return h.type === 'private'; })[0], tb = $('cp-tbody');
    tb.textContent = '';
    rows.slice(0, tblN).concat(q.length < 2 && priv ? [priv] : []).forEach(function (h) {
      var tr = document.createElement('tr'), p = h.pieces;
      tr.innerHTML = '<td><span class="cp-sw" style="background:' + h.colour + '"></span>' + (h.box ? '<a href="#cp-app">' + esc(h.name) + '</a>' : esc(h.type === 'private' ? 'Private holders (individuals, together)' : h.name)) +
        '</td><td class="n">' + num(p.claim) + '</td><td class="n">' + num(p.lease) + '</td><td class="n">' + num(p.patent) + '</td><td class="n">' + num(h.ha) + '</td><td class="n">' + num(h.due) + '</td>';
      var a = tr.querySelector('a'); if (a) a.addEventListener('click', function () { single(h.i, true); });
      tb.appendChild(tr);
    });
    $('cp-more').hidden = rows.length <= tblN;
    $('cp-more').textContent = 'Show more (' + num(rows.length - tblN) + ' more)';
    document.querySelectorAll('.cp-table th[data-sort]').forEach(function (th) { th.classList.toggle('by', th.getAttribute('data-sort') === sortBy); });
  }
  $('cp-tq').addEventListener('input', function () { tblN = 100; drawTable(); });
  $('cp-more').addEventListener('click', function () { tblN += 200; drawTable(); });
  document.querySelectorAll('.cp-table th[data-sort]').forEach(function (th) { th.addEventListener('click', function () { sortBy = th.getAttribute('data-sort'); drawTable(); }); });

  // ---- start ----
  var setP = fetch('/api/set/map', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; }).then(function (d) { if (d) ours(d); }).catch(function () { });
  fetch('/api/geo/holders/list', { credentials: 'same-origin' }).then(function (r) { return r.status === 200 ? r.json() : null; }).then(function (d) {
    if (!d) { $('cp-facts').innerHTML = '<li>The holder map is not built yet. An owner can build it under Admin, Public map layers.</li>'; return; }
    book = d;
    var co = d.holders.filter(function (h) { return h.type !== 'private'; }), claims = d.holders.reduce(function (s, h) { return s + (h.pieces.claim || 0); }, 0);
    $('cp-facts').innerHTML = '<li><b>' + num(claims) + '</b> mining claims</li><li><b>' + num(d.pieces) + '</b> pieces of ground in all</li><li><b>' + num(co.length) + '</b> company holders</li>' +
      '<li>Read <b>' + esc(new Date(d.built).toLocaleDateString('en-CA', { year: 'numeric', month: 'long', day: 'numeric' })) + '</b> from Ontario MLAS</li>';
    $('cp-src').textContent += ' Holder map read ' + d.built.slice(0, 10) + '; the pop-ups and open cells are read live.';
    drawTable();
    setP.then(refresh);
  }).catch(function () { $('cp-facts').innerHTML = '<li>The claims did not load. Reload the page to try again.</li>'; });
  map.on('moveend', refresh);
})();
