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
  var adminKey = '', next = 0, busy = false, admNext = 0;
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
    if (name === 'list' && !$('wp-grid').children.length) loadList(false);
  }

  // ---------------------------------------------------------------- 一覧
  function card(it) {
    var i = it.info || {}, mine = readMine().some(function (m) { return m.wid === it.wid; });
    var stats = '<p class="wp-stats"><span>ダメージ <b>' + esc(i.dmg_min) + '～' + esc(i.dmg_max) + '</b></span><span>射程 <b>' + esc(i.range) + '</b></span><span>攻撃速度 <b>' + esc(i.aspd) + '</b></span>' +
      (i.ammo != null ? '<span>装弾数 <b>' + esc(i.ammo) + '</b></span>' : '<span></span>') +
      '<span>武器Lv <b>' + esc(i.lv) + '</b></span><span>追加効果 <b>' + esc(i.opts) + '個</b></span></p>';
    return '<article class="wp-card" data-wid="' + esc(it.wid) + '"><h4><span class="wp-pill">' + esc(KIND[it.kind] || '') + '</span>' + esc(it.name) + '</h4>' +
      '<div class="wp-meta">見た目: ' + esc(it.look) + ' ／ ' + esc(i.quality) + ' ／ ' + esc(i.prefix) + '</div>' + stats +
      (it.note ? '<p class="wp-note">' + esc(it.note) + '</p>' : '') +
      '<div class="wp-meta">作者: ' + esc(it.author) + ' ／ ' + dateOf(it.created_at) + ' ／ 読み込み ' + esc(it.loads) + '回</div>' +
      '<div class="wp-actions"><button class="btn-mini go" type="button" data-load="' + esc(it.wid) + '">読み込む</button>' +
      '<button class="btn-mini" type="button" data-complain="' + esc(it.wid) + '">通報</button>' +
      (mine ? '<button class="btn-mini del" type="button" data-mydel="' + esc(it.wid) + '">削除</button>' : '') + '</div></article>';
  }
  function loadList(more) {
    if (busy) return; busy = true;
    var st = $('wp-status'); st.hidden = false; st.textContent = '読み込んでいます…'; $('wp-more').hidden = true;
    if (!more) { next = 0; $('wp-grid').innerHTML = ''; }
    var q = '?sort=' + encodeURIComponent($('wp-sort').value) + '&kind=' + encodeURIComponent($('wp-kind').value) + '&q=' + encodeURIComponent($('wp-q').value.trim()) + '&offset=' + next;
    HS.call('GET', '/v1/weapons' + q).then(function (j) {
      busy = false;
      $('wp-grid').insertAdjacentHTML('beforeend', j.items.map(card).join(''));
      next = j.next; $('wp-more').hidden = !j.more;
      st.hidden = $('wp-grid').children.length > 0;
      if (!$('wp-grid').children.length) st.textContent = 'まだ登録された武器がありません。';
    }, function (err) { busy = false; st.hidden = true; msg(err.message, 'err'); });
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
      msg('「' + s.custom.name + '」を登録しました。', 'ok'); $('wp-agree').checked = false; $('wp-grid').innerHTML = '';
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
      msg('削除しました。', 'ok'); if (done) done(); renderMine(); $('wp-grid').innerHTML = ''; if (!$('wp-list').hidden) loadList(false);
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
    return '<li class="' + (r.hidden ? 'hid' : '') + '" data-wid="' + esc(r.wid) + '"><span class="grow"><span class="wp-pill">' + esc(KIND[r.kind] || '') + '</span><b>' + esc(r.name) + '</b> ／ 作者 ' + esc(r.author) + ' ／ ' + esc(r.look) + ' ／ ダメ ' + esc(i.dmg_min) + '～' + esc(i.dmg_max) +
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
    var t = e.target.closest('.wp-tab,[data-load],[data-complain],[data-mydel],[data-showkey],[data-adm],#wp-more,#wp-post-btn,#wp-key-copy,#wp-del-btn,#wp-admin,#wp-adm-reload,#wp-adm-more,#wp-adm-bans,[data-unban]');
    if (!t || !$('wp').contains(t)) return;
    if (t.classList.contains('wp-tab')) { showTab(t.dataset.tab); return; }
    if (t.id === 'wp-more') { loadList(true); return; }
    if (t.id === 'wp-post-btn') { post(); return; }
    if (t.id === 'wp-key-copy') { var k = $('wp-key').textContent; if (navigator.clipboard) navigator.clipboard.writeText(k).then(function () { msg('削除キーをコピーしました。', 'ok'); }, function () { msg('コピーできませんでした。手で控えてください。', 'err'); }); return; }
    if (t.dataset.load) { loadToSlot(t.dataset.load); return; }
    if (t.dataset.complain) {
      if (!confirm('この武器を通報しますか？\n(3人から通報があると、自動で隠れます)')) return;
      HS.call('POST', '/v1/weapons/complain', { wid: t.dataset.complain }).then(function (j) {
        msg('通報しました。ありがとうございます。' + (j.hidden ? '(この武器は隠れました)' : ''), 'ok');
        if (j.hidden) { var c = document.querySelector('.wp-card[data-wid="' + t.dataset.complain + '"]'); if (c) c.remove(); }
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
  ['wp-kind', 'wp-sort'].forEach(function (id) { $(id).addEventListener('change', function () { loadList(false); }); });
  var qTimer = null;
  $('wp-q').addEventListener('input', function () { clearTimeout(qTimer); qTimer = setTimeout(function () { loadList(false); }, 400); });
  $('wp-post-slot').addEventListener('change', preview);
  $('wp-adm-filter').addEventListener('change', function () { admLoad(false); });

  fillSlotSelect();
  window.addEventListener('focus', function () { fillSlotSelect(); if (!$('wp-post').hidden) fillPostSlots(); });
  loadList(false);
  if (adminKey) admin('check').then(admOn, function () { admOff(); });
})();
