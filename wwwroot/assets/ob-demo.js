// Public demo (Pages/Demo.cshtml, Services/Demo.cs): the grading lines by name (no weights) and the Kirkland Lake re-ranking with Off / Low / Normal / High.
// The report itself is drawn by ob-rank.js from #rk-out data-src. Levels are sent as 0-3; the server turns them into weights and never sends them back.
(function () {
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function n(x) { return x == null ? '' : Number(x).toLocaleString('en-CA'); }
  var LEVELS = ['Off', 'Low', 'Normal', 'High'];
  var STATUS = { 'Past Producing Mine With Reserves': 'Past mine (reserves)', 'Past Producing Mine Without Reserves': 'Past mine', 'Past Producing Mine': 'Past mine',
    'Developed Prospect With Reserves': 'Developed prospect (reserves)', 'Developed Prospect Without Reserves': 'Developed prospect' };
  var lines = document.getElementById('dm-lines'), pick = document.getElementById('dm-pick'), found = document.getElementById('dm-found');
  var level = {}, crit = [];

  fetch('/api/demo/criteria').then(function (r) { return r.json(); }).then(function (d) {
    crit = d.criteria;
    var h = '<div class="dm-grid">', group = '';
    crit.forEach(function (c) {
      level[c.key] = 2;
      if (c.group !== group) { group = c.group; h += '<h3 class="dm-group">' + esc(group.replace(/^\d+\.\s*/, '')) + '</h3>'; }
      h += '<div class="dm-line"><b>' + esc(c.label) + '</b><p>' + esc(c.why) + '</p><p class="rk-note">' + esc(c.levels) + '</p><p class="rk-note">Source: ' + esc(c.source) + '</p></div>';
    });
    lines.innerHTML = h + '</div><p class="rk-note">Grades: ' + d.grades.map(function (g) { return '<b>' + g.letter + '</b> from ' + g.from; }).join(' · ') + ' (out of 100).</p>';
    var p = '<table class="dm-pick-t"><tbody>';
    crit.forEach(function (c) {
      p += '<tr><td>' + esc(c.label) + '</td><td class="dm-seg" data-k="' + esc(c.key) + '">' + LEVELS.map(function (l, i) { return '<button type="button" data-v="' + i + '"' + (i === 2 ? ' class="on"' : '') + '>' + l + '</button>'; }).join('') + '</td></tr>';
    });
    pick.innerHTML = p + '</tbody></table><p><button class="btn" type="button" id="dm-reset">Back to normal</button></p>';
    pick.querySelectorAll('.dm-seg button').forEach(function (b) {
      b.addEventListener('click', function () {
        var seg = b.parentNode; seg.querySelectorAll('button').forEach(function (x) { x.classList.toggle('on', x === b); });
        level[seg.dataset.k] = +b.dataset.v; find();
      });
    });
    document.getElementById('dm-reset').addEventListener('click', function () {
      crit.forEach(function (c) { level[c.key] = 2; }); pick.querySelectorAll('.dm-seg button').forEach(function (x) { x.classList.toggle('on', x.dataset.v === '2'); }); find();
    });
    find();
  });

  var seq = 0;
  function find() {
    var my = ++seq, w = crit.map(function (c) { return c.key + ':' + level[c.key]; }).join(',');
    found.classList.add('dm-busy');
    fetch('/api/demo/find?w=' + encodeURIComponent(w)).then(function (r) { return r.json(); }).then(function (d) {
      if (my !== seq) return; found.classList.remove('dm-busy');
      if (d.error) { found.innerHTML = '<p class="rk-err">' + esc(d.error) + '</p>'; return; }
      var o = d.ours, h = '<p class="dm-ours">' + (o.place ? 'The best record ' + (o.onGround ? 'on' : 'next to') + ' Eby-Otto is <b>place ' + n(o.place) + ' of ' + n(d.of) + '</b> in the area' +
        (d.changed && o.standard && o.standard !== o.place ? ' (it was ' + n(o.standard) + ' with the normal weights)' : '') + '.' : 'No graded record on Eby-Otto itself.') + '</p>';
      h += '<table><thead><tr><th class="num">Place</th><th class="num">Was</th><th>Record</th><th>Township</th><th>Grade</th></tr></thead><tbody>';
      var last = 0;
      d.rows.forEach(function (r) {
        if (r.place > last + 1) h += '<tr class="dm-gap"><td colspan="5">…</td></tr>';
        last = r.place;
        var move = r.standardPlace ? r.standardPlace - r.place : 0;
        h += '<tr' + (r.ours ? ' class="dm-mine"' : '') + '><td class="num"><b>' + n(r.place) + '</b></td><td class="num">' + n(r.standardPlace) +
          (d.changed && move ? ' <span class="' + (move > 0 ? 'rk-up' : 'rk-down') + '">' + (move > 0 ? '▲' : '▼') + n(Math.abs(move)) + '</span>' : '') + '</td>' +
          '<td>' + (r.link ? '<a href="' + esc(r.link) + '" target="_blank" rel="noopener">' : '') + esc(r.name || 'Named after a person') + (r.link ? '</a>' : '') +
          (r.ours ? ' <span class="dm-tag">' + (r.ours === 'on' ? 'On Eby-Otto' : 'Next to Eby-Otto') + '</span>' : '') + '<div class="rk-note">' + esc(STATUS[r.status] || r.status) + ' · ' + esc(r.metals) + (r.more ? ' · +' + r.more + ' more within 500 m' : '') + '</div></td>' +
          '<td>' + esc(r.township || '') + '</td><td class="nw"><span class="rk-chip rk-g' + r.grade + '">' + r.grade + '</span> ' + r.score + '</td></tr>';
      });
      found.innerHTML = h + '</tbody></table><p class="rk-note">Records of the same metal within 500 m count as one place. "Was" = its place with the normal weights.</p>';
    }).catch(function () { if (my === seq) found.innerHTML = '<p class="rk-err">That did not load. Try again.</p>'; });
  }

  var rb = document.getElementById('dm-refresh');
  if (rb) rb.addEventListener('click', function () {
    var note = document.getElementById('dm-refresh-note'); rb.disabled = true; note.textContent = 'Asking MLAS and making the report (up to a minute)…';
    fetch('/api/demo/refresh', { method: 'POST', credentials: 'same-origin' }).then(function (r) { return r.json(); }).then(function (d) {
      rb.disabled = false; note.textContent = d.ok ? 'Done. Reloading…' : (d.error || 'It did not work.'); if (d.ok) location.reload();
    }).catch(function () { rb.disabled = false; note.textContent = 'It did not work.'; });
  });
})();
