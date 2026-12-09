(function () {
  var root = document.documentElement;
  function token() { var t = document.querySelector('input[name="__RequestVerificationToken"]'); return t ? t.value : ''; }

  // ----- theme
  function applyTheme(t) {
    root.setAttribute('data-theme', t); root.setAttribute('data-bs-theme', t);
    try { localStorage.setItem('itam-theme', t); } catch (e) {}
    document.querySelectorAll('[data-theme-icon]').forEach(function (el) { el.style.display = el.getAttribute('data-theme-icon') === t ? 'none' : ''; });
  }
  applyTheme(root.getAttribute('data-theme') || 'light');
  document.querySelectorAll('[data-theme-toggle]').forEach(function (btn) {
    btn.addEventListener('click', function () {
      var next = root.getAttribute('data-theme') === 'dark' ? 'light' : 'dark';
      applyTheme(next);
      var tk = token();
      if (btn.getAttribute('data-persist') === '1' && tk) {
        fetch('/Account/SetTheme', { method: 'POST', headers: { 'RequestVerificationToken': tk, 'Content-Type': 'application/x-www-form-urlencoded' }, body: 'theme=' + next, credentials: 'same-origin' }).catch(function () {});
      }
    });
  });

  // ----- sidebar
  var sb = document.querySelector('[data-sidebar-toggle]');
  if (sb) sb.addEventListener('click', function () {
    if (window.matchMedia('(max-width: 991.98px)').matches) { root.classList.toggle('sb-open'); }
    else { root.classList.toggle('sb-collapsed'); try { localStorage.setItem('itam-sb', root.classList.contains('sb-collapsed') ? '1' : '0'); } catch (e) {} }
  });
  document.addEventListener('click', function (e) {
    if (root.classList.contains('sb-open') && !e.target.closest('.sidebar') && !e.target.closest('[data-sidebar-toggle]')) root.classList.remove('sb-open');
  });

  // ----- confirm dialogs
  document.addEventListener('submit', function (e) {
    var f = e.target; var msg = f.getAttribute && f.getAttribute('data-confirm');
    if (msg && !window.confirm(msg)) e.preventDefault();
  });

  // ----- global search typeahead
  var input = document.getElementById('gsearch-input'), box = document.getElementById('gsearch-box');
  if (input && box) {
    var timer = null, idx = -1;
    function hide() { box.style.display = 'none'; idx = -1; }
    function esc(s) { var d = document.createElement('div'); d.textContent = s == null ? '' : s; return d.innerHTML; }
    input.addEventListener('input', function () {
      clearTimeout(timer);
      var q = input.value.trim();
      if (q.length < 2) { hide(); return; }
      timer = setTimeout(function () {
        fetch('/Search/Suggest?q=' + encodeURIComponent(q), { credentials: 'same-origin' }).then(function (r) { return r.ok ? r.json() : []; }).then(function (items) {
          if (!items.length) { hide(); return; }
          box.innerHTML = items.map(function (i) {
            return '<a href="/Assets/Details/' + i.id + '"><span><strong>' + esc(i.assetId) + '</strong> ' + esc(i.name) + '</span><small>' + esc(i.team) + (i.ip ? ' · ' + esc(i.ip) : '') + '</small></a>';
          }).join('') + '<a href="/Search?q=' + encodeURIComponent(q) + '"><span>See all results for “' + esc(q) + '”</span><small>Enter</small></a>';
          box.style.display = 'block'; idx = -1;
        }).catch(hide);
      }, 200);
    });
    input.addEventListener('keydown', function (e) {
      var links = box.querySelectorAll('a'); if (box.style.display !== 'block' || !links.length) return;
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault(); idx = (idx + (e.key === 'ArrowDown' ? 1 : -1) + links.length) % links.length;
        links.forEach(function (l, n) { l.classList.toggle('sel', n === idx); });
      } else if (e.key === 'Enter' && idx >= 0) { e.preventDefault(); window.location = links[idx].href; }
      else if (e.key === 'Escape') hide();
    });
    document.addEventListener('click', function (e) { if (!e.target.closest('.gsearch')) hide(); });
    document.addEventListener('keydown', function (e) { if (e.key === '/' && !/INPUT|TEXTAREA|SELECT/.test(document.activeElement.tagName)) { e.preventDefault(); input.focus(); } });
  }

  // ----- asset form: dependent dropdowns & custom fields
  var cat = document.getElementById('CategoryId'), type = document.getElementById('TypeId');
  function fillSelect(sel, items, keep) {
    var cur = keep || sel.value; sel.innerHTML = '<option value="">—</option>';
    items.forEach(function (i) { var o = document.createElement('option'); o.value = i.id; o.textContent = i.name; if (String(i.id) === String(cur)) o.selected = true; sel.appendChild(o); });
  }
  function showCustom() {
    if (!cat) return;
    document.querySelectorAll('[data-cf-category]').forEach(function (el) {
      var c = el.getAttribute('data-cf-category'); var show = !c || c === cat.value;
      el.style.display = show ? '' : 'none';
      el.querySelectorAll('input,select,textarea').forEach(function (i) { i.disabled = !show; });
    });
  }
  if (cat && type) {
    cat.addEventListener('change', function () {
      if (!cat.value) { fillSelect(type, []); showCustom(); return; }
      fetch('/Assets/Types?categoryId=' + encodeURIComponent(cat.value), { credentials: 'same-origin' }).then(function (r) { return r.json(); }).then(function (items) { fillSelect(type, items, ''); });
      showCustom();
    });
    showCustom();
  }
  var dc = document.getElementById('DataCenterId'), rack = document.getElementById('RackId');
  if (dc && rack) dc.addEventListener('change', function () {
    fetch('/Assets/Racks?dataCenterId=' + encodeURIComponent(dc.value || ''), { credentials: 'same-origin' }).then(function (r) { return r.json(); }).then(function (items) { fillSelect(rack, items, ''); });
  });

  // ----- relationship asset-id suggestions
  var rel = document.getElementById('rel-target');
  if (rel) {
    var dl = document.getElementById('rel-list'), t2;
    rel.addEventListener('input', function () {
      clearTimeout(t2); var q = rel.value.trim(); if (q.length < 2) return;
      t2 = setTimeout(function () {
        fetch('/Search/Suggest?q=' + encodeURIComponent(q), { credentials: 'same-origin' }).then(function (r) { return r.json(); }).then(function (items) {
          dl.innerHTML = items.map(function (i) { var o = document.createElement('option'); o.value = i.assetId; o.textContent = i.name + ' (' + i.team + ')'; return o.outerHTML; }).join('');
        });
      }, 200);
    });
  }
})();
