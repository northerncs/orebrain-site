// The card for one mine or showing (MDI), shared by /map and /map/3d. obShowing(id, lat, lon, set): set(html) is called each time a part arrives
// (the record and what is around it: /api/geo/mdi/{id} in Services/ShowingCard.cs; the heat-map rank; who holds the ground, asked live).
// A card replaced by another click stops updating (the caller's set is not called again once obShowing is called for another dot).
(function () {
  var turn = 0;
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function yrs(a, b) { return a && b && a !== b ? a + '–' + b : (b || a || ''); }
  function many(n, one) { return n + ' ' + one + (n === 1 ? '' : 's'); }
  function get(u) { return fetch(u, { credentials: 'same-origin' }).then(function (r) { if (r.status === 204) return null; if (!r.ok) throw r.status; return r.json(); }); }
  function report(a) {   // opens the report's PDF in the pop-up (kg-pdfview.js); Ctrl-click = the province's record page
    var href = 'https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + encodeURIComponent(a.techId) + '.html';
    return '<a href="' + href + '" data-report="' + esc(a.techId) + '" target="_blank" rel="noopener">' + esc(a.techId) + '</a>' + (a.year ? ' (' + a.year + ')' : '') +
      (a.work ? ' · ' + esc(a.work.replace(/\b[A-Z0-9]{2,} \(([^)]*)\)/g, '$1').split(',').slice(0, 2).join(', ')) : '') + (a.forWho ? ' · ' + esc(a.forWho) : '');
  }
  window.obShowing = function (id, lat, lon, set) {
    var my = ++turn, d = null, rank, ground;
    function draw() {
      if (my !== turn) return;
      if (!d) { set('Loading…'); return; }
      var h = d.holes, r = d.reports;
      set('<div class="ob-pop ob-show"><b>' + esc(d.name || d.id) + '</b>' + (d.otherNames.length ? '<br><small>Also called ' + esc(d.otherNames.join(', ')) + '</small>' : '') +
        '<br>' + esc([d.status, d.kind].filter(Boolean).join(' · ')) +
        (d.primary ? '<br>Metals: ' + esc(d.primary) + (d.secondary ? '<br><small>Also: ' + esc(d.secondary) + '</small>' : '') : '') +
        (d.township || d.district ? '<br><small>' + esc([d.township ? d.township + ' township' : '', d.district ? d.district + ' district' : ''].filter(Boolean).join(', ')) + '</small>' : '') +
        '<p style="margin:6px 0 2px"><b>Within 500 m</b> (public records)<br>' +
        (h.count ? many(h.count, 'drill hole') + (yrs(h.first, h.last) ? ', ' + yrs(h.first, h.last) : '') + (h.deepest ? ', deepest ' + h.deepest + ' m' : '') +
          (h.firms.length ? '<br><small>Mostly by ' + esc(h.firms.join(', ')) + '</small>' : '') : 'No recorded drill holes') +
        '<br>' + (r.count ? many(r.count, 'assessment report') + (yrs(r.first, r.last) ? ', ' + yrs(r.first, r.last) : '') : 'No assessment reports') + '</p>' +
        (r.recent.length ? '<small>Latest:<br>' + r.recent.map(report).join('<br>') + '</small>' : '') +
        (rank ? '<p style="margin:6px 0 2px"><b>Where to look</b> <span style="background:#b3261e;color:#fff;border-radius:3px;padding:0 4px;font-size:10px">FIRST DRAFT</span><br>' + rank + '</p>' : '') +
        '<p style="margin:6px 0 2px"><b>Ground</b><br>' + (ground || 'Checking the province\'s claim map…') + '</p>' +
        '<small>' + esc(d.id) + (/^https?:/.test(d.link || '') ? ' · <a href="' + esc(d.link) + '" target="_blank" rel="noopener">Mineral inventory record</a>' : '') + '</small>' +
        '<br><small style="color:#666">Mineral Deposit Inventory, drill holes and assessment files: Ontario Geological Survey. Claims: MLAS, read just now.</small></div>');
    }
    draw();
    get('/api/geo/mdi/' + encodeURIComponent(id)).then(function (x) { d = x; draw(); }).catch(function () { if (my === turn) set('<div class="ob-pop">This record didn\'t load. Click the dot again to try again.</div>'); });
    get('/api/geo/prospect/at?lat=' + lat.toFixed(5) + '&lon=' + lon.toFixed(5) + '&view=all').then(function (c) {
      if (!c) return; var top = Math.max(0.1, 100 - c.pct); rank = 'This spot is in the top ' + (top < 1 ? top.toFixed(1) : Math.round(top)) + '% of the Kirkland Lake–Larder Lake belt.'; draw();
    }).catch(function () { });
    get('/api/geo/holders/at?lat=' + lat.toFixed(6) + '&lon=' + lon.toFixed(6)).then(function (g) {
      var seen = {}, rows = [];
      (g.pieces || []).forEach(function (p) {
        var who = p.holders.map(function (x) { return x.name + (x.pct && x.pct < 100 ? ' ' + Math.round(x.pct) + '%' : ''); }).join(', ') || 'Holder not given';
        var k = who + '|' + p.kind; if (seen[k]) return; seen[k] = 1;
        rows.push(esc(who) + ' <small>(' + esc(p.kind) + (p.due ? ', due ' + esc(String(p.due).slice(0, 10)) : '') + ')</small>');
      });
      ground = rows.length ? rows.join('<br>') : 'No claim, lease or patent at this exact point. That doesn\'t make it open: it may be private land or closed to staking. Check the province\'s staking grid.';
      draw();
    }).catch(function () { ground = 'The province\'s claim map didn\'t answer.'; draw(); });
  };
})();
