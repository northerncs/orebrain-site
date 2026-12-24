// "Rank this spot" on /map (Rank my property, Pages/Map/Rank.cshtml): a right-click (or long press) on the map offers a report for 1 km round that spot.
// Loaded from _Layout for signed-in partners; does nothing on pages without window.obMap.
(function () {
  var map = window.obMap;
  if (!map || !window.L) return;
  function url(ll, r) { return '/map/rank?lat=' + ll.lat.toFixed(5) + '&lon=' + ll.lng.toFixed(5) + '&r=' + r; }
  map.on('contextmenu', function (e) {
    var q = e.latlng.lat.toFixed(5) + ',' + e.latlng.lng.toFixed(5);
    L.popup({ maxWidth: 260 }).setLatLng(e.latlng).setContent('<div style="font-size:13px"><b>' + q + '</b><br><a href="' + url(e.latlng, 1) + '">Rank 1 km round this spot</a> · <a href="' + url(e.latlng, 0.5) + '">0.5 km</a></div>').openOn(map);
  });
})();
