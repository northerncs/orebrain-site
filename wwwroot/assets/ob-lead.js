// Free report lead form (Pages/FreeReport.cshtml, Services/FreeReport.cs): a pin map that fills the box, then POST /api/free-report and the link.
(function () {
  var form = document.getElementById('lead-form'); if (!form) return;
  var qIn = document.getElementById('lead-q'), rIn = document.getElementById('lead-r'), out = document.getElementById('lead-out');
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }

  // ---- pin map (the same behaviour as Rank my property's, without the claims layer, which needs a sign-in) ----
  if (window.L) {
    var pick = L.map('rk-pick', { scrollWheelZoom: true }).setView([48.6, -82.5], 6);
    var street = L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 18, attribution: '© OpenStreetMap contributors' }).addTo(pick);
    var sat = L.tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', { maxZoom: 18, attribution: 'Imagery © Esri' });
    L.control.layers({ 'Map': street, 'Satellite': sat }, null, { position: 'topright' }).addTo(pick);
    var pin = null, ring = null;
    var km = function () { return (parseFloat(rIn.value) || 1) * 1000; };
    var put = function (lat, lon, typed) {
      var ll = L.latLng(lat, lon);
      if (!pin) {
        pin = L.marker(ll, { draggable: true }).addTo(pick);
        pin.on('drag', function () { ring.setLatLng(pin.getLatLng()); });
        pin.on('dragend', function () { var p = pin.getLatLng(); put(p.lat, p.lng); });
        ring = L.circle(ll, { radius: km(), color: '#0b3d91', weight: 3, dashArray: '7 5', fillOpacity: .06, interactive: false }).addTo(pick);
      } else { pin.setLatLng(ll); ring.setLatLng(ll); }
      if (!typed) qIn.value = lat.toFixed(5) + ', ' + lon.toFixed(5);
    };
    pick.on('click', function (e) { put(e.latlng.lat, e.latlng.lng); if (pick.getZoom() < 12) pick.setView(e.latlng, 13); });
    rIn.addEventListener('change', function () { if (ring) ring.setRadius(km()); });
    qIn.addEventListener('change', function () {
      var m = qIn.value.trim().match(/^(-?\d+(?:\.\d+)?)\s*[,\s]\s*(-?\d+(?:\.\d+)?)$/); if (!m || +m[1] < 40) return;
      put(+m[1], +m[2], true); pick.fitBounds(ring.getBounds().pad(1.5));
    });
  }

  form.addEventListener('submit', function (e) {
    e.preventDefault();
    var btn = form.querySelector('button[type=submit]'); btn.disabled = true;
    out.innerHTML = '<p class="rk-wait">Sending…</p>';
    fetch('/api/free-report', { method: 'POST', body: new FormData(form), credentials: 'same-origin' })
      .then(function (r) { return r.json().catch(function () { return { error: 'Something went wrong (' + r.status + ').' }; }); })
      .then(function (d) {
        btn.disabled = false;
        if (d.error) { out.innerHTML = '<p class="rk-err">' + esc(d.error) + '</p>'; return; }
        form.querySelectorAll('input,select,button').forEach(function (x) { x.disabled = true; });
        out.innerHTML = '<div class="lead-done"><h3>Thanks! Your report is being made.</h3><p>It takes up to a minute. ' +
          (d.mailReady ? 'We\'ll email you the link as soon as it is ready.' : '') + '</p>' +
          (d.token ? '<p><a class="btn gold" href="/r/' + esc(d.token) + '">Open it now</a></p>' : '') + '</div>';
      })
      .catch(function () { btn.disabled = false; out.innerHTML = '<p class="rk-err">That didn\'t send. Check the connection and try again.</p>'; });
  });
})();
