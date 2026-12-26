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
      // step 3 (2026-12-25): gold in sample tables read by AI off the filed reports (/api/surveys/gold, Admins only, unchecked); surface samples only
      if (!map.getPane('surveyGold')) { map.createPane('surveyGold'); map.getPane('surveyGold').style.zIndex = 445; }
      var goldLayer = L.layerGroup(), gseq = 0, gt = null;
      var GSTEP = [[1000, '#b30000', '1 g/t+'], [300, '#e34a33', '0.3–1 g/t'], [100, '#fc8d59', '100–300 ppb'], [30, '#fdcc8a', '30–100 ppb'], [0, '#fef0d9', 'under 30 ppb']];
      function gcol(p) { if (p[2] == null) return '#9e9e9e'; if (p[11]) return '#ffffff'; for (var i = 0; i < GSTEP.length; i++) if (p[2] >= GSTEP[i][0]) return GSTEP[i][1]; return '#fef0d9'; }
      function goldRefresh() {
        if (!map.hasLayer(goldLayer)) return;
        clearTimeout(gt); gt = setTimeout(function () {
          var b = map.getBounds(), my = ++gseq;
          fetch('/api/surveys/gold?bbox=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(4); }).join(','), { credentials: 'same-origin' })
            .then(function (r) { return r.ok ? r.json() : []; }).then(function (list) {
              if (my !== gseq) return; goldLayer.clearLayers();
              list.slice().reverse().forEach(function (p) {   // highest drawn last (on top)
                var big = p[2] != null && p[2] >= 300;
                var m = L.circleMarker([p[1], p[0]], { pane: 'surveyGold', renderer: o.canvas, radius: big ? 5 : 3.5, weight: 1, color: '#333', fillColor: gcol(p), fillOpacity: .95 });
                m.on('click', function (e) { L.DomEvent.stopPropagation(e); goldCard(p, e.latlng); });
                m.addTo(goldLayer);
              });
            });
        }, 300);
      }
      map.on('moveend', goldRefresh); goldLayer.on('add', goldRefresh);
      function goldCard(p, ll) {
        var unit = p[5] === -1 ? 'ppb <small>(the heading says another unit, but values like these can only be ppb: read as ppb)</small>' : p[4] ? esc(p[4]) + (p[5] ? ' <small>(the page prints no unit; the report\'s own text gives ' + esc(p[4]) + ' on ' + pdf(p[10], p[8], p[5]) + ')</small>' : '') : '<b>unit not printed</b>';
        var h = '<div class="ob-pop"><b>Gold ' + esc(p[3]) + (p[4] ? ' ' + esc(p[4]) : '') + '</b><br><small>Sample ' + esc(p[7] || '?') + ', ' + esc(p[6]) + ', report ' + esc(p[10]) + '</small>' +
          '<div><small>Unit:</small> ' + unit + '</div>' + (p[6] === 'mmi' ? '<div><small>MMI is a partial leach: its ppb are far lower than a fire assay\'s and are not comparable with the colours of other samples.</small></div>' : '') + '<div><small>Read from:</small> ' + pdf(p[10], p[8], p[9], (/-(\d+)\.pdf$/i.test(p[8]) ? 'part ' + /-(\d+)\.pdf$/i.exec(p[8])[1] + ' ' : '') + 'p.' + p[9]) + '</div>' +
          (p[12] ? '<div><small><b>AI-read, then compared with the page picture</b> (' + esc(p[12]) + ', Admins only): value, unit, sample and coordinates match the page. Not checked by a geologist.</small></div></div>'
                 : '<div><small><b>AI-read, not checked</b> (Admins only): the value and the coordinates are as the table prints them, placed with the datum the page gives (else the datum the report\'s other pages give, else NAD 83). Open the page and compare before trusting it.</small></div></div>');
        L.popup({ maxWidth: 320 }).setLatLng(ll).setContent(h).openOn(map);
      }
      pics.push({ id: 'surveys-gold', label: 'Gold in filed sample tables (Admins only, AI-read, unchecked)', layer: goldLayer, minZoom: 10, zoomNote: 'Zoom in to see them',
        key: '<small>Soil, rock, channel and sediment samples whose gold was read off the reports\' printed tables (drill core left out). Grey = unit not printed; white = below detection.</small><div>' +
          GSTEP.map(function (s) { return '<span style="display:inline-block;width:10px;height:10px;border-radius:50%;border:1px solid #333;background:' + s[1] + '"></span> ' + s[2]; }).join(' &nbsp;') + '</div>' });
      // step 4 (2026-12-25, Graham: "Start placing maps"): the reports' own vector maps, placed by their UTM tick labels (map_pictures.py); Admins only until checked
      if (!map.getPane('surveyMaps')) { map.createPane('surveyMaps'); map.getPane('surveyMaps').style.zIndex = 355; }
      var MK = [['ip', 'IP'], ['resistivity', 'Resistivity'], ['em', 'EM'], ['vlf', 'VLF'], ['magnetics', 'Magnetics'], ['gravity', 'Gravity'], ['radiometric', 'Radiometric'], ['soil', 'Soil / till / geochem'], ['samples', 'Sample and trench maps']];
      var mapLayer = L.layerGroup(), mshown = {}, mseq = 0, mt = null, mop = +(localStorage.getItem('ob-sv-mop') || .8);
      function mapKinds() { return [].map.call(document.querySelectorAll('#ob-sv-mk input:checked'), function (i) { return i.value; }).join(','); }
      function mapRefresh() {
        if (!map.hasLayer(mapLayer)) return;
        clearTimeout(mt); mt = setTimeout(function () {
          var b = map.getBounds(), my = ++mseq;
          fetch('/api/surveys/maps?bbox=' + [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()].map(function (v) { return v.toFixed(4); }).join(',') + '&kinds=' + mapKinds(), { credentials: 'same-origin' })
            .then(function (r) { return r.ok ? r.json() : []; }).then(function (list) {
              if (my !== mseq) return;
              var keep = {};
              list.slice().reverse().forEach(function (m) {   // best-fitting map last = on top
                keep[m.key] = 1; if (mshown[m.key]) return;
                var bb = m.bounds, ov = L.imageOverlay('/api/surveys/maps/' + encodeURIComponent(m.key) + '.webp', [[bb[1], bb[0]], [bb[3], bb[2]]], { pane: 'surveyMaps', opacity: mop, interactive: true });
                ov.on('click', function (e) { L.DomEvent.stopPropagation(e); mapCard(m, e.latlng); });
                ov.addTo(mapLayer); mshown[m.key] = ov;
              });
              Object.keys(mshown).forEach(function (k) { if (!keep[k]) { mapLayer.removeLayer(mshown[k]); delete mshown[k]; } });
            });
        }, 300);
      }
      map.on('moveend', mapRefresh); mapLayer.on('add', mapRefresh);
      document.addEventListener('change', function (e) {
        if (e.target.closest && e.target.closest('#ob-sv-mk')) { Object.keys(mshown).forEach(function (k) { mapLayer.removeLayer(mshown[k]); delete mshown[k]; }); mapRefresh(); }
        if (e.target.id === 'ob-sv-mop') { mop = +e.target.value; localStorage.setItem('ob-sv-mop', mop); Object.keys(mshown).forEach(function (k) { mshown[k].setOpacity(mop); }); }
      });
      function mapCard(m, ll) {
        var names = (m.kinds || []).map(function (k) { var x = MK.filter(function (y) { return y[0] === k; })[0]; return x ? x[1] : k; }).join(', ');
        var dat = m.datumFrom === 'page' ? 'the datum printed on the map (' + esc(m.datum) + ')' : m.datumFrom === 'file' ? esc(m.datum) + ', as an earlier page of the same file says' : m.datumFrom === 'report' ? esc(m.datum) + ', as the report\'s other pages say' : 'NAD 83 (the report names no datum)';
        var h = '<div class="ob-pop"><b>Map from report ' + esc(m.tech) + '</b><br><small>Words on the page: ' + esc(names) + '</small>' +
          '<div><small>Page:</small> ' + pdf(m.tech, m.file, m.page, (/-(\d+)\.pdf$/i.test(m.file) ? 'part ' + /-(\d+)\.pdf$/i.exec(m.file)[1] + ' ' : '') + 'p.' + m.page) + '</div>' +
          '<div><small>Placed by the UTM numbers printed on its frame, with ' + dat + '; about ' + (m.mpp >= 1 ? Math.round(m.mpp) : m.mpp) + ' m a pixel. White paper is see-through; the title block and legend can be cut off.</small></div>' +
          '<div class="ob-sv-chk"><small>' + (m.checked === true ? '<b>Checked: sits right</b> (' + esc(m.checkedBy || '') + ', ' + esc((m.checkedAt || '').slice(0, 10)) + ')'
            : m.checked === false ? '<b>Marked wrong</b> (' + esc(m.checkedBy || '') + ')' + (m.note ? ': ' + esc(m.note) : '')
            : '<b>Not checked yet</b> (Admins only): compare lakes, roads and claim lines under it.') + '</small><br>' +
          '<button type="button" data-ok="1">Sits right</button> <button type="button" data-ok="0">Wrong</button></div></div>';
        var pop = L.popup({ maxWidth: 340 }).setLatLng(ll).setContent(h); pop.openOn(map);
        setTimeout(function () {
          var el = (pop.getElement ? pop.getElement() : null) || document;
          [].forEach.call(el.querySelectorAll('.ob-sv-chk button'), function (b) {
            b.addEventListener('click', function () {
              var ok = b.getAttribute('data-ok') === '1', note = ok ? '' : (prompt('What is wrong with it? (optional)') || '');
              fetch('/api/surveys/maps/' + encodeURIComponent(m.key) + '/check?ok=' + ok + '&note=' + encodeURIComponent(note), { method: 'POST', credentials: 'same-origin' })
                .then(function (r) { return r.ok ? r.json() : null; }).then(function (k) {
                  if (!k) return;
                  m.checked = k.ok; m.checkedBy = k.by; m.checkedAt = k.at; m.note = k.note;
                  if (!ok && mshown[m.key]) { mapLayer.removeLayer(mshown[m.key]); delete mshown[m.key]; }
                  mapCard(m, ll);
                });
            });
          });
        }, 0);
      }
      pics.push({ id: 'surveys-maps', label: 'Report maps placed on the ground (Admins only, unchecked)', layer: mapLayer, minZoom: 11, zoomNote: 'Zoom in to see them',
        key: '<small>The filed reports\' own maps (IP, EM, VLF, magnetics, soil, sample maps...), placed by the UTM numbers on their frames. Up to 40 at a time, the ones that best fit the view on top. Tick kinds to show only those; none ticked = all.</small>' +
          '<div id="ob-sv-mk">' + MK.map(function (k) { return '<label class="ob-lay-sub" style="display:inline-block;margin-right:.6em"><input type="checkbox" value="' + k[0] + '"> ' + k[1] + '</label>'; }).join('') + '</div>' +
          '<label class="ob-lay-sub">See-through <input id="ob-sv-mop" type="range" min=".3" max="1" step=".05" value="' + mop + '"></label>' });
      pics.push({ id: 'surveys-pics', label: 'Survey pictures from filed reports (Admins only, unchecked)', layer: picLayer, minZoom: 9, zoomNote: 'Zoom in to see them',
        key: '<small>Magnetics and VLF-EM gridded from readings read off the filed reports (posted values on their plan maps, or printed tables with UTM). Click a picture for its pages.</small>' });
    }
    return pics.concat([{ id: 'surveys-ont', label: 'Surveys in filed reports', layer: layer, minZoom: 9, zoomNote: 'Zoom in to township scale to see them',
      key: '<small>Every geophysical and geochemical survey found in the province\'s filed reports (public record). Tick kinds to show only those; none ticked = all.</small>' +
        '<div id="ob-sv-kinds">' + kindsHtml() + '</div>' +
        '<label class="ob-lay-sub">Only reports with <select id="ob-sv-need"><option value="">anything</option><option value="readings"' + (need === 'readings' ? ' selected' : '') + '>reading tables</option>' +
        '<option value="tie"' + (need === 'tie' ? ' selected' : '') + '>a grid tie</option><option value="digital"' + (need === 'digital' ? ' selected' : '') + '>digital data</option></select></label>' +
        '<small>Click an area for its surveys and the pages to read.</small>' }]);
  };
})();
