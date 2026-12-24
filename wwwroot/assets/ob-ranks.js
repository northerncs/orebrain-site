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
    whole: q.get('whole') || '', sort: q.get('sort') || 'found', dir: q.get('dir') === 'desc' ? -1 : 1, shown: 200, open: {} };

  function load() {
    api('/api/ranks').then(function (d) {
      rows = d.rows || []; updated = d.updated; byKey = {}; rows.forEach(function (r) { byKey[r.key] = r; });
      draw();
    }).catch(function () { out.innerHTML = '<p class="rk-err">The list did not load. Try again.</p>'; });
  }

  // ---------- filtering and sorting ----------
  function pass(r) {
    if (st.whole) return r.whole === st.whole;
    if (st.kind === 'top' && r.kind === 'part') return false;
    if (st.kind === 'company' && r.kind !== 'company') return false;
    if (st.kind === 'private' && r.kind !== 'private') return false;
    if (st.kind === 'whole' && r.kind !== 'whole') return false;
    if (st.kind === 'part' && r.kind !== 'part') return false;
    if (st.made && !r.made && r.kind !== 'whole') return false;
    if (st.made && r.kind === 'whole' && !(r.grid || []).some(function (g) { return g[3] || g[4]; })) return false;
    if (st.found && (st.found === '-' ? r.found : r.found !== st.found)) return false;
    if (st.geo && (st.geo === '-' ? r.geo : r.geo !== st.geo)) return false;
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
  };
  function sorted(list) {
    var k = KEYS[st.sort] || KEYS.found;
    return list.slice().sort(function (a, b) { var x = k(a), y = k(b); return (x < y ? -1 : x > y ? 1 : 0) * st.dir || (KEYS.found(a) - KEYS.found(b)); });
  }

  // ---------- drawing ----------
  function counts(list, f) { var c = {}; list.forEach(function (r) { var v = r[f] || '-'; c[v] = (c[v] || 0) + 1; }); return c; }
  function strip(label, f, list) {
    var c = counts(list, f), tot = list.length || 1;
    return '<div class="rks-strip"><span class="rks-strip-l">' + label + '</span>' + LET.concat(['-']).map(function (g) {
      var k = c[g] || 0, on = st[f === 'found' ? 'found' : 'geo'] === g;
      return '<button type="button" class="rks-bar' + (on ? ' on' : '') + '" data-f="' + (f === 'found' ? 'found' : 'geo') + '" data-v="' + g + '" title="' + (g === '-' ? 'No letter' : 'Letter ' + g) + ': ' + n(k) + ' – click to show only these">' +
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
  function row(r, i) {
    var open = r.kind === 'whole' ? '<button type="button" class="rks-parts" data-k="' + esc(r.key) + '">' + r.parts + ' parts ' + (st.open[r.key] ? '▾' : '▸') + '</button>'
      : r.made ? '<a href="/map/rank?unit=' + encodeURIComponent(r.key) + '">Report ›</a>' : r.err ? '<span class="rks-err" title="' + esc(r.err) + '">failed</span>' : '<span class="muted">not yet</span>';
    var name = r.kind === 'private' ? '<span class="rks-priv">' + esc(r.name) + '</span>' : esc(r.name);
    var h = '<tr class="rks-' + r.kind + '"><td class="num muted">' + (i + 1) + '</td><td>' + name + (r.kind === 'whole' ? ' <small class="rks-tag">' + r.rows + '×' + r.cols + ' parts</small>' : '') + '</td>' +
      '<td>' + esc(r.company || '') + '</td><td>' + esc(r.town || '') + '</td><td class="num">' + n(Math.round(r.ha)) + '</td>' +
      '<td class="rks-l">' + chip(r.found) + (r.top != null ? ' <small>top ' + r.top + '%' + (r.basis === 'near' ? ', 1 km' : '') + '</small>' : '') + (r.rec ? '<div class="rks-rec">' + esc(r.rec) + '</div>' : '') + '</td>' +
      '<td class="rks-l">' + chip(r.geo, true) + (r.geoPct != null ? ' <small>beats ' + Math.round(r.geoPct) + '%</small>' : '') + (r.fam ? '<div class="rks-rec">' + esc(r.fam) + '</div>' : '') + '</td>' +
      '<td class="num">' + n(r.holes) + '</td><td class="num">' + n(r.files) + '</td><td class="num">' + n(r.shows) + '</td><td class="num">' + (r.heat != null ? 'top ' + Math.max(0.1, 100 - r.heat).toFixed(1).replace(/\.0$/, '') + '%' : '') + '</td>' +
      '<td>' + open + '</td></tr>';
    if (r.kind === 'whole' && st.open[r.key]) h += '<tr class="rks-sub"><td></td><td colspan="11">' + grid(r) + ' <a href="/map/ranks?whole=' + encodeURIComponent(r.key) + '">List the parts ›</a></td></tr>';
    return h;
  }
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
    if (st.whole && byKey[st.whole]) h += '<div class="rks-whole"><b>' + esc(byKey[st.whole].name) + '</b>: ' + n(byKey[st.whole].parts) + ' parts of ~20 km, ' + n(Math.round(byKey[st.whole].ha)) + ' ha in all. ' +
      '<a href="/map/ranks">All properties ›</a>' + grid(byKey[st.whole]) + '</div>';
    h += '<form class="rks-f" onsubmit="return false"><input id="rks-text" type="search" placeholder="Name, holder, township or record" value="' + esc(st.text) + '">' +
      '<select id="rks-kind">' + [['top', 'Properties (huge ones as one row)'], ['company', 'Company properties only'], ['private', 'Private blocks only'], ['whole', 'Huge ones only'], ['part', 'Every ~20 km part']]
        .map(function (o) { return '<option value="' + o[0] + '"' + (st.kind === o[0] ? ' selected' : '') + '>' + o[1] + '</option>'; }).join('') + '</select>' +
      '<label>at least <input id="rks-min" type="number" min="0" step="10" value="' + esc(st.minHa) + '" placeholder="0"> ha</label>' +
      '<label><input id="rks-made" type="checkbox"' + (st.made ? ' checked' : '') + '> only reports made</label>' +
      (st.found || st.geo || st.text || st.minHa || st.whole ? '<button type="button" class="btn" id="rks-clear">Clear filters</button>' : '') +
      '<button type="button" class="btn" id="rks-csv">Download CSV</button><span class="muted">' + n(list.length) + ' rows</span></form>';
    h += '<div class="rks-tw"><table class="rks-t"><thead><tr><th>#</th>' + th('name', 'Property') + th('company', 'Holder') + th('town', 'Township') + th('ha', 'ha', 'num') +
      th('found', "What's been found") + th('geo', 'Geology offers') + th('holes', 'Holes on it', 'num') + th('files', 'Reports', 'num') + th('shows', 'Showings', 'num') + th('heat', 'Heat map', 'num') + '<th></th></tr></thead><tbody>' +
      list.slice(0, st.shown).map(row).join('') + '</tbody></table></div>';
    if (list.length > st.shown) h += '<p><button type="button" class="btn" id="rks-more">Show ' + n(Math.min(500, list.length - st.shown)) + ' more</button></p>';
    h += '<p class="muted rks-note">Letters are the same A–E as Rank my property (first draft, not reviewed by a geologist). "Found" with "1 km" = the record is just off the ground. ' +
      'Holes, reports and showings count what is on the ground. Heat map = the best square, only where the first-draft heat map reaches (Kirkland Lake – Larder Lake belt). ' +
      'Holders come from the province\'s claim list (people shown as "Private holder"). Public records only; nothing here is advice.</p>';
    var fy = document.activeElement && document.activeElement.id;
    out.innerHTML = h;
    if (fy && document.getElementById(fy)) { var el = document.getElementById(fy); el.focus(); if (el.setSelectionRange && el.type === 'search') el.setSelectionRange(el.value.length, el.value.length); }
    wire(list);
  }
  function url() {
    var p = new URLSearchParams();
    if (st.text) p.set('text', st.text); if (st.kind !== 'top' && !st.whole) p.set('kind', st.kind); if (st.found) p.set('found', st.found); if (st.geo) p.set('geo', st.geo);
    if (st.minHa) p.set('min', st.minHa); if (st.whole) p.set('whole', st.whole); if (st.sort !== 'found') p.set('sort', st.sort); if (st.dir < 0) p.set('dir', 'desc');
    history.replaceState(null, '', '/map/ranks' + (p.toString() ? '?' + p : ''));
  }
  var typing = 0;
  function wire(list) {
    out.querySelectorAll('[data-sort]').forEach(function (b) { b.addEventListener('click', function () { var k = b.dataset.sort; if (st.sort === k) st.dir = -st.dir; else { st.sort = k; st.dir = 1; } st.shown = 200; url(); draw(); }); });
    out.querySelectorAll('.rks-bar').forEach(function (b) { b.addEventListener('click', function () { var f = b.dataset.f; st[f] = st[f] === b.dataset.v ? '' : b.dataset.v; st.shown = 200; url(); draw(); }); });
    out.querySelectorAll('.rks-parts').forEach(function (b) { b.addEventListener('click', function () { st.open[b.dataset.k] = !st.open[b.dataset.k]; draw(); }); });
    var t = document.getElementById('rks-text');
    t.addEventListener('input', function () { clearTimeout(typing); typing = setTimeout(function () { st.text = t.value.trim(); st.shown = 200; url(); draw(); }, 300); });
    document.getElementById('rks-kind').addEventListener('change', function () { st.kind = this.value; st.whole = ''; st.shown = 200; url(); draw(); });
    document.getElementById('rks-min').addEventListener('change', function () { st.minHa = this.value; st.shown = 200; url(); draw(); });
    document.getElementById('rks-made').addEventListener('change', function () { st.made = this.checked; st.shown = 200; draw(); });
    var c = document.getElementById('rks-clear'); if (c) c.addEventListener('click', function () { st.text = st.found = st.geo = st.minHa = st.whole = ''; st.kind = 'top'; st.shown = 200; url(); draw(); });
    var m = document.getElementById('rks-more'); if (m) m.addEventListener('click', function () { st.shown += 500; draw(); });
    document.getElementById('rks-csv').addEventListener('click', function () { csv(list); });
  }
  function csv(list) {
    var cols = ['name', 'kind', 'company', 'town', 'ha', 'lat', 'lon', 'found', 'top', 'basis', 'rec', 'geo', 'geoPct', 'fam', 'holes', 'near', 'files', 'readFiles', 'shows', 'heat', 'pieces', 'part', 'made'];
    var lines = [cols.concat(['report']).join(',')].concat(list.map(function (r) {
      return cols.map(function (k) { var v = r[k] == null ? '' : String(r[k]); return /[",\n]/.test(v) ? '"' + v.replace(/"/g, '""') + '"' : v; }).concat([location.origin + '/map/rank?unit=' + r.key]).join(',');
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
