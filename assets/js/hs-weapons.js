/*
  みんなのEDIT武器 (simulator.html)
  計算機で作ったEDIT武器(保存枠)を、公開の保管庫に登録し、みんなの武器を保存枠に読み込む。
  ・保存枠は、シミュレーター本体と同じブラウザの記録(localStorage の qbsim.slots.v1)。読み込みのあとにページを開き直して反映する。
  ・自分の登録は「削除キー」で消す。キーはこのブラウザに自動で保存する(別の端末からは、控えたキーで消せる)。
  ・管理者は、広場と同じ合言葉(ADMIN_KEY)で、編集・非表示・復活・削除・登録禁止ができる。
*/
(function () {
  'use strict';
  var HS = window.HS, $ = function (id) { return document.getElementById(id); };
  if (!HS || !$('wp')) return;
  var SLOTS_KEY = 'qbsim.slots.v1', MINE_KEY = 'hs.wp.mine', AUTHOR_KEY = 'hs.wp.author', ADMIN_SS = 'hs-gal-admin';
  var KIND = { melee: '近接', shoot: '射撃', blast: '爆発' };
  var KIND_BY_TRIGGER = { '登録する(近接)': 'melee', '登録する(射撃)': 'shoot', '登録する(爆発)': 'blast' };
  var adminKey = '', admNext = 0, single = '', singleKind = '', singleTitle = '', ddItems = null, seq = 0, CALC = null, calcP = null;
  try { adminKey = sessionStorage.getItem(ADMIN_SS) || ''; } catch (e) {}

  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function msg(text, kind) { var m = $('wp-msg'); m.textContent = text || ''; m.className = 'rep-msg' + (kind ? ' ' + kind : ''); m.hidden = !text; if (text) m.scrollIntoView({ block: 'nearest' }); }
  function dateOf(sec) { var d = new Date(sec * 1000); return d.getFullYear() + '/' + (d.getMonth() + 1) + '/' + d.getDate(); }
  function fmtKey(k) { return String(k).replace(/(.{5})(?=.)/g, '$1-').toUpperCase(); }

  // ---------------------------------------------------------------- このブラウザの記録
  function readSlots() { try { var o = JSON.parse(localStorage.getItem(SLOTS_KEY) || '{}'); return o && typeof o === 'object' && !Array.isArray(o) ? o : {}; } catch (e) { return {}; } }
  function readMine() { try { var a = JSON.parse(localStorage.getItem(MINE_KEY) || '[]'); return Array.isArray(a) ? a : []; } catch (e) { return []; } }
  function writeMine(a) { try { localStorage.setItem(MINE_KEY, JSON.stringify(a)); } catch (e) {} }
  function isEditSlot(s) { return s && typeof s === 'object' && s.custom && typeof s.custom === 'object' && s.edit_data; }
  function slotLabel(n, s) {
    if (!isEditSlot(s)) return n + ': ' + (s && s.weapon ? s.weapon + '(EDIT武器ではありません)' : '(空)');
    return n + ': ' + s.custom.name + '(' + (KIND[KIND_BY_TRIGGER[s.custom.trigger]] || '') + '・' + s.custom.weapon + ')';
  }

  // ---------------------------------------------------------------- タブ
  function showTab(name) {
    ['list', 'post', 'mine'].forEach(function (t) { $('wp-' + t).hidden = t !== name; });
    Array.prototype.forEach.call(document.querySelectorAll('.wp-tab'), function (b) { b.setAttribute('aria-selected', String(b.dataset.tab === name)); });
    if (name === 'post') fillPostSlots();
    if (name === 'mine') renderMine();
    if (name === 'list' && !$('wp-grid').children.length) loadList();
  }

  // ---------------------------------------------------------------- 一覧
  // 追加効果の名前と単位 (EDIT窓と同じ名前。pct=％、flat=そのままの数、数値は武器Lv0の値。表示は ×(武器Lv+1))
  var FX = { dmg: ['ダメージ', 1], range: ['射程', 1], aspd: ['攻撃速度', 1], ammo: ['装弾数', 1], crit: ['クリティカル率', 1], kb: ['ノックバック', 0], fatal: ['致命打', 1], reload: ['リロード速度', 1],
    mindmg: ['最小ダメージ', 0], maxdmg: ['最大ダメージ', 0], hpmax: ['QBの最大HP割合ダメージ', 1], hpcur: ['QBのHP割合ダメージ', 1], pierce: ['貫通', 0], mp: ['魔力', 0], mnd: ['精神', 0], agi: ['敏捷', 0], luck: ['幸運', 0] };
  function num(v) { return String(Math.round(v * 10000) / 10000); }
  function fxText(e, kind, lv) {
    var d = FX[e.k] || [e.k, 0], v = Math.round(e.v * (lv + 1) * 10000) / 10000, name = d[0];
    if (e.k === 'range' && kind === 'blast') name = '範囲';
    return '<li>' + esc(name) + ' <b>' + (v > 0 ? '+' : '') + num(v) + (d[1] ? '％' : '') + '</b></li>';
  }
  function isNew(sec) { return Date.now() / 1000 - sec < 86400; }
  // ---------------------------------------------------------------- 計算機の右の枠と同じ値 (補正込みのダメージ・射程・攻撃速度・装弾数)
  // 計算機(CalcEngine.BaseLines)と同じ式: 基本値に、EDITの追加効果(武器Lvで×(Lv+1))・クオリティ・接頭語の効果を足す。近接は、装弾数・貫通・攻撃速度の補正を無視し、リロード速度%を攻撃速度%に置き換える。
  var EUNIT = { dmg: 'pct', range: 'pct', aspd: 'pct', ammo: 'pct', reload: 'pct', mindmg: 'flat', maxdmg: 'flat' };
  function roundEven(x) { var f = Math.floor(x), d = x - f; return d < 0.5 ? f : d > 0.5 ? f + 1 : (f % 2 === 0 ? f : f + 1); }
  function trunc(x) { return x < 0 ? Math.ceil(x) : Math.floor(x); }
  function calcData() {
    if (!calcP) { calcP = fetch('assets/data/wp-calc.json').then(function (r) { if (!r.ok) throw new Error('data'); return r.json(); }).then(function (d) { CALC = d; return d; }); calcP.then(null, function () { calcP = null; }); }
    return calcP;
  }
  function calcStats(it) {
    var i = it.info || {};
    if (!CALC) return null;
    var wt = it.kind === 'melee' ? 'melee' : it.kind === 'blast' ? 'explosive' : 'ranged', m = {};
    function add(k, u, v) { var key = k + '|' + u; m[key] = (m[key] || 0) + v; }
    function get(k, u) { return m[k + '|' + u] || 0; }
    var mult = (i.lv || 0) + 1;
    (i.effects || []).forEach(function (e) { var u = EUNIT[e.k]; if (u && e.v !== 0) add(e.k, u, roundEven(e.v * mult * 10000) / 10000); });
    var q = CALC.quality[i.quality], p = CALC.prefix[i.prefix];
    ((q && q[i.qlv]) || []).forEach(function (e) { add(e[0], e[1], e[2]); });
    ((p && p[i.plv]) || []).forEach(function (e) { add(e[0], e[1], e[2]); });
    var dmgPct = get('dmg', 'pct'), mind = get('mindmg', 'flat'), maxd = get('maxdmg', 'flat'), rangePct = get('range', 'pct');
    var aspdPct = wt === 'melee' ? get('reload', 'pct') : get('aspd', 'pct'), ammoPct = wt === 'melee' ? 0 : get('ammo', 'pct');
    var dmin = Number(i.dmg_min), dmax = Number(i.dmg_max), mul = (100 + dmgPct) / 100, brand = dmax - dmin;
    var minDamage = Math.max(1, trunc(dmin * mul) + mind), randDamage = Math.max(0, trunc(brand * mul) - mind + maxd);
    var out = { dmg: trunc(minDamage) + '～' + trunc(minDamage + randDamage), range: String(trunc(roundEven(Number(i.range)) * (1 + rangePct / 100))) };
    var aspd = roundEven(Number(i.aspd)), denom = 100 + aspdPct, faspd = denom > 0 ? trunc(aspd * 100 / denom) : aspd, raw = Math.max(100, faspd);
    out.aspd = wt === 'melee' && raw < 300 ? '300 (' + raw + ')' : String(raw);
    out.ammo = (wt !== 'melee' && i.ammo != null) ? String(Math.max(1, trunc(roundEven(Number(i.ammo)) * (1 + ammoPct / 100)))) : null;
    return out;
  }
  function card(it) {
    var i = it.info || {}, mine = readMine().some(function (m) { return m.wid === it.wid; }), blast = it.kind === 'blast';
    var title = i.title || it.name;
    var cs = calcStats(it) || { dmg: '—', range: '—', aspd: '—', ammo: i.ammo != null ? '—' : null };
    var stats = '<p class="wp-stats"><span>ダメージ <b>' + esc(cs.dmg) + '</b></span><span>' + (blast ? '範囲' : '射程') + ' <b>' + esc(cs.range) + '</b></span><span>攻撃速度(ms) <b>' + esc(cs.aspd) + '</b></span>' +
      (cs.ammo != null ? '<span>装弾数 <b>' + esc(cs.ammo) + '</b></span>' : '') + '</p>';
    var fx = (i.effects && i.effects.length) ? '<ul class="wp-fx">' + i.effects.map(function (e) { return fxText(e, it.kind, i.lv); }).join('') + '</ul><p class="wp-fxnote">追加効果の値は、武器Lv' + esc(i.lv) + 'のとき(Lv0の値の' + (i.lv + 1) + '倍)です。</p>'
      : '<ul class="wp-fx"><li class="none">追加効果なし</li></ul>';
    return '<article class="wp-card" data-wid="' + esc(it.wid) + '"><h4><span class="wp-pill k-' + esc(it.kind) + '">' + esc(KIND[it.kind] || '') + '</span><span class="wp-title">' + esc(title) + '</span>' + (isNew(it.created_at) ? '<span class="wp-new">NEW</span>' : '') + '</h4>' +
      '<div class="wp-sub"><span>見た目 <b>' + esc(it.look) + '</b></span><span>武器Lv <b>' + esc(i.lv) + '</b></span><span>クオリティ <b>' + esc(i.quality) + '</b> Lv <b>' + esc(i.qlv) + '</b></span><span>接頭語 <b>' + esc(i.prefix) + '</b> Lv <b>' + esc(i.plv) + '</b></span><span>Lv合計 <b>+' + esc(i.total) + '</b></span></div>' +
      '<div class="wp-sec">能力値</div>' + stats + '<div class="wp-sec">追加効果</div>' + fx +
      (it.note ? '<p class="wp-note">ひとこと: ' + esc(it.note) + '</p>' : '') +
      '<div class="wp-meta">作者: ' + esc(it.author) + ' ／ 登録 ' + dateOf(it.created_at) + ' ／ 読み込み ' + esc(it.loads) + '回 ／ ID ' + esc(it.wid) + '</div>' +
      '<div class="wp-actions"><button class="btn-mini go" type="button" data-load="' + esc(it.wid) + '">読み込む</button>' +
      '<button class="btn-mini" type="button" data-copyname="' + esc(it.wid) + '" data-title="' + esc(title) + '">名前をコピー</button>' +
      '<button class="btn-mini" type="button" data-copylink="' + esc(it.wid) + '">リンクをコピー</button>' +
      '<button class="btn-mini" type="button" data-complain="' + esc(it.wid) + '">通報</button>' +
      (mine ? '<button class="btn-mini del" type="button" data-mydel="' + esc(it.wid) + '">削除</button>' : '') + '</div></article>';
  }
  function params() { return 'sort=' + encodeURIComponent($('wp-sort').value) + '&kind=' + encodeURIComponent($('wp-kind').value) + '&q=' + encodeURIComponent($('wp-q').value.trim()); }
  function setHash(wid) { try { history.replaceState(null, '', wid ? '#wp=' + wid : location.pathname + location.search); } catch (e) {} }
  // 登録された武器は、いつも1件だけを表示する。表示する1件は、プルダウンで選ぶ(最初は、並びの先頭の1件)。
  function getItems() {
    if (ddItems) return Promise.resolve(ddItems);
    return HS.call('GET', '/v1/weapons?compact=1&' + params()).then(function (j) { ddItems = j.items; return ddItems; });
  }
  function loadList() {
    var my = ++seq, st = $('wp-status');
    st.hidden = false; st.textContent = '読み込んでいます…'; $('wp-grid').innerHTML = '';
    getItems().then(function (items) {
      if (my !== seq) return;
      var cur = single ? items.filter(function (x) { return x.wid === single; })[0] : null;
      if (single && !cur) msg('この武器は、削除されたか、非表示になっています。', 'err');
      cur = cur || items[0];
      if (!cur) { setSingle('', '', ''); st.textContent = $('wp-q').value.trim() || $('wp-kind').value ? '該当する武器がありません。' : 'まだ登録された武器がありません。'; return; }
      setSingle(cur.wid, cur.kind, cur.title);
      return Promise.all([HS.call('GET', '/v1/weapons?wid=' + encodeURIComponent(cur.wid)), calcData().then(null, function () { msg('計算に使うデータを読み込めませんでした。', 'err'); })]).then(function (r) {
        if (my !== seq) return;
        var list = r[0].items;
        if (!list.length) { ddItems = null; single = ''; loadList(); return; }
        $('wp-grid').innerHTML = list.map(card).join('');
        st.hidden = true;
      });
    }).then(null, function (err) { if (my !== seq) return; st.hidden = true; msg(err.message, 'err'); });
  }

  // ---------------------------------------------------------------- 横長のプルダウン (登録されている武器を、すべて並べる。選ぶと、その1件を表示)
  function pillHtml(kind) { return '<span class="wp-pill k-' + esc(kind) + '">' + esc(KIND[kind] || '') + '</span>'; }
  function renderDdLabel() {
    $('wp-dd-label').innerHTML = single ? pillHtml(singleKind) + esc(singleTitle) : '読み込んでいます…';
  }
  function setSingle(wid, kind, title) {
    single = wid; singleKind = kind || ''; singleTitle = title || '';
    renderDdLabel();
  }
  function ddInvalidate() { ddItems = null; if (!$('wp-dd-list').hidden) closeDd(); }
  function closeDd(focusBtn) { $('wp-dd-list').hidden = true; $('wp-dd-btn').setAttribute('aria-expanded', 'false'); if (focusBtn) $('wp-dd-btn').focus(); }
  function renderDdList() {
    $('wp-dd-list').innerHTML = ddItems.length ? ddItems.map(function (x) { return '<li role="presentation"><button class="wp-dd-item" type="button" role="option" data-pick="' + esc(x.wid) + '" data-kind="' + esc(x.kind) + '" data-title="' + esc(x.title) + '" aria-selected="' + (x.wid === single) + '">' + pillHtml(x.kind) + esc(x.title) + '</button></li>'; }).join('') : '<li class="wp-dd-empty">該当する武器がありません。</li>';
  }
  function openDd() {
    var ul = $('wp-dd-list'), btn = $('wp-dd-btn');
    ul.hidden = false; btn.setAttribute('aria-expanded', 'true');
    var show = function () { renderDdList(); var sel = ul.querySelector('[aria-selected="true"]') || ul.querySelector('.wp-dd-item'); if (sel) { sel.focus({ preventScroll: true }); sel.scrollIntoView({ block: 'nearest' }); } };
    if (ddItems) { show(); return; }
    ul.innerHTML = '<li class="wp-dd-empty">読み込んでいます…</li>';
    getItems().then(function () { if (!ul.hidden) show(); }, function (err) { closeDd(); msg(err.message, 'err'); });
  }
  function pick(wid, kind, title) {
    closeDd(true);
    if (wid !== single) { setSingle(wid, kind, title); setHash(wid); loadList(); }
  }

  // ---------------------------------------------------------------- 読み込み (保存枠へ)
  function fillSlotSelect() {
    var sel = $('wp-slot'), keep = sel.value, slots = readSlots(), h = '';
    for (var n = 1; n <= 7; n++) h += '<option value="' + n + '">' + esc(slotLabel(n, slots[String(n)]).replace('(EDIT武器ではありません)', '(使用中)')) + '</option>';
    sel.innerHTML = h; if (keep) sel.value = keep;
  }
  function loadToSlot(wid) {
    var n = $('wp-slot').value, slots = readSlots(), old = slots[n];
    if (old && Object.keys(old).length && !confirm('枠' + n + ' には「' + (old.weapon || '武器') + '」が記録されています。上書きして読み込みますか？\n(上書きすると、元の記録は消えます。必要なら先に「記録を書き出し」で保存してください)')) return;
    HS.call('POST', '/v1/weapons/load', { wid: wid }).then(function (j) {
      slots = readSlots();
      slots[n] = j.slot;
      try { localStorage.setItem(SLOTS_KEY, JSON.stringify(slots, null, 2)); } catch (e) { msg('このブラウザには保存できませんでした(プライベートモードなど)。', 'err'); return; }
      alert('「' + j.name + '」(作者: ' + j.author + ')を、枠' + n + ' に読み込みました。\nページを開き直して、反映します。');
      location.reload();
    }, function (err) { msg(err.message, 'err'); });
  }

  // ---------------------------------------------------------------- 登録
  function fillPostSlots() {
    var sel = $('wp-post-slot'), keep = sel.value, slots = readSlots(), h = '', any = false;
    for (var n = 1; n <= 7; n++) { var s = slots[String(n)]; if (isEditSlot(s)) { any = true; h += '<option value="' + n + '">' + esc(slotLabel(n, s)) + '</option>'; } }
    sel.innerHTML = any ? h : '<option value="">(EDIT武器の枠がありません)</option>'; if (keep) sel.value = keep;
    try { if (!$('wp-author').value) $('wp-author').value = localStorage.getItem(AUTHOR_KEY) || ''; } catch (e) {}
    preview();
  }
  function preview() {
    var s = readSlots()[$('wp-post-slot').value], el = $('wp-preview');
    if (!isEditSlot(s)) { el.textContent = '計算機で「登録する」から武器を作り、Editで能力値を決めて、保存枠に記録してください。'; return; }
    var b = s.edit_data.base || {}, on = Object.keys(s.edit_data.options || {}).filter(function (k) { return s.edit_data.options[k].checked; }).length;
    el.innerHTML = '<b>' + esc(s.custom.name) + '</b>(' + esc(KIND[KIND_BY_TRIGGER[s.custom.trigger]] || '') + '・見た目: ' + esc(s.custom.weapon) + ')<br>ダメージ ' + esc(b.dmg_min) + '～' + esc(b.dmg_max) + ' ／ 射程 ' + esc(b.range) + ' ／ 攻撃速度 ' + esc(b.aspd) + ' ／ 追加効果 ' + on + '個 ／ 武器Lv ' + esc(s.weapon_lv);
  }
  function post() {
    var n = $('wp-post-slot').value, s = readSlots()[n];
    if (!isEditSlot(s)) { msg('登録する枠を選んでください。', 'err'); return; }
    if (!$('wp-agree').checked) { msg('公開の説明に同意してください。', 'err'); return; }
    var btn = $('wp-post-btn'); btn.disabled = true;
    var author = $('wp-author').value.trim();
    HS.call('POST', '/v1/weapons/post', { slot: s, author: author, note: $('wp-note').value.trim() }).then(function (j) {
      btn.disabled = false;
      try { localStorage.setItem(AUTHOR_KEY, author); } catch (e) {}
      var a = readMine(); a.unshift({ wid: j.wid, key: j.key, name: s.custom.name, t: Math.floor(Date.now() / 1000) }); writeMine(a);
      $('wp-key').textContent = fmtKey(j.key); $('wp-keyid').textContent = j.wid; $('wp-keybox').hidden = false;
      $('wp-keybox').scrollIntoView({ block: 'nearest' });
      msg('「' + s.custom.name + '」を登録しました。', 'ok'); $('wp-agree').checked = false; $('wp-grid').innerHTML = ''; ddInvalidate();
    }, function (err) { btn.disabled = false; msg(err.message, 'err'); });
  }

  // ---------------------------------------------------------------- 自分の登録・削除
  function renderMine() {
    var a = readMine(), ul = $('wp-mine-list');
    ul.innerHTML = a.length ? a.map(function (m) {
      return '<li><span class="grow"><b>' + esc(m.name) + '</b> ／ ' + dateOf(m.t) + '<br><small>ID: ' + esc(m.wid) + ' ／ 削除キー: <span data-keyshow="' + esc(m.wid) + '">●●●●●</span></small></span>' +
        '<button class="btn-mini" type="button" data-showkey="' + esc(m.wid) + '">キーを見る</button><button class="btn-mini del" type="button" data-mydel="' + esc(m.wid) + '">削除</button></li>';
    }).join('') : '<li>このブラウザで登録した武器はありません。</li>';
  }
  function doDelete(wid, key, done) {
    HS.call('POST', '/v1/weapons/delete', { wid: wid, key: key }).then(function () {
      writeMine(readMine().filter(function (m) { return m.wid !== wid; }));
      msg('削除しました。', 'ok'); if (done) done(); renderMine(); ddInvalidate(); if (single === wid) { single = ''; setHash(''); } $('wp-grid').innerHTML = ''; if (!$('wp-list').hidden) loadList();
    }, function (err) {
      msg(err.message, 'err');
      // 自分の一覧の武器が、すでにサーバーに無い(管理人が消した・別の端末で削除した)ときは、この一覧から外せる
      if (err.code === 'wrong_key' && readMine().some(function (m) { return m.wid === wid && m.key === key; }) &&
          confirm('サーバーに、この武器はもうありません(削除済みか、管理人が消しました)。この一覧から外しますか？')) {
        writeMine(readMine().filter(function (m) { return m.wid !== wid; })); renderMine();
      }
    });
  }

  // ---------------------------------------------------------------- 管理者
  function admin(action, extra) { return HS.call('POST', '/v1/admin', Object.assign({ key: adminKey, action: action }, extra || {})); }
  function admRow(r) {
    var i = r.info || {};
    return '<li class="' + (r.hidden ? 'hid' : '') + '" data-wid="' + esc(r.wid) + '"><span class="grow"><span class="wp-pill k-' + esc(r.kind) + '">' + esc(KIND[r.kind] || '') + '</span><b>' + esc(r.name) + '</b> ／ 作者 ' + esc(r.author) + ' ／ ' + esc(r.look) + ' ／ ダメ ' + esc(i.dmg_min) + '～' + esc(i.dmg_max) +
      '<br><small>' + esc(r.note || '(ひとこと無し)') + ' ／ ' + dateOf(r.created_at) + ' ／ 通報 ' + esc(r.complaints) + ' ／ 読み込み ' + esc(r.loads) + ' ／ 登録者 ' + esc(r.poster) + (r.hidden ? ' ／ <b>非表示</b>' : '') + '</small></span>' +
      '<button class="btn-mini" type="button" data-adm="edit" data-wid="' + esc(r.wid) + '">編集</button>' +
      (r.hidden ? '<button class="btn-mini" type="button" data-adm="restore" data-wid="' + esc(r.wid) + '">復活</button>' : '<button class="btn-mini" type="button" data-adm="hide" data-wid="' + esc(r.wid) + '">非表示</button>') +
      '<button class="btn-mini del" type="button" data-adm="delete" data-wid="' + esc(r.wid) + '">削除</button>' +
      '<button class="btn-mini del" type="button" data-adm="ban" data-wid="' + esc(r.wid) + '">この人を登録禁止</button></li>';
  }
  function admLoad(more) {
    if (!more) admNext = 0;
    admin('weapons_list', { filter: $('wp-adm-filter').value, offset: admNext }).then(function (j) {
      if (!more) $('wp-adm-list').innerHTML = '';
      $('wp-adm-list').insertAdjacentHTML('beforeend', j.items.map(admRow).join('') || (more ? '' : '<li>該当する武器はありません。</li>'));
      admNext = j.next; $('wp-adm-more').hidden = !j.more;
    }, function (err) { msg(err.message, 'err'); });
  }
  function admOn() { $('wp-admin').textContent = '管理者モードをやめる'; $('wp-admin-box').hidden = false; admLoad(false); }
  function admOff() { adminKey = ''; try { sessionStorage.removeItem(ADMIN_SS); } catch (e) {} $('wp-admin').textContent = '管理者用'; $('wp-admin-box').hidden = true; }

  // ---------------------------------------------------------------- クリック
  document.addEventListener('click', function (e) {
    if (!e.target.closest('#wp-dd')) closeDd();
    var t = e.target.closest('.wp-tab,#wp-dd-btn,.wp-dd-item,[data-copyname],[data-copylink],[data-load],[data-complain],[data-mydel],[data-showkey],[data-adm],#wp-post-btn,#wp-key-copy,#wp-del-btn,#wp-admin,#wp-adm-reload,#wp-adm-more,#wp-adm-bans,[data-unban]');
    if (!t || !$('wp').contains(t)) return;
    if (t.classList.contains('wp-tab')) { showTab(t.dataset.tab); return; }
    if (t.id === 'wp-dd-btn') { if ($('wp-dd-list').hidden) openDd(); else closeDd(); return; }
    if (t.classList.contains('wp-dd-item')) { pick(t.dataset.pick, t.dataset.kind, t.dataset.title); return; }
    if (t.dataset.copyname || t.dataset.copylink) {
      var text = t.dataset.copyname ? t.dataset.title : location.origin + location.pathname + '#wp=' + t.dataset.copylink;
      if (navigator.clipboard) navigator.clipboard.writeText(text).then(function () { msg((t.dataset.copyname ? '名前' : 'リンク') + 'をコピーしました。', 'ok'); }, function () { msg('コピーできませんでした。', 'err'); });
      else msg('このブラウザではコピーできません。', 'err');
      return;
    }
    if (t.id === 'wp-post-btn') { post(); return; }
    if (t.id === 'wp-key-copy') { var k = $('wp-key').textContent; if (navigator.clipboard) navigator.clipboard.writeText(k).then(function () { msg('削除キーをコピーしました。', 'ok'); }, function () { msg('コピーできませんでした。手で控えてください。', 'err'); }); return; }
    if (t.dataset.load) { loadToSlot(t.dataset.load); return; }
    if (t.dataset.complain) {
      if (!confirm('この武器を通報しますか？\n(3人から通報があると、自動で隠れます)')) return;
      HS.call('POST', '/v1/weapons/complain', { wid: t.dataset.complain }).then(function (j) {
        msg('通報しました。ありがとうございます。' + (j.hidden ? '(この武器は隠れました)' : ''), 'ok');
        if (j.hidden) { ddInvalidate(); if (single === t.dataset.complain) { single = ''; setHash(''); } loadList(); }
      }, function (err) { msg(err.message, 'err'); });
      return;
    }
    if (t.dataset.showkey) {
      var m = readMine().filter(function (x) { return x.wid === t.dataset.showkey; })[0], span = document.querySelector('[data-keyshow="' + t.dataset.showkey + '"]');
      if (m && span) span.textContent = fmtKey(m.key);
      return;
    }
    if (t.dataset.mydel) {
      var mm = readMine().filter(function (x) { return x.wid === t.dataset.mydel; })[0];
      if (!mm || !confirm('「' + mm.name + '」を削除します(元に戻せません)。よろしいですか？')) return;
      doDelete(mm.wid, mm.key);
      return;
    }
    if (t.id === 'wp-del-btn') {
      var w = $('wp-del-wid').value.trim(), key = $('wp-del-key').value.trim();
      if (!w || !key) { msg('武器IDと削除キーを入れてください。', 'err'); return; }
      if (!confirm('この武器を削除します(元に戻せません)。よろしいですか？')) return;
      doDelete(w, key, function () { $('wp-del-wid').value = ''; $('wp-del-key').value = ''; });
      return;
    }
    if (t.id === 'wp-admin') {
      if (adminKey) { admOff(); return; }
      var pw = prompt('管理者の合言葉を入れてください');
      if (!pw) return;
      adminKey = pw;
      admin('check').then(function () { try { sessionStorage.setItem(ADMIN_SS, pw); } catch (e2) {} msg('管理者モードです。', 'ok'); admOn(); }, function (err) { adminKey = ''; msg(err.message, 'err'); });
      return;
    }
    if (t.id === 'wp-adm-reload') { admLoad(false); return; }
    if (t.id === 'wp-adm-more') { admLoad(true); return; }
    if (t.id === 'wp-adm-bans') {
      var bl = $('wp-adm-banlist');
      admin('weapons_bans').then(function (j) {
        bl.hidden = false;
        bl.innerHTML = j.items.length ? j.items.map(function (b) { return '<li><span class="grow">登録者 ' + esc(b.poster) + ' ／ ' + dateOf(b.created_at) + '</span><button class="btn-mini" type="button" data-unban="' + esc(b.poster) + '">禁止を解く</button></li>'; }).join('') : '<li>登録を禁止している人はいません。</li>';
      }, function (err) { msg(err.message, 'err'); });
      return;
    }
    if (t.dataset.unban) { admin('weapons_unban', { poster: t.dataset.unban }).then(function () { msg('禁止を解きました。', 'ok'); $('wp-adm-bans').click(); }, function (err) { msg(err.message, 'err'); }); return; }
    if (t.dataset.adm) {
      var a = t.dataset.adm, id = t.dataset.wid;
      if (a === 'delete') { if (!confirm('この武器を削除します(元に戻せません)。よろしいですか？')) return; admin('weapons_delete', { wid: id }).then(function () { msg('削除しました。', 'ok'); admLoad(false); }, function (err) { msg(err.message, 'err'); }); return; }
      if (a === 'hide' || a === 'restore') { admin('weapons_' + a, { wid: id }).then(function () { msg(a === 'hide' ? '非表示にしました。' : '復活しました。', 'ok'); admLoad(false); }, function (err) { msg(err.message, 'err'); }); return; }
      if (a === 'ban') { if (!confirm('この登録者の武器をすべて削除し、これからの登録も禁止します。よろしいですか？')) return; admin('weapons_ban', { wid: id }).then(function (j) { msg('登録を禁止し、' + j.deleted + '件を削除しました。', 'ok'); admLoad(false); }, function (err) { msg(err.message, 'err'); }); return; }
      if (a === 'edit') {
        admin('weapons_view', { wid: id }).then(function (v) {
          var it = v.item, name = prompt('武器の名前(9文字まで)', it.name); if (name === null) return;
          var author = prompt('作者名(12文字まで)', it.author); if (author === null) return;
          var note = prompt('ひとこと(40文字まで。空で消去)', it.note); if (note === null) return;
          return admin('weapons_edit', { wid: id, name: name, author: author, note: note }).then(function () { msg('編集しました。', 'ok'); admLoad(false); });
        }).then(null, function (err) { msg(err.message, 'err'); });
      }
    }
  });
  ['wp-kind', 'wp-sort'].forEach(function (id) { $(id).addEventListener('change', function () { single = ''; setHash(''); ddInvalidate(); loadList(); }); });
  var qTimer = null;
  $('wp-q').addEventListener('input', function () { clearTimeout(qTimer); qTimer = setTimeout(function () { single = ''; setHash(''); ddInvalidate(); loadList(); }, 400); });
  $('wp-dd').addEventListener('keydown', function (e) {
    var items = Array.prototype.slice.call($('wp-dd-list').querySelectorAll('.wp-dd-item')), k = items.indexOf(document.activeElement);
    if (e.key === 'Escape' && !$('wp-dd-list').hidden) { e.preventDefault(); closeDd(true); }
    else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault();
      if ($('wp-dd-list').hidden) { openDd(); return; }
      var n = e.key === 'ArrowDown' ? Math.min(items.length - 1, k + 1) : Math.max(0, k - 1); if (items[n]) items[n].focus();
    }
  });
  $('wp-post-slot').addEventListener('change', preview);
  $('wp-adm-filter').addEventListener('change', function () { admLoad(false); });

  fillSlotSelect();
  window.addEventListener('focus', function () { fillSlotSelect(); if (!$('wp-post').hidden) fillPostSlots(); });
  var hm = /^#wp=([0-9a-f]{12,64})$/.exec(location.hash);
  if (hm) {   // 共有のリンクから開いたときは、その武器を表示する
    single = hm[1]; $('wp').scrollIntoView();
  }
  loadList();
  if (adminKey) admin('check').then(admOn, function () { admOff(); });
})();
