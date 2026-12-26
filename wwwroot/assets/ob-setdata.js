// A highlight set's own data (grid lines, trails, points: Admin › Highlight sets › {set} › Own map data; import plan stage A, 2026-12-23).
// The page puts the list it may show in window.OB_SETDATA ([{id, name, label, kind, colour, count, source}]); shapes come from /api/setdata/{id},
// which checks the set's grant again. obSetDataMap(map) -> a Layers-panel group for /map; obSetData3d() draws them on the 3D ground.
(function () {
  'use strict';
  var LIST = window.OB_SETDATA || [];
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function title(d) { return d.name + (d.label ? ' ' + d.label : ''); }
  var cache = {};
  // Conductors (EM / IP picks) as a symbol, not the words "Conductor 25" (Graham 2026-12-24: "Conductor should be images...not words"):
  // a point whose type or name says conductor gets a lightning-bolt badge in the set's colour; its name moves to the hover tip and the card.
  function isCond(f) { var q = f.properties || {}, p = q.p || {}; return /conductor/i.test(p.type || q.type || '') || /^conductor\b/i.test(q.name || ''); }
  var BOLT = [[19, 5], [9, 18], [15, 18], [12, 27], [23, 13], [17, 13], [20, 5]];   // on a 32 px square
  function condSvg(col) {
    return '<svg xmlns="http://www.w3.org/2000/svg" width="20" height="20" viewBox="0 0 32 32"><circle cx="16" cy="16" r="14" fill="' + esc(col) + '" stroke="#16232f" stroke-width="2.5"/>' +
      '<path d="M' + BOLT.map(function (b) { return b.join(' '); }).join(' L') + 'Z" fill="#fff" stroke="#16232f" stroke-width="1.2" stroke-linejoin="round"/></svg>';
  }
  function condIcon(col) { return L.divIcon({ className: 'ob-sd-cond', html: condSvg(col), iconSize: [20, 20], iconAnchor: [10, 10] }); }
  // a grid line's name as a chainage, the way grids are written on maps (kirklandgold.com): "1600E" -> "16+00E", "350N" -> "3+50N"
  function chain(n) { var m = /^(-?\d+)\s*([NSEW])$/i.exec(String(n || '').trim()); if (!m) return n; var v = Math.abs(+m[1]); return Math.floor(v / 100) + '+' + ('0' + v % 100).slice(-2) + m[2].toUpperCase(); }

  // Station lines (kirklandgold.com's dashed 100 m lines across the grid): from a grid-lines file's own lines. Their common direction is the grid's
  // "north"; the line named Baseline... is station 0; every 100 m from the southmost to the northmost reading, across the whole grid, labelled at both ends.
  function stations(fc) {
    var lat0 = 0, n0 = 0; fc.features.forEach(function (f) { if (f.geometry.type === 'LineString') { lat0 += f.geometry.coordinates[0][1]; n0++; } });
    if (n0 < 3) return null; lat0 /= n0;
    var kx = 111320 * Math.cos(lat0 * Math.PI / 180), ky = 110540, lon0 = fc.features[0].geometry.coordinates[0][0];
    function xy(c) { return [(c[0] - lon0) * kx, (c[1] - lat0) * ky]; }
    function ll(p) { return [p[1] / ky + lat0, p[0] / kx + lon0]; }
    var lines = [], base = null, ux = 0, uy = 0;
    fc.features.forEach(function (f) {
      if (f.geometry.type !== 'LineString') return;
      var c = f.geometry.coordinates, a = xy(c[0]), b = xy(c[c.length - 1]), dx = b[0] - a[0], dy = b[1] - a[1], L = Math.hypot(dx, dy); if (L < 20) return;
      if (/^base/i.test(f.properties.name || '')) { base = [a, b]; return; }
      if (dy < 0) { dx = -dx; dy = -dy; } lines.push([a, b]); ux += dx / L; uy += dy / L;
    });
    if (!base || lines.length < 3) return null;
    var L2 = Math.hypot(ux, uy); ux /= L2; uy /= L2;   // along the lines ("north"); across = (uy, -ux) ("east")
    function along(p) { return p[0] * ux + p[1] * uy; } function across(p) { return p[0] * uy - p[1] * ux; }
    var s0 = (along(base[0]) + along(base[1])) / 2, lo = Infinity, hi = -Infinity, w0 = Infinity, w1 = -Infinity;
    lines.forEach(function (l) { l.forEach(function (p) { var a = along(p) - s0, c = across(p); lo = Math.min(lo, a); hi = Math.max(hi, a); w0 = Math.min(w0, c); w1 = Math.max(w1, c); }); });
    var out = [];
    for (var st = Math.ceil(lo / 100) * 100; st <= hi + 1; st += 100) {
      if (Math.abs(st) < 1) continue;   // the baseline itself is drawn as a line
      var pt = function (c) { var a = st + s0; return ll([a * ux + c * uy, a * uy - c * ux]); };
      out.push({ a: pt(w0 - 15), b: pt(w1 + 15), t: Math.abs(st / 100) + '+00' + (st > 0 ? 'N' : 'S') });
    }
    // top(lon/lat on a line) -> the spot straight up the line at the grid's top edge: every name in one row, as kirklandgold.com
    // span(lon/lat on a line) -> [[lon,lat] at the grid's south edge, [lon,lat] at the name row]: the faint dotted run each line carries on as (kirklandgold.com; Graham 2026-12-23)
    out.span = function (c) { var q = across(xy(c)); return [lo + s0, hi + s0 + 10].map(function (a) { var r = ll([a * ux + q * uy, a * uy - q * ux]); return [r[1], r[0]]; }); };
    out.top = function (c) { var q = across(xy(c)), a = hi + s0 + 10; return ll([a * ux + q * uy, a * uy - q * ux]); };
    return out;
  }
  function get(id) {
    return cache[id] || (cache[id] = fetch('/api/setdata/' + id, { credentials: 'same-origin' }).then(function (r) { if (!r.ok) throw new Error(r.status); return r.json(); }));
  }

  // ---- richer kinds (2026-12-23, Kirkland Gold sample import; any client's uploads read the same way: Services/SetDataReaders.cs)
  // the rail menu of each kind (Services/SetData.cs Kinds keeps the same list)
  var MENU = { gridlines: 'surveys', survey: 'surveys', picture: 'surveys', model: 'surveys', holes: 'drilling', planned: 'drilling', photos: 'drilling', samples: 'minerals', showings: 'minerals',
    geology: 'geology', targets: 'targets', land: 'land', access: 'access', shapes: 'other', points: 'other' };
  // gold bands, g/t (the same as the property pack's tubes, ob-pack.js)
  var BANDS = [[10, '#7b2cff', '10 g/t and up'], [3, '#ff3b30', '3 – 10 g/t'], [1, '#ff9f1a', '1 – 3 g/t'], [.5, '#ffe14d', '0.5 – 1 g/t'], [.1, '#9fc3d6', '0.1 – 0.5 g/t']];
  function band(g) { if (g == null) return null; for (var i = 0; i < BANDS.length; i++) if (g >= BANDS[i][0]) return BANDS[i]; return null; }
  function bandKey() { return BANDS.map(function (b) { return '<div><i class="sw" style="background:' + b[1] + '"></i>' + b[2] + '</div>'; }).join('') + '<div><i class="sw" style="background:#8a8f96"></i>under 0.1 g/t or no gold</div>'; }
  // a value in g/t from its unit (ppb, ppm, g/t, oz/t, %)
  function gpt(v, u) {
    if (v == null || isNaN(v)) return null; u = String(u || 'g/t').toLowerCase().replace(/\s/g, '');
    return u === 'ppb' ? v / 1000 : u === 'oz/t' || u === 'opt' ? v * 34.2857 : u === '%' || u === 'pct' ? v * 10000 : v;
  }
  // a point's gold from its columns: au_ppb, au_gpt, au_g/t, au_ppm, au_oz/t, au (g/t)
  function auOf(p) {
    if (!p) return null;
    for (var k in p) { var m = /^au(?:[_ (]*(ppb|ppm|gpt|g\/t|opt|oz\/t))?\)?$/i.exec(k); if (m && typeof p[k] === 'number') return gpt(p[k], m[1] || 'g/t'); }
    return null;
  }
  // a hole's gold intervals [from, to, g/t, sample], best first
  function holeGold(p) {
    return (p && p.assays || []).filter(function (a) { return /^au$/i.test(a[2]); }).map(function (a) { return [a[0], a[1], gpt(a[3], a[4]), a[5]]; })
      .filter(function (a) { return a[2] != null; });
  }
  function fmt(g) { return g >= 10 ? g.toFixed(1) : g >= 1 ? g.toFixed(2) : g.toFixed(3); }
  function propsHtml(p, skip) {
    var out = []; for (var k in p) { if ((skip || []).indexOf(k) >= 0 || p[k] == null || typeof p[k] === 'object') continue; out.push('<tr><th>' + esc(k.replace(/_/g, ' ')) + '</th><td>' + esc(p[k]) + '</td></tr>'); if (out.length >= 14) break; }
    return out.length ? '<table class="ob-sd-props">' + out.join('') + '</table>' : '';
  }
  // ---- photos (2026-12-23, kind "photos": Services/SetDataPhotos.cs): photos taken at the same spot (~10 m) share one marker; the card shows their thumbnails,
  // a click opens the 1,600 px copy. Both come through /api/setdata/{id}/photo/{n} (the set's access check).
  function photoSpots(fc) {
    var by = {}, out = [];
    fc.features.forEach(function (f) {
      if (f.geometry.type !== 'Point') return; var c = f.geometry.coordinates, k = c[0].toFixed(4) + ',' + c[1].toFixed(4);
      if (!by[k]) out.push(by[k] = { at: c, list: [] }); by[k].list.push(f);
    });
    out.forEach(function (s) { s.list.sort(function (a, b) { var p = a.properties.p || {}, q = b.properties.p || {}; return (+p.from || 0) - (+q.from || 0) || String(a.properties.name).localeCompare(b.properties.name); }); });
    return out;
  }
  function photoThumbs(id, list) {
    return '<div style="display:grid;grid-template-columns:repeat(auto-fill,minmax(104px,1fr));gap:6px;margin:6px 0">' + list.map(function (f) {
      var p = f.properties.p || {}, src = '/api/setdata/' + id + '/photo/' + p.photo, sub = [p.taken, p.picket].filter(Boolean).join(' · ');
      return '<a href="' + src + '" target="_blank" rel="noopener" title="' + esc(f.properties.name || '') + '" style="text-decoration:none;color:inherit"><img src="' + src + '?s=t" loading="lazy" alt="' + esc(f.properties.name || 'photo') +
        '" style="width:100%;aspect-ratio:3/2;object-fit:cover;border-radius:4px;background:#e4e6ea;display:block"><small style="display:block;line-height:1.2;margin-top:2px">' + esc(f.properties.name || '') + (sub ? '<br><span style="color:#7a7f87">' + esc(sub) + '</span>' : '') + '</small></a>';
    }).join('') + '</div>';
  }
  function photoCard(s, d) {
    var f0 = s.list[0].properties, p0 = f0.p || {}, hole = s.list.every(function (f) { return (f.properties.p || {}).hole === p0.hole; }) ? p0.hole : null;
    return '<h3>' + esc(hole ? hole + ': ' + s.list.length + ' core photo' + (s.list.length > 1 ? 's' : '') : s.list.length > 1 ? s.list.length + ' photos here' : f0.name || 'Photo') + '</h3><p>' + esc(title(d)) + '</p>' +
      (hole ? '<p class="fine">At the collar; the metres are along the hole. Click a photo for the large copy.</p>' : '<p class="fine">Click a photo for the large copy.</p>') + photoThumbs(d.id, s.list) +
      (d.source ? '<p class="fine">Source: ' + esc(d.source) + '</p>' : '') + '<p class="fine">This set\'s own data: shown only to its logins.</p>';
  }
  // ---- public drill holes a set's own holes already carry (2026-12-25, Bulk additions for Graham: "Yes, do both"; Kirkland Gold: 103 of its 120 are in the province's database).
  // Covered = the same province hole number (`ogs_hole` in the set's collar file), else a collar within 15 m with the same year or a length within 1 m (the public
  // record sends no hole name). Only `holes` datasets cover; planned holes cover nothing. 3D uses it (obSetData3d -> ob3.refilterHoles); /map has the same rule in Map/Index.cshtml.
  function holeCover(fcs) {
    var ogs = {}, pts = [];
    fcs.forEach(function (fc) { fc.features.forEach(function (f) {
      var p = f.properties.p || {}, g = f.geometry || {}, c = g.type === 'Point' ? g.coordinates : g.type === 'LineString' ? g.coordinates[0] : null;
      if (+p.ogs_hole) ogs[+p.ogs_hole] = 1; else if (c) pts.push({ lon: c[0], lat: c[1], y: parseInt(p.year, 10) || null, m: +p.length || null });
    }); });
    return function (id, lat, lon, year, len) {
      if (ogs[+id]) return true; var k = 111320 * Math.cos(lat * Math.PI / 180);
      return pts.some(function (h) { var dx = (lon - h.lon) * k, dy = (lat - h.lat) * 110540; return dx * dx + dy * dy <= 225 && ((h.y && +year === h.y) || (h.m && len && Math.abs(len - h.m) <= 1)); });
    };
  }
  window.obSetDataHoleCover = holeCover;
  function holeCard(n, p, d) {
    var g = holeGold(p).sort(function (a, b) { return b[2] - a[2]; }), best = g.slice(0, 6);
    return '<h3>' + esc(n) + '</h3><p>' + esc(title(d)) + (d.kind === 'planned' ? ' · <b>planned, not drilled</b>' : '') + '</p>' +
      '<p>' + [p.year, p.company, p.length != null ? p.length + ' m' : null, p.az != null ? 'az ' + p.az + '°' : null, p.dip != null ? 'dip ' + p.dip + '°' : null].filter(Boolean).map(esc).join(' · ') + '</p>' +
      (p.surveys ? '<p class="fine">Path from ' + p.surveys + ' downhole survey' + (p.surveys > 1 ? 's' : '') + ' (minimum curvature).</p>' : p.path ? '<p class="fine">Path straight at the collar\'s azimuth and dip (no downhole surveys).</p>' : '') +
      (best.length ? '<p><b>Best gold</b></p><table class="ob-sd-props">' + best.map(function (a) { return '<tr><th>' + a[0] + '–' + a[1] + ' m</th><td><b>' + fmt(a[2]) + ' g/t</b>' + (a[3] ? ' <span class="fine">' + esc(a[3]) + '</span>' : '') + '</td></tr>'; }).join('') + '</table>' +
        '<p class="fine">' + g.length + ' gold assay' + (g.length === 1 ? '' : 's') + ' on this hole' + ((p.assays || []).length > g.length ? ', ' + ((p.assays || []).length - g.length) + ' other values' : '') + '.</p>' : (p.assays ? '<p class="fine">' + p.assays.length + ' assay values, no gold.</p>' : '')) +
      (p.logs ? '<p class="fine">' + p.logs.length + ' logged intervals.</p>' : '') +
      propsHtml(p, ['hole', 'year', 'company', 'length', 'az', 'dip', 'surveys', 'elev']);
  }

  // ---- /map: one Layers row per dataset, fetched the first time it is ticked; names as small labels from zoom 14
  window.obSetDataMap = function (map) {
    if (!LIST.length) return null;
    if (!document.getElementById('ob-sd-css')) { var css = document.createElement('style'); css.id = 'ob-sd-css';   // the cards' small tables (kept here: the page belongs to another session)
      css.textContent = '.ob-sd-props{border-collapse:collapse;font-size:12px;margin:4px 0}.ob-sd-props th{text-align:left;font-weight:500;color:#667;padding:1px 8px 1px 0;vertical-align:top}.ob-sd-props td{padding:1px 0}'; document.head.appendChild(css); }
    if (!map.getPane('setdata')) { var p = map.createPane('setdata'); p.style.zIndex = 640; }
    if (!map.getPane('setpic')) { var pp = map.createPane('setpic'); pp.style.zIndex = 420; pp.style.pointerEvents = 'none'; }   // survey pictures: over the base map, under lines and labels (over the property's red fill, which would tint their colours)
    function zoomCls() { map.getContainer().classList.toggle('ob-sd-far', map.getZoom() < 14); }
    // names that would cover one already shown are hidden until you zoom in (left to right, so every 2nd or 5th line keeps its name)
    var tips = [];
    function tidy() {
      var used = [].map.call(map.getContainer().querySelectorAll('.ob-label'), function (el) { return el.getBoundingClientRect(); }).filter(function (r) { return r.width; });   // the property names stay clear
      tips.filter(function (t) { return t._map; }).map(function (t) { return { t: t, el: t.getElement() }; }).filter(function (x) { return x.el; })
        .sort(function (a, b) { return a.t.getLatLng().lng - b.t.getLatLng().lng; })
        .forEach(function (x) {
          x.el.style.visibility = ''; var r = x.el.getBoundingClientRect();
          var hit = used.some(function (u) { return r.left < u.right + 3 && r.right > u.left - 3 && r.top < u.bottom && r.bottom > u.top; });
          if (hit) x.el.style.visibility = 'hidden'; else used.push(r);
        });
    }
    map.on('zoomend', function () { zoomCls(); setTimeout(tidy, 0); }); zoomCls();
    var rows = LIST.filter(function (d) { return d.kind !== 'model'; }).map(function (d) {   // 3D models: the 3D view only
      var g = L.layerGroup(), loaded = false;
      g.on('add', function () {
        if (loaded) return; loaded = true;
        get(d.id).then(function (fc) {
          var grid = d.kind === 'gridlines';
          var st = grid ? stations(fc) : null;
          if (st) st.forEach(function (s) {
            L.polyline([s.a, s.b], { pane: 'setdata', color: d.colour, weight: 1, opacity: .7, dashArray: '3 5', interactive: false }).addTo(g);
            [[s.a, 'left'], [s.b, 'right']].forEach(function (e) {
              var t = L.tooltip({ permanent: true, direction: e[1], className: 'ob-sd-label ob-sd-st', interactive: false }).setLatLng(e[0]).setContent(s.t); g.addLayer(t);
            });
          });
          if (d.kind === 'picture') {   // a gridded survey image, under the lines
            fc.features.forEach(function (f) {
              var r = f.geometry.coordinates[0], w = Math.min(r[0][0], r[2][0]), e = Math.max(r[0][0], r[2][0]), so = Math.min(r[0][1], r[2][1]), no = Math.max(r[0][1], r[2][1]);
              L.imageOverlay('/api/setdata/' + d.id + '/image', [[so, w], [no, e]], { pane: 'setpic', opacity: .75, interactive: false }).addTo(g);
            });
            var kel = document.getElementById('sdk' + d.id); if (kel && fc.features[0]) kel.innerHTML = picKey(fc.features[0].properties.p);
            return;
          }
          if (d.kind === 'photos') {   // one camera marker per spot, the count beside it when several (photoCard)
            photoSpots(fc).forEach(function (s) {
              var n = s.list.length, ic = L.divIcon({ className: '', iconSize: [22, 22], iconAnchor: [11, 11], html: '<div title="' + n + ' photo' + (n > 1 ? 's' : '') + '" style="width:22px;height:22px;border-radius:50%;background:' + d.colour +
                ';border:2px solid #fff;box-shadow:0 1px 3px rgba(0,0,0,.5);display:flex;align-items:center;justify-content:center;position:relative"><svg width="12" height="12" viewBox="0 0 24 24" fill="#fff"><path d="M9 4 7.2 6H4a2 2 0 0 0-2 2v10a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-3.2L15 4H9zm3 4.5a4.5 4.5 0 1 1 0 9 4.5 4.5 0 0 1 0-9z"/></svg>' +
                  (n > 1 ? '<b style="position:absolute;left:17px;top:-7px;font:700 10px/14px system-ui;background:#fff;color:#222;border-radius:7px;padding:0 4px;box-shadow:0 0 0 1px rgba(0,0,0,.25)">' + n + '</b>' : '') + '</div>' });
              L.marker([s.at[1], s.at[0]], { icon: ic, pane: 'setdata', keyboard: false }).on('click', function (e) { L.DomEvent.stopPropagation(e); L.popup({ maxWidth: 480 }).setLatLng(e.latlng).setContent(photoCard(s, d)).openOn(map); }).addTo(g);
            });
            return;
          }
          var holes = d.kind === 'holes' || d.kind === 'planned';
          // a file of many small shapes (the 1,012 outcrops of the 1994-96 geology map): solid with a light edge so a 12 m² outcrop still shows, no names (the card has them), as in 3D
          var many = fc.features.filter(function (f) { return /Polygon/.test(f.geometry.type); }).length > 150;
          if (d.kind === 'samples') fc = { type: 'FeatureCollection', features: fc.features.slice().sort(function (a, b) { return (auOf(a.properties.p) || -1) - (auOf(b.properties.p) || -1); }) };   // gold drawn last, on top
          L.geoJSON(fc, {
            pane: 'setdata',
            style: function (f) { if (d.kind === 'samples' && f.geometry.type === 'Point') return {};   // the dots keep their own edge (pointToLayer)
              if (many && /Polygon/.test(f.geometry.type)) return { color: '#fff3e0', weight: 1.5, opacity: .85, fillColor: d.colour, fillOpacity: .9, smoothFactor: 0 }; return grid ? { color: d.colour, weight: 1, opacity: .8 } : holes ? { color: d.colour, weight: 2, opacity: .9, dashArray: d.kind === 'planned' ? '4 4' : null } : { color: d.colour, weight: 2, opacity: .95 }; },
            pointToLayer: function (f, ll) {
              var au = d.kind === 'samples' ? auOf(f.properties.p) : null, b = band(au);
              if (d.kind === 'samples') return L.circleMarker(ll, b ? { pane: 'setdata', radius: 5, color: '#222', weight: 1, fillColor: b[1], fillOpacity: .95 } : { pane: 'setdata', radius: 2.5, color: '#222', weight: .5, opacity: .5, fillColor: '#c9ced4', fillOpacity: .55 });   // no gold: small and faint, as in 3D
              if (holes) { var hb0 = band(holeGold(f.properties.p).reduce(function (m, a) { return Math.max(m, a[2]); }, -1));
                return L.circleMarker(ll, { pane: 'setdata', radius: hb0 ? 4.5 : 3, color: d.colour, weight: 1.5, fillColor: hb0 ? hb0[1] : d.colour, fillOpacity: .95 }); }
              if (isCond(f)) return L.marker(ll, { pane: 'setdata', icon: condIcon(d.colour || '#00e5ff'), keyboard: false });
              return L.circleMarker(ll, { pane: 'setdata', radius: f.properties.name && !holes ? 2 : 3.5, color: d.colour, weight: 1.5, fillOpacity: .9 });
            },
            onEachFeature: function (f, layer) {
              var n = f.properties.name, p = f.properties.p || {};
              if (holes && f.geometry.type === 'LineString') {   // the collar: a dot at the trace's start, coloured by the hole's best gold
                var c0 = f.geometry.coordinates[0], best = holeGold(p).reduce(function (m, a) { return Math.max(m, a[2]); }, -1), hb = band(best);
                var dot = L.circleMarker([c0[1], c0[0]], { pane: 'setdata', radius: hb ? 4.5 : 3, color: d.colour, weight: 1.5, fillColor: hb ? hb[1] : d.colour, fillOpacity: .95 }).addTo(g);
                dot.on('click', function (e) { L.DomEvent.stopPropagation(e); L.popup().setLatLng(e.latlng).setContent(holeCard(n, p, d)).openOn(map); });
              }
              if (holes || many) n = null;   // hole names: in the card, not on the map (dozens of collars)
              if (isCond(f)) { if (n) layer.bindTooltip(esc(n), { direction: 'top', offset: [0, -8], sticky: f.geometry.type !== 'Point' }); n = null; }   // the badge (or the axis line itself), not the words
              if (grid && st && f.geometry.type === 'LineString' && !/^base/i.test(n || '')) {   // the line carried on faint and dotted across the whole grid, up to its name (kirklandgold.com)
                var c1 = f.geometry.coordinates, sp = st.span(c1[0][1] > c1[c1.length - 1][1] ? c1[0] : c1[c1.length - 1]);
                L.polyline(sp.map(function (q) { return [q[1], q[0]]; }), { pane: 'setdata', color: d.colour, weight: 1, opacity: .45, dashArray: '1 5', interactive: false }).addTo(g);
              }
              if (n && d.kind !== 'samples') {   // a line's name at its north end (a grid line's top, as kirklandgold.com), a point's beside it
                var c = f.geometry.coordinates, at = f.geometry.type === 'Point' ? c : f.geometry.type === 'LineString' ? (c[0][1] > c[c.length - 1][1] ? c[0] : c[c.length - 1]) : f.geometry.type === 'Polygon' ? c[0][0] : null;
                var up = grid && f.geometry.type === 'LineString' && !/^base/i.test(n);   // grid lines: the name upright at the top of the line
                if (at) { var t = L.tooltip({ permanent: true, direction: f.geometry.type === 'Point' ? 'right' : 'top', className: 'ob-sd-label' + (up ? ' ob-sd-up' : ''), interactive: false, pane: 'tooltipPane' })
                  .setLatLng(up && st ? st.top(at) : [at[1], at[0]]).setContent(up ? '<span>' + esc(chain(n)) + '</span>' : esc(n)); g.addLayer(t); tips.push(t); }
              }
              layer.on('click', function (e) {
                L.DomEvent.stopPropagation(e);   // the card is this shape's, not the heat map square's under it
                var nm = f.properties.name, au = auOf(p);
                L.popup().setLatLng(e.latlng).setContent(holes ? holeCard(nm, p, d) + (d.source ? '<p class="fine">Source: ' + esc(d.source) + '</p>' : '') + '<p class="fine">This set\'s own data: shown only to its logins.</p>' :
                  '<h3>' + esc(nm || title(d)) + '</h3><p>' + esc(title(d)) + '</p>' + (au != null ? '<p><b>Gold ' + fmt(au) + ' g/t</b></p>' : '') + propsHtml(p) +
                  (d.source ? '<p class="fine">Source: ' + esc(d.source) + '</p>' : '') + '<p class="fine">This set\'s own data: shown only to its logins.</p>').openOn(map);
              });
            }
          }).addTo(g);
          setTimeout(tidy, 0);
        }).catch(function (e) { loaded = false; console.warn('Own data ' + d.id + ' did not draw:', e); });   // untick and tick again to retry
      });
      var what = { photos: 'photos', holes: 'holes', planned: 'planned holes', samples: 'samples', showings: 'showings', picture: 'picture', points: 'points' }[d.kind] || 'shapes';
      return { id: 'sd' + d.id, label: esc(title(d)), layer: g, on: d.kind === 'gridlines', menu: MENU[d.kind] || 'other',
        key: '<div><i class="sw" style="background:' + d.colour + '"></i>' + d.count.toLocaleString() + ' ' + what + '</div>' + (d.kind === 'samples' || d.kind === 'holes' ? '<small>Coloured by gold:</small>' + bandKey() : '') + (d.kind === 'picture' ? '<span id="sdk' + d.id + '"></span>' : '') +
          (d.source ? '<small>' + esc(d.source) + '</small>' : '') };
    });
    // one group per rail menu that has data (Map/Index.cshtml concats .groups; the old single group stays for pages that don't)
    var groups = [];
    rows.forEach(function (r) { var gr = groups.filter(function (x) { return x.menu === r.menu; })[0]; if (!gr) groups.push(gr = { menu: r.menu, title: { access: 'This set\'s own data: access', other: 'This set\'s own data: other' }[r.menu] || 'This set\'s own data', rows: [] }); gr.rows.push(r); });
    return { title: 'This set\'s own data', rows: rows, groups: groups };
  };

  // ---- 3D: lines laid on the ground (a point every ~10 m, 2 m up), names as labels; ticks in the Property panel
  window.obSetData3d = function () {
    if (!LIST.length) return;
    var host = document.getElementById('ob3-setdata'); if (!host) return;
    // KG-style list (Graham 2026-12-23: "Toggles are better on KG"): a find box, the layers grouped under headings, a switch on the right of each row
    if (!document.getElementById('ob-sd3-css')) { var css = document.createElement('style'); css.id = 'ob-sd3-css';
      css.textContent = '#ob3-setdata .sd3-find{width:100%;box-sizing:border-box;padding:7px 10px 7px 30px;border:2px solid #e3b23c;border-radius:10px;font:inherit;margin:2px 0 8px;background:#fff url("data:image/svg+xml,%3Csvg xmlns=%27http://www.w3.org/2000/svg%27 width=%2716%27 height=%2716%27 viewBox=%270 0 24 24%27 fill=%27none%27 stroke=%27%23555%27 stroke-width=%272.5%27%3E%3Ccircle cx=%2711%27 cy=%2711%27 r=%277%27/%3E%3Cpath d=%27M21 21l-5-5%27/%3E%3C/svg%3E") 9px 50% no-repeat}' +
        '#ob3-setdata .sd3-box{border:1px solid #e2e4e8;border-radius:10px;overflow:hidden;background:#fff}' +
        '#ob3-setdata .sd3-h{font-size:11px;font-weight:700;letter-spacing:.06em;text-transform:uppercase;color:#8a6a10;padding:9px 12px 3px;background:#fafafa;border-top:1px solid #eceef1}#ob3-setdata .sd3-h:first-child{border-top:0}' +
        '#ob3-setdata .sd3-row{display:flex;align-items:center;gap:8px;padding:7px 12px;border-top:1px solid #f0f1f3;cursor:pointer;margin:0}#ob3-setdata .sd3-h+.sd3-row{border-top:0}#ob3-setdata .sd3-row:hover{background:#f7f8fa}' +
        '#ob3-setdata .sd3-sw{flex:0 0 14px;height:4px;border-radius:2px;box-shadow:0 0 0 1px rgba(0,0,0,.25)}' +
        '#ob3-setdata .sd3-t{flex:1;min-width:0;line-height:1.25}#ob3-setdata .sd3-t small{display:block;color:#7a7f87;font-size:12px}' +
        '#ob3-setdata .sd3-row input{appearance:none;-webkit-appearance:none;flex:0 0 40px;width:40px;height:22px;border-radius:11px;background:#d5d8dd;position:relative;margin:0;cursor:pointer;transition:background .15s}' +
        '#ob3-setdata .sd3-row input::after{content:"";position:absolute;top:2px;left:2px;width:18px;height:18px;border-radius:50%;background:#fff;box-shadow:0 1px 2px rgba(0,0,0,.3);transition:left .15s}' +
        '#ob3-setdata .sd3-row input:checked{background:#e3b23c}#ob3-setdata .sd3-row input:checked::after{left:20px}#ob3-setdata .sd3-row input:focus-visible{outline:2px solid #1a73e8;outline-offset:2px}' +
        '#ob3-setdata .sd3-none{padding:10px 12px;color:#7a7f87;display:none}' +
        '#ob3-setdata .sd3-box > :not(.sd3-row):not(.sd3-h):not(.sd3-none){padding:0 12px 9px 34px;margin:0;font-size:12.5px;color:#5f6670;line-height:1.4}' +
        '#ob3-setdata .sd3-box > :not(.sd3-row):not(.sd3-h):not(.sd3-none) select{margin:2px 4px 4px 0;font:inherit;max-width:100%}';
      document.head.appendChild(css); }
    var HEAD = { surveys: 'Surveys', drilling: 'Drilling', minerals: 'Gold and samples', geology: 'Geology', targets: 'Targets', land: 'Land', access: 'Access', other: 'Other', old: 'Historic maps' };
    var ORDER = ['surveys', 'drilling', 'minerals', 'geology', 'targets', 'land', 'access', 'old', 'other'];
    var WHAT = { gridlines: 'Grid lines', survey: 'Survey lines', picture: 'Gridded picture', holes: 'Drill holes', planned: 'Planned holes', model: '3D model', samples: 'Samples', showings: 'Showings', geology: 'Geology', targets: 'Targets', land: 'Land', access: 'Access', shapes: 'Shapes', points: 'Points', photos: 'Photos' };
    function grp(d) { return /^old map:/i.test(d.name) ? 'old' : MENU[d.kind] || 'other'; }
    var html = '<h3>This set\'s own data</h3><input type="search" class="sd3-find" placeholder="Find a layer" aria-label="Find a layer"><div class="sd3-box">';
    ORDER.forEach(function (gk) {
      var rows = LIST.filter(function (d) { return grp(d) === gk; }); if (!rows.length) return;
      html += '<div class="sd3-h" data-g="' + gk + '">' + HEAD[gk] + '</div>' + rows.map(function (d) {
        var nm = gk === 'old' ? d.name.replace(/^old map:\s*/i, '') + (d.label ? ' ' + d.label : '') : title(d);
        return '<label class="sd3-row" data-g="' + gk + '" data-q="' + esc((title(d) + ' ' + HEAD[gk] + ' ' + (WHAT[d.kind] || '')).toLowerCase()) + '"><i class="sd3-sw" style="background:' + d.colour + '"></i>' +
          '<span class="sd3-t">' + esc(nm) + '<small>' + esc(HEAD[gk] + ' › ' + (WHAT[d.kind] || 'Shapes')) + ' <span data-sdn="' + d.id + '"></span></small></span>' +
          '<input type="checkbox" role="switch" data-sd="' + d.id + '"' + (d.kind === 'gridlines' ? ' checked' : '') + ' aria-label="' + esc(nm) + '"></label>';
      }).join('');
    });
    host.innerHTML = html + '<div class="sd3-none">No layer matches.</div></div><p class="fine">Shown only to this set\'s logins.</p>';
    // the 3D rail's menus (ThreeD.cshtml, 2026-12-23): only this menu's own layers; null = all. Returns how many rows show.
    var IN = { base: ['old'], land: ['land', 'access'], surveys: ['surveys', 'other'] };
    window.obSetData3dMenu = function (menu) {
      var want = menu ? IN[menu] || [menu] : null, n = 0;
      host.querySelectorAll('.sd3-row').forEach(function (r) { var ok = !want || want.indexOf(r.getAttribute('data-g')) >= 0; r.classList.toggle('ob3-mhide', !ok); if (ok) n++; });
      host.querySelectorAll('.sd3-h').forEach(function (h) { h.classList.toggle('ob3-mhide', !!want && want.indexOf(h.getAttribute('data-g')) < 0); });
      host.querySelector('h3').textContent = menu ? 'This set\'s own layers' : 'This set\'s own data';
      host.hidden = !!want && !n; return n;
    };
    host.querySelector('.sd3-find').addEventListener('input', function () {
      var q = this.value.trim().toLowerCase(), any = false;
      host.querySelectorAll('.sd3-row').forEach(function (r) { var ok = !q || q.split(/\s+/).every(function (w) { return r.getAttribute('data-q').indexOf(w) >= 0; }); r.style.display = ok ? '' : 'none'; if (ok) any = true; });
      host.querySelectorAll('.sd3-h').forEach(function (h) { h.style.display = [].some.call(host.querySelectorAll('.sd3-row[data-g="' + h.getAttribute('data-g') + '"]'), function (r) { return r.style.display !== 'none'; }) ? '' : 'none'; });
      host.querySelector('.sd3-none').style.display = any ? 'none' : 'block';
    });
    var groups = {};
    (function wait() { if (window.ob3 && window.ob3.world) go(); else setTimeout(wait, 300); })();
    function go() {
      var ob3 = window.ob3, hfc = {};   // hfc: the set's own holes files loaded so far, for holeCover
      function recover() {   // the public holes the ticked own holes carry are left out of ob-3d.js's drawing
        var on = Object.keys(hfc).filter(function (k) { var b = host.querySelector('[data-sd="' + k + '"]'); return b && b.checked; }).map(function (k) { return hfc[k]; });
        window.obSetDataCovered = on.length ? holeCover(on) : null; if (ob3.refilterHoles) ob3.refilterHoles();
      }
      host.querySelectorAll('[data-sd]').forEach(function (box) {
        var id = box.getAttribute('data-sd');
        function sync() {
          var kk = host.querySelector('[data-sdk="' + id + '"]'); if (kk) kk.style.display = box.checked ? '' : 'none';
          if (groups[id]) { groups[id].visible = box.checked; tidy3.n = (tidy3.n || 0) + 1; if (hfc[id]) recover(); ob3.draw(); return; }
          if (!box.checked) return;
          groups[id] = new THREE.Group(); ob3.world.add(groups[id]);
          get(id).then(function (fc) { fc.id = id; if (fc.kind === 'holes') { hfc[id] = fc; recover(); } var n = build(fc, groups[id], ob3); watchTidy(ob3); var el = host.querySelector('[data-sdn="' + id + '"]'); if (el) el.textContent = n ? '(' + n + ' here)' : '(none in this view)';
            if (el && fc.kind === 'picture' && fc.features[0] && !host.querySelector('[data-sdk="' + id + '"]')) {   // the colour key under the tick, not in it
              var kd = document.createElement('div'); kd.className = 'fine'; kd.setAttribute('data-sdk', id); kd.innerHTML = picKey(fc.features[0].properties.p);
              (el.closest('label') || el.parentNode).insertAdjacentElement('afterend', kd); /* under the whole row, not squeezed beside the switch */ } ob3.draw(); });
        }
        box.addEventListener('change', sync); sync();
      });
    }
  };
  // Graham 2026-12-23 (on the first 3D grid): "KG labels more subtle, straight ... labels not huge. They complement, not overwhelm".
  // So: small white text with a soft shadow and no box (upright on grid lines, chainage "16+00E"; station names flat at both ends of the
  // dashed 100 m lines), and lines whose heights are smoothed over ~90 m so they read straight instead of following every LiDAR bump.
  function txt(text, upright) {
    // drawn at 2x for crisp edges, with room on every side for the shadow (2026-12-23: names were clipped, "+00 N")
    var px = 32, pad = 10, font = '500 ' + px + 'px system-ui,sans-serif', cv = document.createElement('canvas'), x = cv.getContext('2d'); x.font = font;
    var w = Math.ceil(x.measureText(text).width) + 2 * pad, h = px + 2 * pad;
    cv.width = upright ? h : w; cv.height = upright ? w : h; x = cv.getContext('2d'); x.font = font;
    x.fillStyle = '#fff'; x.shadowColor = 'rgba(0,0,0,.9)'; x.shadowBlur = 5; x.textBaseline = 'middle';
    if (upright) { x.translate(h / 2, w - pad); x.rotate(-Math.PI / 2); x.fillText(text, 0, 0); } else x.fillText(text, pad, h / 2);
    var t = new THREE.CanvasTexture(cv); t.minFilter = THREE.LinearFilter; t.generateMipmaps = false;
    var sp = new THREE.Sprite(new THREE.SpriteMaterial({ map: t, sizeAttenuation: false, depthTest: false, transparent: true }));
    sp.userData.cw = cv.width / h; sp.userData.ch = cv.height / h; sp.renderOrder = 11; return sp;
  }
  var mine = [];
  // Graham 2026-12-23 ("2d grid is good, 3d is still not"): upright screen-facing names bunched into a row above the tilted grid, were cut off
  // and ran into town names. Grid and station names now lie FLAT on the ground, turned with the grid, like the 2D map: tilt the view and they
  // tilt with the ground. flat(text, [x,z] start, [dx,dz] reading direction, height m, y, centred) -> a mesh; anchor = where the text starts.
  function flat(text, at, d, H, y, mid) {
    var px = 64, pad = 14, font = '400 ' + px + 'px system-ui,sans-serif', cv = document.createElement('canvas'), x = cv.getContext('2d'); x.font = font;
    cv.width = Math.ceil(x.measureText(text).width) + 2 * pad; cv.height = px + 2 * pad; x = cv.getContext('2d'); x.font = font; x.textBaseline = 'middle';
    x.shadowColor = 'rgba(0,0,0,.85)'; x.shadowBlur = 6; x.fillStyle = '#f2f2f2'; x.fillText(text, pad, cv.height / 2);   // thin, a soft shadow only (as kirklandgold.com)
    var t = new THREE.CanvasTexture(cv); t.anisotropy = 8;
    var W = H * cv.width / cv.height, geo = new THREE.PlaneGeometry(W, H); geo.rotateX(-Math.PI / 2);   // lying down, texture "up" = scene -z
    var m = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ map: t, transparent: true, depthTest: false, depthWrite: false, side: THREE.DoubleSide }));
    var L = Math.hypot(d[0], d[1]) || 1, ux = d[0] / L, uz = d[1] / L, k = mid ? 0 : W / 2;
    m.rotation.y = Math.atan2(-uz, ux); m.position.set(at[0] + ux * k, y, at[1] + uz * k); m.renderOrder = 11; return m;
  }

  // ---- 3D drill holes: the desurveyed path (stations [depth, east m, north m, down m] from the collar) as a line, gold intervals as tubes coloured by grade
  // (the property pack's look, ob-pack.js), seen through the ground faintly; hole names small at the collar
  function holes3d(fc, grp, ob3) {
    var pts = [], tubes = [], shown = 0, planned = fc.kind === 'planned', runs = [];
    function along(path, dd) {   // position at depth dd, straight between stations
      for (var i = 1; i < path.length; i++) if (dd <= path[i][0] || i === path.length - 1) {
        var a = path[i - 1], b = path[i], t = b[0] > a[0] ? Math.min(1, Math.max(0, (dd - a[0]) / (b[0] - a[0]))) : 0;
        return [a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t, a[3] + (b[3] - a[3]) * t];
      }
      return [0, 0, 0];
    }
    fc.features.forEach(function (f) {
      var p = f.properties.p || {}, c = f.geometry.type === 'Point' ? f.geometry.coordinates : f.geometry.coordinates[0];
      var q = ob3.xz(c), y0 = ob3.at(q[0], q[1]); if (y0 == null) return; shown++;
      var path = p.path || [[0, 0, 0, 0], [p.length || 30, 0, 0, p.length || 30]];
      function P(o) { return new THREE.Vector3(q[0] + o[0], y0 - o[2], q[1] - o[1]); }
      for (var i = 1; i < path.length; i++) { var a = P(path[i - 1].slice(1)), b = P(path[i].slice(1)); pts.push(a.x, a.y, a.z, b.x, b.y, b.z); runs.push([a, b, y0]); }
      holeGold(p).forEach(function (s) { if (s[2] >= .1 && band(s[2])) tubes.push({ a: P(along(path, s[0])), b: P(along(path, s[1])), c: band(s[2])[1] }); });
      if (fc.features.length <= 200 && f.properties.name) { var sp = txt(String(f.properties.name), false); sp.center.set(-.05, .5); sp.position.set(q[0], y0 + 6, q[1]); grp.add(sp); mine.push(sp); }
    });
    // where each hole crosses the depth bar's depth (metres below its own collar, as the public holes): a ringed dot
    var xg = new THREE.BufferGeometry(), xp = new THREE.Points(xg, new THREE.PointsMaterial({ size: 10, sizeAttenuation: false, color: 0x00e5ff, depthTest: false, transparent: true, map: typeof disc === 'function' ? disc() : null, alphaTest: .4 }));
    xp.renderOrder = 12; xp.visible = false; grp.add(xp);
    DEPTH.on.push(function () {
      var d = [], m = DEPTH.m; xp.visible = m > 0; if (!(m > 0)) { ob3.draw(); return; }
      runs.forEach(function (r) { var y = r[2] - m, a = r[0], b = r[1]; if ((a.y - y) * (b.y - y) > 0 || a.y === b.y) return; var t = (y - a.y) / (b.y - a.y); d.push(a.x + (b.x - a.x) * t, y, a.z + (b.z - a.z) * t); });
      xg.setAttribute('position', new THREE.Float32BufferAttribute(d, 3)); xg.computeBoundingSphere(); ob3.draw();
    });
    DEPTH.on[DEPTH.on.length - 1]();
    var col = new THREE.Color(fc.colour || '#ffffff'), geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pts, 3));
    var mat = planned ? new THREE.LineDashedMaterial({ color: col, dashSize: 8, gapSize: 6 }) : new THREE.LineBasicMaterial({ color: col });
    var line = new THREE.LineSegments(geo, mat); if (planned) line.computeLineDistances(); grp.add(line);
    var ghost = new THREE.LineSegments(geo, new THREE.LineBasicMaterial({ color: col, transparent: true, opacity: .35, depthFunc: THREE.GreaterDepth, depthWrite: false })); ghost.renderOrder = 8; grp.add(ghost);
    if (tubes.length) {
      var r = Math.max(2.5, ob3.size / 700), cg = new THREE.CylinderGeometry(1, 1, 1, 8), up = new THREE.Vector3(0, 1, 0), m = new THREE.Matrix4(), qt = new THREE.Quaternion(), cc = new THREE.Color();
      var mesh = new THREE.InstancedMesh(cg, new THREE.MeshBasicMaterial({ color: 0xffffff }), tubes.length);
      tubes.forEach(function (t, i) {
        var dir = t.b.clone().sub(t.a), L = Math.max(.5, dir.length()); dir.normalize(); if (!isFinite(dir.x)) dir.set(0, -1, 0);
        qt.setFromUnitVectors(up, dir); m.compose(t.a.clone().add(t.b).multiplyScalar(.5), qt, new THREE.Vector3(r, L, r)); mesh.setMatrixAt(i, m); mesh.setColorAt(i, cc.set(t.c));
      });
      mesh.renderOrder = 7; grp.add(mesh);
      var gm = new THREE.InstancedMesh(cg, new THREE.MeshBasicMaterial({ color: 0xffffff, transparent: true, opacity: .6, depthFunc: THREE.GreaterDepth, depthWrite: false }), tubes.length);
      gm.instanceMatrix = mesh.instanceMatrix; gm.instanceColor = mesh.instanceColor; gm.renderOrder = 8; grp.add(gm);
    }
    size(ob3);
    return shown + (tubes.length ? ', ' + tubes.length + ' gold intervals 0.1 g/t+' : '');
  }
  // ---- 3D samples: a dot each on the ground, coloured by gold
  function samples3d(fc, grp, ob3) {
    // round dots (2026-12-23: square grey dots read as clutter): gold samples 8 px in their band colour with a dark rim, the rest 4 px, faint
    var hi = { pos: [], cols: [] }, lo = { pos: [], cols: [] }, cc = new THREE.Color(), shown = 0;
    fc.features.forEach(function (f) {
      if (f.geometry.type !== 'Point') return; var q = ob3.xz(f.geometry.coordinates), y = ob3.at(q[0], q[1]); if (y == null) return; shown++;
      var b = band(auOf(f.properties.p)), o = b ? hi : lo; cc.set(b ? b[1] : '#c9ced4'); o.pos.push(q[0], y + 2, q[1]); o.cols.push(cc.r, cc.g, cc.b);
    });
    [[lo, 4, .55, 8], [hi, 8, 1, 10]].forEach(function (x) {
      if (!x[0].pos.length) return;
      var geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(x[0].pos, 3)); geo.setAttribute('color', new THREE.Float32BufferAttribute(x[0].cols, 3));
      var pm = new THREE.Points(geo, new THREE.PointsMaterial({ size: x[1], sizeAttenuation: false, vertexColors: true, depthTest: false, transparent: true, opacity: x[2], map: disc(), alphaTest: .4 }));
      pm.renderOrder = x[3]; grp.add(pm);
    });
    return shown;
  }
  // a round dot with a dark rim, white inside (vertex colours tint it)
  function condSprite(col) {   // the 2D badge, drawn for the 3D ground (screen-sized like the names)
    var px = 64, cv = document.createElement('canvas'); cv.width = cv.height = px; var x = cv.getContext('2d'), k = px / 32;
    x.beginPath(); x.arc(16 * k, 16 * k, 14 * k, 0, 7); x.fillStyle = col; x.fill(); x.lineWidth = 2.5 * k; x.strokeStyle = '#16232f'; x.stroke();
    x.beginPath(); BOLT.forEach(function (b, i) { x[i ? 'lineTo' : 'moveTo'](b[0] * k, b[1] * k); }); x.closePath();
    x.fillStyle = '#fff'; x.fill(); x.lineWidth = 1.2 * k; x.lineJoin = 'round'; x.stroke();
    var t = new THREE.CanvasTexture(cv); t.minFilter = THREE.LinearFilter; t.generateMipmaps = false;
    var sp = new THREE.Sprite(new THREE.SpriteMaterial({ map: t, sizeAttenuation: false, depthTest: false, transparent: true }));
    sp.userData.cw = sp.userData.ch = 1.1; sp.userData.keep = true; sp.renderOrder = 12; return sp;   // keep: never hidden by tidy3 (a missing conductor would mislead)
  }
  function disc() {
    if (disc.t) return disc.t; var cv = document.createElement('canvas'); cv.width = cv.height = 32; var x = cv.getContext('2d');
    x.beginPath(); x.arc(16, 16, 14, 0, 7); x.fillStyle = '#222'; x.fill(); x.beginPath(); x.arc(16, 16, 10.5, 0, 7); x.fillStyle = '#fff'; x.fill();
    return (disc.t = new THREE.CanvasTexture(cv));
  }
  // ---- names that would cover one already shown are hidden (as /map's tidy), checked again whenever the view moves; first come, first kept
  function tidy3(ob3) {
    var cam = ob3.camera, el = ob3.renderer.domElement, W = el.clientWidth, Hh = el.clientHeight, f = cam.projectionMatrix.elements[5], v = new THREE.Vector3(), ws = new THREE.Vector3(), used = [];
    mine.forEach(function (sp) {
      var on = true; for (var o = sp.parent; o; o = o.parent) if (!o.visible) { on = false; break; }
      if (!on) return;
      if (sp.userData.keep) { sp.visible = true; return; }
      sp.getWorldPosition(v); v.project(cam); if (v.z > 1) { sp.visible = false; return; }
      sp.getWorldScale(ws);   // world scale: the height stretch (vex) reaches the names too
      var sx = (v.x + 1) / 2 * W, sy = (1 - v.y) / 2 * Hh, w = ws.x * f * Hh / 2, h = ws.y * f * Hh / 2;
      var r = { l: sx - sp.center.x * w, t: sy - (1 - sp.center.y) * h }; r.r = r.l + w; r.b = r.t + h;
      var hit = used.some(function (u) { return r.l < u.r - 4 && r.r > u.l + 4 && r.t < u.b - 3 && r.b > u.t + 3; });
      sp.visible = !hit; if (!hit) used.push(r);
    });
  }
  function watchTidy(ob3) {
    if (watchTidy.on) return; watchTidy.on = true; var last = '';
    setInterval(function () {
      var key = ob3.camera.matrixWorld.elements.map(function (x) { return x.toFixed(1); }).join() + ob3.vex() + mine.length + ob3.renderer.domElement.clientWidth + '|' + (tidy3.n || 0);
      if (key === last) return; last = key; tidy3(ob3); ob3.draw();
    }, 300);
  }
  // ---- a gridded survey's colour key (stage C: readings and merges carry a legend of values at ranks, and the method, levelling included)
  function picKey(p) {
    if (!p || !p.legend) return '';
    if (typeof p.legend === 'string') return '<small>' + esc(p.legend) + '</small>';   // a key written as words (Ground magnetics, analytic signal 1994-96)
    if (!Array.isArray(p.legend) || p.legend.length < 6) return '';
    function fv(v) { return Math.abs(v) >= 100 ? Math.round(v).toLocaleString() : (+v.toPrecision(3)).toString(); }
    var u = p.unit ? ' ' + esc(p.unit) : '', L = p.legend;
    return '<div style="height:8px;margin:4px 0 1px;border-radius:2px;background:linear-gradient(90deg,' + L.map(function (x) { return x.colour + ' ' + (x.p * 100) + '%'; }).join(',') + ')"></div>' +
      '<small style="display:flex;justify-content:space-between"><span>' + fv(L[1].value) + '</span><span>' + fv(L[3].value) + '</span><span>' + fv(L[5].value) + u + '</span></small>' +
      '<small>5%, middle and 95% of the gridded area' + (p.merge ? '. <b>Merged</b>: ' : ': ') + esc(p.method || '') + '</small>';
  }
  // ---- 3D survey picture: the image draped on the ground (a 64 x 64 grid of ground heights + 1.5 m)
  function picture3d(fc, grp, ob3) {
    var shown = 0;
    fc.features.forEach(function (f) {
      var r = f.geometry.coordinates[0], w = Math.min(r[0][0], r[2][0]), e = Math.max(r[0][0], r[2][0]), so = Math.min(r[0][1], r[2][1]), no = Math.max(r[0][1], r[2][1]);
      var tex = new THREE.TextureLoader().load('/api/setdata/' + fc.id + '/image', function () { ob3.draw(); });
      if (drape(w, so, e, no, tex, .8, grp, ob3)) shown++;
    });
    return shown;
  }
  // an image laid over the ground between w,s,e,n (a 64 x 64 grid of ground heights + 1.5 m); false where none of it is on the ground
  function drape(w, so, e, no, tex, opacity, grp, ob3, over) {
    {
      var N = 64, pos = [], uv = [], idx = [], ok = [];
      for (var j = 0; j <= N; j++) for (var i = 0; i <= N; i++) {
        var lon = w + (e - w) * i / N, lat = no - (no - so) * j / N, q = ob3.xz([lon, lat]), y = ob3.at(q[0], q[1]);
        ok.push(y != null); pos.push(q[0], y == null ? 0 : y + 1.5, q[1]); uv.push(i / N, 1 - j / N);
      }
      for (j = 0; j < N; j++) for (i = 0; i < N; i++) {
        var a = j * (N + 1) + i, b = a + 1, c = a + N + 1, dd = c + 1;
        if (ok[a] && ok[b] && ok[c] && ok[dd]) idx.push(a, c, b, b, c, dd);
      }
      if (!idx.length) return false;
      var geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3)); geo.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2)); geo.setIndex(idx);
      var mesh = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ map: tex, transparent: true, opacity: opacity, depthWrite: false, depthTest: !over, polygonOffset: true, polygonOffsetFactor: -3, polygonOffsetUnits: -3, side: THREE.DoubleSide }));
      mesh.renderOrder = 3; grp.add(mesh); return true;
    }
  }
  // filled shapes (geology units, claim groups, targets) painted on one picture and draped, as /map fills them (2026-12-23: the 1994-96 geology map's
  // 1,012 small outcrop shapes showed only as dark outlines nobody could see)
  function fills3d(polys, colour, grp, ob3, small) {
    var w = 180, e = -180, so = 90, no = -90;
    polys.forEach(function (rings) { rings[0].forEach(function (c) { w = Math.min(w, c[0]); e = Math.max(e, c[0]); so = Math.min(so, c[1]); no = Math.max(no, c[1]); }); });
    if (!(e > w && no > so)) return;
    var mx = 111320 * Math.cos((so + no) / 2 * Math.PI / 180) * (e - w), my = 110540 * (no - so), k = Math.min(2048 / Math.max(mx, my), 1.5);   // up to ~0.7 px a metre, 2048 px at most
    var cv = document.createElement('canvas'); cv.width = Math.max(8, Math.round(mx * k)); cv.height = Math.max(8, Math.round(my * k)); var x = cv.getContext('2d');
    function P(c) { return [(c[0] - w) / (e - w) * cv.width, (no - c[1]) / (no - so) * cv.height]; }
    x.fillStyle = colour; x.strokeStyle = small ? '#fff3e0' : colour; x.lineWidth = small ? 1.5 : Math.max(1, cv.width / 1200); x.lineJoin = 'round';   // small shapes (outcrops): solid, with a light edge
    polys.forEach(function (rings) {
      x.beginPath(); rings.forEach(function (r) { r.forEach(function (c, i) { var q = P(c); if (i) x.lineTo(q[0], q[1]); else x.moveTo(q[0], q[1]); }); x.closePath(); });
      x.globalAlpha = small ? .9 : .45; x.fill('evenodd'); x.globalAlpha = small ? .8 : .95; x.stroke();
    });
    var tex = new THREE.CanvasTexture(cv); tex.anisotropy = 8;
    drape(w, so, e, no, tex, 1, grp, ob3, true);
  }
  // ---- 3D model (stage D): shells under the ground, one group and level at a time (a choice under the tick), each fetched when first shown.
  // Shading is worked out here (no lights added to the scene); a faint copy shows where the ground hides it (as ob-pack.js's gold).
  var LIGHT = window.THREE ? new THREE.Vector3(.4, .8, .45).normalize() : null;   // only the 3D page loads three.js (on /map this line threw)
  // photos in 3D: a dot per spot in the dataset's colour (no click in 3D), the spots and their thumbnails under the tick
  function photos3d(fc, grp, ob3) {
    var spots = photoSpots(fc), pos = [], shown = 0;
    spots.forEach(function (s) { var q = ob3.xz(s.at), y = ob3.at(q[0], q[1]); if (y == null) return; s.here = true; shown++; pos.push(q[0], y + 3, q[1]); });
    if (pos.length) {
      var geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
      var pm = new THREE.Points(geo, new THREE.PointsMaterial({ size: 11, sizeAttenuation: false, color: new THREE.Color(fc.colour || '#26a69a'), depthTest: false, transparent: true, map: typeof disc === 'function' ? disc() : null, alphaTest: .4 }));
      pm.renderOrder = 10; grp.add(pm);
    }
    var host = document.getElementById('ob3-setdata'), tick = host && host.querySelector('[data-sdn="' + fc.id + '"]');
    if (tick && !host.querySelector('[data-sdk="' + fc.id + '"]')) {
      var ui = document.createElement('div'); ui.className = 'fine'; ui.setAttribute('data-sdk', fc.id); ui.style.margin = '2px 0 8px 12px';
      ui.innerHTML = spots.filter(function (s) { return s.here; }).map(function (s) {
        var f0 = s.list[0].properties, p0 = f0.p || {};
        return '<details><summary>' + esc(p0.hole ? p0.hole + ', ' + s.list.length + ' core photos' : s.list.length > 1 ? s.list.length + ' photos: ' + (f0.name || '') : f0.name || 'Photo') + '</summary>' + photoThumbs(fc.id, s.list) + '</details>';
      }).join('') + (fc.source ? '<p class="fine">' + esc(fc.source) + '</p>' : '');
      var row = tick.closest('label') || tick.parentNode; row.insertAdjacentElement('afterend', ui);
    }
    return shown;
  }
  // ---- the depth bar (ob-3d.js setDepth calls obSetDataDepth(m), 2026-12-24): models and the set's holes answer it; m = metres below the ground
  var DEPTH = { m: 0, on: [] };
  window.obSetDataDepth = function (m) { DEPTH.m = +m || 0; DEPTH.on.forEach(function (fn) { try { fn(); } catch (e) { } }); };
  // the models on show, for a click (their card) and a section (their outline on its face): ob-3d.js calls obSetDataClick / obSetDataSection (2026-12-25)
  var MODELS = [];
  function cutTris(g, P, out, col) {   // where the plane P (normal n, constant c: n·p + c = 0) meets a mesh: line pieces, world-local coordinates
    var p = g.getAttribute('position').array, ix = g.index.array, n = P.normal, c = P.constant;
    function d(i) { return n.x * p[i * 3] + n.y * p[i * 3 + 1] + n.z * p[i * 3 + 2] + c; }
    function pt(i, j, di, dj) { var t = di / (di - dj); out.push(p[i * 3] + (p[j * 3] - p[i * 3]) * t, p[i * 3 + 1] + (p[j * 3 + 1] - p[i * 3 + 1]) * t, p[i * 3 + 2] + (p[j * 3 + 2] - p[i * 3 + 2]) * t); col.push(col.c.r, col.c.g, col.c.b); }
    for (var t = 0; t < ix.length; t += 3) { var a = ix[t], b = ix[t + 1], e = ix[t + 2], da = d(a), db = d(b), de = d(e), sa = da > 0, sb = db > 0, se = de > 0;
      if (sa === sb && sb === se) continue; if (sa !== sb) pt(a, b, da, db); if (sb !== se) pt(b, e, db, de); if (se !== sa) pt(e, a, de, da); }
  }
  window.obSetDataClick = function (ev, show) {
    var ob3 = window.ob3; if (!ob3 || !MODELS.length) return false;
    var cv = ob3.renderer.domElement, b = cv.getBoundingClientRect(), ray = new THREE.Raycaster(), best = null;
    ray.setFromCamera(new THREE.Vector2((ev.clientX - b.left) / b.width * 2 - 1, 1 - (ev.clientY - b.top) / b.height * 2), ob3.camera);
    MODELS.forEach(function (M) {
      if (!M.grp.visible || !M.shown()) return;
      M.shown().forEach(function (f) { var m = M.meshes[f.n]; if (!m || !m.visible) return; var h = ray.intersectObject(m.children[0], false)[0];
        if (h && (!best || h.distance < best.h.distance)) best = { h: h, f: f, M: M }; });
    });
    if (!best) return false;
    var f = best.f, M = best.M, fc = M.fc, y = best.h.point.y / ob3.vex() + ob3.base, w = M.wms().filter(function (x) { return x.f === f; })[0];
    var q = ob3.world.worldToLocal(best.h.point.clone()), g = ob3.at(q.x, q.z), dep = g == null ? null : Math.round(g - (y - ob3.base));
    function asl(v) { v = Math.round(v); return v < 0 ? -v + ' m below sea level' : v + ' m above sea level'; }
    var d0 = LIST.filter(function (d) { return String(d.id) === String(fc.id); })[0];
    show('<b class="ob3-hc-t">' + esc(d0 ? title(d0) : 'Model') + '</b><div>' + esc(f.group || '') + '</div><table class="ob3-hc">' +
      '<tr><th>' + (f.slice != null ? 'Slice' : 'Shell') + '</th><td>' + esc(f.name) + (w ? ' (' + (w.col === '#3949ab' ? 'weak' : w.col === '#d81b60' ? 'medium' : 'strong') + ')' : '') + '</td></tr>' +
      '<tr><th>Here</th><td>' + asl(y) + (dep != null && dep > 0 ? ', about ' + dep.toLocaleString() + ' m below the ground' : '') + '</td></tr>' +
      (f.slice == null ? '<tr><th>Body</th><td>' + asl(f.bottom) + ' to ' + asl(f.top) + '</td></tr>' : '') + '</table>' +
      M.key(true) +
      '<p class="fine">' + (f.slice != null ? 'A model worked out from the survey readings, shown at one level: where it is strong is a target to test, not a measured body.' : 'The surface where the model\'s value reaches this level: a model worked out from the survey readings, not a body anyone has seen. Where it is strong is a target to test.') + '</p>' +
      (fc.source ? '<p class="fine">Source: ' + esc(fc.source) + '</p>' : '') + '<p class="fine">This set\'s own data: shown only to its logins.</p>');
    return true;
  };
  window.obSetDataDeep = function () {   // the lowest model on show, as a scene height (null = none), so a section reaches down to it
    var lo = null, base = window.ob3 ? ob3.base : 0;
    MODELS.forEach(function (M) { if (M.grp.visible && M.shown()) M.shown().forEach(function (f) { var y = (f.slice != null ? f.level : f.bottom) - base; if (lo == null || y < lo) lo = y; }); });
    return lo;
  };
  var SECT = null;
  window.obSetDataSection = function (s) { SECT = s; MODELS.forEach(function (M) { try { M.section(); } catch (e) { } }); };
  function model3d(fc, grp, ob3) {
    var fs = fc.features.map(function (f) { var p = f.properties.p || {}; var r = f.geometry.coordinates[0];
      return { n: p.slice != null ? 's' + p.slice : p.shell, slice: p.slice, box: [Math.min(r[0][0], r[2][0]), Math.min(r[0][1], r[2][1]), Math.max(r[0][0], r[2][0]), Math.max(r[0][1], r[2][1])],
        name: f.properties.name, col: p.colour || fc.colour || '#d7191c', group: p.group || '', level: p.level, top: p.top, bottom: p.bottom, unit: p.unit, scale: p.scale }; });
    var gnames = []; fs.forEach(function (f) { if (gnames.indexOf(f.group) < 0) gnames.push(f.group); });
    var meshes = {}, ui = document.createElement('div'); ui.className = 'fine'; ui.setAttribute('data-sdk', fc.id); ui.style.margin = '2px 0 8px 24px';
    function of(g) { return fs.filter(function (f) { return f.group === g; }).sort(function (a, b) { return (a.level || 0) - (b.level || 0); }); }
    function opts() {
      var g = ui.querySelector('[data-g]').value, list = of(g), sel = ui.querySelector('[data-l]');
      var sl = list[0] && list[0].slice != null;
      // (2026-12-24, Graham: "You are missing all the 3d model under the ground"; as kirklandgold.com: the whole bodies at once, weak / medium / strong
      // nested and seen through each other; depth slices follow the depth bar)
      sel.innerHTML = (sl ? '<option value="depth" selected>Follow the depth bar</option>' : list.length >= 3 ? '<option value="wms" selected>Weak, medium and strong (3 of ' + list.length + ' levels)</option>' : '') +
        '<option value="all"' + (!sl && list.length < 3 ? ' selected' : '') + '>All ' + list.length + ' levels</option>' + list.map(function (f) { return '<option value="' + f.n + '">' + esc(f.name) + '</option>'; }).join('');
    }
    function load(f) {
      if (meshes[f.n]) return Promise.resolve(meshes[f.n]);
      if (f.slice != null) return new Promise(function (ok, no) {   // a depth slice: the picture flat at its elevation (true depth: the height slider stretches it with everything)
        new THREE.TextureLoader().load('/api/setdata/' + fc.id + '/slice/' + f.slice, function (tex) {
          var N = 24, pos = [], uv = [], idx = [], y = f.level - ob3.base;
          for (var j = 0; j <= N; j++) for (var i = 0; i <= N; i++) { var q = ob3.xz([f.box[0] + (f.box[2] - f.box[0]) * i / N, f.box[3] - (f.box[3] - f.box[1]) * j / N]); pos.push(q[0], y, q[1]); uv.push(i / N, 1 - j / N); }
          for (j = 0; j < N; j++) for (i = 0; i < N; i++) { var a = j * (N + 1) + i; idx.push(a, a + N + 1, a + 1, a + 1, a + N + 1, a + N + 2); }
          var geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3)); geo.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2)); geo.setIndex(idx);
          var m = new THREE.Group();
          m.add(new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ map: tex, transparent: true, opacity: .85, side: THREE.DoubleSide, depthWrite: false })));
          m.add(new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ map: tex, transparent: true, opacity: .3, side: THREE.DoubleSide, depthWrite: false, depthFunc: THREE.GreaterDepth })));
          m.children.forEach(function (c) { c.renderOrder = 4; }); m.visible = false; grp.add(m); meshes[f.n] = m; ok(m);
        }, undefined, function () { no('slice'); });
      });
      return fetch('/api/setdata/' + fc.id + '/shell/' + f.n, { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.arrayBuffer() : Promise.reject(r.status); }).then(function (buf) {
        var dv = new DataView(buf), zone = dv.getInt32(0, true), nv = dv.getUint32(4, true), nt = dv.getUint32(8, true), e0 = dv.getFloat64(16, true), n0 = dv.getFloat64(24, true);
        if (zone !== ob3.zone) throw 'zone';
        var v = new Float32Array(buf, 32, nv * 3), pos = new Float32Array(nv * 3);
        for (var i = 0; i < nv; i++) { var q = ob3.utmXZ(e0 + v[i * 3], n0 + v[i * 3 + 1]); pos[i * 3] = q[0]; pos[i * 3 + 1] = v[i * 3 + 2] - ob3.base; pos[i * 3 + 2] = q[1]; }
        var geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.BufferAttribute(pos, 3));
        geo.setIndex(new THREE.BufferAttribute(new Uint32Array(buf, 32 + nv * 12, nt * 3), 1)); geo.computeVertexNormals();
        var nrm = geo.getAttribute('normal'), c = new THREE.Color(f.col), cols = new Float32Array(nv * 3), n3 = new THREE.Vector3();
        for (i = 0; i < nv; i++) { n3.set(nrm.getX(i), nrm.getY(i), nrm.getZ(i)); var k = .45 + .55 * Math.abs(n3.dot(LIGHT)); cols[i * 3] = c.r * k; cols[i * 3 + 1] = c.g * k; cols[i * 3 + 2] = c.b * k; }
        geo.setAttribute('color', new THREE.BufferAttribute(cols, 3));
        var m = new THREE.Group();
        var front = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ vertexColors: true, transparent: true, opacity: .6, side: THREE.DoubleSide, depthWrite: false }));
        var hid = new THREE.Mesh(geo, new THREE.MeshBasicMaterial({ vertexColors: true, transparent: true, opacity: .22, side: THREE.DoubleSide, depthWrite: false, depthFunc: THREE.GreaterDepth }));
        front.renderOrder = 4; hid.renderOrder = 4; m.add(front); m.add(hid); m.visible = false; grp.add(m); meshes[f.n] = m; return m;
      });
    }
    function show() {
      var g = ui.querySelector('[data-g]').value, l = ui.querySelector('[data-l]').value, list = of(g), want, wms = WMS(list);
      if (l === 'wms') want = wms.map(function (w) { return w.f; });
      else if (l === 'depth') { var y = depthY(list); want = [list.reduce(function (b, f) { return Math.abs(f.level - ob3.base - y) < Math.abs(b.level - ob3.base - y) ? f : b; }, list[list.length - 1])]; }
      else want = list.filter(function (f) { return l === 'all' || String(f.n) === l; });
      if (!want.length || !want[0]) return;
      shownNow = want; mode = l;
      Object.keys(meshes).forEach(function (k) { meshes[k].visible = false; });
      var note = ui.querySelector('[data-note]'); note.textContent = 'Loading…';
      Promise.all(want.map(function (f) { return load(f).then(function (m) { if (shownNow !== want) return; m.visible = true; var w = l === 'wms' && wms.filter(function (x) { return x.f === f; })[0]; tint(m, f, w); }); })).then(function () {
        if (shownNow !== want) return; outline(); section(); ui.querySelector('[data-key]').innerHTML = key(false);
        var lo = Math.min.apply(null, want.map(function (f) { return f.bottom; })), hi = Math.max.apply(null, want.map(function (f) { return f.top; }));
        var sl = want.filter(function (f) { return f.slice != null; }).length, what = sl ? sl + ' slice' + (sl === 1 ? '' : 's') : want.length + ' shell' + (want.length === 1 ? '' : 's');
        function asl(v) { v = Math.round(v); return v < 0 ? -v + ' m below sea level' : v + ' m above sea level'; }
        note.textContent = (l === 'wms' ? 'Weak (blue), medium (pink) and strong (yellow): ' + wms.map(function (w) { return esc(w.f.name); }).join(', ') + '. ' : '') + what + (lo === hi ? ' at ' + asl(lo) : ', ' + asl(lo) + ' to ' + asl(hi)) +
          (l === 'depth' ? '. Drag the depth bar to step through them.' : '. Seen through the ground; the depth bar draws where they meet that depth.');
        ob3.draw();
      }).catch(function (e) { note.textContent = e === 'zone' ? 'This model is in another UTM zone than this view.' : 'The model didn\'t load.'; });
    }
    var shownNow = null, mode = '', cutG = new THREE.Group(); grp.add(cutG);
    function WMS(list) {   // three of the levels, as kirklandgold.com's weak / medium / strong shells (for 10 levels: the 2nd, 5th and 8th)
      if (list.length < 3 || list[0].slice != null) return [];
      return [[1 / 9, '#3949ab', .3], [4 / 9, '#d81b60', .42], [7 / 9, '#ffb300', .75]].map(function (w) { return { f: list[Math.round((list.length - 1) * w[0])], col: w[1], op: w[2] }; });
    }
    function tint(m, f, w) {   // weak / medium / strong: their own colours, more solid inward; otherwise the file's colours
      if (f.slice != null || !m.children[0].geometry.getAttribute('color')) return;
      var c = new THREE.Color(w ? w.col : f.col), base = m.userData.base || (m.userData.base = m.children[0].geometry.getAttribute('color').array.slice()), arr = m.children[0].geometry.getAttribute('color'), f0 = new THREE.Color(f.col);
      for (var i = 0; i < arr.count; i++) { var k = (base[i * 3] + base[i * 3 + 1] + base[i * 3 + 2]) / Math.max(.001, f0.r + f0.g + f0.b); arr.setXYZ(i, c.r * k, c.g * k, c.b * k); }
      arr.needsUpdate = true; m.children[0].material.opacity = w ? w.op : .6; m.children[1].material.opacity = w ? w.op * .4 : .22;
      m.userData.line = w ? w.col : f.col;
    }
    function depthY(list) {   // the depth bar's depth as a scene height: metres below the ground at the model's middle (0 = the shallowest level)
      var b = list[0].box, q = ob3.xz([(b[0] + b[2]) / 2, (b[1] + b[3]) / 2]), g = ob3.at(q[0], q[1]); if (g == null) g = 0;
      return DEPTH.m > 0 ? g - DEPTH.m : 1e9;
    }
    function outline() {   // where the shown shells meet the depth bar's depth, in each shell's colour (as kirklandgold.com's viewer-cuts)
      while (cutG.children.length) { var o = cutG.children.pop(); o.geometry.dispose(); o.material.dispose(); }
      if (!(DEPTH.m > 0) || !shownNow || mode === 'depth') return;
      var y = depthY(shownNow), pos = [], col = [];
      shownNow.forEach(function (f) { var m = meshes[f.n]; if (!m || f.slice != null) return; var g = m.children[0].geometry, p = g.getAttribute('position').array, ix = g.index.array, c = new THREE.Color(m.userData.line || f.col).lerp(new THREE.Color('#fff'), .15);
        function pt(i, j) { var t = (y - p[i * 3 + 1]) / (p[j * 3 + 1] - p[i * 3 + 1]); pos.push(p[i * 3] + (p[j * 3] - p[i * 3]) * t, y, p[i * 3 + 2] + (p[j * 3 + 2] - p[i * 3 + 2]) * t); col.push(c.r, c.g, c.b); }
        for (var t = 0; t < ix.length; t += 3) { var a = ix[t], b = ix[t + 1], e = ix[t + 2], sa = p[a * 3 + 1] > y, sb = p[b * 3 + 1] > y, se = p[e * 3 + 1] > y;
          if (sa === sb && sb === se) continue; if (sa !== sb) pt(a, b); if (sb !== se) pt(b, e); if (se !== sa) pt(e, a); } });
      if (!pos.length) return;
      var lg = new THREE.BufferGeometry(); lg.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3)); lg.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
      var ls = new THREE.LineSegments(lg, new THREE.LineBasicMaterial({ vertexColors: true, depthTest: false })); ls.renderOrder = 9; cutG.add(ls);
    }
    DEPTH.on.push(function () { if (!grp.visible) return; if (mode === 'depth') show(); else outline(); });
    var sectG = new THREE.Group(); grp.add(sectG);
    function section() {   // where the shown shells meet a section's line, in their colours, on its middle plane (as kirklandgold.com's section panel)
      while (sectG.children.length) { var o = sectG.children.pop(); o.geometry.dispose(); o.material.dispose(); }
      if (!SECT || !shownNow) return;
      var P = new THREE.Plane(new THREE.Vector3(SECT.n[0], 0, SECT.n[1]), -(SECT.n[0] * SECT.a[0] + SECT.n[1] * SECT.a[1])), pos = [], col = [];
      shownNow.forEach(function (f) { var m = meshes[f.n]; if (!m || f.slice != null) return; col.c = new THREE.Color(m.userData.line || f.col).lerp(new THREE.Color('#fff'), .1); cutTris(m.children[0].geometry, P, pos, col); });
      if (!pos.length) return;
      var lg = new THREE.BufferGeometry(); lg.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3)); lg.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
      var ls = new THREE.LineSegments(lg, new THREE.LineBasicMaterial({ vertexColors: true, depthTest: false })); ls.renderOrder = 9; sectG.add(ls); ob3.draw();
    }
    function key(card) {   // the colour key: weak / medium / strong with their levels, or a slice's colour bar (Props.scale) with its ends
      var list = shownNow || [], w = mode === 'wms' ? WMS(of(ui.querySelector('[data-g]').value)) : [], u = list[0] && list[0].unit ? ' ' + esc(list[0].unit) : '';
      if (w.length) return '<div style="display:flex;flex-wrap:wrap;gap:4px 10px;margin:4px 0 2px;font-size:12px">' + w.map(function (x, i) { return '<span><i style="display:inline-block;width:11px;height:11px;border-radius:2px;vertical-align:-1px;margin-right:4px;background:' + x.col + '"></i>' + ['Weak', 'Medium', 'Strong'][i] + ' ≥ ' + esc(String(x.f.level)) + u + '</span>'; }).join('') + '</div>' +
        (card ? '' : '<small>Each is the surface where the model reaches that value; strong sits inside medium, medium inside weak.</small>');
      var sc = list[0] && list[0].scale;
      if (sc && sc.colours) return '<div style="height:8px;margin:4px 0 1px;border-radius:2px;background:linear-gradient(90deg,' + sc.colours.join(',') + ')"></div>' +
        '<small style="display:flex;justify-content:space-between"><span>' + esc(String(sc.lo)) + '</span><span>' + esc(sc.unit || '') + '</span><span>' + esc(Number(sc.hi).toLocaleString()) + '</span></small>' +
        '<small>Low (blue) to high (pink)' + (sc.note ? ', ' + esc(sc.note) : '') + (sc.source ? '. Colours: ' + esc(sc.source) : '') + '.</small>';
      if (list.length > 1 && list[0].slice == null) return '<small>Colours as in the file: ' + list.map(function (f) { return '<span style="color:' + f.col + '">■</span> ' + esc(String(f.level)) + u; }).join(' · ') + '</small>';
      return '';
    }
    MODELS.push({ fc: fc, grp: grp, meshes: meshes, shown: function () { return shownNow; }, wms: function () { return mode === 'wms' ? WMS(of(ui.querySelector('[data-g]').value)) : []; }, key: key, section: section });
    ui.innerHTML = (gnames.length > 1 || gnames[0] ? '<select data-g style="max-width:100%">' + gnames.map(function (g) { return '<option>' + esc(g) + '</option>'; }).join('') + '</select> ' : '<select data-g hidden><option></option></select>') +
      '<select data-l style="max-width:100%"></select><div data-key></div><span data-note></span>' + (fc.source ? '<br>' + esc(fc.source) : '');
    var host = document.getElementById('ob3-setdata'), tick = host && host.querySelector('[data-sdn="' + fc.id + '"]');
    if (tick) (tick.closest('label') || tick.parentNode).insertAdjacentElement('afterend', ui);   // under the whole row (2026-12-25: inside it, it squeezed the name beside the switch)
    ui.querySelector('[data-g]').addEventListener('change', function () { opts(); show(); });
    ui.querySelector('[data-l]').addEventListener('change', show);
    opts(); show();
    return fs.length;
  }
  function size(ob3) { var k = .019, v = ob3.vex(); mine.forEach(function (sp) { sp.scale.set(k * sp.userData.cw, k * sp.userData.ch / v, 1); }); }
  function build(fc, grp, ob3) {
    if (fc.kind === 'holes' || fc.kind === 'planned') return holes3d(fc, grp, ob3);
    if (fc.kind === 'samples') return samples3d(fc, grp, ob3);
    if (fc.kind === 'picture') return picture3d(fc, grp, ob3);
    if (fc.kind === 'model') return model3d(fc, grp, ob3);
    if (fc.kind === 'photos') return photos3d(fc, grp, ob3);
    var pts = [], dash = [], step = 10, shown = 0, col = new THREE.Color(fc.colour || '#ffffff'), st = stations(fc);   // (st.top: names in one row along the grid's top, as /map)
    function lay(line, out) {   // ground heights every ~10 m, smoothed (moving average over 9 samples), 3 m up; gaps where the ground ends
      var run = [];
      function flush() {   // ruler-straight (Graham: "the kg still better"): one piece from the first to the last point on the ground, at their heights + 3 m
        var had = run.length > 1;
        if (had) { var a = run[0], b = run[run.length - 1]; out.push(a[0], a[1] + 3, a[2], b[0], b[1] + 3, b[2]); }
        run = []; return had;
      }
      var any = false;
      for (var i = 1; i < line.length; i++) {
        var a = ob3.xz(line[i - 1]), b = ob3.xz(line[i]), L = Math.hypot(b[0] - a[0], b[1] - a[1]), k = Math.max(1, Math.ceil(L / step));
        for (var j = 0; j <= k; j++) {
          var x = a[0] + (b[0] - a[0]) * j / k, z = a[1] + (b[1] - a[1]) * j / k, y = ob3.at(x, z);
          if (y == null) { any = flush() || any; continue; }
          run.push([x, y, z]);
        }
        any = flush() || any;   // each straight piece of the file stays one straight piece
      }
      return any;
    }
    function place(sp, lonlat, up) { var q = ob3.xz(lonlat), y = ob3.at(q[0], q[1]); if (y == null) return; sp.position.set(q[0], y + up, q[1]); grp.add(sp); mine.push(sp); }
    // names: on a grid, the round lines (every 500), the first and the last (a steady set, demo walk-through 2026-12-23); other files name everything
    var nums = fc.features.map(function (f) { var m = /^(\d+)\s*[EW]$/i.exec((f.properties && f.properties.name) || ''); return m ? +m[1] : null; }).filter(function (v) { return v != null; });
    var lo = Math.min.apply(null, nums), hi = Math.max.apply(null, nums);
    function named(n) { if (!st) return true; var m = /^(\d+)\s*[EW]$/i.exec(n); if (!m) return !/^base/i.test(n); var v = +m[1]; return v % 200 === 0 || v === lo || v === hi; }
    var polys = [], many = fc.features.filter(function (f) { return f.geometry.type === 'Polygon'; }).length > 150;   // many shapes: filled only, names in /map's cards
    var flats = [], ext = [];   // grid names to lay flat: {t, at: [x,z], d: [dx,dz] south -> north}; ext: dotted extensions
    fc.features.forEach(function (f) {
      var g = f.geometry, n = f.properties && f.properties.name, at = null, ok = false;
      if (g.type === 'LineString') {
        ok = lay(g.coordinates, pts); var c = g.coordinates, nEnd = c[0][1] > c[c.length - 1][1] ? 0 : c.length - 1, sEnd = nEnd ? 0 : c.length - 1; at = c[nEnd];
        if (st && !/^base/i.test(n || '')) {
          lay(st.span(at), ext);
          if (n && named(String(n))) { var tl = st.top(at), p0 = ob3.xz(c[sEnd]), p1 = ob3.xz(c[nEnd]); flats.push({ t: chain(n), at: ob3.xz([tl[1], tl[0]]), d: [p1[0] - p0[0], p1[1] - p0[1]] }); }
          at = null;
        }
      }
      else if (g.type === 'Polygon') { polys.push(g.coordinates); if (many) { var q0 = ob3.xz(g.coordinates[0][0]); ok = ob3.at(q0[0], q0[1]) != null; } else { g.coordinates.forEach(function (r) { ok = lay(r, pts) || ok; }); at = g.coordinates[0][0]; } }
      else if (g.type === 'Point') { at = g.coordinates; var q = ob3.xz(at); ok = ob3.at(q[0], q[1]) != null; }
      if (ok) shown++;
      if (g.type === 'Point' && isCond(f)) { if (ok) place(condSprite(fc.colour || '#00e5ff'), at, 3); }   // conductors: the badge, not the words
      else if (n && at && named(String(n)) && !isCond(f)) { var sp = txt(String(n), false); sp.center.set(-.05, .5); place(sp, at, 3); }
    });
    // letter size from the gap between named lines (names never touch), 8-150 m: about the 2D map's size against the grid
    var gap = Infinity; flats.forEach(function (a) { flats.forEach(function (b) { if (a !== b) gap = Math.min(gap, Math.hypot(a.at[0] - b.at[0], a.at[1] - b.at[1])); }); });
    var H = Math.max(8, Math.min(150, (isFinite(gap) ? gap : 60) * .36));   // small like kirklandgold.com's (Graham: "gridlines still better on KG")
    function ground(p) { var y = ob3.at(p[0], p[1]); return y == null ? null : y + 3; }
    flats.forEach(function (f) { var y = ground(f.at); if (y == null) return; var L = Math.hypot(f.d[0], f.d[1]) || 1; grp.add(flat(f.t, [f.at[0] + f.d[0] / L * H * .2, f.at[1] + f.d[1] / L * H * .2], f.d, H, y)); });
    // station lines, dashed, named flat at both ends, reading west to east (as /map and kirklandgold.com)
    (st || []).forEach(function (s) {
      var a = [s.a[1], s.a[0]], b = [s.b[1], s.b[0]], qa = ob3.xz(a), qb = ob3.xz(b), d = [qb[0] - qa[0], qb[1] - qa[1]], L = Math.hypot(d[0], d[1]) || 1, e = [d[0] / L, d[1] / L];
      lay([a, b], dash);
      var ya = ground(qa), yb = ground(qb);
      if (ya != null) { var l = flat(s.t, [qa[0] - e[0] * H * .3, qa[1] - e[1] * H * .3], [-e[0], -e[1]], H * .9, ya); l.rotation.y += Math.PI; l.userData.st = true; grp.add(l); }
      if (yb != null) { var r = flat(s.t, [qb[0] + e[0] * H * .3, qb[1] + e[1] * H * .3], e, H * .9, yb); r.userData.st = true; grp.add(r); }
    });
    function seg(arr, mat) {
      if (!arr.length) return;
      var geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(arr, 3));
      var m = new THREE.LineSegments(geo, mat); if (mat.isLineDashedMaterial) m.computeLineDistances(); m.renderOrder = 8; grp.add(m);
    }
    seg(pts, new THREE.LineBasicMaterial({ color: col, depthTest: false, transparent: true, opacity: .6 }));
    seg(dash, new THREE.LineDashedMaterial({ color: col, depthTest: false, transparent: true, opacity: .5, dashSize: 6, gapSize: 9 }));
    seg(ext, new THREE.LineDashedMaterial({ color: col, depthTest: false, transparent: true, opacity: .35, dashSize: 4, gapSize: 10 }));
    if (polys.length) fills3d(polys, fc.colour || '#ffffff', grp, ob3, many);
    size(ob3);
    // keep text unstretched when the height is exaggerated; station names only once zoomed in (camera within 3 km of the turn point):
    // in the first, whole-box view they ran together at the grid's sides (demo walk-through, 2026-12-23)
    if (!build.watch) {
      build.watch = true; var v0 = ob3.vex(), near0 = null;
      setInterval(function () {
        var near = ob3.camera.position.distanceTo(ob3.controls.target) < 3000, ch = false;
        if (ob3.vex() !== v0) { v0 = ob3.vex(); size(ob3); ch = true; }
        if (ch) ob3.draw();
      }, 400);
    }
    return shown;
  }
})();
