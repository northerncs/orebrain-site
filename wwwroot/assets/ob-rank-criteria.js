// Rank my property › "How the grade is worked out" (Pages/Map/Rank.cshtml; Services/RankCriteria.cs). Shows the grading table's lines with their standard
// weights, levels and sources; sliders change the weights and "Find the best places" lists Ontario's best places with those weights. Nothing is saved on the
// server; the person's own weights stay in this browser (localStorage ob-rank-w). Same gate as the report (sign-in + RankProperty.Allowed).
(function () {
  var host = document.getElementById('rk-crit'); if (!host) return;
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function n(x) { return x == null ? '' : Number(x).toLocaleString('en-CA'); }
  var LAND = { open: 'Open to stake', held: 'Held', 'private': 'Private land', closed: 'Closed', unchecked: 'Not checked' };
  var STATUS = { 'Past Producing Mine With Reserves': 'Past mine (reserves)', 'Past Producing Mine Without Reserves': 'Past mine', 'Past Producing Mine': 'Past mine',
    'Developed Prospect With Reserves': 'Developed prospect (reserves)', 'Developed Prospect Without Reserves': 'Developed prospect' };
  var FAM = { base: 'Base metals', gold: 'Gold', silver: 'Silver', nickel: 'Nickel', lithium: 'Lithium' };
  var T = null, saved = {};
  try { saved = JSON.parse(localStorage.getItem('ob-rank-w') || '{}') || {}; } catch (e) { saved = {}; }

  host.addEventListener('toggle', function () { if (host.open && !T) load(); });
  function load() {
    host.querySelector('.rk-crit-body').innerHTML = '<p class="rk-wait">Loading the grading table…</p>';
    fetch('/api/rank/criteria', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; }).then(function (d) {
      if (!d) { host.querySelector('.rk-crit-body').innerHTML = '<p class="rk-err">The grading table did not load.</p>'; return; }
      T = d; draw();
    });
  }
  function weight(c) { return saved[c.key] != null ? saved[c.key] : c.weight; }
  function draw() {
    var h = '<p class="rk-note">Every graded mineral record in Ontario is scored on these lines. Each line gives the record 0 to 100% (the levels below); the score is the weighted average of the lines that could be measured for it, out of 100. ' +
      'Grades: ' + T.grades.map(function (g) { return '<b>' + g.letter + '</b> from ' + g.from; }).join(' · ') + '. First draft: not reviewed by a geologist.</p>';
    h += '<table class="rk-crit-t"><thead><tr><th>Line</th><th>How it is measured</th><th class="num">Standard</th><th>Your weight</th></tr></thead><tbody>';
    var group = '';
    T.criteria.forEach(function (c) {
      if (c.group !== group) { group = c.group; h += '<tr class="rk-crit-g"><td colspan="4">' + esc(group) + '</td></tr>'; }
      h += '<tr><td><b>' + esc(c.label) + '</b>' + (c.score === 'practical' ? ' <span class="tag">practical</span>' : '') + '<div class="rk-note">' + esc(c.why) + '</div></td>' +
        '<td><div>' + esc(c.levels) + '</div><div class="rk-note">Source: ' + esc(c.source) + '</div></td>' +
        '<td class="num">' + c.weight + '</td>' +
        '<td class="nw"><input type="range" min="0" max="' + T.maxWeight + '" step="1" value="' + weight(c) + '" data-k="' + esc(c.key) + '"> <output>' + weight(c) + '</output></td></tr>';
    });
    h += '</tbody></table>';
    if (T.missing && T.missing.length) h += '<p class="rk-note"><b>Not in the score yet:</b> ' + T.missing.map(function (m) { return esc(m.label); }).join('; ') + '.</p>';
    h += '<div class="rk-crit-go"><label>Metal <select id="rk-fam"><option value="">Any</option>' + T.families.map(function (f) { return '<option value="' + esc(f) + '">' + esc(FAM[f] || f.charAt(0).toUpperCase() + f.slice(1)) + '</option>'; }).join('') + '</select></label>' +
      '<label>Ground <select id="rk-land"><option value="">Any</option><option value="notclosed">Not closed to staking</option><option value="open">Open to stake only</option></select></label>' +
      '<button class="btn gold" type="button" id="rk-find">Find the best places</button><button class="btn" type="button" id="rk-reset">Back to standard weights</button></div><div id="rk-found"></div>';
    host.querySelector('.rk-crit-body').innerHTML = h;
    host.querySelectorAll('input[type=range]').forEach(function (s) {
      s.addEventListener('input', function () { s.nextElementSibling.textContent = s.value; saved[s.dataset.k] = +s.value; keep(); });
    });
    document.getElementById('rk-find').addEventListener('click', find);
    document.getElementById('rk-reset').addEventListener('click', function () { saved = {}; keep(); draw(); });
  }
  function keep() { try { localStorage.setItem('ob-rank-w', JSON.stringify(saved)); } catch (e) { } }

  function find() {
    var w = T.criteria.map(function (c) { return c.key + ':' + weight(c); }).join(','), out = document.getElementById('rk-found');
    out.innerHTML = '<p class="rk-wait">Scoring every record with your weights…</p>';
    fetch('/api/rank/find?w=' + encodeURIComponent(w) + '&family=' + encodeURIComponent(document.getElementById('rk-fam').value) + '&land=' + document.getElementById('rk-land').value + '&n=50', { credentials: 'same-origin' })
      .then(function (r) { return r.json().catch(function () { return { error: 'Something went wrong (' + r.status + ').' }; }); })
      .then(function (d) {
        if (d.error) { out.innerHTML = '<p class="rk-err">' + esc(d.error) + '</p>'; return; }
        var h = '<p class="rk-note">' + (d.changed ? 'With <b>your weights</b>' : 'With the <b>standard weights</b>') + ': the best ' + d.rows.length + ' of ' + n(d.of) + ' places (records of the same metal within 500 m count as one place). ' +
          '"Was" = its place with the standard weights.</p>';
        h += '<table><thead><tr><th class="num">Place</th><th class="num">Was</th><th>Record</th><th>Where</th><th>Grade</th><th>Ground</th><th></th></tr></thead><tbody>';
        d.rows.forEach(function (r) {
          var move = r.standardPlace ? r.standardPlace - r.place : 0;
          h += '<tr><td class="num"><b>' + n(r.place) + '</b></td><td class="num">' + n(r.standardPlace) + (d.changed && move ? ' <span class="' + (move > 0 ? 'rk-up' : 'rk-down') + '">' + (move > 0 ? '▲' : '▼') + n(Math.abs(move)) + '</span>' : '') + '</td>' +
            '<td>' + (r.link ? '<a href="' + esc(r.link) + '" target="_blank" rel="noopener">' : '') + esc(r.name || 'Named after a person') + (r.link ? '</a>' : '') +
            '<div class="rk-note">' + esc(STATUS[r.status] || r.status) + ' · ' + esc(r.metals) + (r.more ? ' · +' + r.more + ' more within 500 m' : '') + '</div></td>' +
            '<td>' + esc(r.township || '') + '<div class="rk-note">' + esc(r.district || '') + '</div></td>' +
            '<td class="nw"><span class="rk-chip rk-g' + r.grade + '">' + r.grade + '</span> ' + r.score + '<div class="rk-note">potential ' + r.potential + ', practical ' + r.practical + '</div></td>' +
            '<td>' + esc(LAND[r.land] || r.land || '') + '</td>' +
            '<td class="nw"><a href="/map/rank?lat=' + r.lat + '&lon=' + r.lon + '&r=1">Rank 1 km round it</a><br><a href="/map?at=' + r.lat + ',' + r.lon + '">Map</a></td></tr>';
        });
        out.innerHTML = h + '</tbody></table>';
      })
      .catch(function () { out.innerHTML = '<p class="rk-err">That didn\'t load. Try again.</p>'; });
  }
})();
