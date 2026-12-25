/* Ontario surveys layer (2026-12-24): surveys found in the filed assessment reports (Services/OntarioSurveys.cs, free text pass, no AI).
   window.obSurveysRows(map, { canvas, esc, cite }) -> rows for the /map Surveys menu. The layer = each report's work area that holds a survey of the ticked kinds;
   a click opens the card: each survey with instrument, contractor, spacing, line-km, grid tie and the pages that hold readings and maps, each opening the PDF at that page. */
(function () {
  'use strict';
  var REC = 'https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/';
  window.obSurveysRows = function (map, o) {
    o = o || {};
    var esc = o.esc || function (s) { return String(s == null ? '' : s).replace(/[&<>"]/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]; }); };
    var kinds = [], colour = {}, label = {}, on = {}, need = '';
    try { var saved = JSON.parse(localStorage.getItem('ob-sv') || 'null'); if (saved) { on = saved.on || {}; need = saved.need || ''; } } catch (e) { }
    if (!map.getPane('surveys')) { map.createPane('surveys'); map.getPane('surveys').style.zIndex = 372; }
    var layer = L.geoJSON(null, { pane: 'surveys', renderer: o.canvas, style: function (f) {
      var k = (f.properties.k || []).filter(function (x) { return !Object.keys(on).length || on[x]; })[0] || (f.properties.k || [])[0];
      var c = colour[k] || '#2c7fb8'; return { color: c, weight: 1.4, opacity: .85, fillColor: c, fillOpacity: .06 }; } });
    var seq = 0, t = null;
    function picked() { return Object.keys(on).filter(function (k) { return on[k]; }); }
    function save() { try { localStorage.setItem('ob-sv', JSON.stringify({ on: on, need: need })); } catch (e) { } }
    function refresh() {
      if (!map.hasLayer(layer)) return;
      clearTimeout(t); t = setTimeout(function () {
        var z = Math.round(map.getZoom()), my = ++seq;
        if (z < 9) { layer.clearLayers(); return; }
        var b = map.getBounds().pad(0.15);
        var q = '/api/surveys?bbox=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(3); }).join(',') + '&z=' + z +
          (picked().length ? '&kinds=' + picked().join(',') : '') + (need ? '&need=' + need : '');
        fetch(q, { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : null; }).then(function (d) {
          if (my !== seq || !d) return; layer.clearLayers(); layer.addData(d);
        });
      }, 250);
    }
    map.on('moveend', refresh); layer.on('add', refresh);
    fetch('/api/surveys/kinds', { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : []; }).then(function (ks) {
      kinds = ks.filter(function (k) { return k.n > 0; }); ks.forEach(function (k) { colour[k.key] = k.colour; label[k.key] = k.label; });
      var box = document.getElementById('ob-sv-kinds'); if (box) box.innerHTML = kindsHtml();
    });
    function kindsHtml() {
      if (!kinds.length) return '<small>No surveys loaded yet.</small>';
      return kinds.map(function (k) {
        return '<label class="ob-lay-sub"><input type="checkbox" class="ob-sv-k" value="' + esc(k.key) + '"' + (on[k.key] ? ' checked' : '') + '> ' +
          '<i class="sw" style="background:transparent;border:2px solid ' + k.colour + '"></i>' + esc(k.label) + ' <small>(' + k.n.toLocaleString() + ')</small></label>';
      }).join('');
    }
    document.addEventListener('change', function (e) {
      var el = e.target;
      if (el.classList && el.classList.contains('ob-sv-k')) { on[el.value] = el.checked; if (!el.checked) delete on[el.value]; save(); refresh(); }
      else if (el.id === 'ob-sv-need') { need = el.value; save(); refresh(); }
    });
    function pdf(id, file, page, text) {
      var part = /-(\d+)\.pdf$/i.exec(file || ''); part = part ? part[1] : '';
      return '<a href="' + REC + encodeURIComponent(id) + '.html" data-report="' + esc(id) + '" data-page="' + page + '"' + (part ? ' data-part="' + part + '"' : '') +
        ' target="_blank" rel="noopener">' + esc(text || ('p.' + page)) + '</a>';
    }
    function pages(id, list, max) {
      if (!list || !list.length) return '';
      var more = list.length > max ? ' … +' + (list.length - max) : '';
      return list.slice(0, max).map(function (x) { return pdf(id, x[0], x[1], (/-(\d+)\.pdf$/i.test(x[0]) ? 'part ' + /-(\d+)\.pdf$/i.exec(x[0])[1] + ' ' : '') + 'p.' + x[1]); }).join(', ') + more;
    }
    function line(name, v, cite, id) { return v == null || v === '' ? '' : '<div><small>' + name + ':</small> ' + esc(v) + (cite ? ' <small>(' + pdf(id, cite[0], cite[1]) + ')</small>' : '') + '</div>'; }
    function card(d) {
      var yrs = d.yearFrom && d.yearTo && d.yearFrom !== d.yearTo ? d.yearFrom + '–' + d.yearTo : (d.yearTo || d.yearFrom || '');
      var h = '<div class="ob-pop ob-sv-card"><b>Surveys in report ' + esc(d.techId) + (yrs ? ' (' + yrs + ')' : '') + '</b>' +
        (d.property ? '<br>' + esc(d.property) : '') + (d.performedFor ? '<br><small>For ' + esc(d.performedFor) + '</small>' : '') +
        (d.township ? '<br><small>' + esc(d.township) + ' township</small>' : '');
      d.surveys.forEach(function (s) {
        var id = d.techId;
        h += '<div style="margin-top:.6em;padding-top:.4em;border-top:1px solid rgba(128,128,128,.35)"><b>' +
          '<i class="sw" style="background:transparent;border:2px solid ' + (colour[s.kind] || '#999') + '"></i>' + esc(d.labels[s.kind] || s.kind) + '</b>' +
          ' <small>' + (s.source === 'text' ? 'found only in the report text (the province does not list it: may be an older survey the report talks about)' : s.source === 'listed' ? 'listed by the province' : 'listed + in the text') + '</small>' +
          line('Instrument', (s.instruments || []).join(', '), s.instrument_cite, id) +
          line('Contractor', (s.contractors || []).join(', '), null, id) +
          line('Line spacing', s.line_spacing_m != null ? s.line_spacing_m + ' m (printed “' + s.line_spacing_m_printed + '”)' : null, s.line_spacing_m_cite, id) +
          line('Station spacing', s.station_spacing_m != null ? s.station_spacing_m + ' m (printed “' + s.station_spacing_m_printed + '”)' : null, s.station_spacing_m_cite, id) +
          line('Line-km', s.line_km != null ? s.line_km + ' (printed “' + s.line_km_printed + '”)' : null, s.line_km_cite, id) +
          line('Line direction', s.line_azimuth, s.line_azimuth_cite, id) +
          (s.grid_tie ? '<div><small>Grid tie (words near a UTM point):</small> <small>“' + esc(s.grid_tie.slice(0, 180)) + '…” (' + pdf(id, s.grid_tie_cite[0], s.grid_tie_cite[1]) + ')</small></div>' : '') +
          (s.reading_pages ? '<div><small>Pages that look like reading tables (' + s.reading_pages_n + (s.readings_with_utm ? ', ' + s.readings_with_utm + ' with UTM' : '') + '):</small> ' + pages(id, s.reading_pages, 12) + '</div>' : '') +
          (s.map_pages ? '<div><small>Map pages (' + s.map_pages_n + '):</small> ' + pages(id, s.map_pages, 10) + '</div>' : '') +
          line('Digital data mentioned', s.digital_data, s.digital_data_cite, id) +
          (s.evidence && s.evidence.length ? '<div><small>Where it is named most:</small> ' + pages(id, s.evidence, 5) + '</div>' : '') + '</div>';
      });
      return h + '<div style="margin-top:.6em"><small>Found by a word search of the report text (no AI). Check every value on its page; old scans carry reading mistakes.</small></div>' +
        (o.cite ? o.cite('afri') : '') + '</div>';
    }
    layer.on('click', function (e) {
      L.DomEvent.stopPropagation(e);
      var pop = L.popup({ maxWidth: 360 }).setLatLng(e.latlng).setContent('Loading…'); pop._obLayer = e.layer; pop.openOn(map);
      fetch('/api/surveys/' + encodeURIComponent(e.layer.feature.properties.id), { credentials: 'same-origin' }).then(function (r) { return r.json(); })
        .then(function (d) { pop.setContent(card(d)); }).catch(function () { pop.setContent('Could not load the surveys.'); });
    });
    // step 2 (2026-12-25): magnetic pictures gridded from readings read off the reports' maps / tables; Admins only until checked
    var pics = [];
    if (window.obSurveysAdmin) {
      if (!map.getPane('surveyPics')) { map.createPane('surveyPics'); map.getPane('surveyPics').style.zIndex = 360; }
      var picLayer = L.layerGroup(), shown = {}, pseq = 0, pt = null;
      function picRefresh() {
        if (!map.hasLayer(picLayer)) return;
        clearTimeout(pt); pt = setTimeout(function () {
          var b = map.getBounds(), my = ++pseq;
          fetch('/api/surveys/pictures?bbox=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(3); }).join(','), { credentials: 'same-origin' })
            .then(function (r) { return r.ok ? r.json() : []; }).then(function (list) {
              if (my !== pseq) return;
              var keep = {};
              list.forEach(function (p) {
                keep[p.key] = 1; if (shown[p.key]) return;
                var bb = p.bounds, ov = L.imageOverlay('/api/surveys/pictures/' + encodeURIComponent(p.key) + '.png', [[bb[1], bb[0]], [bb[3], bb[2]]], { pane: 'surveyPics', opacity: .85, interactive: true });
                ov.on('click', function (e) { L.DomEvent.stopPropagation(e); picCard(p, e.latlng); });
                ov.addTo(picLayer); shown[p.key] = ov;
              });
              Object.keys(shown).forEach(function (k) { if (!keep[k]) { picLayer.removeLayer(shown[k]); delete shown[k]; } });
            });
        }, 300);
      }
      map.on('moveend', picRefresh); picLayer.on('add', picRefresh);
      function picCard(p, ll) {
        var lg = (p.legend || []).map(function (x) { return '<span style="display:inline-block;width:14px;height:10px;background:' + x.colour + '"></span> ' + Math.round(x.value); }).join(' ');
        var vlf = p.kind === 'vlf';
        var h = '<div class="ob-pop"><b>' + (vlf ? 'VLF-EM' : 'Magnetics') + ', report ' + esc(p.id) + '</b><br><small>' + p.readings.toLocaleString() + (vlf ? ' VLF readings' + (p.column ? ' (column "' + esc(p.column) + '")' : ' (in-phase or dip angle: the first signed column)') : ' total-field readings') + ', ' +
          (p.source === 'map' ? 'read off the values posted on the report\'s plan map and placed by its UTM ticks' : 'read from a printed reading table with UTM points') +
          (p.datums && p.datums.NAD27 ? (p.datums.NAD83 ? ' (the NAD 27 part shifted to NAD 83)' : ' (NAD 27 points shifted to NAD 83)') : '') + '.</small>' +
          '<div><small>From:</small> ' + pages(p.id, p.pages, 8) + '</div><div><small>' + esc(p.method || '') + '</small></div><div><small>' + (vlf ? 'Reading' : 'nT') + ':</small> ' + lg + '</div>' +
          '<div class="ob-sv-chk"><small>' + (p.checked === true ? '<b>Checked: matches the report</b> (' + esc(p.checkedBy || '') + ', ' + esc((p.checkedAt || '').slice(0, 10)) + ')'
            : p.checked === false ? '<b>Marked wrong</b> (' + esc(p.checkedBy || '') + ')' + (p.note ? ': ' + esc(p.note) : '')
            : '<b>Not checked yet</b> (Admins only): open the page above and compare before trusting it.') + ' Values as printed, not levelled to other surveys.</small><br>' +
          '<button type="button" data-ok="1">Matches the report</button> <button type="button" data-ok="0">Wrong</button></div></div>';
        var pop = L.popup({ maxWidth: 340 }).setLatLng(ll).setContent(h); pop.openOn(map);
        setTimeout(function () {
          var el = pop.getElement ? pop.getElement() : null; el = el || document;
          [].forEach.call(el.querySelectorAll('.ob-sv-chk button'), function (b) {
            b.addEventListener('click', function () {
              var ok = b.getAttribute('data-ok') === '1', note = ok ? '' : (prompt('What is wrong with it? (optional)') || '');
              fetch('/api/surveys/pictures/' + encodeURIComponent(p.key) + '/check?ok=' + ok + '&note=' + encodeURIComponent(note), { method: 'POST', credentials: 'same-origin' })
                .then(function (r) { return r.ok ? r.json() : null; }).then(function (m) {
                  if (!m) return;
                  p.checked = m.ok; p.checkedBy = m.by; p.checkedAt = m.at; p.note = m.note;
                  if (!ok && shown[p.key]) { picLayer.removeLayer(shown[p.key]); delete shown[p.key]; }
                  picCard(p, ll);
                });
            });
          });
        }, 0);
      }
      pics = [{ id: 'surveys-pics', label: 'Survey pictures from filed reports (Admins only, unchecked)', layer: picLayer, minZoom: 9, zoomNote: 'Zoom in to see them',
        key: '<small>Magnetics and VLF-EM gridded from readings read off the filed reports (posted values on their plan maps, or printed tables with UTM). Click a picture for its pages.</small>' }];
    }
    return pics.concat([{ id: 'surveys-ont', label: 'Surveys in filed reports', layer: layer, minZoom: 9, zoomNote: 'Zoom in to township scale to see them',
      key: '<small>Every geophysical and geochemical survey found in the province\'s filed reports (public record). Tick kinds to show only those; none ticked = all.</small>' +
        '<div id="ob-sv-kinds">' + kindsHtml() + '</div>' +
        '<label class="ob-lay-sub">Only reports with <select id="ob-sv-need"><option value="">anything</option><option value="readings"' + (need === 'readings' ? ' selected' : '') + '>reading tables</option>' +
        '<option value="tie"' + (need === 'tie' ? ' selected' : '') + '>a grid tie</option><option value="digital"' + (need === 'digital' ? ' selected' : '') + '>digital data</option></select></label>' +
        '<small>Click an area for its surveys and the pages to read.</small>' }]);
  };
})();
