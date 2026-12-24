/* Admin › Grading table (weights, look-back figures) and Admin › Grading results (ranked showings, map, column sort); Services/Grading.cs.
   Both pages read /Admin/Grading?handler=List. On the table page, weights being tried go in the request so the look-back figures follow them; only Save keeps them. */
(function () {
  'use strict';
  var $ = function (id) { return document.getElementById(id); }, inputs = [].slice.call(document.querySelectorAll('#gr-form input[data-k]'));
  var rows = $('gr-rows'), take = 50, timer, turn = 0, map, dots, sort = 'rank', desc = false, COL = { A: '#14663a', B: '#2f6fa3', C: '#8a6100', D: '#5c6a77', E: '#4a4a4a' };
  var TEXT = { name: 1, metals: 1, status: 1, holder: 1, rank: 1 };
  if (!rows && !inputs.length) return;
  function sum() { $('gr-sum').textContent = Math.round(inputs.reduce(function (s, i) { return s + (Number(i.value) || 0); }, 0) * 10) / 10; }
  function el(tag, text, cls) { var e = document.createElement(tag); if (text != null) e.textContent = text; if (cls) e.className = cls; return e; }
  function num(n) { return n.toLocaleString('en-CA'); }
  function tried() { sum(); $('gr-try').textContent = 'Trying these weights. Not saved yet.'; soon(); }
  if (inputs.length) {
    inputs.forEach(function (i) { i.addEventListener('input', tried); });
    $('gr-std').addEventListener('click', function () { inputs.forEach(function (i) { i.value = i.dataset.std; }); tried(); });
    sum();
  }
  if (rows && window.L) {
    map = L.map('gr-map', { preferCanvas: true, scrollWheelZoom: false }).setView([48.5, -84], 5);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 17, attribution: '© OpenStreetMap contributors' }).addTo(map);
    dots = L.layerGroup().addTo(map);
  }
  function more(x) {
    var tr = el('tr', null, 'gr-more'), td = el('td'), t = el('table'), b = el('tbody'), n = el('p', x.lat + ', ' + x.lon + '. ' + (x.note ? x.note + '. ' : ''));
    td.colSpan = 8; tr.hidden = true;
    x.parts.forEach(function (p) { var r = el('tr'); var w = el('td', p.why);
      if (p.key === 'grade' && x.report) { var c = el('a', 'Report ' + x.report + (x.part > 1 ? ' part ' + x.part : '') + ', page ' + x.page); c.href = 'https://www.geologyontario.mines.gov.on.ca/persistent-linking?assessment-file=' + encodeURIComponent(x.report); c.target = '_blank'; c.rel = 'noopener'; c.dataset.report = x.report; c.dataset.page = x.page; if (x.part > 1) c.dataset.part = x.part; w.append('. ', c); }
      r.append(el('td', p.label || p.key), w, el('td', p.of == null ? 'not scored' : p.points + ' of ' + p.of, 'gr-r')); b.append(r); });
    if (/^https:\/\//.test(x.link || '')) { var a = el('a', "Province's record"); a.href = x.link; a.target = '_blank'; a.rel = 'noopener'; n.append(a); }
    t.append(b); td.append(t, n); tr.append(td); return tr;
  }
  function look(d) {
    var lk = d.look, why = { stage: 'Not tested: it is the answer', grade: 'Not tested: too few reports read', room: 'Not tested: practical line', gettable: 'Not tested: practical line' };
    (lk ? lk.lines : d.check).forEach(function (c) { var td = document.querySelector('[data-check="' + c.key + '"]'); if (td) td.textContent = c.beats == null ? (why[c.key] || '–') : c.beats + '%'; });
    if ($('gr-look')) $('gr-look').textContent = !lk ? 'Look-back test: grade all the spots again to run it.' :
      'Look-back test, as of ' + lk.year + ': ' + num(lk.found) + ' spots first drilled since then are now deposits or prospects, among ' + num(lk.spots) + ' not drilled before ' + lk.year +
      '. Using only what was on record then, Potential put ' + lk.top10 + '% of them in its top 10% and ' + lk.top25 + '% in its top 25% (by chance: 10% and 25%). One of them beats an ordinary showing ' + lk.beats + '% of the time. Best placed: ' +
      lk.best.map(function (x) { return x.name + ' (top ' + x.place + '%, first drilled ' + x.first + ')'; }).join('; ') + '.';
  }
  var NAMES = { rank: 'rank', potential: 'Potential', practical: 'Practical', name: 'spot name', metals: 'metals', status: 'listing', holder: 'holder' };
  function heads() {
    [].forEach.call(document.querySelectorAll('#gr-head th[data-sort]'), function (th) {
      var on = th.dataset.sort === sort && (th.dataset.grade == null || sort !== 'rank');
      if (on) th.setAttribute('aria-sort', desc ? 'descending' : 'ascending'); else th.removeAttribute('aria-sort');
    });
  }
  function draw(d) {
    $('gr-sumline').textContent = num(d.matches) + ' places' + (d.matches === d.total ? '' : ' of ' + num(d.total)) + '. Grades: ' +
      d.grades.map(function (g) { return g.letter + ' (' + g.from + '+) ' + num(g.n); }).join(', ') +
      '. Ranked by ' + ({ total: 'overall score', potential: 'Potential', practical: 'Practical' })[d.by] +
      (d.sort && d.sort !== 'rank' ? '; sorted by ' + NAMES[d.sort] + (d.desc ? ', high to low' : ', A to Z').replace(/A to Z/, /potential|practical/.test(d.sort) ? 'low to high' : 'A to Z').replace(/high to low/, /potential|practical/.test(d.sort) ? 'high to low' : 'Z to A') : d.desc ? '; lowest rank first' : '') + '.';
    rows.textContent = ''; if (dots) dots.clearLayers();
    d.spots.forEach(function (x) {
      var tr = el('tr'), g = el('td'), s = el('td'), b = el('button', x.name, 'gr-name'), m = more(x); b.type = 'button'; b.setAttribute('aria-expanded', 'false');
      g.className = 'gr-r'; g.append(el('span', x.grade, 'gr-l gr-' + x.grade), ' ' + x.score);
      s.append(b, el('br'), el('small', [x.township, x.district].filter(Boolean).join(', ') + (x.more ? ' · ' + x.more + ' more record' + (x.more > 1 ? 's' : '') + ' within 500 m' : ''), 'muted'));
      if (x.stop) s.append(el('br'), el('span', x.stop, 'tag red'));
      tr.append(el('td', x.rank), g, el('td', x.potential, 'gr-r'), el('td', x.practical, 'gr-r'), s, el('td', x.metals), el('td', x.status), el('td', x.holder));
      b.addEventListener('click', function () { m.hidden = !m.hidden; b.setAttribute('aria-expanded', String(!m.hidden)); if (map && !m.hidden) map.setView([x.lat, x.lon], 11, { animate: false }); });
      rows.append(tr, m);
      if (dots) L.circleMarker([x.lat, x.lon], { radius: 6, color: '#fff', weight: 1, fillColor: COL[x.grade], fillOpacity: .95 }).bindTooltip(el('span', x.rank + '. ' + x.name + ': ' + x.grade + ' ' + x.score))
        .on('click', function () { if (m.hidden) b.click(); tr.scrollIntoView({ block: 'center' }); }).addTo(dots);
    });
    $('gr-next').hidden = d.spots.length >= Math.min(d.matches, 500);
    heads();
  }
  function load() {
    var me = ++turn, p;
    if (inputs.some(function (i) { return !i.checkValidity(); })) { $('gr-try').textContent = 'Each weight must be a number from 0 to 100.'; return; }
    if (rows) p = new URLSearchParams({ handler: 'List', by: $('gr-by').value, family: $('gr-family').value, land: $('gr-land').value, q: $('gr-q').value, take: take, sort: sort, desc: desc });
    else p = new URLSearchParams({ handler: 'List', take: 1, w: inputs.map(function (i) { return i.dataset.k + ':' + i.value; }).join(',') });
    fetch('/Admin/Grading?' + p, { credentials: 'same-origin' }).then(function (r) { return r.status === 200 ? r.json() : r.status === 204 ? null : r.text().then(function (t) { throw new Error(r.status === 400 ? t : 'The list could not be loaded.'); }); })
      .then(function (d) { if (me !== turn || !d) return; look(d); if (rows) draw(d); })
      .catch(function (e) { if (me !== turn) return; if (rows) $('gr-sumline').textContent = e.message; else if ($('gr-look')) $('gr-look').textContent = e.message; });
  }
  function soon() { clearTimeout(timer); timer = setTimeout(load, 300); }
  if (rows) {
    ['gr-family', 'gr-land', 'gr-by'].forEach(function (id) { $(id).addEventListener('change', function () { take = 50; load(); }); });
    $('gr-q').addEventListener('input', function () { take = 50; soon(); });
    $('gr-next').addEventListener('click', function () { take = Math.min(500, take + 50); load(); });
    [].forEach.call(document.querySelectorAll('#gr-head th[data-sort] button'), function (btn) {
      btn.addEventListener('click', function () {
        var k = btn.parentNode.dataset.sort;
        if (k === sort) desc = !desc; else { sort = k; desc = !TEXT[k]; }   // numbers start high to low; names and rank start from the top
        take = 50; load();
      });
    });
  }
  load();
})();
