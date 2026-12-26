// Claims on /map (2026-12-19; 2026-12-22 Graham: "the claims show on the layers map, one with filters and toggles", "click claim groups",
// the all-Ontario holder table "as a side tab"; /claims now opens /map with this on). All Ontario mining ground, one coloured, labelled block
// per holder (Services/Holders.cs). Blocks for the view from /api/geo/holders, totals and names once from /api/geo/holders/list; a click on a
// block opens its card in the side panel and asks the province live; open grid cells live from /api/claims/open (Services/OpenGround.cs).
// Filters sit under the Claims tick in the Layers panel (ids ob-who-*); the holder list, ticks and Ontario table in the Holders tab.
// Private people are never named. Used by Pages/Map/Index.cshtml: obClaims(map, { canvas, bedrock, aside, street, photo, esc, cite }) returns the layer.
function obClaims(map, o) {
  var esc = o.esc, book = null, focus = null, seq = 0, timer = null, inView = [], aside = [], wasStreet = false, showN = 15, hidden = {};
  var layer = L.layerGroup();
  var blocks = L.geoJSON(null, { renderer: o.canvas, style: style });
  var labels = L.layerGroup();
  map.createPane('wholabels'); map.getPane('wholabels').style.zIndex = 610; map.getPane('wholabels').style.pointerEvents = 'none';
  map.createPane('whoopen'); map.getPane('whoopen').style.zIndex = 405;
  var open = L.layerGroup(), openCanvas = L.canvas({ padding: .3, pane: 'whoopen' }), openSeq = 0;
  layer.addLayer(blocks); layer.addLayer(labels); layer.addLayer(open);
  function $(id) { return document.getElementById(id); }
  var box = $('ob-who'), list = $('ob-who-list'), note = $('ob-who-note'), find = $('ob-who-find'), card = $('ob-who-card'), btn = $('ob-who-btn');

  function H(i) { return book && book.holders[i]; }
  function dark(hex) { return '#' + [1, 3, 5].map(function (k) { return ('0' + Math.round(parseInt(hex.substr(k, 2), 16) * .6).toString(16)).slice(-2); }).join(''); }
  function short(n) { return n.replace(/[,.]?\s+(ltd|limited|inc|incorporated|corp|corporation|ulc|llc|lp)\b\.?/ig, '').replace(/[\s,.]+$/, ''); }   // "AGNICO EAGLE MINES"
  function num(v) { return Number(v || 0).toLocaleString('en-CA', { maximumFractionDigits: v < 10 ? 1 : 0 }); }
  function pieces(p) { return ['claim', 'lease', 'patent', 'licence'].filter(function (k) { return p[k]; }).map(function (k) { return num(p[k]) + ' ' + k + (p[k] === 1 ? '' : 's'); }).join(', '); }
  function nameOf(h) { return h.type === 'private' ? 'Private holders (all)' : h.name; }

  // ---- the filters under the Claims tick (Layers panel) ----
  function ticked(id, dflt) { var b = $(id); return b ? b.checked : dflt; }
  function shown(i) {
    var h = H(i); if (!h || hidden[i]) return false;
    if (h.type === 'private' ? !ticked('ob-who-priv', true) : h.type === 'number' ? !ticked('ob-who-num', true) : !ticked('ob-who-co', true)) return false;
    if (ticked('ob-who-due', false) && !h.due) return false;
    return true;
  }
  function style(f) {
    var i = f.properties.h, h = H(i), c = h ? h.colour : '#888';
    if (!shown(i)) return { stroke: false, fill: false };
    var off = focus !== null && focus !== i, priv = h && h.type === 'private';
    // (2026-12-24, Graham: borders "the same way" as kirklandgold.com: lighter in the middle, a firm darker edge)
    return { color: off ? '#8a8f96' : dark(c), weight: off ? .5 : focus === i ? 3.2 : 2.2, opacity: off ? .5 : 1, fillColor: off ? '#b8bdc4' : c, fillOpacity: off ? .12 : priv ? .28 : .42 };
  }
  function restyle() { blocks.setStyle(style); label(); draw(); }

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
        }).catch(function () { note.textContent = 'The claims did not load. Move the map to try again.'; });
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
    inView = Object.keys(by).map(function (k) { return by[k]; }).sort(function (a, b) { return (H(a.i).type === 'private') - (H(b.i).type === 'private') || b.ha - a.ha; });   // private holders together, last
  }

  // ---- labels: the biggest blocks first, never on top of each other, only where the block is big enough to carry one ----
  function label() {
    labels.clearLayers();
    if (!map.hasLayer(layer)) return;
    var taken = [], size = map.getSize(), all = [], m = map.getContainer().getBoundingClientRect();
    document.querySelectorAll('#obmap .ob-label:not(.nbr), #obmap .leaflet-control, #obmap .ob-top-badge').forEach(function (el) {   // the set's own labels and the map's buttons come first
      if (el.style.visibility === 'hidden') return;
      var r = el.getBoundingClientRect(); taken.push([r.left - m.left, r.top - m.top, r.right - m.left, r.bottom - m.top]);
    });
    inView.forEach(function (t) { var h = H(t.i); if (h.type !== 'private' && shown(t.i)) t.f.forEach(function (f) { all.push({ t: t, f: f, h: h }); }); });
    all.sort(function (a, b) { return (b.t.i === focus) - (a.t.i === focus) || (b.h.type === 'company') - (a.h.type === 'company') || b.f.properties.ha - a.f.properties.ha; });
    var count = {}, put = 0;
    all.forEach(function (x) {
      if (put >= 60 || (focus !== null && x.t.i !== focus)) return;
      var a = map.latLngToContainerPoint([x.f.box[3], x.f.box[0]]), b = map.latLngToContainerPoint([x.f.box[1], x.f.box[2]]);
      if (Math.max(b.x - a.x, b.y - a.y) < 34) return;
      var p = map.latLngToContainerPoint(x.f.properties.at), txt = short(x.h.name).toUpperCase(), w = txt.length * 7.6 + 8, r = [p.x - w / 2, p.y - 9, p.x + w / 2, p.y + 9];
      if (p.x < 0 || p.y < 0 || p.x > size.x || p.y > size.y) return;
      if (taken.some(function (q) { return r[0] < q[2] && r[2] > q[0] && r[1] < q[3] && r[3] > q[1]; })) return;
      if ((count[x.t.i] || []).some(function (q) { return Math.abs(q.x - p.x) < 320 && Math.abs(q.y - p.y) < 220; })) return;   // one name per cluster
      (count[x.t.i] = count[x.t.i] || []).push(p); taken.push(r); put++;
      L.marker(x.f.properties.at, { pane: 'wholabels', interactive: false, keyboard: false,
        icon: L.divIcon({ className: 'ob-who-label', iconSize: [w, 18], html: '<span style="color:' + dark(x.h.colour) + '">' + esc(txt) + '</span>' }) }).addTo(labels);
    });
  }

  // ---- Holders tab: who is in view (or what the search finds in all of Ontario), each with its own tick ----
  function draw() {
    if (!book) return;
    var q = find.value.trim().toLowerCase(), rows, more = 0;
    if (q.length > 1) {
      rows = book.holders.filter(function (h) { return h.type !== 'private' && h.name.toLowerCase().indexOf(q) >= 0; }).map(function (h) { return { i: h.i, ha: h.ha, all: true }; });
      note.textContent = rows.length ? rows.length + ' found in all of Ontario. Click a name to see its ground.' : 'No company by that name holds ground in Ontario.';
    } else {
      rows = inView;
      note.textContent = rows.length ? rows.length + ' holder' + (rows.length === 1 ? '' : 's') + ' on the map now, largest first. Untick to hide; click a name to single it out.' : 'No held ground in this view.';
    }
    more = rows.length - showN; list.textContent = '';
    rows.slice(0, showN).forEach(function (t) {
      var h = H(t.i), li = document.createElement('li');
      li.className = 'who' + (focus === t.i ? ' on' : '') + (shown(t.i) ? '' : ' off');
      li.style.borderLeftColor = h.colour;
      li.innerHTML = '<input type="checkbox"' + (hidden[t.i] ? '' : ' checked') + ' aria-label="Show ' + esc(nameOf(h)) + '"><a href="#" role="button" aria-pressed="' + (focus === t.i) + '"><b>' + esc(nameOf(h)) + '</b><small>' + num(t.ha) + ' ha' + (t.all ? ' in Ontario' : ' on the map') +
        (h.type === 'private' ? '' : ' · ' + num(h.pieces.claim) + ' claim' + (h.pieces.claim === 1 ? '' : 's') + ' in Ontario') + '</small></a>';
      li.querySelector('input').addEventListener('change', function (e) { if (e.target.checked) delete hidden[t.i]; else hidden[t.i] = 1; if (!e.target.checked && focus === t.i) focus = null; restyle(); });
      li.querySelector('a').addEventListener('click', function (e) { e.preventDefault(); single(focus === t.i && !t.all ? null : t.i, t.all); });
      list.appendChild(li);
    });
    if (more > 0) {
      var m = document.createElement('button'); m.type = 'button'; m.className = 'btn sm'; m.textContent = 'Show more (' + num(more) + ')';
      m.addEventListener('click', function () { showN += 30; draw(); }); list.appendChild(m);
    }
  }
  function single(i, zoom, keepCard) {
    focus = i; if (i !== null) delete hidden[i];
    if (!keepCard) map.closePopup();
    var h = i === null ? null : H(i);
    card.hidden = !h;
    if (h) {
      card.innerHTML = '<b>' + esc(h.type === 'private' ? 'Private holders' : h.name) + '</b><br>' + facts(h) +
        '<div style="margin-top:6px">' + (h.box ? '<button type="button" class="btn sm" data-a="all">Show all its ground</button> ' : '') + '<button type="button" class="btn sm" data-a="off">Show everyone</button></div>';
      card.querySelectorAll('button').forEach(function (b) { b.addEventListener('click', function () { if (b.getAttribute('data-a') === 'off') { find.value = ''; single(null); } else fit(h); }); });
    }
    // "Show only this holder" means only it (2026-12-24, Graham: "show only dome mine still shows stardust and kirkland gold"): the set's own
    // red ground and names and the other sets' cyan ground step aside too, and come back with "Show everyone"
    map.getContainer().classList.toggle('ob-who-solo', i !== null);
    blocks.setStyle(style); draw(); label();
    if (h && zoom) fit(h);
  }
  (function () { var st = document.createElement('style');
    st.textContent = '.ob-who-solo .leaflet-whoother-pane, .ob-who-solo .ob-redline, .ob-who-solo .ob-glow, .ob-who-solo .ob-label.ob-own { display:none !important; }';
    document.head.appendChild(st); })();
  function facts(h) {
    return 'In all of Ontario: ' + num(h.ha) + ' ha' + (h.type === 'private' ? '' : ', ' + esc(pieces(h.pieces))) + '.' +
      (h.due ? '<br>' + num(h.due) + ' claim' + (h.due === 1 ? '' : 's') + ' due within 6 months.' : '') + (h.shared ? '<br>' + num(h.shared) + ' held with someone else.' : '') +
      (h.type === 'number' ? '<br><small>The province lists this company by number only.</small>' : '');
  }
  function fit(h) { if (h.box) map.fitBounds([[h.box[0], h.box[1]], [h.box[2], h.box[3]]], { maxZoom: 12, padding: [30, 30], animate: false }); }
  find.addEventListener('input', function () { showN = 15; draw(); });
  $('ob-who-all').addEventListener('click', function () { hidden = {}; focus = null; card.hidden = true; restyle(); });
  $('ob-who-none').addEventListener('click', function () { focus = null; card.hidden = true; inView.forEach(function (t) { hidden[t.i] = 1; }); restyle(); });

  // ---- the all-Ontario table (Holders tab, folded): every holder, sortable, filterable ----
  var sortBy = 'claim', tblN = 50, tq = $('ob-who-tq'), tbody = $('ob-who-tbody'), tmore = $('ob-who-tmore');
  function val(h, k) { return k === 'ha' ? h.ha : k === 'due' ? h.due : (h.pieces[k] || 0); }
  function drawTable() {
    if (!book) return;
    var q = tq.value.trim().toLowerCase();
    var rows = book.holders.filter(function (h) { return h.type !== 'private' && (q.length < 2 || h.name.toLowerCase().indexOf(q) >= 0); })
      .sort(function (a, b) { return val(b, sortBy) - val(a, sortBy) || b.ha - a.ha; });
    tbody.textContent = '';
    rows.slice(0, tblN).forEach(function (h) {
      var tr = document.createElement('tr');
      tr.innerHTML = '<td><span class="ob-who-sw" style="background:' + h.colour + '"></span>' + (h.box ? '<a href="#">' + esc(h.name) + '</a>' : esc(h.name)) + '</td><td class="n">' + num(h.pieces.claim) +
        '</td><td class="n">' + num(h.ha) + '</td><td class="n">' + num(h.due) + '</td>';
      var a = tr.querySelector('a'); if (a) a.addEventListener('click', function (e) { e.preventDefault(); single(h.i, true); });
      tbody.appendChild(tr);
    });
    tmore.hidden = rows.length <= tblN; tmore.textContent = 'Show more (' + num(rows.length - tblN) + ')';
    document.querySelectorAll('#ob-who-table th[data-sort]').forEach(function (th) { var on = th.getAttribute('data-sort') === sortBy; th.classList.toggle('by', on); th.setAttribute('aria-sort', on ? 'descending' : 'none'); });
  }
  tq.addEventListener('input', function () { tblN = 50; drawTable(); });
  tmore.addEventListener('click', function () { tblN += 100; drawTable(); });
  document.querySelectorAll('#ob-who-table th[data-sort]').forEach(function (th) { th.addEventListener('click', function () { sortBy = th.getAttribute('data-sort'); drawTable(); }); });

  // ---- a click on a claim group: its card in the side panel (holder, this block, Ontario totals, the claims at that spot read live) ----
  blocks.on('click', function (e) {
    var i = e.layer.feature.properties.h, h = H(i);
    if (!shown(i)) return;
    L.DomEvent.stopPropagation(e);
    var head = '<b><span class="ob-who-sw" style="background:' + h.colour + '"></span>' + esc(h.type === 'private' ? 'Private holder' : h.name) + '</b>' +
      '<p style="margin:4px 0">This group: ' + num(e.layer.feature.properties.ha) + ' ha.<br>' + facts(h) + '</p>' +
      (h.type === 'private' ? '' : '<p style="margin:4px 0"><button type="button" class="btn sm" data-who-a="only" data-h="' + i + '">Show only this holder</button>' + (h.box ? ' <button type="button" class="btn sm" data-who-a="all" data-h="' + i + '">All its ground</button>' : '') + '</p>');
    var spot = !window.obRankOK ? '' : '<p style="margin:8px 0 0"><a href="/map/rank?lat=' + e.latlng.lat.toFixed(5) + '&lon=' + e.latlng.lng.toFixed(5) + '&r=1">Rank 1 km round this spot</a></p>';
    var pop = L.popup({ maxWidth: 330 }); pop._obLayer = e.layer;
    pop.setLatLng(e.latlng).setContent(body('<small>Asking the province which claim this is…</small>')).openOn(map);
    function body(mid) { return '<div class="ob-pop">' + head + '<h4 style="margin:10px 0 4px;font-size:13px">At this spot</h4>' + mid + spot + o.cite('holders') + '</div>'; }
    fetch('/api/geo/holders/at?lat=' + e.latlng.lat.toFixed(6) + '&lon=' + e.latlng.lng.toFixed(6), { credentials: 'same-origin' }).then(function (r) { if (!r.ok) throw 0; return r.json(); }).then(function (d) {
      var t = d.pieces.map(function (p) {
        return '<div style="margin-bottom:4px"><b>' + esc(p.kind.charAt(0).toUpperCase() + p.kind.slice(1) + ' ' + p.id) + '</b>' + (p.due ? ' · due ' + esc(p.due) : '') + (p.status && p.status !== 'Active' ? ' · ' + esc(p.status) : '') +
          (/^surface/i.test(p.right) ? ' · surface rights only' : '') + (window.obRankOK ? ' · <a href="/map/rank?q=' + encodeURIComponent(p.id) + '">Rank it</a>' : '') + '<br><small>' + p.holders.map(function (w) { return esc(w.name) + (w.pct !== null && p.holders.length > 1 ? ' ' + w.pct + '%' : ''); }).join(', ') + '</small>' +
          (p.part ? '<br><small><b>Part of ' + esc(p.part) + '</b></small>' : '') + '</div>';
      }).join('');
      pop.setContent(body(t || '<small>The province shows no claim at this exact spot today.</small>'));
    }).catch(function () { pop.setContent(body('<small>The province\'s claims service did not answer. Try again in a minute.</small>')); });
  });
  document.addEventListener('click', function (e) {   // the card's buttons (the card lives in the side panel, so listen on the page)
    var b = e.target.closest && e.target.closest('[data-who-a]'); if (!b) return;
    var i = +b.getAttribute('data-h'), h = H(i); if (!h) return;
    if (b.getAttribute('data-who-a') === 'all') { single(i, true, true); } else { single(focus === i ? null : i, false, true); b.textContent = focus === i ? 'Show everyone' : 'Show only this holder'; }
  });

  // ---- likely open ground: grid cells MLAS marks Available, live, camp-sized views only (a filter under the Claims tick) ----
  function openRefresh() {
    var on = map.hasLayer(layer) && ticked('ob-who-open', false), b = map.getBounds(), my = ++openSeq, n = $('ob-who-open-note');
    if (!on) { open.clearLayers(); if (n) n.textContent = ''; return; }
    if (b.getEast() - b.getWest() > 0.55 || b.getNorth() - b.getSouth() > 0.40) { open.clearLayers(); n.textContent = 'zoom in to a camp (about 40 km across)'; return; }
    n.textContent = 'asking the province…';
    fetch('/api/claims/open?bbox=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(4); }).join(','), { credentials: 'same-origin' })
      .then(function (r) { if (!r.ok) throw 0; return r.json(); }).then(function (d) {
        if (my !== openSeq || d.tooBig) return;
        open.clearLayers();
        d.cells.forEach(function (c) {
          L.polygon(c.r.map(function (ring) { return ring.map(function (p) { return [p[1], p[0]]; }); }), { renderer: openCanvas, pane: 'whoopen', color: '#1e7b34', weight: .8, fillColor: '#2ea043', fillOpacity: .4 })
            .bindPopup('<div class="ob-pop"><b>Open grid cell ' + esc(c.l) + '</b><p style="margin:4px 0">' + (c.tw ? esc(c.tw) + ' Township · ' : '') + num(c.ha) + ' ha</p>The province shows this cell as available: likely open for staking.' +
              '<span class="src">Ontario MLAS, read ' + esc(d.read.slice(0, 10)) + '. Check the cell in MLAS before staking.</span></div>').addTo(open);
        });
        n.textContent = d.cells.length ? num(d.cells.length) + ' cells here; check MLAS before staking' : 'none in this view';
      }).catch(function () { if (my === openSeq) n.textContent = 'the province did not answer; move the map to try again'; });
  }
  document.addEventListener('change', function (e) {   // the filters are made by the Layers panel after this runs, so listen on the page
    var id = e.target && e.target.id;
    if (id === 'ob-who-open') openRefresh();
    else if (/^ob-who-(co|num|priv|due)$/.test(id)) { if (focus !== null && !shown(focus)) { focus = null; card.hidden = true; } restyle(); }
  });

  // ---- the other highlight sets' own ground (2026-12-22, Graham: "Highlight Eby-Otto"): only sets this login may open (/api/set/others),
  // a cyan glowing outline (no label since 2026-12-24), one tick each under the Claims filters; never clickable, so a click still reaches the claim ----
  map.createPane('whoother'); map.getPane('whoother').style.zIndex = 460; map.getPane('whoother').style.pointerEvents = 'none';
  var others = {}, othersAsked = false;
  function loadOthers() {
    if (othersAsked) return; othersAsked = true;
    fetch('/api/set/others', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; }).then(function (d) {
      if (!d || !d.features.length) return;
      var svg = L.svg({ pane: 'whoother' }), box = $('ob-who-sets'), html = '';
      d.features.forEach(function (f) {
        var s = f.properties.slug, g = others[s] || (others[s] = { name: f.properties.set, layer: L.layerGroup() });
        // outline only: the "name · set" labels were taken off (2026-12-24, Graham: "Dont have these labels" - they covered the set's own names)
        L.geoJSON(f, { renderer: svg, interactive: false, style: { color: '#00b8d4', weight: 1.8, opacity: .8, fill: false, className: 'ob-other-glow' } }).addTo(g.layer);
      });
      Object.keys(others).forEach(function (s) {
        html += '<label class="ob-lay-sub"><input type="checkbox" data-other="' + esc(s) + '" checked> <i class="sw" style="background:#00b8d4"></i>' + esc(others[s].name) + '’s ground</label>';
        layer.addLayer(others[s].layer);
      });
      if (box) box.innerHTML = html;
      setTimeout(label, 0);
    }).catch(function () { });
  }
  document.addEventListener('change', function (e) {
    var s = e.target && e.target.getAttribute && e.target.getAttribute('data-other'); if (!s || !others[s]) return;
    if (e.target.checked) layer.addLayer(others[s].layer); else layer.removeLayer(others[s].layer);
    label();
  });

  // ---- on and off: rock colours, faults and dots bury the holder colours, so those layers step aside (each can be ticked back on in the
  // Layers panel) and the photo base goes under; switching off puts back what was there ----
  layer.on('add', function () {
    setTimeout(function () {
      aside = o.aside.filter(function (x) { return map.hasLayer(x); }); aside.forEach(function (x) { map.removeLayer(x); });
      wasStreet = map.hasLayer(o.street); if (wasStreet) { map.removeLayer(o.street); o.photo.addTo(map); }
    }, 0);
    box.hidden = false; btn.setAttribute('aria-pressed', 'true'); btn.textContent = 'Hide claims on the map';
    note.textContent = 'Loading…';
    loadOthers();
    if (book) return refresh();
    fetch('/api/geo/holders/list', { credentials: 'same-origin' }).then(function (r) { return r.status === 200 ? r.json() : null; }).then(function (d) {
      if (!d) { note.textContent = 'Not built yet. An owner can build it under Admin, Public map layers.'; return; }
      book = d; $('ob-who-src').textContent = 'Ontario’s public claims record (MLAS), read ' + d.built.slice(0, 10) + '; a click and the open cells are read live. Not a title search. Joint ground is drawn for the largest share. Private people are not named.';
      drawTable(); refresh();
    }).catch(function () { note.textContent = 'The holder list did not load. Switch it off and on to try again.'; });
  });
  layer.on('remove', function () {
    seq++; openSeq++; clearTimeout(timer); blocks.clearLayers(); labels.clearLayers(); open.clearLayers(); box.hidden = true; focus = null; card.hidden = true;
    btn.setAttribute('aria-pressed', 'false'); btn.textContent = 'Show claims on the map';
    setTimeout(function () {
      aside.forEach(function (x) { x.addTo(map); }); aside = [];
      if (wasStreet && map.hasLayer(o.photo)) { map.removeLayer(o.photo); o.street.addTo(map); }
      wasStreet = false;
    }, 0);
  });
  btn.addEventListener('click', function () { if (map.hasLayer(layer)) map.removeLayer(layer); else layer.addTo(map); });
  map.on('moveend', refresh);
  map.on('baselayerchange', function () { if (map.hasLayer(layer)) blocks.setStyle(style); });
  if (/[?&]who=1/.test(location.search)) setTimeout(function () { layer.addTo(map); }, 0);
  return layer;
}
