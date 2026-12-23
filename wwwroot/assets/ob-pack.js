// One property's pack in the 3D view (property packs stage 2, 2026-12-23; plan: Knowledge Base\2026-12-23-property-packs-plan.md).
// /map/3d?prop=<slug> (Admin › Properties › 3D). Reads /api/pack/{slug} (Services/PropertyPacks.cs + PackGold.cs) and adds to ob-3d.js's scene
// through window.ob3: the property's own outline (red, on the ground), gold down the holes (a tube per sample, coloured by grade, placed by depth
// along the hole's straight path, as the holes themselves), and in the Property panel: the summary and badge, the property toggles (Gold,
// Drilling, Targets, Land; Surveys to come), the best gold with its report page, and the reports on the ground. The universal toggles
// (ground picture, roads, faults, mines, height) stay in the Layers panel as for any area.
(function () {
  'use strict';
  var root = document.getElementById('ob3-root'), host = document.getElementById('ob3-pack');
  if (!root || !host || !root.dataset.prop) return;
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function n(x) { return (x || 0).toLocaleString(); }
  // grade bands, g/t: the colour of a sample's tube (kept off the drill holes' pink)
  var BANDS = [[10, '#7b2cff', '10 g/t and up'], [3, '#ff3b30', '3 – 10 g/t'], [1, '#ff9f1a', '1 – 3 g/t'], [.5, '#ffe14d', '0.5 – 1 g/t'], [.1, '#9fc3d6', '0.1 – 0.5 g/t']];
  function band(g) { for (var i = 0; i < BANDS.length; i++) if (g >= BANDS[i][0]) return BANDS[i]; return null; }
  var BADGE = { full: ['Full', '#1f7a3a', '#fff', 'Recorded holes and assay results read from their reports.'],
    partial: ['Partial', '#f2b631', '#16232f', 'Recorded holes, but no assay results read yet.'], map: ['Map only', '#dfe3e8', '#333', 'No recorded drill holes on this ground.'] };

  var pack, ob3;
  fetch('/api/pack/' + encodeURIComponent(root.dataset.prop), { credentials: 'same-origin' }).then(function (r) { if (!r.ok) throw new Error(r.status); return r.json(); })
    .then(function (d) { pack = d; panel(); ready(); })
    .catch(function () { host.innerHTML = '<p class="fine">This property\'s pack didn\'t load. Reload the page to try again.</p>'; });
  (function wait() { if (window.ob3 && window.ob3.world) { ob3 = window.ob3; ready(); } else setTimeout(wait, 300); })();
  // the Property panel shows the pack: open it once on arrival
  setTimeout(function () {
    var sec = document.querySelector('.ob3-side [data-sec="prop"]'), side = document.querySelector('.ob3-side'), b = document.querySelector('.ob-rail [data-v="prop"]');
    if (b && sec && (sec.hidden || side.classList.contains('shut'))) b.click();
  }, 0);

  var goldG, lineG, min = .5;
  function ready() { if (!pack || !ob3 || goldG) return; outline(); gold(); }

  // ---- the property's own outline: a red line laid on the ground (a point every ~20 m, 3 m up so it isn't swallowed)
  function outline() {
    var g = pack.outline; if (!g) return;
    var polys = g.type === 'Polygon' ? [g.coordinates] : g.type === 'MultiPolygon' ? g.coordinates : [], pts = [], step = 20;
    polys.forEach(function (poly) {
      poly.forEach(function (ring) {
        for (var i = 1; i < ring.length; i++) {
          var a = ob3.xz(ring[i - 1]), b = ob3.xz(ring[i]), L = Math.hypot(b[0] - a[0], b[1] - a[1]), k = Math.max(1, Math.ceil(L / step)), prev = null;
          for (var j = 0; j <= k; j++) {
            var x = a[0] + (b[0] - a[0]) * j / k, z = a[1] + (b[1] - a[1]) * j / k, y = ob3.at(x, z);
            var p = y == null ? null : [x, y + 3, z];
            if (p && prev) pts.push(prev[0], prev[1], prev[2], p[0], p[1], p[2]);
            prev = p;
          }
        }
      });
    });
    var geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pts, 3));
    lineG = new THREE.Group();
    var main = new THREE.LineSegments(geo, new THREE.LineBasicMaterial({ color: 0xe3262e, depthTest: false, transparent: true }));
    main.renderOrder = 9; lineG.add(main); ob3.world.add(lineG); ob3.draw();
  }

  // ---- gold down the holes: one tube per sample, from-to along the hole's straight path (ob-3d.js draws the hole on the same rule)
  function gold() {
    var list = []; (pack.gold.holes || []).forEach(function (h) {
      var q = ob3.xz([h.lon, h.lat]), y0 = ob3.at(q[0], q[1]); if (y0 == null) return;
      var dip = h.dip * Math.PI / 180, az = h.az * Math.PI / 180, dir = new THREE.Vector3(Math.sin(az) * Math.cos(dip), -Math.sin(dip), -Math.cos(az) * Math.cos(dip));
      h.s.forEach(function (s) { list.push({ h: h, s: s, c: new THREE.Vector3(q[0], y0 + 1, q[1]), d: dir }); });
    });
    goldG = new THREE.Group(); ob3.world.add(goldG);
    var r = Math.max(2.5, ob3.size / 700), geo = new THREE.CylinderGeometry(1, 1, 1, 8), up = new THREE.Vector3(0, 1, 0);
    var shown = list.filter(function (x) { return x.s[2] >= min && band(x.s[2]); });
    if (shown.length) {
      var mesh = new THREE.InstancedMesh(geo, new THREE.MeshBasicMaterial({ color: 0xffffff }), shown.length), m = new THREE.Matrix4(), qt = new THREE.Quaternion(), col = new THREE.Color();
      shown.forEach(function (x, i) {
        var a = x.c.clone().addScaledVector(x.d, x.s[0]), b = x.c.clone().addScaledVector(x.d, x.s[1]), mid = a.clone().add(b).multiplyScalar(.5);
        qt.setFromUnitVectors(up, x.d); m.compose(mid, qt, new THREE.Vector3(r, Math.max(.5, x.s[1] - x.s[0]), r)); mesh.setMatrixAt(i, m);
        mesh.setColorAt(i, col.set(band(x.s[2])[1]));
      });
      mesh.renderOrder = 7; goldG.add(mesh);
      // the same tubes again, faint, where the ground is in front of them (the holes' own "ghost" trick in ob-3d.js): gold is underground
      var ghost = new THREE.InstancedMesh(geo, new THREE.MeshBasicMaterial({ color: 0xffffff, transparent: true, opacity: .6, depthFunc: THREE.GreaterDepth, depthWrite: false }), shown.length);
      ghost.instanceMatrix = mesh.instanceMatrix; ghost.instanceColor = mesh.instanceColor; ghost.renderOrder = 8; goldG.add(ghost);
    }
    goldG.visible = !document.getElementById('pk-gold') || document.getElementById('pk-gold').checked;
    var cnt = document.getElementById('pk-gold-n'); if (cnt) cnt.textContent = '(' + n(shown.length) + ')';
    gold.list = list; ob3.draw();
  }
  function regold() { if (!goldG) return; ob3.world.remove(goldG); goldG = null; gold(); }

  // ---- fly to a sample: look at it from where the camera is, closer
  function flyTo(x) {
    if (!ob3) return;
    var v = ob3.vex(), p = x.c.clone().addScaledVector(x.d, (x.s[0] + x.s[1]) / 2); p.y *= v;
    var cam = ob3.camera, ctl = ob3.controls, off = cam.position.clone().sub(ctl.target), want = Math.max(150, ob3.size / 6);
    off.setLength(want); ctl.target.copy(p); cam.position.copy(p).add(off); ctl.update(); ob3.draw();
  }

  // ---- the panel
  function mirror(id, label, note) {   // a property toggle that works the Layers panel's own switch
    var o = document.getElementById(id); if (!o) return '';
    return '<label' + (o.disabled ? ' class="off"' : '') + '><input type="checkbox" data-mirror="' + id + '"' + (o.checked ? ' checked' : '') + (o.disabled ? ' disabled' : '') + '> ' + label +
      (note ? ' <span class="fine">' + note + '</span>' : '') + '</label>';
  }
  function panel() {
    var d = pack, b = BADGE[d.detail] || ['Not counted yet', '#eee', '#555', 'Admin › Properties › Pack.'], h = [];
    h.push('<p style="margin:6px 0 4px"><span title="' + esc(b[3]) + '" style="background:' + b[1] + ';color:' + b[2] + ';padding:1px 8px;border-radius:9px;font-size:12px;font-weight:600">' + b[0] + '</span> ' +
      '<span class="fine">' + esc(b[3]) + '</span></p>');
    h.push('<p class="fine" style="margin:0 0 6px">' + [d.company ? 'Holder: ' + esc(d.company) : null, d.op ? 'Operator: ' + esc(d.op) : null, d.townships ? esc(d.townships) : null,
      n(Math.round(d.ha)) + ' ha' + (d.blocks > 1 ? ' in ' + d.blocks + ' blocks' : '')].filter(Boolean).join(' · ') + '</p>');
    h.push('<p class="fine" style="margin:0 0 8px">' + n(d.holes) + ' recorded holes (' + n(d.paths) + ' with a path) · ' + n(d.showings) + ' showings · ' + n(d.reports) + ' reports</p>');
    if (d.test) h.push('<p class="fine" style="background:#fff4d6;padding:4px 7px;border-radius:4px">Gold values are AI readings of the reports, not yet all checked by a person. Not NI 43-101.</p>');
    else if (d.checkedOnly) h.push('<p class="fine" style="background:#eef6ee;padding:4px 7px;border-radius:4px">Only gold values read a second time off their page are shown. Not NI 43-101.</p>');

    h.push('<h3>This property</h3>');
    h.push('<label><input type="checkbox" id="pk-line" checked> Its outline <span class="fine">(red)</span></label>');
    h.push('<label><input type="checkbox" id="pk-gold" checked> Gold down the holes <span class="fine" id="pk-gold-n"></span></label>');
    h.push('<div class="key" id="pk-key" style="margin:2px 0 4px 24px">' + BANDS.map(function (x) { return '<div><i style="background:' + x[1] + '"></i>' + x[2] + '</div>'; }).join('') +
      '<label style="margin-top:4px">Show from <select id="pk-min" style="width:auto;padding:2px 4px">' + [.1, .5, 1, 3].map(function (v) { return '<option value="' + v + '"' + (v === min ? ' selected' : '') + '>' + v + ' g/t</option>'; }).join('') + '</select></label></div>');
    h.push(mirror('l-holes', 'Drilling'));
    h.push(mirror('l-heat', 'Targets <span class="ob3-draft">FIRST DRAFT</span>', ''));
    h.push(mirror('l-claims', 'Land (who holds what)'));
    h.push('<label class="off" title="Next: the province\'s airborne magnetics and EM over this ground"><input type="checkbox" disabled> Surveys <span class="fine">(coming)</span></label>');
    h.push('<p class="fine">Base maps, roads, faults and mines are in <b>Layers</b>, the same for every property.</p>');

    var all = [], low = 0; (d.gold.holes || []).forEach(function (g) { g.s.forEach(function (s) { if (s[2] >= .1) all.push({ h: g, s: s }); else low++; }); });
    all.sort(function (a, b) { return b.s[2] - a.s[2]; });
    // one hole can be in two reports, written two ways and placed a little apart (ME85-3 / ME-85-3): the same value over the same depths,
    // same name without punctuation or within 50 m, is listed once (both tubes stay: which collar is right is the province's question)
    function key(t) { return String(t).toUpperCase().replace(/[^A-Z0-9]/g, ''); }
    all = all.filter(function (x, i) {
      return !all.slice(0, i).some(function (y) { return y.s[2] === x.s[2] && Math.abs(y.s[0] - x.s[0]) < .15 && Math.abs(y.s[1] - x.s[1]) < .15 &&
        (key(y.h.name) === key(x.h.name) || Math.abs(y.h.lat - x.h.lat) < .00045 && Math.abs(y.h.lon - x.h.lon) < .0007); });
    });
    // own ground first; holes collared next door (same reports, up to 500 m out) get their own short list, never mixed in
    var own = all.filter(function (x) { return !x.h.out; }), near = all.filter(function (x) { return x.h.out; });
    host._best = own.slice(0, 8).concat(near.slice(0, 4));
    function item(x, i) {
      return '<li style="margin:0 0 4px"><a href="#" data-best="' + i + '"><b>' + x.s[2].toFixed(2) + ' g/t</b> over ' + (x.s[1] - x.s[0]).toFixed(1) + ' m</a> · hole ' + esc(x.h.name) + ', ' +
        x.s[0].toFixed(1) + '–' + x.s[1].toFixed(1) + ' m' + (x.s[5] ? ' <span title="read a second time off its page">✓</span>' : '') +
        (x.h.out ? ' <span class="fine">· collar ' + x.h.out + ' m outside</span>' : '') +
        '<br><a class="fine" href="https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + encodeURIComponent(x.s[3]) + '.html" data-report="' + esc(x.s[3]) + '" data-page="' + x.s[4] + '" target="_blank" rel="noopener">report ' + esc(x.s[3]) + ', page ' + x.s[4] + '</a></li>';
    }
    h.push('<h3>Best gold</h3>');
    if (!own.length) h.push('<p class="fine">' + (low ? 'No gold of 0.1 g/t or more read down this ground\'s holes yet: the samples placed so far are nil, trace or under 0.1 g/t. ' : 'No gold placed down this ground\'s own holes yet. ') + '</p>');
    else h.push('<ol style="margin:0 0 4px;padding-left:20px;font-size:13px">' + own.slice(0, 8).map(item).join('') + '</ol>');
    if (near.length) h.push('<h3 style="font-size:13px">Next door <span class="fine">(holes collared just outside, in the same reports; they may drill under this ground)</span></h3>' +
      '<ol style="margin:0 0 4px;padding-left:20px;font-size:13px">' + near.slice(0, 4).map(function (x, i) { return item(x, Math.min(own.length, 8) + i); }).join('') + '</ol>');
    h.push('<p class="fine">' + esc(d.gold.note) + (all.length ? ' Values as read (single samples, not cut). Click one to fly to it.' : '') + '</p>');

    h.push('<h3>Reports on the ground <span class="fine">(' + n(d.reports) + ')</span></h3>');
    h.push('<ul style="list-style:none;margin:0;padding:0;font-size:13px">' + d.list.slice(0, 12).map(function (r) {
      var yr = r.y1 && r.y1 !== r.y0 ? r.y0 + '–' + r.y1 : (r.y0 || '');
      return '<li style="margin:0 0 4px"><a href="' + esc(r.link || ('https://www.geologyontario.mndm.gov.on.ca/mndmfiles/afri/data/records/' + r.id + '.html')) + '" data-report="' + esc(r.id) + '" target="_blank" rel="noopener">' + esc(r.id) + '</a> ' +
        '<span class="fine">' + esc(yr) + (r.work ? ' · ' + esc(r.work) : '') + (r.who ? ' · ' + esc(r.who) : '') + '</span></li>';
    }).join('') + '</ul>' + (d.reports > 12 ? '<p class="fine">Newest 12 of ' + n(d.reports) + '. All of them: <a href="/reports">Reports</a>.</p>' : ''));
    h.push('<p class="fine" style="margin-top:12px">Holes, showings and reports: Ontario Geological Survey. Outline: Ontario MLAS. © King\'s Printer for Ontario.</p>');
    host.innerHTML = h.join('');

    host.addEventListener('change', function (e) {
      var t = e.target;
      if (t.id === 'pk-line' && lineG) { lineG.visible = t.checked; ob3 && ob3.draw(); }
      else if (t.id === 'pk-gold') { if (goldG) goldG.visible = t.checked; document.getElementById('pk-key').hidden = !t.checked; ob3 && ob3.draw(); }
      else if (t.id === 'pk-min') { min = +t.value; regold(); }
      else if (t.dataset.mirror) { var o = document.getElementById(t.dataset.mirror); if (o && o.checked !== t.checked) { o.checked = t.checked; o.dispatchEvent(new Event('change', { bubbles: true })); } }
    });
    // keep the mirrors in step when the Layers panel's own switches change (or get enabled once the heat map is known)
    ['l-holes', 'l-heat', 'l-claims'].forEach(function (id) {
      var o = document.getElementById(id), m = host.querySelector('[data-mirror="' + id + '"]'); if (!o || !m) return;
      var sync = function () { m.checked = o.checked; m.disabled = o.disabled; m.parentNode.classList.toggle('off', o.disabled); };
      o.addEventListener('change', sync); new MutationObserver(sync).observe(o, { attributes: true, attributeFilter: ['disabled'] });
      var lab = o.closest('label'); if (lab) new MutationObserver(sync).observe(lab, { attributes: true, attributeFilter: ['class'] });
    });
    host.addEventListener('click', function (e) {
      var a = e.target.closest('[data-best]'); if (!a) return; e.preventDefault();
      var x = host._best[+a.dataset.best], it = gold.list && gold.list.filter(function (y) { return y.s === x.s; })[0];
      if (it) flyTo(it);   // outside this 10 km window (a big property): open the view round that hole
      else location.href = '/map/3d?prop=' + encodeURIComponent(root.dataset.prop) + '&at=' + x.h.lat.toFixed(5) + ',' + x.h.lon.toFixed(5);
    });
  }
})();
