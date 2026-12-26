// Every property in Ontario, ranked (Pages/Map/Ranks.cshtml; data from Services/AllReports.cs). A sortable, filterable chart of the reports made ahead;
// each row opens its report at /map/rank?unit=<key>. Huge ground shows one top row (best part) with a letter grid of its ~20 km parts.
(function () {
  var out = document.getElementById('rks-out'), adm = document.getElementById('rks-admin');
  var GRADE = { A: '#9a3a2a', B: '#c2621b', C: '#b58a00', D: '#4f8f2a', E: '#1b7a3a' }, LET = ['A', 'B', 'C', 'D', 'E'];
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function n(x) { return x == null ? '' : Number(x).toLocaleString('en-CA'); }
  function chip(g, stripe) { return g ? '<span class="rk-chip' + (stripe ? ' rks-geo' : '') + '" style="background:' + (GRADE[g] || '#7b8794') + '">' + g + '</span>' : '<span class="rks-none">–</span>'; }
  function api(url, opt) { return fetch(url, Object.assign({ credentials: 'same-origin' }, opt || {})).then(function (r) { return r.ok ? r.json() : Promise.reject(r.status); }); }

  var rows = [], byKey = {}, updated = null;
  var q = new URLSearchParams(location.search);
  // search state (2026-12-24, Graham: "This whole search needs a rehaul", "Found and Geology could be sliders from and to"); the address keeps it all
  var STOP = ['A', 'B', 'C', 'D', 'E', 'none'];
  function rng(v) { var m = /^([A-EN])-?([A-EN])?$/.exec(v || ''); var ix = function (c) { return c === 'N' ? 5 : LET.indexOf(c); }; return m ? [ix(m[1]), ix(m[2] || m[1])] : [0, 5]; }
  function num(v) { return v == null || v === '' || isNaN(+v) ? '' : String(+v); }
  var DEF = { text: '', kind: 'top', f: [0, 5], g: [0, 5], haMin: '', haMax: '', days: '', hk: '', rk: '', fam: '', town: '', sh: '', metal: '', ours: '', made: true, whole: '', sort: 'found', dir: 1, preset: '' };
  var st = { text: q.get('q') || '', kind: q.get('whole') ? 'part' : (q.get('kind') || 'top'), f: rng(q.get('found')), g: rng(q.get('geo')),
    haMin: num(q.get('hamin')), haMax: num(q.get('hamax')), days: num(q.get('days')), hk: num(q.get('holes')), rk: num(q.get('reps')), fam: q.get('fam') || '', town: q.get('town') || '', sh: q.get('sh') || '', metal: q.get('metal') || '', ours: q.get('ours') || '',
    made: q.get('all') !== '1', whole: q.get('whole') || '', sort: q.get('sort') || 'found', dir: q.get('dir') === 'desc' ? -1 : 1, preset: q.get('p') || '', shown: 200, open: {} };

  function load() {
    api('/api/ranks').then(function (d) {
      rows = d.rows || []; updated = d.updated; CUTS = {}; POS = {}; byKey = {}; rows.forEach(function (r) { byKey[r.key] = r; });
      draw(); if (lastStatus && !lastStatus.running) paint(lastStatus);
      api('/api/ranks/set').then(function (x) { SET = x && x.set ? x : null; if (SET) { var b = document.getElementById('rks-oursf'); if (b) b.hidden = false; draw(); } }).catch(function () { });
    }).catch(function () { out.innerHTML = '<p class="rk-err">The list did not load. Try again.</p>'; });
  }

  // the highlight set's own ground and neighbours (2026-12-25, Graham: "Mark client ground"): from /api/ranks/set, the set the login is on
  var SET = null;
  function ownOf(r) { return SET && SET.own[r.key]; }
  function nearOf(r) { return SET && !SET.own[r.key] && SET.near[r.key]; }
  function mark(r) {
    if (ownOf(r)) return '<span class="rks-star" style="color:' + esc(SET.colour || '#d9a441') + '" title="' + esc(SET.set + ': ' + SET.own[r.key]) + '">★</span>';
    if (nearOf(r)) return '<span class="rks-nb" style="color:' + esc(SET.nbr || '#3d8bd9') + '" title="' + esc('Neighbour to watch: ' + SET.near[r.key]) + '">◆</span>';
    return '';
  }

  // ---------- filtering and sorting ----------
  // Combined 0-100 = half from what's been found (100 - its top %) + half from what the geology beats; nothing found = the geology half only (no found half)
  function comb(r) { var g = gp(r); if (g == null && r.top == null) return null; return Math.round(((r.top != null ? 100 - r.top : 0) + (g || 0)) / 2); }
  var METALS = [['', 'Best of the five'], ['gold', 'Gold'], ['base', 'Copper, zinc, lead'], ['nickel', 'Nickel, platinum, palladium'], ['lithium', 'Lithium, cesium, tantalum'], ['silver', 'Silver, cobalt']];
  // a letter scale per metal (2026-12-25, Graham: "Own scale per metal"): each metal hands out A-E in the same shares as the best-metal letters
  // (A ~3% of ground, B ~33%...), ranked on that metal's own geology share, so the best gold ground is an A for gold
  // letters go by place in the line, not by a score cut-off, so ties can't swell a letter (2026-12-25, Graham: "Add tie-breaker"):
  // same share for the metal -> better overall geology (best-metal share) -> bigger ground first
  var CUTS = {}, POS = {};
  function cuts(m) {
    var u = rows.filter(function (r) { return r.kind !== 'whole' && r.made; });
    var share = {}, n = 0; u.forEach(function (r) { if (r.geo) { share[r.geo] = (share[r.geo] || 0) + 1; n++; } });
    var line = u.filter(function (r) { return r.gp && r.gp[m] != null; }).sort(function (a, b) {
      return (b.gp[m] - a.gp[m]) || ((b.geoPct || 0) - (a.geoPct || 0)) || ((b.ha || 0) - (a.ha || 0));
    });
    var lets = {}, pos = {}, acc = 0, k = 0;
    LET.forEach(function (g) { acc += (share[g] || 0) / (n || 1); var end = g === 'E' ? line.length : Math.round(acc * line.length); for (; k < end; k++) { lets[line[k].key] = g; pos[line[k].key] = k; } });
    u.forEach(function (r) { if (r.whole && lets[r.key]) { var w = lets[r.whole]; if (!w || LET.indexOf(lets[r.key]) < LET.indexOf(w)) lets[r.whole] = lets[r.key]; if (pos[r.whole] == null || pos[r.key] < pos[r.whole]) pos[r.whole] = pos[r.key]; } });   // a whole = its best part
    CUTS[m] = lets; POS[m] = pos;
  }
  function placeFor(r, m) { if (!CUTS[m]) cuts(m); var v = POS[m][r.key]; return v == null ? 1e9 : v; }
  function letterFor(r, m) { if (!CUTS[m]) cuts(m); return CUTS[m][r.key] || null; }
  function gp(r) { return st.metal ? (r.gp && r.gp[st.metal] != null ? r.gp[st.metal] : null) : r.geoPct; }
  function gl(r) { return st.metal ? letterFor(r, st.metal) : r.geo; }
  function metalName() { var m = METALS.filter(function (x) { return x[0] === st.metal; })[0]; return m ? m[1] : ''; }
  function km2(r) { return Math.max(0.01, r.ha / 100); }
  // a letter against a from-to range of stops (5 = no letter)
  function letterOk(v, r) { var i = v ? LET.indexOf(v) : 5; return i >= r[0] && i <= r[1]; }
  function pass(r, anyKind) {   // anyKind: a huge ground's part on the map, checked on its own letters and counts
    if (st.whole && !anyKind) return r.whole === st.whole;
    if (!anyKind && st.kind === 'top' && r.kind === 'part') return false;
    if (!anyKind && st.kind !== 'top' && r.kind !== st.kind) return false;
    if (st.made && !r.made && r.kind !== 'whole') return false;
    if (st.made && r.kind === 'whole' && !(r.grid || []).some(function (g) { return g[3] || g[4]; })) return false;
    if (!letterOk(r.found, st.f) || !letterOk(gl(r), st.g)) return false;
    if (st.sh === '0' && r.shows > 0) return false;
    if (st.sh === '1' && !(r.shows > 0)) return false;
    if (st.haMin && r.ha < +st.haMin) return false;
    if (st.haMax && r.ha > +st.haMax) return false;
    if (st.days) { var d = daysLeft(r); if (d == null || d < 0 || d > +st.days) return false; }
    if (st.hk !== '' && r.holes / km2(r) >= +st.hk) return false;
    if (st.rk !== '' && r.files / km2(r) >= +st.rk) return false;
    if (st.fam && r.fam !== st.fam) return false;
    if (st.town && (r.town || '').toLowerCase() !== st.town.toLowerCase()) return false;
    if (st.ours && SET && !(ownOf(r) || (st.ours === '2' && nearOf(r)))) return false;
    if (st.text) {
      var hay = (r.name + ' ' + (r.company || '') + ' ' + (r.town || '') + ' ' + (r.rec || '')).toLowerCase();
      if (!st.text.toLowerCase().split(/\s+/).every(function (w) { return !w || hay.indexOf(w) >= 0; })) return false;
    }
    return true;
  }
  // ready-made searches: they only set the filters, which stay changeable
  var PRESETS = {
    under: { label: 'Under-explored', tip: '100 ha+, geology A–B, no graded record above D, under 1 hole and 0.5 reports per km²', set: { g: [0, 1], f: [3, 5], haMin: '100', hk: '1', rk: '0.5', sort: 'geo' } },
    strong: { label: 'Strong geology, nothing on record', tip: '100 ha+, geology A–B, no graded record on or within 1 km and no showing of any kind on the ground', set: { g: [0, 1], f: [5, 5], sh: '0', haMin: '100', sort: 'geo' } },
    due: { label: 'Claims due soon', tip: 'Next claim due within 90 days, soonest first', set: { days: '90', sort: 'due' } },
    best: { label: 'Best known ground', tip: "What's been found A, best place first", set: { f: [0, 0], sort: 'found' } },
  };
  var KEYS = {
    comb: function (r) { var c = comb(r); return c == null ? 1e9 : -c; },
    top: function (r) { return r.rank != null ? r.rank : 1e9 + (100 - (gp(r) || 0)); }, beats: function (r) { if (st.metal) return placeFor(r, st.metal); var g = gp(r); return g != null ? -g : 1e9; },
    found: function (r) { return r.rank != null ? r.rank : 1e9 + (100 - (gp(r) || 0)); },
    geo: function (r) { if (st.metal) return placeFor(r, st.metal); var g = gp(r); return g != null ? -g : 1e9; },
    name: function (r) { return (r.name || '').toLowerCase(); }, company: function (r) { return (r.company || '').toLowerCase(); }, town: function (r) { return (r.town || '').toLowerCase(); },
    ha: function (r) { return -r.ha; }, holes: function (r) { return -r.holes; }, files: function (r) { return -r.files; }, shows: function (r) { return -r.shows; },
    heat: function (r) { return r.heat != null ? -r.heat : 1e9; }, pieces: function (r) { return -r.pieces; },
    due: function (r) { var d = daysLeft(r); return d == null ? 1e9 : d; }, work: function (r) { return (r.holes + r.files) / km2(r); },
  };
  function sorted(list) {
    var k = KEYS[st.sort] || KEYS.found;
    return list.slice().sort(function (a, b) { var x = k(a), y = k(b); return (x < y ? -1 : x > y ? 1 : 0) * st.dir || (KEYS.found(a) - KEYS.found(b)); });
  }

  // ---------- drawing ----------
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
  function row(r, i, lab) {   // lab: the number shown (a part under its master shows "7.3")
    var link = r.made ? '<a href="/map/rank?unit=' + encodeURIComponent(r.key) + '">Report ›</a>' : r.err ? '<span class="rks-err" title="' + esc(r.err) + '">failed</span>' : '<span class="muted">not yet</span>';
    var open = r.kind === 'whole' ? '<button type="button" class="rks-parts" data-k="' + esc(r.key) + '">' + r.parts + ' parts ' + (st.open[r.key] ? '▾' : '▸') + '</button>' : link;
    var can = r.kind === 'whole' || r.made, isOpen = !!st.open[r.key];
    var name = r.kind === 'part' && lab ? '<span class="rks-pn">↳ ' + esc(r.part || r.name) + '</span>' : (r.kind === 'private' ? '<span class="rks-priv">' + esc(r.name) + '</span>' : esc(r.name)) + (r.kind === 'whole' ? ' <small class="rks-tag">' + r.rows + '×' + r.cols + '</small>' : '');
    var d = daysLeft(r);
    var h = '<tr class="rks-' + r.kind + (can ? ' rks-x' : '') + (isOpen ? ' rks-on' : '') + '" data-k="' + esc(r.key) + '">' +
      '<td class="rks-tg">' + (can ? (isOpen ? '▾' : '▸') : '') + '</td><td class="num muted">' + (lab || i + 1) + '</td>' +
      '<td class="rks-c rks-cn" title="' + esc(r.name) + '">' + mark(r) + name + '</td><td class="rks-c" title="' + esc(r.company || '') + '">' + esc(r.company || '') + '</td>' +
      '<td class="rks-c rks-ct">' + esc(r.town || '') + '</td><td class="num">' + n(Math.round(r.ha)) + '</td>' +
      '<td class="rks-l" title="' + esc(r.rec || (r.shows ? r.shows + ' showing' + (r.shows > 1 ? 's' : '') + ' on the ground of a kind the grading does not cover (e.g. uranium, iron, diamonds, molybdenum)' : '')) + '">' + chip(r.found) + (!r.found && r.shows ? '<span class="rks-oth">◆' + (r.shows > 1 ? r.shows : '') + '</span>' : '') + '</td><td class="num rks-pc" title="' + (r.basis === 'near' ? 'The record is just off the ground (within 1 km)' : esc(r.rec || '')) + '">' + (r.top != null ? r.top + '%' + (r.basis === 'near' ? '*' : '') : '') + '</td>' +
      '<td class="rks-l" title="' + esc(st.metal ? 'Geology for ' + metalName() : (r.fam || '')) + '">' + chip(gl(r), true) + '</td><td class="num rks-pc" title="Share of graded ' + esc(st.metal ? metalName().toLowerCase() : 'records of its best metal') + ' records its geology beats' + (!st.metal && r.fam ? ' (' + esc(r.fam) + ')' : '') + '">' + (gp(r) != null ? Math.round(gp(r)) + '%' : '') + '</td>' +
      '<td class="num" title="Half from what\'s been found (100 − top %), half from what the geology beats' + (r.top == null ? '; no graded record, so geology half only' : '') + '"><b class="rks-cb">' + (comb(r) == null ? '' : comb(r)) + '</b></td>' +
      '<td class="num">' + n(r.holes) + '</td><td class="num">' + n(r.files) + '</td><td class="num">' + n(r.shows) + '</td>' +
      '<td class="num" title="' + (r.nextDue ? 'Next due ' + esc(r.nextDue) + (r.due6 ? ' · ' + n(r.due6) + ' due within 6 months' : '') : '') + '">' +
        (d == null ? '' : d < 0 ? '<span class="rks-past">past</span>' : d === 0 ? '<b class="rks-soon">today</b>' : d <= 90 ? '<b class="rks-soon">' + n(d) + '</b>' : n(d)) + '</td>' +
      '<td class="num">' + (r.heat != null ? Math.max(0.1, 100 - r.heat).toFixed(1).replace(/\.0$/, '') + '%' : '') + '</td>' +
      '<td class="rks-go">' + open + '</td></tr>';
    // a huge ground opened: its letter grid, then every part as a row of its own with the same columns (2026-12-25, Graham: "all stacked so they have all the same items but just for that part")
    if (isOpen && r.kind === 'whole') {
      var parts = sorted((r.grid || []).map(function (g) { return byKey[g[5]]; }).filter(Boolean));
      h += '<tr class="rks-sub rks-gridrow"><td></td><td colspan="16">' + grid(r) + '</td></tr>' +
        parts.map(function (p, j) { return row(p, j, (i + 1) + '.' + (j + 1)).replace('<tr class="rks-part', '<tr class="rks-part rks-inpart'); }).join('');
    }
    else if (isOpen) h += '<tr class="rks-sub"><td></td><td colspan="16">' + ('<div class="rks-more" data-k="' + esc(r.key) + '">' + (cache[r.key] ? more(r, cache[r.key]) : '<span class="muted">Loading…</span>') + '</div>') + '</td></tr>';
    return h;
  }
  // the detail row: what the stored report says, in short
  var cache = {};
  function loadOne(r, then) {   // then(d) once the stored report is here (at once when cached)
    if (cache[r.key]) { if (then && !cache[r.key].failed) then(cache[r.key]); return; }
    api('/api/ranks/r/' + encodeURIComponent(r.key)).then(function (d) { cache[r.key] = d; fill(r); if (then) then(d); }, function () { cache[r.key] = { failed: true }; fill(r); });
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
        ((g.read || []).length ? '<p class="rks-fams">' + g.read.slice().sort(function (a, b) { return b.pct - a.pct; }).map(function (x) { return '<span' + (x.family === st.metal ? ' class="on"' : '') + '>' + esc(x.name) + ' <b>' + Math.round(x.pct) + '%</b></span>'; }).join('') + '</p>' : '') + (rocks ? '<p>Rock: ' + rocks + '</p>' : '') + (g.fault && g.fault.m != null ? '<p>Nearest mapped fault ' + n(g.fault.m) + ' m</p>' : '') + '</div>' +
      '<div><h4>Work on the record</h4><p>Holes on it: <b>' + n(don.count || 0) + '</b>' + (don.count ? ' (' + don.first + '–' + don.last + ', ' + n(Math.round(don.metres || 0)) + ' m)' : '') + dens2(don.count || 0, r) + '<br>' +
        'Within 1 km: ' + n(dnr.count || 0) + (dnr.count ? ' (' + dnr.first + '–' + dnr.last + ')' : '') + '<br>' +
        'Reports: <b>' + n(w.files || 0) + '</b>' + dens2(w.files || 0, r) + (w.readCount ? ', ' + n(w.readCount) + ' read' : '') + '</p>' +
        ((w.kinds || []).length ? '<p class="muted">' + w.kinds.slice(0, 3).map(function (k) { return esc(k.name) + ' ' + k.files; }).join(' · ') + '</p>' : '') + '</div>' +
      '<div><h4>Claims</h4><p>' + n((d.tenure || {}).count || 0) + ' pieces' + (r.nextDue ? '<br>Next due <b>' + esc(r.nextDue) + '</b>' + (daysLeft(r) >= 0 ? ' (' + n(daysLeft(r)) + ' days)' : ' (past)') : '') +
        (r.due6 ? '<br>' + n(r.due6) + ' due within 6 months' : '') + '</p>' + (r.heat != null ? '<p>Heat map: best square top ' + Math.max(0.1, 100 - r.heat).toFixed(1) + '%</p>' : '') + '</div>' +
      '<div><h4>In its favour</h4>' + li(d.plus) + '</div><div><h4>Against</h4>' + li(d.minus) + '</div></div>' +
      '<p class="rks-mlinks"><a class="btn" href="/map/rank?unit=' + encodeURIComponent(r.key) + '">Open the full report ›</a> <a href="/map?at=' + r.lat + ',' + r.lon + '&unit=' + encodeURIComponent(r.key) + '" target="_blank" rel="noopener">On the big map ›</a>' +
      (url3d(r, d) ? ' <a href="' + url3d(r, d) + '" target="_blank" rel="noopener" title="Opens this ground in 3D in a new tab. A first visit to new ground fetches the terrain (1-3 min).">On the 3D map ›</a>' : '') +
      (r.whole ? ' <a href="/map/ranks?whole=' + encodeURIComponent(r.whole) + '">All parts of this ground ›</a>' : '') + '</p>';
    return c;
  }
  // the ground in 3D, in a new tab (2026-12-25, Graham: "open on 3d map but new tab"): same box and outline as the report's "3D view" button (url3d / olParam
  // in ob-rank.js): ground + 0.5 km, at most 10 km a side round its middle (Terrain.ParseBox's limit); outline simplified to ~400 points.
  // Ground wider than the 10 km window (2026-12-25, Graham picked "centre on the best spot"): the window goes round the best graded record (on it or within 1 km),
  // else the hottest heat-map square, else the middle; kept on the ground (centre clamped to its box). Title says so ("best 10 km of 27").
  function url3d(r, d) {
    if (!d || !d.bbox) return '';
    var b = d.bbox, cx = (b[0] + b[2]) / 2, cy = (b[1] + b[3]) / 2, k = 111.2, cl = Math.cos(cy * Math.PI / 180);
    var wKm = (b[2] - b[0]) * k * cl, hKm = (b[3] - b[1]) * k, big = wKm + 1 > 9.9 || hKm + 1 > 9.9;
    var hw = Math.min(4.95, wKm / 2 + 0.5) / (k * cl), hh = Math.min(4.95, hKm / 2 + 0.5) / k, t = r.name + ' (Rank report)';
    if (big) {
      var s = best3d(d);
      if (s) { cx = Math.max(b[0] + hw - 0.5 / (k * cl), Math.min(b[2] - hw + 0.5 / (k * cl), s[1])); cy = Math.max(b[1] + hh - 0.5 / k, Math.min(b[3] - hh + 0.5 / k, s[0])); }
      var across = Math.round(Math.max(wKm, hKm)); if (across > 10) t = r.name + ' (best 10 km of ' + across + ')';
    }
    return '/map/3d?box=' + [cx - hw, cy - hh, cx + hw, cy + hh].map(function (v) { return v.toFixed(4); }).join(',') + '&t=' + encodeURIComponent(t) + olParam(d.outline, cy);
  }
  function best3d(d) {   // [lat, lon] or null
    var rec = d.rating && d.rating.record;
    if (rec && rec.lat != null) return [rec.lat, rec.lon];
    var sq = ((d.heat || {}).squares || []).slice().sort(function (a, b) { return b[2] - a[2]; })[0];
    return sq ? [sq[0], sq[1]] : null;
  }
  // the ground's border on this page's map (2026-12-25, Graham: "Draw the border on the ranked page map"): one at a time; fit = zoom to it (row opened)
  var focus = null, focusKey = '';
  function showGround(r, d, fit) {
    if (!map || !d || !d.outline || !d.outline.length) return;
    if (focus) map.removeLayer(focus);
    focus = L.featureGroup([L.polygon(d.outline, { color: '#fff', weight: 5, opacity: .8, fill: false, interactive: false }),
      L.polygon(d.outline, { color: '#d62728', weight: 2.5, fillOpacity: .1, interactive: false })]).addTo(map);
    focusKey = r.key;
    if (fit) map.fitBounds(focus.getBounds(), { padding: [30, 30], maxZoom: 13 });
  }
  function hideGround(key) { if (focus && focusKey === key) { map.removeLayer(focus); focus = null; focusKey = ''; } }
  function olParam(outline, lat) {
    if (!outline || !outline.length) return '';
    var kx = 111.32 * Math.cos(lat * Math.PI / 180), ky = 111.2;
    function dp(pts, tol) {
      if (pts.length < 3) return pts;
      var keep = new Array(pts.length); keep[0] = keep[pts.length - 1] = true;
      (function rec(i, j) {
        var ax = pts[i][1] * kx, ay = pts[i][0] * ky, bx = pts[j][1] * kx, by = pts[j][0] * ky, L = Math.hypot(bx - ax, by - ay), m = -1, at = -1;
        for (var q = i + 1; q < j; q++) {
          var px = pts[q][1] * kx, py = pts[q][0] * ky, dd = L === 0 ? Math.hypot(px - ax, py - ay) : Math.abs((bx - ax) * (ay - py) - (ax - px) * (by - ay)) / L;
          if (dd > m) { m = dd; at = q; }
        }
        if (m > tol) { keep[at] = true; rec(i, at); rec(at, j); }
      })(0, pts.length - 1);
      return pts.filter(function (p, i) { return keep[i]; });
    }
    var rings = [].concat.apply([], outline), res, tol = 0.005;   // km
    for (var t = 0; t < 12; t++, tol *= 2) {
      res = rings.map(function (x) { return dp(x, tol); }).filter(function (x) { return x.length >= 3; });
      if (res.reduce(function (s, x) { return s + x.length; }, 0) <= 400) break;
    }
    return '&ol=' + res.map(function (x) { return x.map(function (p) { return p[1].toFixed(5) + ',' + p[0].toFixed(5); }).join(';'); }).join('|');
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

  function lettersLine(list, f) {
    var c = {}; list.forEach(function (r) { var v = (f === 'geo' ? gl(r) : r[f]) || '-'; c[v] = (c[v] || 0) + 1; });
    return LET.map(function (g) { return '<span class="rks-lc"><i style="background:' + GRADE[g] + '"></i>' + g + ' ' + n(c[g] || 0) + '</span>'; }).join('') + '<span class="rks-lc"><i style="background:#c3c9d0"></i>none ' + n(c['-'] || 0) + '</span>';
  }
  var curList = [];
  function draw() {
    if (!rows.length) { out.innerHTML = '<p>No reports made yet.' + (adm ? ' Use the buttons above to make them.' : '') + '</p>'; return; }
    if (!document.getElementById('rks-fb')) { out.innerHTML = '<div id="rks-fb" class="rks-fb"></div><div id="rks-res"></div>'; bar(); }
    var res = document.getElementById('rks-res');
    var all = rows.filter(function (r) { return r.kind !== 'whole'; });
    var made = all.filter(function (r) { return r.made; }).length;
    var list = curList = sorted(rows.filter(function (r) { return pass(r); }));
    var h = '';
    if (st.whole && byKey[st.whole]) h += '<div class="rks-whole"><b>' + esc(byKey[st.whole].name) + '</b>: ' + n(byKey[st.whole].parts) + ' parts of ~20 km, ' + n(Math.round(byKey[st.whole].ha)) + ' ha in all. ' +
      '<a href="/map/ranks">All properties ›</a>' + grid(byKey[st.whole]) + '</div>';
    h += '<div class="rks-lsum"><span class="rks-lsl">Found</span>' + lettersLine(list, 'found') + '<span class="rks-lsl">Geology' + (st.metal ? ' for ' + esc(metalName().toLowerCase()) : '') + '</span>' + lettersLine(list, 'geo') + '</div>';
    h += '<div class="rks-tw"><table class="rks-t"><thead><tr><th></th><th>#</th>' + th('name', 'Property') + th('company', 'Holder') + th('town', 'Township') + th('ha', 'ha', 'num') +
      th('found', 'Found') + th('top', 'Top', 'num') + th('geo', st.metal ? 'Geo: ' + ({ gold: 'gold', base: 'Cu-Zn', nickel: 'Ni-PGE', lithium: 'Li', silver: 'Ag-Co' })[st.metal] : 'Geology') + th('beats', 'Beats', 'num') + th('comb', 'Combined', 'num') + th('holes', 'Holes', 'num') + th('files', 'Reports', 'num') + th('shows', 'Showings', 'num') + th('due', 'Days left', 'num') + th('heat', 'Heat', 'num') + '<th></th></tr></thead><tbody>' +
      list.slice(0, st.shown).map(function (r, i) { return row(r, i); }).join('') + '</tbody></table></div>';
    if (!list.length) h += '<p class="muted">Nothing matches. Widen a slider or press Clear.</p>';
    if (list.length > st.shown) h += '<p><button type="button" class="btn" id="rks-more">Show ' + n(Math.min(500, list.length - st.shown)) + ' more</button></p>';
    h += '<p class="muted rks-note">Click a row (▸) for its details; "Report ›" opens the full report. Found = the best graded record on or within 1 km; only five metal groups are graded (copper-zinc-lead, nickel-PGE, lithium, gold, silver-cobalt), so ◆ marks ground whose showings are of other kinds (uranium, iron, diamonds, molybdenum...). Top = where the found record sits among all graded records (* = just off the ground, within 1 km); Beats = share of graded records its geology beats (for its best metal, or the metal picked under "Geology for"). Combined (0–100) = half found (100 − top %) + half geology (beats %); ground with nothing found gets the geology half only. ' +
      'Letters are the same A–E as Rank my property (first draft, not reviewed by a geologist). Holes, reports and showings count what is on the ground; "per km²" filters use the same counts. ' +
      '"Days left" = days until the next claim is due, from the claim list as of its report. Heat = the best heat-map square, only where the first-draft heat map reaches (the Ontario part of the Abitibi belt). ' +
      'Only the public record counts: ground can be drilled without filing, and held or closed ground is not free to stake. ' + n(made) + ' of ' + n(all.length) + ' reports made' +
      (updated ? ', list updated ' + String(updated).slice(0, 16).replace('T', ' ') + ' UTC' : '') + '. Holders come from the province\'s claim list (people shown as "Private holder"). Nothing here is advice.</p>';
    res.innerHTML = h;
    var cnt = document.getElementById('rks-count'); if (cnt) cnt.innerHTML = '<b>' + n(list.length) + '</b> ' + (list.length === 1 ? 'property matches' : 'properties match');
    syncBar();
    wire(list);
    drawMap(list);
  }

  // ---------- the filter bar (drawn once; draw() only refreshes the results) ----------
  function rtxt(r) { return r[0] === 0 && r[1] === 5 ? 'any' : r[0] === r[1] ? STOP[r[0]] : STOP[r[0]] + ' – ' + STOP[r[1]]; }
  function dual(id, label, r) {
    return '<div class="rks-fg rks-dual" id="' + id + '"><div class="rks-fh"><span class="rks-fl">' + label + '</span><b class="rks-dv"></b></div>' +
      '<div class="rks-dr"><input type="range" min="0" max="5" step="1" value="' + r[0] + '" class="rks-d0" aria-label="' + label + ' from"><input type="range" min="0" max="5" step="1" value="' + r[1] + '" class="rks-d1" aria-label="' + label + ' to"></div>' +
      '<div class="rks-dt">' + STOP.map(function (g, i) { return '<button type="button" data-i="' + i + '" style="left:calc(8px + (100% - 16px) * ' + i + ' / 5)" title="Only ' + g + '">' + (i < 5 ? '<i style="background:' + GRADE[g] + '"></i>' : '') + g + '</button>'; }).join('') + '</div></div>';
  }
  function opts(list, cur) { return list.map(function (o) { return '<option value="' + o[0] + '"' + (cur === o[0] ? ' selected' : '') + '>' + o[1] + '</option>'; }).join(''); }
  function bar() {
    var fams = {}, towns = {}; rows.forEach(function (r) { if (r.fam) fams[r.fam] = 1; if (r.town) towns[r.town] = 1; });
    var fb = document.getElementById('rks-fb');
    fb.innerHTML =
      '<div class="rks-top"><div class="rks-pre">' + Object.keys(PRESETS).map(function (k) { return '<button type="button" class="rks-pb" data-p="' + k + '" title="' + esc(PRESETS[k].tip) + '">' + esc(PRESETS[k].label) + '</button>'; }).join('') + '</div>' +
        '<input id="rks-text" type="search" placeholder="Search name, holder, township or record" value="' + esc(st.text) + '"></div>' +
      '<div class="rks-fr">' +
        dual('rks-df', "What's been found", st.f) + dual('rks-dg', 'What the geology offers', st.g) +
        '<div class="rks-fg"><span class="rks-fl">Geology for</span><select id="rks-metal">' + opts(METALS) + '</select></div>' +
        '<div class="rks-fg"><span class="rks-fl">Size (ha)</span><span class="rks-two"><input id="rks-hamin" type="number" min="0" step="10" placeholder="min"><span>–</span><input id="rks-hamax" type="number" min="0" step="10" placeholder="max"></span></div>' +
        '<div class="rks-fg" id="rks-oursf" hidden><span class="rks-fl">Highlight set</span><select id="rks-ours">' + opts([['', 'Everyone'], ['1', '★ Our ground only'], ['2', '★ Ours + ◆ neighbours']]) + '</select></div>' +
        '<div class="rks-fg"><span class="rks-fl">Show</span><select id="rks-kind">' + opts([['top', 'All properties'], ['company', 'Companies'], ['private', 'Private holders'], ['whole', 'Huge ones'], ['part', 'Every ~20 km part']]) + '</select></div>' +
        '<div class="rks-fg"><span class="rks-fl">Next claim due</span><select id="rks-days">' + opts([['', 'Any time'], ['30', 'In 30 days'], ['90', 'In 90 days'], ['180', 'In 6 months'], ['365', 'In a year']]) + '</select></div>' +
        '<button type="button" class="rks-advb" id="rks-advb" aria-expanded="false">More <span id="rks-advn"></span> ▾</button>' +
      '</div>' +
      '<div class="rks-fr rks-adv" id="rks-adv" hidden>' +
        '<div class="rks-fg"><span class="rks-fl">Holes / km² under</span><input id="rks-hk" type="number" min="0" step="0.5" placeholder="any"></div>' +
        '<div class="rks-fg"><span class="rks-fl">Reports / km² under</span><input id="rks-rk" type="number" min="0" step="0.5" placeholder="any"></div>' +
        '<div class="rks-fg"><span class="rks-fl">Showings on the ground</span><select id="rks-sh">' + opts([['', 'Any'], ['0', 'None of any kind'], ['1', 'Some']]) + '</select></div>' +
        '<div class="rks-fg"><span class="rks-fl">Best metal is</span><select id="rks-fam"><option value="">Any</option>' + Object.keys(fams).sort().map(function (f) { return '<option>' + esc(f) + '</option>'; }).join('') + '</select></div>' +
        '<div class="rks-fg"><span class="rks-fl">Township</span><input id="rks-town" list="rks-towns" placeholder="any"><datalist id="rks-towns">' + Object.keys(towns).sort().map(function (t) { return '<option value="' + esc(t) + '">'; }).join('') + '</datalist></div>' +
        '<label class="rks-chk"><input id="rks-made" type="checkbox"> only ground with a report made</label>' +
      '</div>' +
      '<div class="rks-fe"><span id="rks-count"></span><span id="rks-chips"></span><span class="rks-sp"></span><button type="button" class="rks-lnk" id="rks-clear">Clear all</button><button type="button" class="btn" id="rks-csv">Download CSV</button></div>';
    wireBar();
  }
  // what is on, as chips with an ×; each × undoes just that filter
  function active() {
    var a = [];
    if (st.text) a.push(['text', '"' + st.text + '"']);
    if (st.f[0] || st.f[1] < 5) a.push(['f', 'Found ' + rtxt(st.f)]);
    if (st.g[0] || st.g[1] < 5) a.push(['g', 'Geology ' + rtxt(st.g)]);
    if (st.haMin || st.haMax) a.push(['ha', st.haMin && st.haMax ? n(+st.haMin) + '–' + n(+st.haMax) + ' ha' : st.haMin ? n(+st.haMin) + ' ha +' : 'up to ' + n(+st.haMax) + ' ha']);
    if (st.kind !== 'top' && !st.whole) a.push(['kind', { company: 'Companies', private: 'Private holders', whole: 'Huge ones', part: 'Every part' }[st.kind]]);
    if (st.days) a.push(['days', 'Due in ' + st.days + ' days']);
    if (st.hk !== '') a.push(['hk', '< ' + st.hk + ' holes/km²']);
    if (st.rk !== '') a.push(['rk', '< ' + st.rk + ' reports/km²']);
    if (st.metal) a.push(['metal', 'Geology for ' + metalName().toLowerCase()]);
    if (st.sh) a.push(['sh', st.sh === '0' ? 'No showings' : 'Has showings']);
    if (st.fam) a.push(['fam', 'Best metal: ' + st.fam]);
    if (st.town) a.push(['town', st.town]);
    if (st.ours && SET) a.push(['ours', st.ours === '1' ? '★ ' + SET.set + ' ground' : '★ ' + SET.set + ' + neighbours']);
    if (!st.made) a.push(['made', 'incl. not made']);
    return a;
  }
  // the bar follows the state (after a preset, Clear, a chip's ×, or an address)
  function syncBar() {
    var v = function (id, x) { var el = document.getElementById(id); if (el && document.activeElement !== el) { if (el.type === 'checkbox') el.checked = x; else el.value = x; } };
    v('rks-text', st.text); v('rks-hamin', st.haMin); v('rks-hamax', st.haMax); v('rks-kind', st.whole ? 'part' : st.kind); v('rks-days', st.days); v('rks-hk', st.hk); v('rks-rk', st.rk); v('rks-fam', st.fam); v('rks-town', st.town); v('rks-made', st.made); v('rks-metal', st.metal); v('rks-ours', st.ours); v('rks-sh', st.sh);
    [['rks-df', st.f], ['rks-dg', st.g]].forEach(function (x) {
      var el = document.getElementById(x[0]); if (!el) return;
      el.querySelector('.rks-d0').value = x[1][0]; el.querySelector('.rks-d1').value = x[1][1];
      el.querySelector('.rks-dv').textContent = rtxt(x[1]);
      var dr = el.querySelector('.rks-dr'); dr.style.setProperty('--a', x[1][0] / 5 * 100 + '%'); dr.style.setProperty('--b', x[1][1] / 5 * 100 + '%');
      el.querySelectorAll('.rks-dt button').forEach(function (b) { var i = +b.dataset.i; b.classList.toggle('on', i >= x[1][0] && i <= x[1][1]); });
    });
    var adv = (st.sh ? 1 : 0) + (st.hk !== '' ? 1 : 0) + (st.rk !== '' ? 1 : 0) + (st.fam ? 1 : 0) + (st.town ? 1 : 0) + (st.made ? 0 : 1);
    document.getElementById('rks-advn').textContent = adv ? '(' + adv + ')' : '';
    // the More panel stays as the person left it: its filters show as chips anyway
    document.querySelectorAll('.rks-pb').forEach(function (b) { b.classList.toggle('on', b.dataset.p === st.preset); });
    var a = active();
    document.getElementById('rks-chips').innerHTML = a.map(function (c) { return '<span class="rks-chipf">' + esc(c[1]) + '<button type="button" data-x="' + c[0] + '" aria-label="Remove ' + esc(c[1]) + '">×</button></span>'; }).join('');
    document.getElementById('rks-clear').hidden = !a.length;
  }
  var advTouched = false;
  function changed() { st.preset = ''; st.shown = 200; url(); draw(); }
  function wireBar() {
    var t = document.getElementById('rks-text');
    t.addEventListener('input', function () { clearTimeout(typing); typing = setTimeout(function () { st.text = t.value.trim(); changed(); }, 300); });
    [['rks-df', 'f'], ['rks-dg', 'g']].forEach(function (x) {
      var el = document.getElementById(x[0]), a = el.querySelector('.rks-d0'), b = el.querySelector('.rks-d1');
      function go(which) { var lo = +a.value, hi = +b.value; if (lo > hi) { if (which === 0) hi = lo; else lo = hi; } st[x[1]] = [lo, hi]; changed(); }
      a.addEventListener('input', function () { go(0); }); b.addEventListener('input', function () { go(1); });
      // a letter under the slider: click = only that stop; shift-click = stretch the range to it
      el.querySelectorAll('.rks-dt button').forEach(function (btn) { btn.addEventListener('click', function (e) {
        var i = +btn.dataset.i, r = st[x[1]];
        st[x[1]] = e.shiftKey ? [Math.min(r[0], i), Math.max(r[1], i)] : (r[0] === i && r[1] === i ? [0, 5] : [i, i]); changed();
      }); });
    });
    var nums = { 'rks-hamin': 'haMin', 'rks-hamax': 'haMax', 'rks-hk': 'hk', 'rks-rk': 'rk', 'rks-town': 'town' };
    Object.keys(nums).forEach(function (id) { document.getElementById(id).addEventListener('input', function () { var el = this; clearTimeout(typing); typing = setTimeout(function () { st[nums[id]] = el.value.trim(); changed(); }, 400); }); });
    document.getElementById('rks-kind').addEventListener('change', function () { st.kind = this.value; st.whole = ''; changed(); });
    document.getElementById('rks-days').addEventListener('change', function () { st.days = this.value; changed(); });
    document.getElementById('rks-fam').addEventListener('change', function () { st.fam = this.value; changed(); });
    document.getElementById('rks-ours').addEventListener('change', function () { st.ours = this.value; changed(); });
    document.getElementById('rks-metal').addEventListener('change', function () { st.metal = this.value; changed(); });
    document.getElementById('rks-sh').addEventListener('change', function () { st.sh = this.value; changed(); });
    document.getElementById('rks-made').addEventListener('change', function () { st.made = this.checked; changed(); });
    document.getElementById('rks-advb').addEventListener('click', function () { advTouched = true; var p = document.getElementById('rks-adv'); p.hidden = !p.hidden; this.setAttribute('aria-expanded', String(!p.hidden)); });
    document.getElementById('rks-chips').addEventListener('click', function (e) {
      var b = e.target.closest('[data-x]'); if (!b) return;
      var k = b.dataset.x;
      if (k === 'ha') { st.haMin = st.haMax = ''; } else if (k === 'made') st.made = true; else if (k === 'kind') st.kind = 'top'; else st[k] = Array.isArray(DEF[k]) ? DEF[k].slice() : DEF[k];
      changed();
    });
    document.querySelectorAll('.rks-pb').forEach(function (b) { b.addEventListener('click', function () {
      var k = b.dataset.p, on = st.preset === k;
      reset(); if (!on) { var s2 = PRESETS[k].set; Object.keys(s2).forEach(function (x) { st[x] = Array.isArray(s2[x]) ? s2[x].slice() : s2[x]; }); st.preset = k; st.dir = 1; }
      st.shown = 200; url(); draw();
    }); });
    document.getElementById('rks-clear').addEventListener('click', function () { reset(); st.shown = 200; url(); draw(); });
    document.getElementById('rks-csv').addEventListener('click', function () { csv(curList); });
  }
  function reset() { Object.keys(DEF).forEach(function (k) { st[k] = Array.isArray(DEF[k]) ? DEF[k].slice() : DEF[k]; }); }

  // ---------- the map (2026-12-24, Graham: "Build both"): every listed property as a dot in its letter's colour, sized by area ----------
  var map = null, dots = null, by = 'found', byChosen = false, lastZoom = '';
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
    if (!byChosen) { by = st.f[0] >= 3 ? 'geo' : 'found'; document.querySelectorAll('input[name=rks-by]').forEach(function (i) { i.checked = i.value === by; }); }
    // huge ground shows as its parts (they have their own places)
    var pts = [];
    list.forEach(function (r) {
      if (r.kind === 'whole') (r.grid || []).forEach(function (g) { var p = byKey[g[5]]; if (p && p.made && pass(p, true)) pts.push(p); });
      else if (r.made) pts.push(r);
    });
    dots.clearLayers();
    // "our ground only": zoom to it, once per change of the filter (not on every redraw)
    var zk = st.ours && SET ? SET.set + st.ours : '';
    if (zk && zk !== lastZoom && pts.length) map.fitBounds(L.latLngBounds(pts.map(function (p) { return [p.lat, p.lon]; })).pad(0.4), { maxZoom: 11 });
    else if (!zk && lastZoom) map.setView([49.5, -85], 5);
    lastZoom = zk;
    var shown = pts.slice().sort(function (a, b) { var ga = LET.indexOf(lt(a)), gb = LET.indexOf(lt(b)); return (ownOf(a) ? 1 : 0) - (ownOf(b) ? 1 : 0) || (gb < 0 ? 9 : gb) - (ga < 0 ? 9 : ga); });   // best letters drawn last, on top; the set's own ground above all
    shown.forEach(function (r) {
      var g = lt(r), c = GRADE[g] || '#9aa3ad';
      var mk = L.circleMarker([r.lat, r.lon], { radius: Math.max(3, Math.min(14, 2 + Math.sqrt(r.ha) / 18)), color: ownOf(r) ? (SET.colour || '#d9a441') : nearOf(r) ? (SET.nbr || '#3d8bd9') : '#1f2937', weight: ownOf(r) || nearOf(r) ? 3 : .6, fillColor: c, fillOpacity: g ? .85 : .45 });
      // the dot's card: border drawn on open, both map links (2026-12-25, Graham); the 3D link waits for the stored report (its box and outline)
      mk.bindTooltip((ownOf(r) ? '★ ' : nearOf(r) ? '◆ ' : '') + esc(r.name) + ' · found ' + (r.found || '–') + ' · geology ' + (gl(r) || '–'))
        .bindPopup(function () {
          loadOne(r, function (d) { showGround(r, d, false); if (mk.isPopupOpen() && !mk._ob3d) { mk._ob3d = 1; mk.setPopupContent(card()); } });
          return card();
        }).addTo(dots);
      function card() {
          var d = cache[r.key], u3 = d && !d.failed ? url3d(r, d) : '';
          return '<div class="rks-pop"><b>' + esc(r.name) + '</b><br>' + esc(r.company || '') + (r.town ? ' · ' + esc(r.town) : '') + ' · ' + n(Math.round(r.ha)) + ' ha<br>' +
            "What's been found " + chip(r.found) + (r.top != null ? ' top ' + r.top + '%' : '') + ' · Geology' + (st.metal ? ' (' + esc(metalName().toLowerCase()) + ')' : '') + ' ' + chip(gl(r), true) + (gp(r) != null ? ' beats ' + Math.round(gp(r)) + '%' : '') + '<br>' +
            n(r.holes) + ' holes · ' + n(r.files) + ' reports · ' + n(r.shows) + ' showings' + (daysLeft(r) != null ? ' · next claim due in <b>' + n(daysLeft(r)) + ' days</b> (' + esc(r.nextDue) + ')' : '') +
            '<br><a href="/map/rank?unit=' + encodeURIComponent(r.key) + '" target="_blank" rel="noopener">Open the report ›</a>' +
            ' · <a href="/map?at=' + r.lat + ',' + r.lon + '&unit=' + encodeURIComponent(r.key) + '" target="_blank" rel="noopener">Big map ›</a>' +
            (u3 ? ' · <a href="' + u3 + '" target="_blank" rel="noopener">3D map ›</a>' : d ? '' : ' · <span class="muted">3D…</span>') + '</div>';
      }
    });
    document.getElementById('rks-mapn').textContent = n(shown.length) + ' on the map' + (st.preset ? ' (' + PRESETS[st.preset].label.toLowerCase() + ')' : '');
  }
  var lastList = [];
  function lt(r) { return by === 'geo' ? gl(r) : r.found; }
  function url() {
    var p = new URLSearchParams(), L2 = function (r) { var c = function (i) { return i === 5 ? 'N' : LET[i]; }; return r[0] === r[1] ? c(r[0]) : c(r[0]) + '-' + c(r[1]); };
    if (st.preset) p.set('p', st.preset);
    if (st.text) p.set('q', st.text); if (st.kind !== 'top' && !st.whole) p.set('kind', st.kind);
    if (st.f[0] || st.f[1] < 5) p.set('found', L2(st.f));
    if (st.g[0] || st.g[1] < 5) p.set('geo', L2(st.g));
    if (st.haMin) p.set('hamin', st.haMin); if (st.haMax) p.set('hamax', st.haMax); if (st.days) p.set('days', st.days);
    if (st.hk !== '') p.set('holes', st.hk); if (st.rk !== '') p.set('reps', st.rk); if (st.fam) p.set('fam', st.fam); if (st.metal) p.set('metal', st.metal); if (st.ours) p.set('ours', st.ours); if (st.sh) p.set('sh', st.sh); if (st.town) p.set('town', st.town); if (!st.made) p.set('all', '1');
    if (st.whole) p.set('whole', st.whole); if (st.sort !== 'found') p.set('sort', st.sort); if (st.dir < 0) p.set('dir', 'desc');
    history.replaceState(null, '', '/map/ranks' + (p.toString() ? '?' + p : ''));
  }
  var typing = 0;
  function wire(list) {
    out.querySelectorAll('[data-sort]').forEach(function (b) { b.addEventListener('click', function () { var k = b.dataset.sort; if (st.sort === k) st.dir = -st.dir; else { st.sort = k; st.dir = 1; } st.shown = 200; url(); draw(); }); });
    out.querySelectorAll('.rks-parts').forEach(function (b) { b.addEventListener('click', function (e) { e.stopPropagation(); st.open[b.dataset.k] = !st.open[b.dataset.k]; draw(); }); });
    out.querySelectorAll('tr.rks-x').forEach(function (tr) { tr.addEventListener('click', function (e) {
      if (e.target.closest('a,button')) return;
      var k = tr.dataset.k; st.open[k] = !st.open[k];
      if (st.open[k] && byKey[k] && byKey[k].kind !== 'whole') loadOne(byKey[k], function (d) { if (st.open[k]) showGround(byKey[k], d, true); });
      else if (!st.open[k]) hideGround(k);
      var y = window.scrollY; draw(); window.scrollTo(0, y);
    }); });
    Object.keys(st.open).forEach(function (k) { if (st.open[k] && byKey[k] && byKey[k].kind !== 'whole') loadOne(byKey[k]); });
    var m = document.getElementById('rks-more'); if (m) m.addEventListener('click', function () { st.shown += 500; draw(); });
  }
  function csv(list) {
    var cols = ['name', 'kind', 'company', 'town', 'ha', 'lat', 'lon', 'found', 'top', 'basis', 'rec', 'geo', 'geoPct', 'fam', 'holes', 'near', 'files', 'readFiles', 'shows', 'heat', 'pieces', 'due6', 'nextDue', 'daysLeft', 'combined', 'part', 'made'];
    var lines = [cols.concat(['report']).join(',')].concat(list.map(function (r) {
      return cols.map(function (k) { var v = k === 'combined' ? (comb(r) == null ? '' : String(comb(r))) : k === 'daysLeft' ? (daysLeft(r) == null ? '' : String(daysLeft(r))) : r[k] == null ? '' : String(r[k]); return /[",\n]/.test(v) ? '"' + v.replace(/"/g, '""') + '"' : v; }).concat([location.origin + '/map/rank?unit=' + r.key]).join(',');
    }));
    var a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([lines.join('\n')], { type: 'text/csv' })); a.download = 'ore-brain-every-property.csv'; a.click();
  }

  // ---------- Admin: make the reports (one at a time in the background on our server) ----------
  function admin() {
    if (!adm) return;
    api('/api/ranks/status').then(function (s) {
      lastStatus = s; paint(s);
      if (s.running) { setTimeout(admin, 5000); if (Date.now() - lastLoad > 60000) { lastLoad = Date.now(); load(); } }
      else if (wasRunning) load();
      wasRunning = s.running;
    }).catch(function () { adm.textContent = 'Status did not load.'; });
  }
  // the whole picture from the saved list (every property), not only what the last run made
  function overall() {
    var all = rows.filter(function (r) { return r.kind !== 'whole'; }), made = 0, failed = 0;
    all.forEach(function (r) { if (r.made) made++; else if (r.err) failed++; });
    return { all: all.length, made: made, failed: failed, missing: all.length - made - failed };
  }
  function paint(s) {
      var o = overall(), last = s.note && /^Finished/.test(s.note) ? 'Last run made ' + n(s.done) + (s.failed ? ', ' + n(s.failed) + ' failed' : '') + ' (the rest were already made).' : (s.note ? esc(s.note) : '');
      var idle = !o.all ? 'No list yet.'
        : (o.missing || o.failed ? n(o.made) + ' of ' + n(o.all) + ' made · <b>' + n(o.missing) + ' missing</b>' + (o.failed ? ' · <b>' + n(o.failed) + ' failed</b>' : '')
          : '<b>All ' + n(o.all) + ' made.</b> Nothing missing.');
      var left = Math.max(0, s.toDo - s.done - s.failed), eta = s.avgSecs ? left * s.avgSecs * 1.5 / 3600 : null;
      adm.innerHTML = '<b>Making the reports</b> (Admins only) · ' + (s.running
        ? 'running: ' + n(s.done) + ' made, ' + n(s.failed) + ' failed, ' + n(left) + ' to go' + (s.avgSecs ? ' · about ' + s.avgSecs + ' s each' + (eta != null ? ', ~' + (eta < 1 ? Math.round(eta * 60) + ' min' : eta.toFixed(1) + ' h') + ' left' : '') : '') +
          '<br><small>Now: ' + esc(s.current || '') + '</small> <button type="button" class="btn" id="rks-stop">Stop</button>'
        : idle + ' ' + (last ? '<small class="muted">' + last + '</small> ' : '') + (o.missing || o.failed || !o.all ? '<button type="button" class="btn" data-go="20">Make the next 20 (test)</button> ' : '') + '<button type="button" class="btn' + (o.missing || o.failed || !o.all ? ' gold' : '') + '" data-go="0">' + (o.missing || o.failed || !o.all ? 'Make all that are missing' : 'Check for new or changed ground') + '</button>' +
          ' <small class="muted">One at a time with a rest after each, so the site stays usable. Ground already made and unchanged is skipped; new or changed claims are made. Free: our own tables only, no AI, no MLAS.</small>');
      var stop = document.getElementById('rks-stop');
      if (stop) stop.addEventListener('click', function () { api('/api/ranks/stop', { method: 'POST', headers: { 'X-OB': '1' } }).then(admin); });
      adm.querySelectorAll('[data-go]').forEach(function (b) { b.addEventListener('click', function () { api('/api/ranks/start' + (+b.dataset.go ? '?limit=' + b.dataset.go : ''), { method: 'POST', headers: { 'X-OB': '1' } }).then(admin); }); });
  }
  var lastLoad = Date.now(), wasRunning = false, lastStatus = null;
  load(); admin();
})();
