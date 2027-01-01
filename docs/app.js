// Downloads for the Veylit Windows site.
//
// The buttons work out of the box: the v0.5.0 executables are served from ./downloads.
// On GitHub Pages the repository is taken from the hostname; locally or on a custom
// domain it comes from data-owner / data-repo on <body>. If the repository publishes a
// release whose version is the same as data-version or newer, the buttons are upgraded
// to the release assets; otherwise they keep serving the bundled downloads.
(function () {
  var body = document.body;
  var owner = body.dataset.owner || '';
  var repo = body.dataset.repo || '';
  var siteVersion = body.dataset.version || '0.5.0';
  var host = location.hostname;

  if (host.endsWith('.github.io')) {
    owner = host.split('.')[0];
    var seg = location.pathname.split('/').filter(Boolean)[0];
    if (seg && !seg.endsWith('.html')) repo = seg;
  }

  var configured = owner && repo && owner.indexOf('<') === -1;
  var repoUrl = configured ? 'https://github.com/' + owner + '/' + repo : null;
  var releasesUrl = repoUrl ? repoUrl + '/releases' : null;

  ['repo-link', 'repo-link-2'].forEach(function (id) {
    var el = document.getElementById(id);
    if (el && releasesUrl) el.href = releasesUrl;
  });

  var x64 = document.getElementById('dl-x64');
  var arm = document.getElementById('dl-arm');
  var bottom = document.getElementById('dl-bottom');
  var label = document.getElementById('dl-label');
  var meta = document.getElementById('dl-meta');
  var localX64 = x64.getAttribute('href');
  var localArm = arm.getAttribute('href');

  function parts(v) {
    var m = String(v || '').match(/(\d+)\.(\d+)\.(\d+)/);
    return m ? [Number(m[1]), Number(m[2]), Number(m[3])] : null;
  }
  function newerOrSame(a, b) {
    var pa = parts(a), pb = parts(b);
    if (!pa || !pb) return false;
    for (var i = 0; i < 3; i++) {
      if (pa[i] !== pb[i]) return pa[i] > pb[i];
    }
    return true;
  }

  function setSizeText(sizeMb, ver, isArm) {
    if (!meta) return;
    meta.textContent = 'Windows 10 (2004+) and Windows 11 · ' + (isArm ? 'ARM64' : '64-bit') +
      (sizeMb ? ' · ' + sizeMb + ' MB' : '') + ' · .NET included' + (ver ? ' · v' + ver : '');
  }

  // Pick the right architecture for this machine.
  var ua = navigator.userAgent || '';
  var isArm = /ARM64|arm64|aarch64/i.test(ua) || /ARM/i.test(navigator.platform || '');
  if (isArm) {
    if (label) label.textContent = 'Windows on ARM (ARM64)';
    x64.classList.remove('btn-primary');
    x64.classList.add('btn-ghost');
    arm.classList.remove('btn-ghost');
    arm.classList.add('btn-primary');
    x64.setAttribute('href', localArm);
    x64.setAttribute('download', '');
    x64.removeAttribute('target');
    bottom.setAttribute('href', localArm);
    setSizeText(74, siteVersion, true);
  } else {
    setSizeText(78, siteVersion, false);
  }

  if (!configured) return;

  // Look for a published release that is at least as new as the bundled build.
  var api = 'https://api.github.com/repos/' + owner + '/' + repo + '/releases?per_page=10';
  fetch(api, { headers: { Accept: 'application/vnd.github+json' } })
    .then(function (r) { if (!r.ok) throw new Error('http ' + r.status); return r.json(); })
    .then(function (releases) {
      if (!Array.isArray(releases)) return;
      var rel = null, ver = null;
      for (var i = 0; i < releases.length; i++) {
        var r = releases[i];
        if (r.draft || !r.assets || !r.assets.length) continue;
        var v = (String(r.tag_name || '').match(/(\d+\.\d+\.\d+(?:-[0-9A-Za-z.]+)?)/) || [])[1] ||
                (String(r.name || '').match(/(\d+\.\d+\.\d+(?:-[0-9A-Za-z.]+)?)/) || [])[1];
        if (v && newerOrSame(v, siteVersion)) { rel = r; ver = v; break; }
      }
      if (!rel) return;
      var assets = rel.assets;
      function pick(needle) {
        for (var i = 0; i < assets.length; i++) {
          var n = assets[i].name.toLowerCase();
          if (n.indexOf('win') !== -1 && n.indexOf(needle) !== -1 && /\.exe$/.test(n)) return assets[i];
        }
        return null;
      }
      var aX64 = pick('x64') || pick('amd64');
      var aArm = pick('arm64') || pick('arm');
      var base = 'https://github.com/' + owner + '/' + repo + '/releases/download/' + rel.tag_name + '/';
      var urlX64 = aX64 ? base + encodeURIComponent(aX64.name) : null;
      var urlArm = aArm ? base + encodeURIComponent(aArm.name) : null;
      if (!urlX64 && !urlArm) return;
      var assetFor = isArm ? (aArm || aX64) : (aX64 || aArm);
      [x64, arm, bottom].forEach(function (el) {
        if (assetFor) {
          el.href = isArm ? (urlArm || urlX64) : (urlX64 || urlArm);
          el.removeAttribute('download');
        }
      });
      var primary = assetFor;
      var sizeMb = primary && primary.size ? Math.round(primary.size / 1048576) : null;
      if (label) label.textContent = (isArm ? 'Windows on ARM (ARM64)' : 'Intel / AMD (x64)') + ' · v' + ver;
      setSizeText(sizeMb, ver, isArm);
      var eyebrow = document.querySelector('.eyebrow');
      if (eyebrow) eyebrow.textContent = 'Veylit Windows · v' + ver;
    })
    .catch(function () { /* keep the bundled downloads */ });
})();
