/*
  はらぺこskip グラフ (SVG。外部の部品は使いません)
  hbar: 横の棒グラフ / vbar: 縦のグラフ(順位つき) / pie: 円グラフ / line: 推移の折れ線
  どれも「SVGの文字」を返します。項目には data-key が付き、クリックで選べます。
*/
(function (root) {
  'use strict';
  var HS = root.HS = root.HS || {};
  var esc = function (s) { return HS.esc(s); };
  var POS = '#ff7fae', NEG = '#46aee6', HI = '#8d73d6';

  function niceMax(v) {
    if (v <= 0) return 1;
    var p = Math.pow(10, Math.floor(Math.log10(v)));
    var m = v / p;
    return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * p;
  }

  /** 横の棒グラフ。items: [{key,label,value}] opt: {highlight, fmt, rankStart} 値が負の時は左へ伸びる(青)。 */
  function hbar(items, opt) {
    opt = opt || {};
    var fmt = opt.fmt || HS.num;
    var W = 720, rowH = 36, top = 8, labelW = 168, right = 96;
    var H = top * 2 + items.length * rowH;
    var mx = 0, mn = 0;
    items.forEach(function (it) { if (it.value > mx) mx = it.value; if (it.value < mn) mn = it.value; });
    var span = (mx - mn) || 1;
    var x0 = labelW + (-mn / span) * (W - labelW - right);
    var scale = (W - labelW - right) / span;
    var s = '<svg class="ch" viewBox="0 0 ' + W + ' ' + H + '" role="img" aria-label="' + esc(opt.aria || '横の棒グラフ') + '">';
    s += '<line class="ch-axis" x1="' + x0 + '" y1="' + top + '" x2="' + x0 + '" y2="' + (H - top) + '"/>';
    items.forEach(function (it, i) {
      var y = top + i * rowH, bw = Math.abs(it.value) * scale, neg = it.value < 0;
      var bx = neg ? x0 - bw : x0;
      var hi = opt.highlight === it.key;
      var color = hi ? HI : (neg ? NEG : POS);
      var rank = (opt.rankStart || 1) + i;
      s += '<g class="ch-item' + (hi ? ' on' : '') + '" data-key="' + esc(it.key) + '" tabindex="0">';
      s += '<title>' + esc(it.label) + ': ' + esc(fmt(it.value)) + '</title>';
      s += '<rect class="ch-hit" x="0" y="' + y + '" width="' + W + '" height="' + rowH + '"/>';
      s += '<text class="ch-rank" x="6" y="' + (y + rowH / 2 + 5) + '">' + rank + '</text>';
      s += '<text class="ch-label" x="34" y="' + (y + rowH / 2 + 5) + '">' + esc(trunc(it.label, 9)) + '</text>';
      s += '<rect x="' + bx + '" y="' + (y + 6) + '" width="' + Math.max(bw, it.value === 0 ? 0 : 3) + '" height="' + (rowH - 12) + '" rx="8" fill="' + color + '"/>';
      var tx = neg ? bx - 6 : bx + bw + 6;
      s += '<text class="ch-val" x="' + tx + '" y="' + (y + rowH / 2 + 5) + '" text-anchor="' + (neg ? 'end' : 'start') + '">' + esc(fmt(it.value)) + '</text>';
      s += '</g>';
    });
    return s + '</svg>';
  }

  function trunc(s, n) { s = String(s); return s.length > n ? s.slice(0, n - 1) + '…' : s; }
  function wrap2(s) {
    s = String(s);
    if (s.length <= 5) return [s];
    var cut = Math.ceil(s.length / 2);
    return [s.slice(0, cut), s.slice(cut)];
  }

  /** 縦のグラフ(順位つき)。items は順位の順。opt: {highlight, fmt, rankStart} */
  function vbar(items, opt) {
    opt = opt || {};
    var fmt = opt.short || HS.short;
    var n = Math.max(items.length, 1);
    var W = 720, H = 360, left = 8, right = 8, base = 232, topPad = 40, botPad = 100;
    var mx = 0, mn = 0;
    items.forEach(function (it) { if (it.value > mx) mx = it.value; if (it.value < mn) mn = it.value; });
    var up = mx > 0 ? mx : 0, dn = mn < 0 ? -mn : 0;
    var avail = base - topPad;
    var availDn = dn > 0 ? 56 : 0;
    var baseY = dn > 0 ? base - 0 : base + 0;
    var scaleUp = up > 0 ? (avail - (dn > 0 ? 0 : 0)) / up : 1;
    var scaleDn = dn > 0 ? availDn / dn : 1;
    var cw = (W - left - right) / n, bwid = Math.min(cw * 0.62, 56);
    var s = '<svg class="ch" viewBox="0 0 ' + W + ' ' + H + '" role="img" aria-label="' + esc(opt.aria || '縦のグラフ') + '">';
    s += '<line class="ch-axis" x1="' + left + '" y1="' + baseY + '" x2="' + (W - right) + '" y2="' + baseY + '"/>';
    items.forEach(function (it, i) {
      var cx = left + cw * i + cw / 2, hi = opt.highlight === it.key, neg = it.value < 0;
      var h = neg ? Math.abs(it.value) * scaleDn : it.value * scaleUp;
      var color = hi ? HI : (neg ? NEG : POS);
      var y = neg ? baseY : baseY - h;
      var rank = (opt.rankStart || 1) + i;
      s += '<g class="ch-item' + (hi ? ' on' : '') + '" data-key="' + esc(it.key) + '" tabindex="0">';
      s += '<title>' + esc(it.label) + ': ' + esc(HS.num(it.value)) + '</title>';
      s += '<rect class="ch-hit" x="' + (cx - cw / 2) + '" y="0" width="' + cw + '" height="' + H + '"/>';
      s += '<rect x="' + (cx - bwid / 2) + '" y="' + y + '" width="' + bwid + '" height="' + Math.max(h, it.value === 0 ? 0 : 3) + '" rx="9" fill="' + color + '"/>';
      s += '<text class="ch-val" x="' + cx + '" y="' + (neg ? baseY + h + 16 : y - 7) + '" text-anchor="middle">' + esc(fmt(it.value)) + '</text>';
      s += '<circle class="ch-medal' + (rank <= 3 ? ' top' + rank : '') + '" cx="' + cx + '" cy="' + (base + 74) + '" r="13"/>';
      s += '<text class="ch-medal-t" x="' + cx + '" y="' + (base + 79) + '" text-anchor="middle">' + rank + '</text>';
      var lines = wrap2(trunc(it.label, 10));
      lines.forEach(function (ln, k) { s += '<text class="ch-label s" x="' + cx + '" y="' + (base + 22 + k * 15) + '" text-anchor="middle">' + esc(ln) + '</text>'; });
      s += '</g>';
    });
    return s + '</svg>';
  }

  /** 円グラフ(ドーナツ)。items: [{key,label,value}] 0以下は除く。凡例も返す。 */
  function pie(items, opt) {
    opt = opt || {};
    var list = items.filter(function (it) { return it.value > 0; });
    var total = list.reduce(function (a, it) { return a + it.value; }, 0);
    if (!list.length || total <= 0) return { svg: '<p class="ch-empty">表示できる数がありません。</p>', legend: '' };
    var R = 118, r = 66, cx = 150, cy = 150, a0 = -Math.PI / 2;
    var s = '<svg class="ch pie" viewBox="0 0 300 300" role="img" aria-label="' + esc(opt.aria || '円グラフ') + '">';
    var legend = '<ul class="pie-legend">';
    list.forEach(function (it, i) {
      var frac = it.value / total, a1 = a0 + frac * Math.PI * 2;
      var color = HS.PALETTE[i % HS.PALETTE.length];
      var hi = opt.highlight === it.key;
      var pct = (frac * 100);
      var pctText = pct >= 10 ? pct.toFixed(0) : pct.toFixed(1);
      var d;
      if (list.length === 1) {
        d = 'M ' + (cx - R) + ' ' + cy + ' a ' + R + ' ' + R + ' 0 1 0 ' + (R * 2) + ' 0 a ' + R + ' ' + R + ' 0 1 0 ' + (-R * 2) + ' 0 M ' + (cx - r) + ' ' + cy + ' a ' + r + ' ' + r + ' 0 1 1 ' + (r * 2) + ' 0 a ' + r + ' ' + r + ' 0 1 1 ' + (-r * 2) + ' 0';
      } else {
        var x0 = cx + R * Math.cos(a0), y0 = cy + R * Math.sin(a0), x1 = cx + R * Math.cos(a1), y1 = cy + R * Math.sin(a1);
        var x2 = cx + r * Math.cos(a1), y2 = cy + r * Math.sin(a1), x3 = cx + r * Math.cos(a0), y3 = cy + r * Math.sin(a0);
        var large = frac > 0.5 ? 1 : 0;
        d = 'M ' + x0 + ' ' + y0 + ' A ' + R + ' ' + R + ' 0 ' + large + ' 1 ' + x1 + ' ' + y1 + ' L ' + x2 + ' ' + y2 + ' A ' + r + ' ' + r + ' 0 ' + large + ' 0 ' + x3 + ' ' + y3 + ' Z';
      }
      s += '<path class="ch-item' + (hi ? ' on' : '') + '" data-key="' + esc(it.key) + '" tabindex="0" d="' + d + '" fill="' + color + '" fill-rule="evenodd"><title>' + esc(it.label) + ': ' + esc(HS.num(it.value)) + ' (' + pctText + '%)</title></path>';
      legend += '<li class="ch-item' + (hi ? ' on' : '') + '" data-key="' + esc(it.key) + '" tabindex="0"><i style="background:' + color + '"></i><span>' + esc(it.label) + '</span><b>' + pctText + '%</b></li>';
      a0 = a1;
    });
    s += '<text class="ch-center" x="150" y="146" text-anchor="middle">' + esc(opt.centerTop || '合計') + '</text><text class="ch-center b" x="150" y="172" text-anchor="middle">' + esc(HS.short(total)) + '</text>';
    return { svg: s + '</svg>', legend: legend + '</ul>' };
  }

  /** 折れ線(推移)。labels: ['2026-11-30',...] series: [{name,color,values}] */
  function line(labels, series, opt) {
    opt = opt || {};
    var W = 720, H = opt.h || 300, L = 64, R = 18, T = 20, B = 44;
    var n = labels.length;
    if (!n) return '<p class="ch-empty">推移を表示するには、2日分以上の集計が必要です。</p>';
    var mx = 0, mn = Infinity;
    series.forEach(function (sr) { sr.values.forEach(function (v) { if (v != null) { if (v > mx) mx = v; if (v < mn) mn = v; } }); });
    if (mn === Infinity) mn = 0;
    var lo = opt.zero === false ? mn : Math.min(0, mn);
    var hi = niceMax(Math.max(mx, lo + 1));
    if (opt.zero === false) { var padv = (mx - mn) * 0.1 || 1; lo = Math.max(0, mn - padv); hi = mx + padv; }
    var sx = function (i) { return n === 1 ? (L + W - R) / 2 : L + (W - L - R) * i / (n - 1); };
    var sy = function (v) { return T + (H - T - B) * (1 - (v - lo) / ((hi - lo) || 1)); };
    var s = '<svg class="ch line" viewBox="0 0 ' + W + ' ' + H + '" role="img" aria-label="' + esc(opt.aria || '推移の折れ線グラフ') + '">';
    for (var g = 0; g <= 4; g++) {
      var v = lo + (hi - lo) * g / 4, y = sy(v);
      s += '<line class="ch-grid" x1="' + L + '" y1="' + y + '" x2="' + (W - R) + '" y2="' + y + '"/><text class="ch-tick" x="' + (L - 8) + '" y="' + (y + 4) + '" text-anchor="end">' + esc(HS.short(v)) + '</text>';
    }
    var step = Math.max(1, Math.ceil(n / 6));
    for (var i = 0; i < n; i += step) s += '<text class="ch-tick" x="' + sx(i) + '" y="' + (H - 16) + '" text-anchor="middle">' + esc(HS.dayLabel(labels[i])) + '</text>';
    series.forEach(function (sr, k) {
      var color = sr.color || HS.PALETTE[k % HS.PALETTE.length], pts = [], dots = '';
      var last = -1; sr.values.forEach(function (v, i) { if (v != null) last = i; });
      sr.values.forEach(function (v, i) {
        if (v == null) return;
        pts.push(sx(i).toFixed(1) + ',' + sy(v).toFixed(1));
        if (n > 16 && i !== last) return;   // 日数が多い時は、点を最後だけにして軽くする
        dots += '<circle cx="' + sx(i).toFixed(1) + '" cy="' + sy(v).toFixed(1) + '" r="' + (sr.width ? (sr.width > 4 ? 5.5 : 3.6) : 4.5) + '" fill="' + color + '"' + (sr.opacity != null ? ' opacity="' + sr.opacity + '"' : '') + '><title>' + esc(sr.name + ' ' + HS.dayLabel(labels[i]) + ': ' + HS.num(v)) + '</title></circle>';
      });
      if (pts.length > 1) s += '<polyline fill="none" stroke="' + color + '" stroke-width="' + (sr.width || 3.2) + '"' + (sr.opacity != null ? ' stroke-opacity="' + sr.opacity + '"' : '') + ' stroke-linejoin="round" stroke-linecap="round" points="' + pts.join(' ') + '"/>';
      s += dots;
    });
    return s + '</svg>';
  }

  HS.charts = { hbar: hbar, vbar: vbar, pie: pie, line: line };
})(window);
