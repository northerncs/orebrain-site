/* Header search (2026-12-25, Graham: "Can we change this to an ajax drop down search of every property in ontario?"): replaces the highlight-set dropdown
   for logins with Rank (_Layout). Empty box = the login's sets (a pick posts /set/switch, as the old dropdown); typing = matching sets, then up to 12 of
   every ranked property in Ontario (/api/ranks/find, AllReports.cs). A property opens where you are: /map → the big map with its outline, /map/3d → 3D
   (same box + outline as /map/ranks' "On the 3D map": url3d / best3d / olParam copied from ob-ranks.js, keep alike), anywhere else → its ranked report. */
(function () {
  var form = document.querySelector('form.ob-pf'); if (!form) return;
  var box = form.querySelector('.ob-pf-in'), list = form.querySelector('.ob-pf-list');
  var sets = []; try { sets = JSON.parse(box.getAttribute('data-sets') || '[]'); } catch (e) { }
  var items = [], at = -1, timer = 0, ctl = null, lastQ = null;
  var path = location.pathname.toLowerCase().replace(/\/+$/, '');
  var where = path === '/map/3d' ? '3d' : path === '/map' ? 'map' : 'report';
  var goWord = { '3d': 'opens in 3D', map: 'shows it on the map', report: 'opens its ranked report' }[where];

  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); }
  function ha(n) { return n >= 1000 ? Math.round(n).toLocaleString() + ' ha' : (Math.round(n * 10) / 10) + ' ha'; }
  function show(on) { list.hidden = !on; box.setAttribute('aria-expanded', on ? 'true' : 'false'); }
  function draw(props, note) {
    var q = box.value.trim().toLowerCase(), h = '';
    var ss = sets.filter(function (s) { return !q || s.name.toLowerCase().indexOf(q) >= 0; });
    items = ss.map(function (s) { return { set: s }; }).concat((props || []).map(function (p) { return { prop: p }; }));
    if (ss.length && sets.length > 1) h += '<li class="ob-pf-h" role="presentation">Your highlight sets</li>';
    var i = 0;
    if (sets.length > 1) ss.forEach(function (s) { h += '<li role="option" id="ob-pf-' + i + '" data-i="' + (i++) + '">' + esc(s.name) + (s.on ? ' <span class="ob-pf-on">on now</span>' : '') + '</li>'; });
    else items = items.filter(function (x) { return !x.set; });
    if (props && props.length) {
      h += '<li class="ob-pf-h" role="presentation">Properties in Ontario <span>· a pick ' + goWord + '</span></li>';
      props.forEach(function (p) {
        var g = (p.found ? '<b class="ob-pf-g g-' + esc(p.found) + '" title="What\'s been found">' + esc(p.found) + '</b>' : '<b class="ob-pf-g g-n" title="Nothing graded found">–</b>') +
                (p.geo ? '<b class="ob-pf-g g-' + esc(p.geo) + ' ob-pf-geo" title="What the geology offers">' + esc(p.geo) + '</b>' : '');
        h += '<li role="option" id="ob-pf-' + i + '" data-i="' + (i++) + '">' + g + '<span class="ob-pf-n">' + esc(p.name) + '</span>' +
             '<small>' + esc([p.kind === 'private' ? 'Private holder' : p.kind === 'whole' ? 'Large ground, in parts' : null, p.ha ? ha(p.ha) : null].filter(Boolean).join(' · ')) + '</small></li>';
      });
    }
    if (note) h += '<li class="ob-pf-note" role="presentation">' + esc(note) + '</li>';
    list.innerHTML = h; at = -1; show(!!h);
  }
  function ask() {
    var q = box.value.trim();
    if (q === lastQ) return; lastQ = q;
    if (ctl) ctl.abort(); ctl = null;
    if (q.length < 2) { draw(null, q.length ? 'Keep typing…' : (sets.length > 1 ? '' : 'Type a property, company or township')); return; }
    draw(null, 'Searching…');
    ctl = window.AbortController ? new AbortController() : null;
    fetch('/api/ranks/find?q=' + encodeURIComponent(q), { credentials: 'same-origin', signal: ctl && ctl.signal })
      .then(function (r) { if (!r.ok) throw new Error(r.status); return r.json(); })
      .then(function (rows) { draw(rows, rows.length ? null : 'No property matches “' + q + '”'); })
      .catch(function (e) { if (e.name !== 'AbortError') draw(null, 'Search failed, try again'); });
  }
  function mark(i) {
    var lis = list.querySelectorAll('li[data-i]');
    if (!lis.length) return;
    at = (i + lis.length) % lis.length;
    lis.forEach(function (li) { li.classList.toggle('on', +li.getAttribute('data-i') === at); li.setAttribute('aria-selected', +li.getAttribute('data-i') === at ? 'true' : 'false'); });
    box.setAttribute('aria-activedescendant', 'ob-pf-' + at);
    var on = list.querySelector('li.on'); if (on) on.scrollIntoView({ block: 'nearest' });
  }
  function pick(i) {
    var it = items[i]; if (!it) return;
    if (it.set) { if (it.set.on) { show(false); return; } form.querySelector('[name=slug]').value = it.set.slug; form.submit(); return; }
    var p = it.prop;
    if (where === 'map') { location.href = '/map?at=' + p.lat + ',' + p.lon + '&unit=' + encodeURIComponent(p.k3); return; }
    if (where === 'report') { location.href = '/map/rank?unit=' + encodeURIComponent(p.k3); return; }
    draw(null, 'Opening ' + p.name + ' in 3D…');
    fetch('/api/ranks/r/' + encodeURIComponent(p.k3), { credentials: 'same-origin' })
      .then(function (r) { return r.ok ? r.json() : null; })
      .then(function (d) { var u = url3d(p, d); location.href = u || '/map?at=' + p.lat + ',' + p.lon + '&unit=' + encodeURIComponent(p.k3); })
      .catch(function () { location.href = '/map?at=' + p.lat + ',' + p.lon + '&unit=' + encodeURIComponent(p.k3); });
  }

  box.addEventListener('focus', function () { lastQ = null; ask(); });
  box.addEventListener('input', function () { clearTimeout(timer); timer = setTimeout(ask, 250); });
  box.addEventListener('keydown', function (e) {
    if (e.key === 'ArrowDown') { e.preventDefault(); if (list.hidden) ask(); mark(at + 1); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); mark(at - 1); }
    else if (e.key === 'Enter') { e.preventDefault(); if (at < 0) mark(0); if (at >= 0) pick(at); }
    else if (e.key === 'Escape') { show(false); box.blur(); }
  });
  list.addEventListener('mousedown', function (e) { e.preventDefault(); });   // keep focus in the box
  list.addEventListener('click', function (e) { var li = e.target.closest('li[data-i]'); if (li) pick(+li.getAttribute('data-i')); });
  document.addEventListener('mousedown', function (e) { if (!form.contains(e.target)) show(false); });
  box.addEventListener('blur', function () { setTimeout(function () { if (document.activeElement !== box) show(false); }, 150); });

  // ---- copied from ob-ranks.js (url3d / best3d / olParam): keep alike ----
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
  function best3d(d) {
    var rec = d.rating && d.rating.record;
    if (rec && rec.lat != null) return [rec.lat, rec.lon];
    var sq = ((d.heat || {}).squares || []).slice().sort(function (a, b) { return b[2] - a[2]; })[0];
    return sq ? [sq[0], sq[1]] : null;
  }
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
    var rings = [].concat.apply([], outline), res, tol = 0.005;
    for (var t = 0; t < 12; t++, tol *= 2) {
      res = rings.map(function (x) { return dp(x, tol); }).filter(function (x) { return x.length >= 3; });
      if (res.reduce(function (s, x) { return s + x.length; }, 0) <= 400) break;
    }
    return '&ol=' + res.map(function (x) { return x.map(function (p) { return p[1].toFixed(5) + ',' + p[0].toFixed(5); }).join(';'); }).join('|');
  }
})();
