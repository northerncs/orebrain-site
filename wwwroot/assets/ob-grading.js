/* Admin › Grading table: tries out weights and shows the ranked spots (Services/Grading.cs). Weights being tried go in the request; only Save keeps them. */
(function () {
  'use strict';
  var $ = function (id) { return document.getElementById(id); }, inputs = [].slice.call(document.querySelectorAll('#gr-form input[data-k]'));
  var rows = $('gr-rows'), take = 50, timer, turn = 0, label = {}, map, dots, COL = { A: '#14663a', B: '#2f6fa3', C: '#8a6100', D: '#5c6a77', E: '#4a4a4a' };
  inputs.forEach(function (i) { label[i.dataset.k] = i.closest('tr').querySelector('b').textContent; });
  function sum() { $('gr-sum').textContent = Math.round(inputs.reduce(function (s, i) { return s + (Number(i.value) || 0); }, 0) * 10) / 10; }
  function el(tag, text, cls) { var e = document.createElement(tag); if (text != null) e.textContent = text; if (cls) e.className = cls; return e; }
  function num(n) { return n.toLocaleString('en-CA'); }
  function tried() { sum(); $('gr-try').textContent = 'Trying these weights. Not saved yet.'; if (rows) soon(); }
  inputs.forEach(function (i) { i.addEventListener('input', tried); });
  $('gr-std').addEventListener('click', function () { inputs.forEach(function (i) { i.value = i.dataset.std; }); tried(); });
  sum();
  if (!rows) return;
  if (window.L) {
    map = L.map('gr-map', { preferCanvas: true, scrollWheelZoom: false }).setView([48.5, -84], 5);
    L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 17, attribution: '© OpenStreetMap contributors' }).addTo(map);
    dots = L.layerGroup().addTo(map);
  }
  function more(x) {
    var tr = el('tr', null, 'gr-more'), td = el('td'), t = el('table'), b = el('tbody'), n = el('p', x.lat + ', ' + x.lon + '. ' + (x.note ? x.note + '. ' : ''));
    td.colSpan = 8; tr.hidden = true;
    x.parts.forEach(function (p) { var r = el('tr'); var w = el('td', p.why);
      if (p.key === 'grade' && x.report) { var c = el('a', 'Report ' + x.report + (x.part > 1 ? ' part ' + x.part : '') + ', page ' + x.page); c.href = 'https://www.geologyontario.mines.gov.on.ca/persistent-linking?assessment-file=' + encodeURIComponent(x.report); c.target = '_blank'; c.rel = 'noopener'; c.dataset.report = x.report; c.dataset.page = x.page; if (x.part > 1) c.dataset.part = x.part; w.append('. ', c); }
      r.append(el('td', label[p.key] || p.key), w, el('td', p.of == null ? 'not scored' : p.points + ' of ' + p.of, 'gr-r')); b.append(r); });
    if (/^https:\/\//.test(x.link || '')) { var a = el('a', "Province's record"); a.href = x.link; a.target = '_blank'; a.rel = 'noopener'; n.append(a); }
    t.append(b); td.append(t, n); tr.append(td); return tr;
  }
  function draw(d) {
    var lk = d.look, why = { stage: 'Not tested: it is the answer', grade: 'Not tested: too few reports read', room: 'Not tested: practical line', gettable: 'Not tested: practical line' };
    (lk ? lk.lines : d.check).forEach(function (c) { var td = document.querySelector('[data-check="' + c.key + '"]'); if (td) td.textContent = c.beats == null ? (why[c.key] || '–') : c.beats + '%'; });
    $('gr-look').textContent = !lk ? 'Look-back test: grade all the spots again to run it.' :
      'Look-back test, as of ' + lk.year + ': ' + num(lk.found) + ' spots first drilled since then are now deposits or prospects, among ' + num(lk.spots) + ' not drilled before ' + lk.year +
      '. Using only what was on record then, Potential put ' + lk.top10 + '% of them in its top 10% and ' + lk.top25 + '% in its top 25% (by chance: 10% and 25%). One of them beats an ordinary showing ' + lk.beats + '% of the time. Best placed: ' +
      lk.best.map(function (x) { return x.name + ' (top ' + x.place + '%, first drilled ' + x.first + ')'; }).join('; ') + '.';
    $('gr-sumline').textContent = num(d.matches) + ' places' + (d.matches === d.total ? '' : ' of ' + num(d.total)) + '. Grades: ' +
      d.grades.map(function (g) { return g.letter + ' (' + g.from + '+) ' + num(g.n); }).join(', ') +
      '. Ranked by ' + ({ total: 'overall score', potential: 'Potential', practical: 'Practical' })[d.by] + '.';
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
  }
  function load() {
    var me = ++turn;
    if (inputs.some(function (i) { return !i.checkValidity(); })) { $('gr-sumline').textContent = 'Each weight must be a number from 0 to 100.'; return; }
    var p = new URLSearchParams({ handler: 'List', by: $('gr-by').value, family: $('gr-family').value, land: $('gr-land').value, q: $('gr-q').value, take: take, w: inputs.map(function (i) { return i.dataset.k + ':' + i.value; }).join(',') });
    fetch('?' + p, { credentials: 'same-origin' }).then(function (r) { return r.status === 200 ? r.json() : r.text().then(function (t) { throw new Error(r.status === 400 ? t : 'The list could not be loaded.'); }); })
      .then(function (d) { if (me === turn) draw(d); }).catch(function (e) { if (me === turn) $('gr-sumline').textContent = e.message; });
  }
  function soon() { clearTimeout(timer); timer = setTimeout(load, 300); }
  ['gr-family', 'gr-land', 'gr-by'].forEach(function (id) { $(id).addEventListener('change', function () { take = 50; load(); }); });
  $('gr-q').addEventListener('input', function () { take = 50; soon(); });
  $('gr-next').addEventListener('click', function () { take = Math.min(500, take + 50); load(); });
  load();
})();
