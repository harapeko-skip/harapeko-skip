/*
  みんなの記録 (report.html)
  毎日 日本時間 2:10 に集計された「全員の累計」を、日ごとにさかのぼって見たり、日にちを比べたり、グラフで見たりします。
  数字はサーバーの /v1/stats/series から読みます。
*/
(function () {
  'use strict';
  var HS = window.HS, $ = function (id) { return document.getElementById(id); };
  var CATS = [['record', 'ここまでの記録'], ['prefix', '接頭語'], ['quality', 'クオリティ'], ['plus', 'プラス'], ['weapon', '武器']];
  var PAGE = 10;
  var S = { snaps: [], by: {}, days: [], mode: 'total', cat: 'prefix', chart: 'bar', page: 0, sel: null, a: null, b: null, rec: 'total_kills' };

  function seg(id, list, cur, attr) {
    $(id).innerHTML = list.map(function (p) {
      return '<button type="button" class="seg-b' + (p[0] === cur ? ' on' : '') + '" data-' + attr + '="' + p[0] + '" aria-pressed="' + (p[0] === cur) + '">' + HS.esc(p[1]) + '</button>';
    }).join('');
  }
  function prevDay(d) { var i = S.days.indexOf(d); return i > 0 ? S.days[i - 1] : null; }
  function nearestOnOrBefore(d) {
    for (var i = S.days.length - 1; i >= 0; i--) if (S.days[i] <= d) return S.days[i];
    return null;
  }
  function fixRange() {
    if (!S.b || S.days.indexOf(S.b) < 0) S.b = S.days[S.days.length - 1];
    if (S.mode === 'diff') S.a = prevDay(S.b);
    if (S.mode === 'compare') {
      if (!S.a || S.days.indexOf(S.a) < 0 || S.a >= S.b) S.a = prevDay(S.b);
    }
    if (S.mode === 'total') S.a = prevDay(S.b);   // 表の増減の目安 (前日比)
  }
  function hasDiff() { return !!S.a && S.a !== S.b; }
  function metricIsDiff() { return (S.mode === 'diff' || S.mode === 'compare') && hasDiff(); }

  // ---------------------------------------------------------------- データ
  function rows(cat) {
    var snapB = S.by[S.b], snapA = S.a ? S.by[S.a] : null;
    var names = HS.NAMES[cat], keys = Object.keys(names);
    Object.keys((snapB && snapB[cat]) || {}).forEach(function (k) { if (keys.indexOf(k) < 0) keys.push(k); });
    var list = keys.map(function (k) {
      var vb = ((snapB[cat] || {})[k]) || 0;
      var va = snapA ? (((snapA[cat] || {})[k]) || 0) : null;
      var diff = va == null ? null : vb - va;
      return { key: k, label: names[k] || k, value: vb, prev: va, diff: diff, pct: va > 0 ? diff / va * 100 : null };
    });
    var useDiff = metricIsDiff();
    list.forEach(function (r) { r.metric = useDiff ? r.diff : r.value; });
    list.sort(function (x, y) { return (y.metric - x.metric) || (y.value - x.value) || x.label.localeCompare(y.label, 'ja'); });
    list.forEach(function (r, i) { r.rank = i + 1; });
    return list;
  }
  function seriesFor(cat, key, uptoDay) {
    var days = S.days.filter(function (d) { return d <= uptoDay; }).slice(-60);
    var vals = days.map(function (d) { return ((S.by[d][cat] || {})[key]) || 0; });
    if (metricIsDiff()) {
      var all = S.days.filter(function (d) { return d <= uptoDay; });
      var start = all.length - days.length;
      vals = days.map(function (d, i) {
        var idx = start + i;
        if (idx <= 0) return null;
        return ((S.by[all[idx]][cat] || {})[key] || 0) - ((S.by[all[idx - 1]][cat] || {})[key] || 0);
      });
    }
    return { days: days, values: vals };
  }
  function recVal(day, k) { return (S.by[day].record || {})[k] || 0; }

  // ---------------------------------------------------------------- 表示
  function render() {
    fixRange();
    var snapB = S.by[S.b];
    // 上のカード
    var acc = snapB.accounts;
    $('st-cards').innerHTML =
      card('集計した日', HS.dayLabel(S.b, true), '毎日 日本時間 2:10 に更新') +
      card('参加アカウント', acc == null ? '–' : HS.num(acc) + '<small>人</small>', acc == null ? '10人以上になると表示します' : '最新の累計を送ってくれた人') +
      card('最深 wave', HS.num(recVal(S.b, 'deepest_wave')), '全員の中でいちばん深い記録', 'gold');
    seg('st-mode', [['total', 'その日の累計'], ['diff', '前日との増減'], ['compare', '日にちの比較']], S.mode, 'mode');
    seg('st-cat', CATS, S.cat, 'cat');
    renderDays();
    var warn = $('st-warn');
    var needDiff = (S.mode === 'diff' || S.mode === 'compare') && !hasDiff();
    warn.hidden = !needDiff;
    warn.textContent = needDiff ? '増減を表示するには、2日分以上の集計が必要です。いまは累計を表示しています。集計は毎日 2:10 に1日分ずつたまります。' : '';
    if (S.cat === 'record') return renderRecord();
    $('st-record').hidden = true; $('st-main').hidden = false;
    var list = rows(S.cat);
    var pages = Math.ceil(list.length / PAGE);
    if (S.sel && !list.some(function (r) { return r.key === S.sel; })) S.sel = null;
    if (S.sel) S.page = Math.floor((list.filter(function (r) { return r.key === S.sel; })[0].rank - 1) / PAGE);
    S.page = Math.max(0, Math.min(S.page, pages - 1));
    var cur = list.slice(S.page * PAGE, S.page * PAGE + PAGE);
    var sel = S.sel || (cur[0] && cur[0].key);
    seg('st-chart', [['bar', '棒グラフ'], ['column', '縦グラフ'], ['pie', '円グラフ'], ['line', '推移']], S.chart, 'chart');
    $('st-chart').hidden = false;
    // ページ切り替え (10位ごと)
    var pg = '';
    if (pages > 1) for (var p = 0; p < pages; p++) {
      var a = p * PAGE + 1, b = Math.min(list.length, (p + 1) * PAGE);
      pg += '<button type="button" class="seg-b' + (p === S.page ? ' on' : '') + '" data-page="' + p + '">' + a + '〜' + b + '位</button>';
    }
    $('st-pages').innerHTML = pg; $('st-pages').hidden = pages < 2;
    // グラフ
    var items = cur.map(function (r) { return { key: r.key, label: r.label, value: r.metric }; });
    var rankStart = S.page * PAGE + 1, chartHtml = '', legend = '';
    var aria = HS.esc(catName(S.cat)) + (metricIsDiff() ? 'の増減' : 'の累計');
    if (S.chart === 'bar') chartHtml = HS.charts.hbar(items, { highlight: sel, rankStart: rankStart, aria: aria + ' 棒グラフ', fmt: metricIsDiff() ? HS.signed : HS.num });
    else if (S.chart === 'column') chartHtml = HS.charts.vbar(items, { highlight: sel, rankStart: rankStart, aria: aria + ' 縦グラフ' });
    else if (S.chart === 'pie') {
      var pv = HS.charts.pie(items, { highlight: sel, centerTop: metricIsDiff() ? '増えた合計' : 'この' + cur.length + '項目', aria: aria + ' 円グラフ' });
      chartHtml = '<div class="pie-wrap">' + pv.svg + pv.legend + '</div>';
    } else {
      var picks = [sel].concat(cur.map(function (r) { return r.key; }).filter(function (k) { return k !== sel; }).slice(0, 3));
      var labels = null, ser = picks.map(function (k, i) {
        var sr = seriesFor(S.cat, k, S.b);
        labels = sr.days;
        return { name: HS.NAMES[S.cat][k] || k, values: sr.values, color: HS.PALETTE[i % HS.PALETTE.length] };
      });
      chartHtml = (labels && labels.length > 1) ? HS.charts.line(labels, ser, { aria: aria + ' 推移' }) + '<ul class="pie-legend">' + ser.map(function (s) { return '<li><i style="background:' + s.color + '"></i><span>' + HS.esc(s.name) + '</span></li>'; }).join('') + '</ul>'
        : '<p class="ch-empty">推移を表示するには、2日分以上の集計が必要です。</p>';
    }
    $('st-chartbox').innerHTML = chartHtml;
    // 選んだ項目
    var one = list.filter(function (r) { return r.key === sel; })[0];
    var total = list.reduce(function (a, r) { return a + r.value; }, 0);
    $('st-detail').innerHTML = one ? '<h3>' + HS.esc(one.label) + '</h3><div class="st-big"><b>' + one.rank + '</b>位<small> / ' + list.length + '項目中</small></div>' +
      '<dl><dt>累計</dt><dd>' + HS.num(one.value) + '</dd><dt>全体の割合</dt><dd>' + (total > 0 ? (one.value / total * 100).toFixed(1) + '%' : '–') + '</dd>' +
      '<dt>' + (S.mode === 'compare' ? '増減' : '前日比') + '</dt><dd>' + diffHtml(one) + '</dd></dl>' : '';
    // 表
    $('st-table').innerHTML = '<thead><tr><th>順位</th><th>名前</th><th class="r">累計</th><th class="r">' + (S.mode === 'compare' ? '増減' : '前日比') + '</th></tr></thead><tbody>' +
      cur.map(function (r) {
        return '<tr class="ch-item' + (r.key === sel ? ' on' : '') + '" data-key="' + HS.esc(r.key) + '" tabindex="0"><td>' + r.rank + '</td><td>' + HS.esc(r.label) + '</td><td class="r">' + HS.num(r.value) + '</td><td class="r">' + diffHtml(r) + '</td></tr>';
      }).join('') + '</tbody>';
    renderMovers();
  }
  function catName(c) { return CATS.filter(function (x) { return x[0] === c; })[0][1]; }
  function card(t, v, n, cls) { return '<div class="st-card ' + (cls || '') + '"><span>' + HS.esc(t) + '</span><b>' + v + '</b><small>' + HS.esc(n) + '</small></div>'; }
  function diffHtml(r) {
    if (r.diff == null) return '<span class="dz">–</span>';
    var cls = r.diff > 0 ? 'up' : r.diff < 0 ? 'down' : 'dz';
    var ar = r.diff > 0 ? '▲' : r.diff < 0 ? '▼' : '';
    return '<span class="' + cls + '">' + ar + ' ' + HS.signed(r.diff) + (r.pct != null && r.diff !== 0 ? ' <small>(' + (r.pct > 0 ? '+' : '') + r.pct.toFixed(1) + '%)</small>' : '') + '</span>';
  }
  function renderDays() {
    var opts = function (cur, max) {
      return S.days.slice().reverse().filter(function (d) { return !max || d <= max; }).map(function (d) { return '<option value="' + d + '"' + (d === cur ? ' selected' : '') + '>' + HS.dayLabel(d, true) + '</option>'; }).join('');
    };
    var html = '';
    if (S.mode === 'compare') {
      html = '<label>比べる日（古い日）<select id="st-a">' + opts(S.a, S.b) + '</select></label><span class="arrow">→</span><label>新しい日<select id="st-b">' + opts(S.b) + '</select></label>' +
        '<div class="presets"><button type="button" class="btn-mini" data-ago="1">前日と比べる</button><button type="button" class="btn-mini" data-ago="7">7日前と</button><button type="button" class="btn-mini" data-ago="30">30日前と</button></div>';
    } else {
      var i = S.days.indexOf(S.b);
      html = '<button type="button" class="btn-mini" id="st-prev"' + (i <= 0 ? ' disabled' : '') + '>◀ 前の日</button><label class="sr-only" for="st-b">日付</label><select id="st-b">' + opts(S.b) + '</select><button type="button" class="btn-mini" id="st-next"' + (i >= S.days.length - 1 ? ' disabled' : '') + '>次の日 ▶</button>';
    }
    $('st-days').innerHTML = html;
  }
  function renderMovers() {
    var box = $('st-movers');
    if (!metricIsDiff() && !(S.mode === 'total' && hasDiff())) { box.hidden = true; return; }
    var all = [];
    ['prefix', 'quality', 'plus', 'weapon'].forEach(function (c) {
      rows(c).forEach(function (r) { if (r.diff != null) all.push({ cat: c, key: r.key, label: r.label, diff: r.diff }); });
    });
    var ups = all.filter(function (r) { return r.diff > 0; }).sort(function (a, b) { return b.diff - a.diff; }).slice(0, 3);
    var downs = all.filter(function (r) { return r.diff < 0; }).sort(function (a, b) { return a.diff - b.diff; }).slice(0, 3);
    var item = function (r) { return '<li><span class="tg">' + HS.esc(catName(r.cat)) + '</span> ' + HS.esc(r.label) + ' <b class="' + (r.diff > 0 ? 'up' : 'down') + '">' + HS.signed(r.diff) + '</b></li>'; };
    box.hidden = false;
    box.innerHTML = '<h3>' + (S.mode === 'compare' ? HS.dayLabel(S.a) + ' → ' + HS.dayLabel(S.b) : HS.dayLabel(S.a) + ' → ' + HS.dayLabel(S.b)) + ' でいちばん動いた項目</h3>' +
      '<div class="mv"><div><h4>▲ 増えた</h4><ol>' + (ups.length ? ups.map(item).join('') : '<li class="dz">なし</li>') + '</ol></div><div><h4>▼ 減った</h4><ol>' + (downs.length ? downs.map(item).join('') : '<li class="dz">なし</li>') + '</ol></div></div>';
  }
  function renderRecord() {
    $('st-main').hidden = true; $('st-record').hidden = false; $('st-chart').hidden = true; $('st-pages').hidden = true; $('st-movers').hidden = true;
    var M = [['total_waves', '累計 wave数'], ['total_kills', '累計 キル数'], ['total_score', '累計 スコア'], ['deepest_wave', '最深 wave']];
    var html = '<div class="rec-grid">';
    M.forEach(function (m) {
      var v = recVal(S.b, m[0]), p = S.a ? recVal(S.a, m[0]) : null;
      var r = { diff: p == null ? null : v - p, pct: p > 0 ? (v - p) / p * 100 : null };
      html += '<button type="button" class="rec-card' + (S.rec === m[0] ? ' on' : '') + '" data-rec="' + m[0] + '"><span>' + m[1] + '</span><b>' + HS.num(v) + '</b><small>' + HS.short(v) + '</small><em>' + diffHtml(r) + '</em></button>';
    });
    html += '</div><p class="rep-note">最深waveは、全員の中でいちばん深い記録です。これまでの記録を上回らない限り更新されません。他の3つは、全員の累計の合計です。</p>';
    var days = S.days.slice(-60), vals = days.map(function (d) { return recVal(d, S.rec); });
    if (metricIsDiff() && S.rec !== 'deepest_wave') vals = vals.map(function (v, i) { return i === 0 ? null : v - vals[i - 1]; });
    var title = (metricIsDiff() && S.rec !== 'deepest_wave' ? '1日ごとの増え方: ' : '推移: ') + HS.RECORD_JA[S.rec];
    html += '<h3 class="rec-h">' + HS.esc(title) + '</h3>' + (days.length > 1 ? HS.charts.line(days, [{ name: HS.RECORD_JA[S.rec], values: vals, color: '#ff7fae' }], { aria: title, zero: S.rec === 'deepest_wave' ? false : true }) : '<p class="ch-empty">推移を表示するには、2日分以上の集計が必要です。</p>');
    $('st-record').innerHTML = html;
  }

  // ---------------------------------------------------------------- 操作
  document.addEventListener('click', function (e) {
    var t = e.target.closest('[data-mode],[data-cat],[data-chart],[data-page],[data-rec],[data-ago],.ch-item[data-key],#st-prev,#st-next');
    if (!t || !S.days.length) return;
    if (t.dataset.mode) { S.mode = t.dataset.mode; S.page = 0; }
    else if (t.dataset.cat) { S.cat = t.dataset.cat; S.page = 0; S.sel = null; }
    else if (t.dataset.chart) S.chart = t.dataset.chart;
    else if (t.dataset.page != null) { S.page = +t.dataset.page; S.sel = null; }
    else if (t.dataset.rec) S.rec = t.dataset.rec;
    else if (t.dataset.ago) { var target = HS.dayAdd(S.b, -(+t.dataset.ago)); S.a = nearestOnOrBefore(target) === S.b ? prevDay(S.b) : nearestOnOrBefore(target); }
    else if (t.id === 'st-prev') S.b = prevDay(S.b) || S.b;
    else if (t.id === 'st-next') S.b = S.days[S.days.indexOf(S.b) + 1] || S.b;
    else if (t.dataset.key) S.sel = t.dataset.key;
    render();
  });
  document.addEventListener('keydown', function (e) {
    if ((e.key === 'Enter' || e.key === ' ') && e.target.classList && e.target.classList.contains('ch-item') && e.target.dataset.key) { e.preventDefault(); S.sel = e.target.dataset.key; render(); }
  });
  document.addEventListener('change', function (e) {
    if (e.target.id === 'st-b') { S.b = e.target.value; render(); }
    if (e.target.id === 'st-a') { S.a = e.target.value; render(); }
  });

  // ---------------------------------------------------------------- 読み込み
  function showMsg(text, isErr) { var m = $('st-msg'); m.textContent = text; m.className = 'rep-msg' + (isErr ? ' err' : ''); m.hidden = !text; }
  HS.call('GET', '/v1/stats/series?n=400').then(function (j) {
    S.snaps = j.snapshots || [];
    S.snaps.forEach(function (s) { S.by[s.day] = s; });
    S.days = S.snaps.map(function (s) { return s.day; });
    $('st-loading').hidden = true;
    if (!S.days.length) { showMsg('まだ集計がありません。集計は毎日 日本時間の午前2時10分に作られます。', false); return; }
    showMsg('', false);
    $('st-app').hidden = false;
    S.b = S.days[S.days.length - 1];
    render();
  }, function (err) { $('st-loading').hidden = true; showMsg(err.message, true); });
})();
