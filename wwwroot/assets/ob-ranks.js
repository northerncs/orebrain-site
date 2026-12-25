// Every property in Ontario, ranked (Pages/Map/Ranks.cshtml; data from Services/AllReports.cs). A sortable, filterable chart of the reports made ahead;
// each row opens its report at /map/rank?unit=<key>. Huge ground shows one top row (best part) with a letter grid of its ~20 km parts.
(function () {
  var out = document.getElementById('rks-out'), adm = document.getElementById('rks-admin');
  var GRADE = { A: '#1b7a3a', B: '#4f8f2a', C: '#b58a00', D: '#c2621b', E: '#9a3a2a' }, LET = ['A', 'B', 'C', 'D', 'E'];
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function n(x) { return x == null ? '' : Number(x).toLocaleString('en-CA'); }
  function chip(g, stripe) { return g ? '<span class="rk-chip' + (stripe ? ' rks-geo' : '') + '" style="background:' + (GRADE[g] || '#7b8794') + '">' + g + '</span>' : '<span class="rks-none">–</span>'; }
  function api(url, opt) { return fetch(url, Object.assign({ credentials: 'same-origin' }, opt || {})).then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); }); }

  var rows = [], byKey = {}, updated = null;
  var q = new URLSearchParams(location.search);
  var st = { text: q.get('text') || '', kind: q.get('whole') ? 'part' : (q.get('kind') || 'top'), found: q.get('found') || '', geo: q.get('geo') || '', minHa: q.get('min') || '', made: true,
    whole: q.get('whole') || '', under: q.get('under') === '1', sort: q.get('sort') || 'found', dir: q.get('dir') === 'desc' ? -1 : 1, shown: 200, open: {} };

  function load() {
    api('/api/ranks').then(function (d) {
      rows = d.rows || []; updated = d.updated; byKey = {}; rows.forEach(function (r) { byKey[r.key] = r; });
      draw();
    }).catch(function () { out.innerHTML = '<p class="rk-err">The list did not load. Try again.</p>'; });
  }

  // ---------- filtering and sorting ----------
  // under-explored (2026-12-24, Graham: "Build both"): strong geology (A or B), little found (no letter, D or E), little drilled or filed for its size
  function km2(r) { return Math.max(0.01, r.ha / 100); }
  function under(r) { return r.ha >= 100 && (r.geo === 'A' || r.geo === 'B') && !(r.found === 'A' || r.found === 'B' || r.found === 'C') && r.holes / km2(r) < 1 && r.files / km2(r) < 0.5; }
  function pass(r) {
    if (st.whole) return r.whole === st.whole;
    if (st.under && (r.kind === 'whole' || !under(r))) return false;
    if (st.kind === 'top' && r.kind === 'part') return false;
    if (st.kind === 'company' && r.kind !== 'company') return false;
    if (st.kind === 'private' && r.kind !== 'private') return false;
    if (st.kind === 'whole' && r.kind !== 'whole') return false;
    if (st.kind === 'part' && r.kind !== 'part') return false;
    if (st.made && !r.made && r.kind !== 'whole') return false;
    if (st.made && r.kind === 'whole' && !(r.grid || []).some(function (g) { return g[3] || g[4]; })) return false;
    // letters: any of the picked ones (st.found / st.geo hold the picked letters, "-" = no letter; 2026-12-24, Graham: "Need to select more than one")
    if (st.found && st.found.indexOf(r.found || '-') < 0) return false;
    if (st.geo && st.geo.indexOf(r.geo || '-') < 0) return false;
    if (st.minHa && r.ha < +st.minHa) return false;
    if (st.text) {
      var hay = (r.name + ' ' + (r.company || '') + ' ' + (r.town || '') + ' ' + (r.rec || '')).toLowerCase();
      if (!st.text.toLowerCase().split(/\s+/).every(function (w) { return !w || hay.indexOf(w) >= 0; })) return false;
    }
    return true;
  }
  var KEYS = {
    found: function (r) { return r.rank != null ? r.rank : 1e9 + (100 - (r.geoPct || 0)); },
    geo: function (r) { return r.geoPct != null ? -r.geoPct : 1e9; },
    name: function (r) { return (r.name || '').toLowerCase(); }, company: function (r) { return (r.company || '').toLowerCase(); }, town: function (r) { return (r.town || '').toLowerCase(); },
    ha: function (r) { return -r.ha; }, holes: function (r) { return -r.holes; }, files: function (r) { return -r.files; }, shows: function (r) { return -r.shows; },
    heat: function (r) { return r.heat != null ? -r.heat : 1e9; }, pieces: function (r) { return -r.pieces; },
    due: function (r) { var d = daysLeft(r); return d == null ? 1e9 : d; }, work: function (r) { return (r.holes + r.files) / km2(r); },
  };
  function sorted(list) {
    var k = KEYS[st.sort] || KEYS.found;
    if (st.under && st.sort === 'found') k = KEYS.geo;
    return list.slice().sort(function (a, b) { var x = k(a), y = k(b); return (x < y ? -1 : x > y ? 1 : 0) * st.dir || (KEYS.found(a) - KEYS.found(b)); });
  }

  // ---------- drawing ----------
  function counts(list, f) { var c = {}; list.forEach(function (r) { var v = r[f] || '-'; c[v] = (c[v] || 0) + 1; }); return c; }
  function strip(label, f, list) {
    var c = counts(list, f), tot = list.length || 1;
    return '<div class="rks-strip"><span class="rks-strip-l">' + label + '</span>' + LET.concat(['-']).map(function (g) {
      var k = c[g] || 0, on = st[f === 'found' ? 'found' : 'geo'].indexOf(g) >= 0;
      return '<button type="button" class="rks-bar' + (on ? ' on' : '') + '" data-f="' + (f === 'found' ? 'found' : 'geo') + '" data-v="' + g + '" title="' + (g === '-' ? 'No letter' : 'Letter ' + g) + ': ' + n(k) + ' – click to add or take away (several can be picked)">' +
        '<i style="width:' + Math.max(2, 100 * k / tot).toFixed(1) + '%;background:' + (GRADE[g] || '#9aa3ad') + '"></i><b>' + (g === '-' ? 'none' : g) + '</b> ' + n(k) + '</button>';
    }).join('') + '</div>';
  }
  function grid(r) {
    if (!r.grid || !r.grid.length) return '';
    var h = '<div class="rks-grid" style="grid-template-columns:repeat(' + r.cols + ',auto)">';
    var at = {}; r.grid.forEach(function (g) { at[g[0] + ',' + g[1]] = g; });
    for (var i = 1; i <= r.rows; i++) for (var j = 1; j <= r.cols; j++) {
      var g = at[i + ',' + j];
      h += g ? '<a class="rks-cell" href="/map/rank?unit=' + encodeURIComponent(g[5]) + '" title="' + esc(g[2]) + (g[3] ? ' · found ' + g[3] : '') + (g[4] ? ' · geology ' + g[4] : '') + '">' +
        '<span style="background:' + (GRADE[g[3]] || '#d7dce1') + '">' + (g[3] || '·') + '</span><span class="rks-geo" style="background:' + (GRADE[g[4]] || '#d7dce1') + '">' + (g[4] || '·') + '</span></a>'
        : '<span class="rks-cell rks-empty"></span>';
    }
    return h + '</div><p class="rks-gnote">North at the top. Each square: found letter | geology letter. Click one for its report.</p>';
  }
  // one line per property; ▸ opens a detail row filled from the stored report (2026-12-24, Graham: "Fit all on one line, ajax expand, plus report are available for more info")
  function row(r, i) {
    var link = r.made ? '<a href="/map/rank?unit=' + encodeURIComponent(r.key) + '">Report ›</a>' : r.err ? '<span class="rks-err" title="' + esc(r.err) + '">failed</span>' : '<span class="muted">not yet</span>';
    var open = r.kind === 'whole' ? '<button type="button" class="rks-parts" data-k="' + esc(r.key) + '">' + r.parts + ' parts ' + (st.open[r.key] ? '▾' : '▸') + '</button>' : link;
    var can = r.kind === 'whole' || r.made, isOpen = !!st.open[r.key];
    var name = (r.kind === 'private' ? '<span class="rks-priv">' + esc(r.name) + '</span>' : esc(r.name)) + (r.kind === 'whole' ? ' <small class="rks-tag">' + r.rows + '×' + r.cols + '</small>' : '');
    var d = daysLeft(r);
    var h = '<tr class="rks-' + r.kind + (can ? ' rks-x' : '') + (isOpen ? ' rks-on' : '') + '" data-k="' + esc(r.key) + '">' +
      '<td class="rks-tg">' + (can ? (isOpen ? '▾' : '▸') : '') + '</td><td class="num muted">' + (i + 1) + '</td>' +
      '<td class="rks-c rks-cn" title="' + esc(r.name) + '">' + name + '</td><td class="rks-c" title="' + esc(r.company || '') + '">' + esc(r.company || '') + '</td>' +
      '<td class="rks-c rks-ct">' + esc(r.town || '') + '</td><td class="num">' + n(Math.round(r.ha)) + '</td>' +
      '<td class="rks-l" title="' + esc(r.rec || '') + '">' + chip(r.found) + (r.top != null ? ' <small>top ' + r.top + '%' + (r.basis === 'near' ? '*' : '') + '</small>' : '') + '</td>' +
      '<td class="rks-l" title="' + esc(r.fam || '') + '">' + chip(r.geo, true) + (r.geoPct != null ? ' <small>' + Math.round(r.geoPct) + '%</small>' : '') + '</td>' +
      '<td class="num">' + n(r.holes) + '</td><td class="num">' + n(r.files) + '</td><td class="num">' + n(r.shows) + '</td>' +
      '<td class="num" title="' + (r.nextDue ? 'Next due ' + esc(r.nextDue) + (r.due6 ? ' · ' + n(r.due6) + ' due within 6 months' : '') : '') + '">' +
        (d == null ? '' : d < 0 ? '<span class="rks-past">past</span>' : d === 0 ? '<b class="rks-soon">today</b>' : d <= 90 ? '<b class="rks-soon">' + n(d) + '</b>' : n(d)) + '</td>' +
      '<td class="num">' + (r.heat != null ? Math.max(0.1, 100 - r.heat).toFixed(1).replace(/\.0$/, '') + '%' : '') + '</td>' +
      '<td class="rks-go">' + open + '</td></tr>';
    if (isOpen) h += '<tr class="rks-sub"><td></td><td colspan="13">' + (r.kind === 'whole' ? grid(r) + ' <a href="/map/ranks?whole=' + encodeURIComponent(r.key) + '">List the parts ›</a>'
      : '<div class="rks-more" data-k="' + esc(r.key) + '">' + (cache[r.key] ? more(r, cache[r.key]) : '<span class="muted">Loading…</span>') + '</div>') + '</td></tr>';
    return h;
  }
  // the detail row: what the stored report says, in short
  var cache = {};
  function loadOne(r) {
    if (cache[r.key]) return;
    api('/api/ranks/r/' + encodeURIComponent(r.key)).then(function (d) { cache[r.key] = d; fill(r); }, function () { cache[r.key] = { failed: true }; fill(r); });
  }
  function fill(r) { var el = out.querySelector('.rks-more[data-k="' + CSS.escape(r.key) + '"]'); if (el) el.innerHTML = more(r, cache[r.key]); }
  function li(a) { return a && a.length ? '<ul>' + a.slice(0, 5).map(function (x) { return '<li>' + esc(x) + '</li>'; }).join('') + '</ul>' : '<p class="muted">none</p>'; }
  function more(r, d) {
    if (d.failed) return '<span class="rks-err">Could not load the report.</span> <a href="/map/rank?unit=' + encodeURIComponent(r.key) + '">Open it ›</a>';
    var rt = d.rating, gg = d.geoGrade, g = d.geology || {}, dr = d.drilling || {}, w = d.work || {}, rec = rt && rt.record;
    var rk = {}; (g.rocks || []).forEach(function (x) { rk[x.name] = (rk[x.name] || 0) + (x.pct || 0); });   // same rock group from several mapped units = one line
    var rocks = Object.keys(rk).sort(function (a, b) { return rk[b] - rk[a]; }).slice(0, 3).map(function (k) { return esc(k) + ' ' + Math.round(rk[k]) + '%'; }).join(', ');
    var don = dr.on || {}, dnr = dr.near || {};
    var c = '<div class="rks-mg">' +
      '<div><h4>What\'s been found ' + chip(r.found) + '</h4>' + (rec ? '<p><b>' + esc(rec.name || 'Named after a person') + '</b> · ' + esc(rec.status || '') + (rec.primary ? ' · ' + esc(rec.primary) : '') + '<br>' +
        (rt.basis === 'near' ? 'just off the ground (within 1 km) · ' : '') + 'place ' + n(rt.rank) + ' of ' + n(rt.of) + ' (top ' + rt.top + '%)</p>' : '<p class="muted">No graded record on or within 1 km' + (d.far ? '; nearest ' + esc(d.far.name || 'record') + ' ' + (d.far.km != null ? d.far.km + ' km' : '') : '') + '.</p>') +
        '<p>' + n((d.records || {}).on || 0) + ' showings on the ground</p></div>' +
      '<div><h4>What the geology offers ' + chip(r.geo, true) + '</h4><p>' + (gg ? 'beats ' + Math.round(gg.pct) + '% for ' + esc(gg.family || '') : '') + '</p>' +
        (rocks ? '<p>Rock: ' + rocks + '</p>' : '') + (g.fault && g.fault.m != null ? '<p>Nearest mapped fault ' + n(g.fault.m) + ' m</p>' : '') + '</div>' +
      '<div><h4>Work on the record</h4><p>Holes on it: <b>' + n(don.count || 0) + '</b>' + (don.count ? ' (' + don.first + '–' + don.last + ', ' + n(Math.round(don.metres || 0)) + ' m)' : '') + dens2(don.count || 0, r) + '<br>' +
        'Within 1 km: ' + n(dnr.count || 0) + (dnr.count ? ' (' + dnr.first + '–' + dnr.last + ')' : '') + '<br>' +
        'Reports: <b>' + n(w.files || 0) + '</b>' + dens2(w.files || 0, r) + (w.readCount ? ', ' + n(w.readCount) + ' read' : '') + '</p>' +
        ((w.kinds || []).length ? '<p class="muted">' + w.kinds.slice(0, 3).map(function (k) { return esc(k.name) + ' ' + k.files; }).join(' · ') + '</p>' : '') + '</div>' +
      '<div><h4>Claims</h4><p>' + n((d.tenure || {}).count || 0) + ' pieces' + (r.nextDue ? '<br>Next due <b>' + esc(r.nextDue) + '</b>' + (daysLeft(r) >= 0 ? ' (' + n(daysLeft(r)) + ' days)' : ' (past)') : '') +
        (r.due6 ? '<br>' + n(r.due6) + ' due within 6 months' : '') + '</p>' + (r.heat != null ? '<p>Heat map: best square top ' + Math.max(0.1, 100 - r.heat).toFixed(1) + '%</p>' : '') + '</div>' +
      '<div><h4>In its favour</h4>' + li(d.plus) + '</div><div><h4>Against</h4>' + li(d.minus) + '</div></div>' +
      '<p class="rks-mlinks"><a class="btn" href="/map/rank?unit=' + encodeURIComponent(r.key) + '">Open the full report ›</a> <a href="/map?at=' + r.lat + ',' + r.lon + '" target="_blank" rel="noopener">On the big map ›</a>' +
      (r.whole ? ' <a href="/map/ranks?whole=' + encodeURIComponent(r.whole) + '">All parts of this ground ›</a>' : '') + '</p>';
    return c;
  }
  function dens2(k, r) { var t = dens(k, r); return t ? ' <span class="muted">(' + t + ')</span>' : ''; }
  // days left until the next claim on it is due (2026-12-24, Graham: "Change to days left"), counted from today; the stored date is as of the report
  var NOW = new Date(), TODAY = new Date(Date.UTC(NOW.getFullYear(), NOW.getMonth(), NOW.getDate()));   // the person's own date (UTC's is already tomorrow on an Ontario evening)
  function daysLeft(r) { return r.nextDue ? Math.round((new Date(r.nextDue + 'T00:00:00Z') - TODAY) / 864e5) : null; }
  function days(r) {
    var d = daysLeft(r); if (d == null) return '';
    return (d < 0 ? '<span class="rks-past" title="Due ' + esc(r.nextDue) + ': past, check the claim list">past</span>' : d === 0 ? '<b class="rks-soon">today</b>' : d <= 90 ? '<b class="rks-soon">' + n(d) + '</b>' : n(d)) +
      '<div class="rks-rec">' + esc(r.nextDue) + (r.due6 ? ' · ' + n(r.due6) + ' in 6 mo' : '') + '</div>';
  }
  function dens(k, r) { var d = k / km2(r); return r.ha < 100 ? '' : (d < 0.1 ? '&lt;0.1' : d < 10 ? d.toFixed(1) : Math.round(d)) + ' /km²'; }
  function th(k, label, cls) { return '<th class="' + (cls || '') + '"><button type="button" data-sort="' + k + '">' + label + (st.sort === k ? (st.dir > 0 ? ' ▲' : ' ▼') : '') + '</button></th>'; }

  function draw() {
    var all = rows.filter(function (r) { return r.kind !== 'whole'; });
    var made = all.filter(function (r) { return r.made; }).length;
    var list = sorted(rows.filter(pass));
    var base = rows.filter(function (r) { return r.kind !== 'part' && (r.made || r.kind === 'whole' && (r.grid || []).some(function (g) { return g[3] || g[4]; })); });
    var h = '';
    if (!rows.length) { out.innerHTML = '<p>No reports made yet.' + (adm ? ' Use the buttons above to make them.' : '') + '</p>'; return; }
    h += '<p class="rks-sum"><b>' + n(made) + '</b> of ' + n(all.length) + ' reports made' + (updated ? ' · list updated ' + String(updated).slice(0, 16).replace('T', ' ') + ' UTC' : '') +
      ' · ' + n(rows.filter(function (r) { return r.kind === 'company'; }).length) + ' company properties, ' + n(rows.filter(function (r) { return r.kind === 'private'; }).length) + ' private blocks, ' +
      n(rows.filter(function (r) { return r.kind === 'whole'; }).length) + ' huge ones in ' + n(rows.filter(function (r) { return r.kind === 'part'; }).length) + ' parts</p>';
    h += strip("What's been found", 'found', base) + strip('What the geology offers', 'geo', base);
    h += '<p class="rks-gnote">Click letters to pick one or several (A + B = either). Picks in both rows must both match: e.g. geology A or B with nothing found.</p>';
    if (st.whole && byKey[st.whole]) h += '<div class="rks-whole"><b>' + esc(byKey[st.whole].name) + '</b>: ' + n(byKey[st.whole].parts) + ' parts of ~20 km, ' + n(Math.round(byKey[st.whole].ha)) + ' ha in all. ' +
      '<a href="/map/ranks">All properties ›</a>' + grid(byKey[st.whole]) + '</div>';
    h += '<form class="rks-f" onsubmit="return false"><input id="rks-text" type="search" placeholder="Name, holder, township or record" value="' + esc(st.text) + '">' +
      '<select id="rks-kind">' + [['top', 'Properties (huge ones as one row)'], ['company', 'Company properties only'], ['private', 'Private blocks only'], ['whole', 'Huge ones only'], ['part', 'Every ~20 km part']]
        .map(function (o) { return '<option value="' + o[0] + '"' + (st.kind === o[0] ? ' selected' : '') + '>' + o[1] + '</option>'; }).join('') + '</select>' +
      '<label>at least <input id="rks-min" type="number" min="0" step="10" value="' + esc(st.minHa) + '" placeholder="0"> ha</label>' +
      '<label><input id="rks-made" type="checkbox"' + (st.made ? ' checked' : '') + '> only reports made</label>' +
      '<label class="rks-underl" title="100 ha or more; geology letter A or B; nothing found above D; under 1 recorded hole and 0.5 reports per km²"><input id="rks-under" type="checkbox"' + (st.under ? ' checked' : '') + '> <b>Under-explored only</b></label>' +
      (st.found || st.geo || st.text || st.minHa || st.whole || st.under ? '<button type="button" class="btn" id="rks-clear">Clear filters</button>' : '') +
      '<button type="button" class="btn" id="rks-csv">Download CSV</button><span class="muted">' + n(list.length) + ' rows</span></form>';
    if (st.under) h += '<p class="rks-unote"><b>Under-explored:</b> 100 ha or more, the geology letter is A or B, nothing better than a D has been found on or next to it, and the public record shows under 1 drill hole ' +
      'and under 0.5 assessment reports per km². Sorted by geology. "Days left" = days until the next claim on it is due (from the claim list as of its report; the first 400 pieces): ground that may come open. ' +
      'Only the public record counts; ground can be drilled without filing, and held or closed ground is not free to stake.</p>';
    h += '<div class="rks-tw"><table class="rks-t"><thead><tr><th></th><th>#</th>' + th('name', 'Property') + th('company', 'Holder') + th('town', 'Township') + th('ha', 'ha', 'num') +
      th('found', 'Found') + th('geo', 'Geology') + th('holes', 'Holes', 'num') + th('files', 'Reports', 'num') + th('shows', 'Showings', 'num') + th('due', 'Days left', 'num') + th('heat', 'Heat', 'num') + '<th></th></tr></thead><tbody>' +
      list.slice(0, st.shown).map(row).join('') + '</tbody></table></div>';
    if (list.length > st.shown) h += '<p><button type="button" class="btn" id="rks-more">Show ' + n(Math.min(500, list.length - st.shown)) + ' more</button></p>';
    h += '<p class="muted rks-note">Click a row (▸) for its details; "Report ›" opens the full report. Found "top N%*" = the record is just off the ground (within 1 km); Geology % = share of graded records it beats. Letters are the same A–E as Rank my property (first draft, not reviewed by a geologist). "Found" with "1 km" = the record is just off the ground. ' +
      'Holes, reports and showings count what is on the ground. Heat map = the best square, only where the first-draft heat map reaches (Kirkland Lake – Larder Lake belt). ' +
      'Holders come from the province\'s claim list (people shown as "Private holder"). Public records only; nothing here is advice.</p>';
    var fy = document.activeElement && document.activeElement.id;
    out.innerHTML = h;
    if (fy && document.getElementById(fy)) { var el = document.getElementById(fy); el.focus(); if (el.setSelectionRange && el.type === 'search') el.setSelectionRange(el.value.length, el.value.length); }
    wire(list);
    drawMap(list);
  }

  // ---------- the map (2026-12-24, Graham: "Build both"): every listed property as a dot in its letter's colour, sized by area ----------
  var map = null, dots = null, by = 'found', byChosen = false;
  function drawMap(list) {
    var wrap = document.getElementById('rks-mapwrap'); if (!wrap || !window.L) return;
    wrap.hidden = false;
    if (!map) {
      map = L.map('rks-map', { preferCanvas: true, scrollWheelZoom: false }).setView([49.5, -85], 5);
      var street = L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 18, attribution: '© OpenStreetMap contributors' }).addTo(map);
      var sat = L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', { maxZoom: 18, attribution: 'Imagery © Esri' });
      L.control.layers({ 'Map': street, 'Satellite': sat }, null, { position: 'topright' }).addTo(map);
      map.on('click', function () { map.scrollWheelZoom.enable(); });
      dots = L.layerGroup().addTo(map);
      document.querySelectorAll('input[name=rks-by]').forEach(function (i) { i.addEventListener('change', function () { by = this.value; byChosen = true; drawMap(lastList); }); });
      var key = L.control({ position: 'bottomleft' });
      key.onAdd = function () { var d = L.DomUtil.create('div', 'rks-key'); d.innerHTML = LET.map(function (g) { return '<i style="background:' + GRADE[g] + '"></i>' + g; }).join(' ') + ' <i style="background:#9aa3ad"></i>none'; return d; };
      key.addTo(map);
    }
    lastList = list;
    // under-explored ground has mostly no 'found' letter: colour it by geology unless the person picked otherwise
    if (!byChosen) { by = st.under ? 'geo' : 'found'; document.querySelectorAll('input[name=rks-by]').forEach(function (i) { i.checked = i.value === by; }); }
    // huge ground shows as its parts (they have their own places)
    var pts = [];
    list.forEach(function (r) {
      if (r.kind === 'whole') (r.grid || []).forEach(function (g) { var p = byKey[g[5]]; if (p && p.made) pts.push(p); });
      else if (r.made) pts.push(r);
    });
    dots.clearLayers();
    var shown = pts.slice().sort(function (a, b) { var ga = LET.indexOf(a[by]), gb = LET.indexOf(b[by]); return (gb < 0 ? 9 : gb) - (ga < 0 ? 9 : ga); });   // best letters drawn last, on top
    shown.forEach(function (r) {
      var g = r[by], c = GRADE[g] || '#9aa3ad';
      L.circleMarker([r.lat, r.lon], { radius: Math.max(3, Math.min(14, 2 + Math.sqrt(r.ha) / 18)), color: '#1f2937', weight: .6, fillColor: c, fillOpacity: g ? .85 : .45 })
        .bindTooltip(esc(r.name) + ' · found ' + (r.found || '–') + ' · geology ' + (r.geo || '–'))
        .bindPopup(function () {
          return '<div class="rks-pop"><b>' + esc(r.name) + '</b><br>' + esc(r.company || '') + (r.town ? ' · ' + esc(r.town) : '') + ' · ' + n(Math.round(r.ha)) + ' ha<br>' +
            "What's been found " + chip(r.found) + (r.top != null ? ' top ' + r.top + '%' : '') + ' · Geology ' + chip(r.geo, true) + (r.geoPct != null ? ' beats ' + Math.round(r.geoPct) + '%' : '') + '<br>' +
            n(r.holes) + ' holes · ' + n(r.files) + ' reports · ' + n(r.shows) + ' showings' + (daysLeft(r) != null ? ' · next claim due in <b>' + n(daysLeft(r)) + ' days</b> (' + esc(r.nextDue) + ')' : '') +
            '<br><a href="/map/rank?unit=' + encodeURIComponent(r.key) + '" target="_blank" rel="noopener">Open the report ›</a></div>';
        }).addTo(dots);
    });
    document.getElementById('rks-mapn').textContent = n(shown.length) + ' on the map' + (st.under ? ' (under-explored)' : '');
  }
  var lastList = [];
  function url() {
    var p = new URLSearchParams();
    if (st.text) p.set('text', st.text); if (st.kind !== 'top' && !st.whole) p.set('kind', st.kind); if (st.found) p.set('found', st.found); if (st.geo) p.set('geo', st.geo);
    if (st.minHa) p.set('min', st.minHa); if (st.under) p.set('under', '1'); if (st.whole) p.set('whole', st.whole); if (st.sort !== 'found') p.set('sort', st.sort); if (st.dir < 0) p.set('dir', 'desc');
    history.replaceState(null, '', '/map/ranks' + (p.toString() ? '?' + p : ''));
  }
  var typing = 0;
  function wire(list) {
    out.querySelectorAll('[data-sort]').forEach(function (b) { b.addEventListener('click', function () { var k = b.dataset.sort; if (st.sort === k) st.dir = -st.dir; else { st.sort = k; st.dir = 1; } st.shown = 200; url(); draw(); }); });
    out.querySelectorAll('.rks-bar').forEach(function (b) { b.addEventListener('click', function () { var f = b.dataset.f, v = b.dataset.v; st[f] = st[f].indexOf(v) >= 0 ? st[f].replace(v, '') : LET.concat(['-']).filter(function (g) { return g === v || st[f].indexOf(g) >= 0; }).join(''); st.shown = 200; url(); draw(); }); });
    out.querySelectorAll('.rks-parts').forEach(function (b) { b.addEventListener('click', function (e) { e.stopPropagation(); st.open[b.dataset.k] = !st.open[b.dataset.k]; draw(); }); });
    out.querySelectorAll('tr.rks-x').forEach(function (tr) { tr.addEventListener('click', function (e) {
      if (e.target.closest('a,button')) return;
      var k = tr.dataset.k; st.open[k] = !st.open[k]; if (st.open[k] && byKey[k] && byKey[k].kind !== 'whole') loadOne(byKey[k]);
      var y = window.scrollY; draw(); window.scrollTo(0, y);
    }); });
    Object.keys(st.open).forEach(function (k) { if (st.open[k] && byKey[k] && byKey[k].kind !== 'whole') loadOne(byKey[k]); });
    var t = document.getElementById('rks-text');
    t.addEventListener('input', function () { clearTimeout(typing); typing = setTimeout(function () { st.text = t.value.trim(); st.shown = 200; url(); draw(); }, 300); });
    document.getElementById('rks-kind').addEventListener('change', function () { st.kind = this.value; st.whole = ''; st.shown = 200; url(); draw(); });
    document.getElementById('rks-min').addEventListener('change', function () { st.minHa = this.value; st.shown = 200; url(); draw(); });
    document.getElementById('rks-made').addEventListener('change', function () { st.made = this.checked; st.shown = 200; draw(); });
    document.getElementById('rks-under').addEventListener('change', function () { st.under = this.checked; st.shown = 200; url(); draw(); });
    var c = document.getElementById('rks-clear'); if (c) c.addEventListener('click', function () { st.text = st.found = st.geo = st.minHa = st.whole = ''; st.under = false; st.kind = 'top'; st.shown = 200; url(); draw(); });
    var m = document.getElementById('rks-more'); if (m) m.addEventListener('click', function () { st.shown += 500; draw(); });
    document.getElementById('rks-csv').addEventListener('click', function () { csv(list); });
  }
  function csv(list) {
    var cols = ['name', 'kind', 'company', 'town', 'ha', 'lat', 'lon', 'found', 'top', 'basis', 'rec', 'geo', 'geoPct', 'fam', 'holes', 'near', 'files', 'readFiles', 'shows', 'heat', 'pieces', 'due6', 'nextDue', 'daysLeft', 'part', 'made'];
    var lines = [cols.concat(['report']).join(',')].concat(list.map(function (r) {
      return cols.map(function (k) { var v = k === 'daysLeft' ? (daysLeft(r) == null ? '' : String(daysLeft(r))) : r[k] == null ? '' : String(r[k]); return /[",\n]/.test(v) ? '"' + v.replace(/"/g, '""') + '"' : v; }).concat([location.origin + '/map/rank?unit=' + r.key]).join(',');
    }));
    var a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([lines.join('\n')], { type: 'text/csv' })); a.download = 'ore-brain-every-property.csv'; a.click();
  }

  // ---------- Admin: make the reports (one at a time in the background on our server) ----------
  function admin() {
    if (!adm) return;
    api('/api/ranks/status').then(function (s) {
      var left = Math.max(0, s.toDo - s.done - s.failed), eta = s.avgSecs ? left * s.avgSecs * 1.5 / 3600 : null;
      adm.innerHTML = '<b>Making the reports</b> (Admins only) · ' + (s.running
        ? 'running: ' + n(s.done) + ' made, ' + n(s.failed) + ' failed, ' + n(left) + ' to go' + (s.avgSecs ? ' · about ' + s.avgSecs + ' s each' + (eta != null ? ', ~' + (eta < 1 ? Math.round(eta * 60) + ' min' : eta.toFixed(1) + ' h') + ' left' : '') : '') +
          '<br><small>Now: ' + esc(s.current || '') + '</small> <button type="button" class="btn" id="rks-stop">Stop</button>'
        : (s.note ? esc(s.note) + ' ' : 'Not running. ') + '<button type="button" class="btn" data-go="20">Make the next 20 (test)</button> <button type="button" class="btn gold" data-go="0">Make all that are missing</button>' +
          ' <small class="muted">One at a time with a rest after each, so the site stays usable. Already-made ground is skipped. Free: our own tables only, no AI, no MLAS.</small>');
      var stop = document.getElementById('rks-stop');
      if (stop) stop.addEventListener('click', function () { api('/api/ranks/stop', { method: 'POST', headers: { 'X-OB': '1' } }).then(admin); });
      adm.querySelectorAll('[data-go]').forEach(function (b) { b.addEventListener('click', function () { api('/api/ranks/start' + (+b.dataset.go ? '?limit=' + b.dataset.go : ''), { method: 'POST', headers: { 'X-OB': '1' } }).then(admin); }); });
      if (s.running) { setTimeout(admin, 5000); if (Date.now() - lastLoad > 60000) { lastLoad = Date.now(); load(); } }
      else if (wasRunning) load();
      wasRunning = s.running;
    }).catch(function () { adm.textContent = 'Status did not load.'; });
  }
  var lastLoad = Date.now(), wasRunning = false;
  load(); admin();
})();
