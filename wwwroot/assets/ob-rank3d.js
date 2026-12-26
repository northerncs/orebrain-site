// A Rank report's ground in 3D (2026-12-24, Graham: "Add the outline"): /map/3d?box=…&ol=… from the report's "3D view" button (url3d in ob-rank.js).
// ol = the report's outline, rings split by "|", points "lon,lat" split by ";" (simplified in the browser, 5 decimals). Drawn like ob-pack.js's outline:
// a line laid on the ground (a point every ~20 m, 3 m up, always on top), in the report map's yellow. Nothing is fetched: the outline rides in the link.
(function () {
  'use strict';
  var ol = new URLSearchParams(location.search).get('ol'); if (!ol) return;
  var rings = ol.split('|').map(function (r) {
    return r.split(';').map(function (p) { var v = p.split(',').map(Number); return v.length === 2 && isFinite(v[0]) && isFinite(v[1]) ? v : null; }).filter(Boolean);
  }).filter(function (r) { return r.length >= 3; });
  if (!rings.length) return;
  var tries = 0;
  (function wait() {
    var ob3 = window.ob3, c = rings[0][0];
    var ok = ob3 && ob3.world && ob3.xz && ob3.at && (function () { var q = ob3.xz(c); return ob3.at(q[0], q[1]) != null; })();
    if (ok) draw(ob3); else if (++tries < 400) setTimeout(wait, 300);
  })();
  function draw(ob3) {
    var pts = [], step = 20;
    rings.forEach(function (ring) {
      var r = ring.concat([ring[0]]);
      for (var i = 1; i < r.length; i++) {
        var a = ob3.xz(r[i - 1]), b = ob3.xz(r[i]), L = Math.hypot(b[0] - a[0], b[1] - a[1]), k = Math.max(1, Math.ceil(L / step)), prev = null;
        for (var j = 0; j <= k; j++) {
          var x = a[0] + (b[0] - a[0]) * j / k, z = a[1] + (b[1] - a[1]) * j / k, y = ob3.at(x, z), p = y == null ? null : [x, y + 3, z];
          if (p && prev) pts.push(prev[0], prev[1], prev[2], p[0], p[1], p[2]);
          prev = p;
        }
      }
    });
    var geo = new THREE.BufferGeometry(); geo.setAttribute('position', new THREE.Float32BufferAttribute(pts, 3));
    var line = new THREE.LineSegments(geo, new THREE.LineBasicMaterial({ color: 0xf0a020, depthTest: false, transparent: true }));
    line.renderOrder = 9; ob3.world.add(line); ob3.draw();
  }
})();
