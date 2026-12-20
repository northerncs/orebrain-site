// "Who holds what" on /map (2026-12-19): all Ontario mining ground, one coloured, labelled block per holder (Services/Holders.cs).
// Blocks come for the view from /api/geo/holders, totals and names once from /api/geo/holders/list; a click asks the province live.
// Private people are never named. Used by Pages/Map/Index.cshtml: obClaims(map, { canvas, bedrock, aside, street, photo, esc, cite }) returns the layer.
function obClaims(map, o) {
  var esc = o.esc, book = null, focus = null, seq = 0, timer = null, inView = [], aside = [], wasStreet = false, showN = 12;
  var layer = L.layerGroup();
  var blocks = L.geoJSON(null, { renderer: o.canvas, style: style });
  var labels = L.layerGroup();
  layer.addLayer(blocks); layer.addLayer(labels);
  map.createPane('wholabels'); map.getPane('wholabels').style.zIndex = 610; map.getPane('wholabels').style.pointerEvents = 'none';
  var box = document.getElementById('ob-who'), list = document.getElementById('ob-who-list'), note = document.getElementById('ob-who-note'),
      find = document.getElementById('ob-who-find'), card = document.getElementById('ob-who-card'), btn = document.getElementById('ob-who-btn');

  function H(i) { return book && book.holders[i]; }
  function dark(hex) { return '#' + [1, 3, 5].map(function (k) { return ('0' + Math.round(parseInt(hex.substr(k, 2), 16) * .6).toString(16)).slice(-2); }).join(''); }
  function style(f) {
    var h = H(f.properties.h), c = h ? h.colour : '#888', off = focus !== null && focus !== f.properties.h, priv = h && h.type !== 'company';
    return { color: off ? '#8a8f96' : map.hasLayer(o.photo) ? c : dark(c), weight: off ? .5 : focus === f.properties.h ? 3 : 1.6, opacity: off ? .5 : .95, fillColor: off ? '#b8bdc4' : c, fillOpacity: off ? .12 : priv ? .38 : .58 };
  }
  // "Agnico Eagle Mines Limited" reads better on the map as "AGNICO EAGLE MINES"
  function short(n) { return n.replace(/[,.]?\s+(ltd|limited|inc|incorporated|corp|corporation|ulc|llc|lp)\b\.?/ig, '').replace(/[\s,.]+$/, ''); }
  function num(v) { return Number(v).toLocaleString('en-CA', { maximumFractionDigits: v < 10 ? 1 : 0 }); }
  function pieces(p) {
    return ['claim', 'lease', 'patent', 'licence'].filter(function (k) { return p[k]; }).map(function (k) { return num(p[k]) + ' ' + k + (p[k] === 1 ? '' : 's'); }).join(', ');
  }

  // ---- blocks for the view ----
  function refresh() {
    clearTimeout(timer);
    if (!map.hasLayer(layer) || !book) return;
    timer = setTimeout(function () {
      var b = map.getBounds().pad(0.15), my = ++seq;
      fetch('/api/geo/holders?bbox=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(3); }).join(',') + '&z=' + Math.round(map.getZoom()) + '&v=' + encodeURIComponent(book.built), { credentials: 'same-origin' })
        .then(function (r) { return r.status === 200 ? r.json() : null; }).then(function (d) {
          if (my !== seq || !d || !map.hasLayer(layer)) return;
          blocks.clearLayers(); blocks.addData(d);
          blocks.bringToBack(); if (map.hasLayer(o.bedrock)) o.bedrock.bringToBack();   // under faults, mines and drill holes (one shared canvas)
          tally(d.features); draw(); label();
        }).catch(function () { note.textContent = 'The holder map did not load. Move the map to try again.'; });
    }, 250);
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
    inView = Object.keys(by).map(function (k) { return by[k]; }).sort(function (a, b) { return (H(a.i).type === 'private') - (H(b.i).type === 'private') || b.ha - a.ha; });   // private holders together, last
  }

  // ---- labels: the biggest blocks first, never on top of each other, only where the block is big enough to carry one ----
  function label() {
    labels.clearLayers();
    if (!map.hasLayer(layer)) return;
    var taken = [], size = map.getSize(), all = [];
    document.querySelectorAll('#obmap .ob-label:not(.nbr), #obmap .leaflet-control').forEach(function (el) {   // the set's own labels and the map's boxes come first
      var r = el.getBoundingClientRect(), m = map.getContainer().getBoundingClientRect(); taken.push([r.left - m.left, r.top - m.top, r.right - m.left, r.bottom - m.top]);
    });
    inView.forEach(function (t) { var h = H(t.i); if (h.type !== 'private') t.f.forEach(function (f) { all.push({ t: t, f: f, h: h }); }); });
    all.sort(function (a, b) { return (b.t.i === focus) - (a.t.i === focus) || (b.h.type === 'company') - (a.h.type === 'company') || b.f.properties.ha - a.f.properties.ha; });
    var count = {}, put = 0;
    all.forEach(function (x) {
      if (put >= 60 || (focus !== null && x.t.i !== focus)) return;
      var a = map.latLngToContainerPoint([x.f.box[3], x.f.box[0]]), b = map.latLngToContainerPoint([x.f.box[1], x.f.box[2]]);
      if (Math.max(b.x - a.x, b.y - a.y) < 34) return;
      var p = map.latLngToContainerPoint(x.f.properties.at), txt = short(x.h.name).toUpperCase(), w = txt.length * 7.6 + 8, r = [p.x - w / 2, p.y - 9, p.x + w / 2, p.y + 9];
      if (p.x < 0 || p.y < 0 || p.x > size.x || p.y > size.y) return;
      if (taken.some(function (q) { return r[0] < q[2] && r[2] > q[0] && r[1] < q[3] && r[3] > q[1]; })) return;
      var near = (count[x.t.i] || []).some(function (q) { return Math.abs(q.x - p.x) < 320 && Math.abs(q.y - p.y) < 220; });   // one name per cluster
      if (near) return;
      (count[x.t.i] = count[x.t.i] || []).push(p); taken.push(r); put++;
      L.marker(x.f.properties.at, { pane: 'wholabels', interactive: false, keyboard: false,
        icon: L.divIcon({ className: 'ob-who-label', iconSize: [w, 18], html: '<span style="color:' + dark(x.h.colour) + '">' + esc(txt) + '</span>' }) }).addTo(labels);
    });
  }

  // ---- the side list: who is in view, or what the search finds in all of Ontario ----
  function draw() {
    var q = find.value.trim().toLowerCase(), rows, more = 0;
    if (q.length > 1) {
      rows = book.holders.filter(function (h) { return h.type !== 'private' && h.name.toLowerCase().indexOf(q) >= 0; }).map(function (h) { return { i: h.i, ha: h.ha }; });
      note.textContent = rows.length ? 'Found in all of Ontario:' : 'No company by that name holds ground in Ontario.';
    } else {
      rows = inView;
      note.textContent = rows.length ? 'On the map now, largest first. Click a holder to single it out.' : 'No held ground in this view.';
    }
    more = rows.length - showN; list.textContent = '';
    rows.slice(0, showN).forEach(function (t) {
      var h = H(t.i), li = document.createElement('li');
      li.className = 'who' + (focus === t.i ? ' on' : ''); li.tabIndex = 0; li.setAttribute('role', 'button'); li.setAttribute('aria-pressed', focus === t.i);
      li.style.borderLeftColor = h.colour;
      li.innerHTML = '<b>' + esc(h.type === 'private' ? 'Private holders (all)' : h.name) + '</b><small>' + num(t.ha) + ' ha' + (q.length > 1 ? ' in Ontario' : '') + '</small>';
      function go() { single(focus === t.i ? null : t.i, q.length > 1); }
      li.addEventListener('click', go);
      li.addEventListener('keydown', function (e) { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); go(); } });
      list.appendChild(li);
    });
    if (more > 0) {
      var m = document.createElement('button'); m.type = 'button'; m.className = 'btn sm'; m.textContent = 'Show more (' + num(more) + ')';
      m.addEventListener('click', function () { showN += 30; draw(); }); list.appendChild(m);
    }
  }
  function single(i, zoom) {
    focus = i; map.closePopup(); blocks.setStyle(style);
    var h = i === null ? null : H(i);
    card.hidden = !h;
    if (h) {
      card.innerHTML = '<b>' + esc(h.type === 'private' ? 'Private holders' : h.name) + '</b><br>In all of Ontario: ' + num(h.ha) + ' ha, ' + esc(pieces(h.pieces)) + '.' +
        (h.due ? '<br>' + num(h.due) + ' claim' + (h.due === 1 ? '' : 's') + ' due within 6 months.' : '') + (h.shared ? '<br>' + num(h.shared) + ' held with someone else.' : '') +
        (h.type === 'number' ? '<br><small>The province lists this company by number only.</small>' : '') +
        '<div style="margin-top:6px">' + (h.box ? '<button type="button" class="btn sm" data-a="all">Show all its ground</button> ' : '') + '<button type="button" class="btn sm" data-a="off">Show everyone</button></div>';
      card.querySelectorAll('button').forEach(function (b) { b.addEventListener('click', function () { if (b.getAttribute('data-a') === 'off') { find.value = ''; single(null); } else fit(h); }); });
    }
    draw(); label();
    if (h && zoom) fit(h);
  }
  function fit(h) { if (h.box) map.fitBounds([[h.box[0], h.box[1]], [h.box[2], h.box[3]]], { maxZoom: 12, padding: [30, 30], animate: false }); }
  find.addEventListener('input', function () { showN = 12; if (book) draw(); });

  // ---- a click: the exact claims at that spot, from the province, live ----
  blocks.on('click', function (e) {
    L.DomEvent.stopPropagation(e);
    var i = e.layer.feature.properties.h, h = H(i);
    var head = '<b>' + esc(h.name) + '</b><br><small>This block: ' + num(e.layer.feature.properties.ha) + ' ha' + (h.type === 'private' ? '' : '. All of Ontario: ' + num(h.ha) + ' ha') + '</small>';
    var only = h.type === 'private' ? '' : '<br><a href="#" data-only>Show only this holder</a>';
    var lay = document.querySelector('#obmap .leaflet-control-layers');   // keep the pop-up clear of the layer list
    var pop = L.popup(map.getSize().x > 700 ? { maxWidth: 330, autoPanPaddingTopLeft: [60, 20], autoPanPaddingBottomRight: [(lay ? lay.offsetWidth : 0) + 25, 20] } : { maxWidth: 260 }).setLatLng(e.latlng).setContent(body('<small>Asking the province which claim this is…</small>')).openOn(map);
    wire();
    function body(mid) { return '<div class="ob-pop">' + head + only + '<div style="margin-top:5px">' + mid + '</div>' + o.cite('holders') + '</div>'; }
    function wire() { var a = pop.getElement() && pop.getElement().querySelector('[data-only]'); if (a) a.addEventListener('click', function (ev) { ev.preventDefault(); single(i); }); }
    fetch('/api/geo/holders/at?lat=' + e.latlng.lat.toFixed(6) + '&lon=' + e.latlng.lng.toFixed(6), { credentials: 'same-origin' }).then(function (r) { if (!r.ok) throw 0; return r.json(); }).then(function (d) {
      var t = d.pieces.map(function (p) {
        return '<div style="margin-bottom:4px"><b>' + esc(p.kind.charAt(0).toUpperCase() + p.kind.slice(1) + ' ' + p.id) + '</b>' + (p.due ? ' · due ' + esc(p.due) : '') + (p.status && p.status !== 'Active' ? ' · ' + esc(p.status) : '') +
          (/^surface/i.test(p.right) ? ' · surface rights only' : '') + '<br><small>' + p.holders.map(function (w) { return esc(w.name) + (w.pct !== null && p.holders.length > 1 ? ' ' + w.pct + '%' : ''); }).join(', ') + '</small></div>';
      }).join('');
      pop.setContent(body(t || '<small>The province shows no claim at this exact spot today.</small>')); wire();
    }).catch(function () { pop.setContent(body('<small>The province\'s claims service did not answer. Try again in a minute.</small>')); wire(); });
  });

  // ---- on and off: rock colours, faults and dots bury the holder colours, so those layers step aside (each can be ticked back on)
  // and the photo base goes under; switching off puts back what was there ----
  function legend() {   // the geology legend only while something it explains is showing
    var el = document.querySelector('#obmap .ob-legend'); if (!el) return;
    el.hidden = map.hasLayer(layer) && !o.aside.concat(o.legendFor || []).some(function (x) { return map.hasLayer(x); });
    if (map.hasLayer(layer)) label();
  }
  map.on('overlayadd overlayremove', function () { setTimeout(legend, 0); });
  layer.on('add', function () {
    setTimeout(function () {
      aside = o.aside.filter(function (x) { return map.hasLayer(x); }); aside.forEach(function (x) { map.removeLayer(x); });
      wasStreet = map.hasLayer(o.street); if (wasStreet) { map.removeLayer(o.street); o.photo.addTo(map); }
      legend();
    }, 0);
    box.hidden = false; btn.setAttribute('aria-pressed', 'true'); btn.textContent = 'Hide who holds what';
    note.textContent = 'Loading…';
    if (book) return refresh();
    fetch('/api/geo/holders/list', { credentials: 'same-origin' }).then(function (r) { return r.status === 200 ? r.json() : null; }).then(function (d) {
      if (!d) { note.textContent = 'Not built yet. An owner can build it under Admin, Public map layers.'; return; }
      book = d; document.getElementById('ob-who-src').textContent = 'Ontario’s public claims record (MLAS), read ' + d.built.slice(0, 10) + '. Not a title search. Private people are not named.';
      refresh();
    }).catch(function () { note.textContent = 'The holder list did not load. Switch it off and on to try again.'; });
  });
  layer.on('remove', function () {
    seq++; clearTimeout(timer); blocks.clearLayers(); labels.clearLayers(); box.hidden = true; focus = null; card.hidden = true;
    btn.setAttribute('aria-pressed', 'false'); btn.textContent = 'Show who holds what';
    setTimeout(function () {
      aside.forEach(function (x) { x.addTo(map); }); aside = [];
      if (wasStreet && map.hasLayer(o.photo)) { map.removeLayer(o.photo); o.street.addTo(map); }
      wasStreet = false; legend();
    }, 0);
  });
  btn.addEventListener('click', function () { if (map.hasLayer(layer)) map.removeLayer(layer); else layer.addTo(map); });
  map.on('moveend', refresh);
  map.on('baselayerchange', function () { if (map.hasLayer(layer)) blocks.setStyle(style); });
  if (/[?&]who=1/.test(location.search)) setTimeout(function () { layer.addTo(map); }, 0);
  return layer;
}
