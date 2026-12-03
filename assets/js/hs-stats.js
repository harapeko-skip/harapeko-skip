/*
  武器集計データベース (report.html)
  毎日 日本時間 2:10 に集計された「全員の累計」を、日ごとにさかのぼって見たり、日にちを比べたり、グラフで見たりします。
  数字はサーバーの /v1/stats/series から読みます。
*/
(function () {
  'use strict';
  var HS = window.HS, $ = function (id) { return document.getElementById(id); };
  var CAT_JA = { prefix: '接頭語', quality: 'クオリティ', plus: '補正値', weapon: '武器' };
  // 折れ線の10本の色 (10位ごとの10種類。隣り合っても見分けやすい色。明るい背景でも暗い背景でも読める中間の濃さ)
  var LINE_COLORS = ['#e6194b', '#3cb44b', '#4363d8', '#f58231', '#911eb4', '#17a2b8', '#e83e8c', '#9a6324', '#a3a300', '#6b7b8c'];
  var PAGE = 10;
  var S = { snaps: [], by: {}, days: [], mode: 'total', cat: 'prefix', chart: 'line', page: 0, sel: null, a: null, b: null };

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
    $('st-cards').innerHTML =
      card('集計した日', HS.dayLabel(S.b, true), '毎日 日本時間 2:10 に更新') +
      card('最深 wave', HS.num(recVal(S.b, 'deepest_wave')), '全員の中でいちばん深い記録', 'gold');
    seg('st-mode', [['total', 'その日の累計'], ['diff', '前日との増減'], ['compare', '日にちの比較']], S.mode, 'mode');
    renderDays();
    var warn = $('st-warn');
    var needDiff = (S.mode === 'diff' || S.mode === 'compare') && !hasDiff();
    warn.hidden = !needDiff;
    warn.textContent = needDiff ? '増減を表示するには、2日分以上の集計が必要です。いまは累計を表示しています。集計は毎日 2:10 に1日分ずつたまります。' : '';
    renderPanel();
    var list = rows(S.cat);
    var pages = Math.ceil(list.length / PAGE);
    if (S.sel && !list.some(function (r) { return r.key === S.sel; })) S.sel = null;
    if (S.sel) S.page = Math.floor((list.filter(function (r) { return r.key === S.sel; })[0].rank - 1) / PAGE);
    S.page = Math.max(0, Math.min(S.page, pages - 1));
    var cur = list.slice(S.page * PAGE, S.page * PAGE + PAGE);
    var sel = S.sel || (cur[0] && cur[0].key);
    seg('st-chart', [['line', '折れ線グラフ'], ['column', '縦グラフ'], ['pie', '円グラフ']], S.chart, 'chart');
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
    if (S.chart === 'column') chartHtml = HS.charts.vbar(items, { highlight: sel, rankStart: rankStart, aria: aria + ' 縦グラフ' });
    else if (S.chart === 'pie') {
      var pv = HS.charts.pie(items, { highlight: sel, centerTop: metricIsDiff() ? '増えた合計' : 'この' + cur.length + '項目', aria: aria + ' 円グラフ' });
      chartHtml = '<div class="pie-wrap">' + pv.svg + pv.legend + '</div>';
    } else {
      // 折れ線: このページの10種類を、それぞれ別の色で。日にちが進むほど個数が右上へ伸びる (増減の見方の時は、1日ごとの増え方)
      var labels = null, fmtV = metricIsDiff() ? HS.signed : HS.num;
      var ser = cur.map(function (r, i) {
        var sr = seriesFor(S.cat, r.key, S.b);
        labels = sr.days;
        var on = r.key === sel;
        return { name: r.label, values: sr.values, color: LINE_COLORS[i % LINE_COLORS.length], width: on ? 5.2 : 2.6, opacity: on ? 1 : 0.8, key: r.key, shown: r.metric };
      });
      // 選んだ線を最後に描く (いちばん手前に出す)
      ser.sort(function (x, y) { return (x.key === sel) - (y.key === sel); });
      chartHtml = (labels && labels.length > 1)
        ? '<div class="line-wrap">' + HS.charts.line(labels, ser, { aria: aria + ' 折れ線グラフ', h: 340 }) + '<ul class="pie-legend line-legend">' +
          cur.map(function (r, i) { return '<li class="ch-item' + (r.key === sel ? ' on' : '') + '" data-key="' + HS.esc(r.key) + '" tabindex="0"><i style="background:' + LINE_COLORS[i % LINE_COLORS.length] + '"></i><span>' + (rankStart + i) + '. ' + HS.esc(r.label) + '</span><b>' + fmtV(r.metric) + '</b></li>'; }).join('') + '</ul></div>'
        : '<p class="ch-empty">折れ線を表示するには、2日分以上の集計が必要です。集計は毎日 2:10 に1日分ずつたまります。</p>';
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
  function catName(c) { return CAT_JA[c] || c; }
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
  // ---------------------------------------------------------------- 記録のまとめ (アプリの「表示の変更」の画像に合わせた表示)
  var COLOR_FROM = 11;   // アプリと同じ: 最多の数がこの数以上のグループだけ、最多を赤・最少を青にする
  var GROUPS = {
    prefix: [
      ['Lv20', ['献身の', '闇をふり払う', '終焉の', '代償の', '運命の', '光を呼び覚ます', '絶望に抗う', '古の']],
      ['Lv25', ['浄化の', '反逆の', '忘れ去られた', '恐怖の', '贖罪の', '魔女殺しの', '空海の', '万能の', '最高に幸せな', '覚醒の']],
      ['Lv30', ['概念の', '女神の', '夢と希望の', '魔弾の', '永遠の', 'わたしの最高の', '救済の', '最後に残った', '円環の', '奇跡の', '対ワルプルギス', '瞬殺の', '超弩級の']],
      ['Lv35', ['愛情の', '無限に有限の', '導きの', '復活の', 'ずっと一緒の', 'チーズ入りの', '契約の', '時空の', '十周年の', '映画公開中の', 'うわさの']]
    ],
    weapon: [
      ['射撃', ['ピストル', 'マスケット銃', 'ミニミ', 'ローズボウ', 'ブラックボウ', 'ティロフィナーレ', 'クロスボウ']],
      ['爆発物', ['消火器', 'パイプ爆弾', 'ロケットランチャー', 'モベホーン']],
      ['近接', ['ゴルフクラブ', '金属バット', 'サーベル', 'スピア', 'パンチ']]
    ]
  };
  var REV = {};
  ['prefix', 'quality', 'weapon', 'plus'].forEach(function (c) {
    REV[c] = {}; Object.keys(HS.NAMES[c]).forEach(function (k) { REV[c][HS.NAMES[c][k]] = k; });
  });

  function renderPanel() {
    var B = S.by[S.b], A = metricIsDiff() ? S.by[S.a] : null, P = S.by[prevDay(S.b)] || null;
    var diffMode = !!A;
    function cnt(cat, name) {
      var k = REV[cat][name];
      var v = ((B[cat] || {})[k]) || 0;
      return diffMode ? v - (((A[cat] || {})[k]) || 0) : v;
    }
    function fmt(v) { return diffMode ? HS.signed(v) : HS.num(v); }
    function sum(vals) { return vals.reduce(function (a, b) { return a + b; }, 0); }
    // アプリと同じ色分け: 最多が11以上なら、最多を赤・最少を青 (全部同じ数なら色なし)
    function tones(vals) {
      var mx = Math.max.apply(null, vals), mn = Math.min.apply(null, vals);
      return vals.map(function (v) { return (mx < COLOR_FROM || mx === mn) ? '' : v === mx ? ' t-most' : v === mn ? ' t-least' : ''; });
    }
    function head(text, right, cls) { return '<div class="rp-h ' + (cls || '') + '"><span>' + HS.esc(text) + '</span><b>' + (right == null ? '' : HS.esc(right)) + '</b></div>'; }
    function rule() { return '<div class="rp-rule"></div>'; }
    function gap() { return '<div class="rp-gap"></div>'; }
    // 項目を2つずつ (左・右) 並べる。行は1つおきに薄い色
    function cells(cat, names) {
      var vals = names.map(function (n) { return cnt(cat, n); }), tn = tones(vals), h = '';
      for (var i = 0; i < names.length; i += 2) {
        h += '<div class="rp-r">';
        for (var k = i; k < i + 2; k++) {
          h += k < names.length ? '<span class="rp-c"><i>' + HS.esc(names[k]) + '</i><b class="' + tn[k].trim() + '">' + fmt(vals[k]) + '個</b></span>' : '<span class="rp-c"></span>';
        }
        h += '</div>';
      }
      return '<div class="rp-grid">' + h + '</div>';
    }
    function val(label, v, plain) { return '<div class="rp-r one"><span class="rp-c"><i>' + HS.esc(label) + '</i><b class="rp-v">' + (v == null ? '–' : plain ? HS.num(v) : fmt(v)) + '</b></span></div>'; }
    function rec(k) { return ((B.record || {})[k]) || 0; }
    function recDay(k) { return P ? rec(k) - (((P.record || {})[k]) || 0) : null; }   // 本日 = 選んだ日の累計 − 前の日の累計
    function recAcc(k) { return diffMode ? rec(k) - ((((A.record || {})[k])) || 0) : rec(k); }

    var prefixGroups = GROUPS.prefix.map(function (g) { return { t: g[0], names: g[1], total: sum(g[1].map(function (n) { return cnt('prefix', n); })) }; });
    var prefixTotal = sum(prefixGroups.map(function (g) { return g.total; }));
    var qNames = ['マジカル', 'アルティメット'], pNames = HS.PLUS_JA ? Object.keys(HS.PLUS_JA).map(function (k) { return HS.PLUS_JA[k]; }) : [];
    var weaponGroups = GROUPS.weapon.map(function (g) { return { t: g[0], names: g[1], total: sum(g[1].map(function (n) { return cnt('weapon', n); })) }; });

    // 1列目: ここまでの記録 / 累計の獲得武器情報 の頭 / Lv20
    var c1 = gap() + head('ここまでの記録', null, 'sec') +
      val('本日の合計wave数', recDay('total_waves'), true) + val('本日の合計キル数', recDay('total_kills'), true) + val('本日の合計スコア数', recDay('total_score'), true) + gap() +
      val('累計のwave数', recAcc('total_waves')) + val('累計のキル数', recAcc('total_kills')) + val('累計のスコア数', recAcc('total_score')) + val('最深wave数', rec('deepest_wave'), true) + gap() +
      head('累計の獲得武器情報', '計 ' + fmt(prefixTotal) + '個', 'sec') + head('接頭語', null, 'sub') +
      head(prefixGroups[0].t, fmt(prefixGroups[0].total) + '個', 'sub') + cells('prefix', prefixGroups[0].names);
    // 2列目: Lv25 / Lv30 / Lv35
    var c2 = '';
    for (var g = 1; g < 4; g++) c2 += (g > 1 ? rule() : '') + head(prefixGroups[g].t, fmt(prefixGroups[g].total) + '個', 'sub') + cells('prefix', prefixGroups[g].names);
    // 3列目: クオリティ / 補正値 / 武器
    var c3 = head('クオリティ', '合計 ' + fmt(sum(qNames.map(function (n) { return cnt('quality', n); }))) + '個', 'sub') + cells('quality', qNames) + gap() + rule() +
      head('補正値', '合計 ' + fmt(sum(pNames.map(function (n) { return cnt('plus', n); }))) + '個', 'sub') + cells('plus', pNames) + rule() + gap() +
      head('武器', '合計 ' + fmt(sum(weaponGroups.map(function (w) { return w.total; }))) + '個', 'sub');
    weaponGroups.forEach(function (w, i) { c3 += (i ? rule() : '') + head(w.t, fmt(w.total) + '個', 'sub') + cells('weapon', w.names); });

    $('st-cap').textContent = diffMode ? HS.dayLabel(S.a, true) + ' → ' + HS.dayLabel(S.b, true) + ' の増減（累計の項目は、増えた分）' : HS.dayLabel(S.b, true) + ' までの記録';
    $('st-panel').innerHTML = '<div class="rp-col">' + c1 + '</div><div class="rp-col">' + c2 + '</div><div class="rp-col">' + c3 + '</div>';
  }

  // ---------------------------------------------------------------- 操作
  document.addEventListener('click', function (e) {
    var t = e.target.closest('[data-mode],[data-chart],[data-page],[data-ago],.ch-item[data-key],#st-prev,#st-next');
    if (!t || !S.days.length) return;
    if (t.dataset.mode) { S.mode = t.dataset.mode; S.page = 0; }
    else if (t.dataset.chart) S.chart = t.dataset.chart;
    else if (t.dataset.page != null) { S.page = +t.dataset.page; S.sel = null; }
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
