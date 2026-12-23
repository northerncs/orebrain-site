// Live search for the report and claim searches (2026-12-23, Graham: "can you ajax search these text boxes"): the form's own GET is asked for as you type
// (a pause of 450 ms; lists and dates at once), and only #live-results is swapped in; the address bar follows, so Back, a copied link and the CSV keep the search.
// A text box with one letter waits for a second (one letter matches half of Ontario and keeps SQL Server busy). The Search button still works without this.
(function () {
  var form = document.querySelector('form[data-live]'), out = document.getElementById('live-results'); if (!form || !out) return;
  var timer = 0, ctl = null, last = location.search;
  function query() {
    var fd = new FormData(form), q = new URLSearchParams();
    fd.forEach(function (v, k) { if (k !== 'ns-mode' && String(v).trim() !== '') q.append(k, v); });
    return q.toString();
  }
  function tooShort() {
    return Array.prototype.some.call(form.querySelectorAll('input[name]:not([type=hidden]):not([type=number]):not([type=date])'), function (i) { return i.value.trim().length === 1; });
  }
  function run() {
    if (tooShort()) return;
    var qs = query(), url = form.getAttribute('action') + (qs ? '?' + qs : '');
    if ('?' + qs === last || (!qs && !last)) return;
    last = qs ? '?' + qs : '';
    if (ctl) ctl.abort(); ctl = window.AbortController ? new AbortController() : null;
    out.classList.add('busy');
    fetch(url, { credentials: 'same-origin', signal: ctl && ctl.signal, headers: { 'X-Live': '1' } }).then(function (r) { return r.text(); }).then(function (html) {
      var doc = new DOMParser().parseFromString(html, 'text/html'), fresh = doc.getElementById('live-results');
      if (!fresh) return;
      out.innerHTML = fresh.innerHTML; out.classList.remove('busy');
      history.replaceState(null, '', url);
    }).catch(function (e) { if (e.name !== 'AbortError') out.classList.remove('busy'); });
  }
  function soon(e) {
    clearTimeout(timer);
    var t = e.target, now = t.tagName === 'SELECT' || t.type === 'date' || t.type === 'radio';
    timer = setTimeout(run, now ? 0 : 450);
  }
  form.addEventListener('input', soon); form.addEventListener('change', soon);
  form.addEventListener('submit', function (e) { e.preventDefault(); clearTimeout(timer); last = null; run(); });
})();
