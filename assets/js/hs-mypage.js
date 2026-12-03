/*
  マイページ (mypage.html)
  アプリの「報告」ボタンが、10分だけ有効な合言葉つきでこのページを開きます (…/mypage.html#t=合言葉)。
  合言葉を入場券(1時間)に引き換えて、自分のスクリーンショットを見たり、最新の1枚を公開したりします。
  IDはアドレスに出ません。入場券はこのタブだけに覚えます (sessionStorage)。
*/
(function () {
  'use strict';
  var HS = window.HS, $ = function (id) { return document.getElementById(id); };
  var KEY = 'hs-my-session';
  var token = '', me = null, blobUrls = [];

  function msg(text, kind) { var m = $('my-msg'); m.textContent = text || ''; m.className = 'rep-msg' + (kind ? ' ' + kind : ''); m.hidden = !text; }
  function auth() { return { Authorization: 'Bearer ' + token }; }
  function getSaved() { try { var v = JSON.parse(sessionStorage.getItem(KEY) || 'null'); if (v && v.token && v.until > Date.now()) return v.token; } catch (e) {} return ''; }
  function save(t, sec) { try { sessionStorage.setItem(KEY, JSON.stringify({ token: t, until: Date.now() + sec * 1000 - 5000 })); } catch (e) {} }
  function forget() { try { sessionStorage.removeItem(KEY); } catch (e) {} }

  function expired(err) {
    forget(); token = '';
    $('my-app').hidden = true;
    msg(err.message || 'このページの有効期限が切れました。アプリの「報告」ボタンをもう一度押してください。', 'err');
    $('my-closed').hidden = false;
  }
  function fail(err) {
    if (err.code === 'session_expired' || err.code === 'ticket_expired') return expired(err);
    msg(err.message, 'err');
  }

  // ---------------------------------------------------------------- 入場
  function start() {
    var m = /[#&]t=([0-9a-f]{12,64})/.exec(location.hash || '');
    if (m) {
      history.replaceState(null, '', location.pathname + location.search);   // 合言葉をアドレスから消す
      msg('マイページを開いています…', '');
      HS.call('POST', '/v1/session', { ticket: m[1] }).then(function (j) { token = j.session; save(token, j.expires_in); load(); }, function (err) {
        var t = getSaved();
        if (t && err.code === 'ticket_expired') { token = t; load(); return; }   // 開き直し (合言葉は使用済みだが、入場券は残っている)
        fail(err);
      });
      return;
    }
    var s = getSaved();
    if (s) { token = s; load(); return; }
    $('my-closed').hidden = false;
  }

  // ---------------------------------------------------------------- 内容
  function load(keepMsg) {
    return HS.call('POST', '/v1/me', {}, auth()).then(function (j) { me = j; if (keepMsg !== true) msg('', ''); $('my-closed').hidden = true; $('my-app').hidden = false; render(); }, fail);
  }
  function fetchImg(sid) {
    return HS.api().then(function (api) { return fetch(api + '/v1/me/img?sid=' + sid, { headers: auth(), cache: 'no-store' }); }).then(function (r) {
      if (r.status === 401) { var e = new Error('マイページの有効期限（1時間）が切れました。アプリの「報告」ボタンをもう一度押して、開き直してください。'); e.code = 'session_expired'; throw e; }
      if (!r.ok) throw new Error('画像を読み込めませんでした。');
      return r.blob();
    }).then(function (b) { var u = URL.createObjectURL(b); blobUrls.push(u); return u; });
  }
  function setImg(img, sid) { fetchImg(sid).then(function (u) { img.src = u; }, function (err) { if (err.code === 'session_expired') expired(err); else img.alt = '読み込めませんでした'; }); }

  function render() {
    blobUrls.forEach(function (u) { URL.revokeObjectURL(u); }); blobUrls = [];
    var shots = me.shots || [];
    var latest = shots[0];
    var box = $('my-latest');
    if (!latest) {
      box.innerHTML = '<h2>最新の画像</h2><p class="bbs-status">まだ画像がありません。アプリの「表示の変更」を開いて「報告」を押すと、いまの画面が送られて、ここに表示されます。</p>';
    } else {
      box.innerHTML = '<h2>最新の画像 <span class="tg new">NEW</span></h2><div class="my-big"><a class="my-bigimg" id="my-bigimg" href="#"><img id="my-img-latest" alt="最新のスクリーンショット"></a>' +
        '<div class="my-side"><dl><dt>送った日時</dt><dd>' + HS.timeLabel(latest.created_at) + '</dd><dt>大きさ</dt><dd>' + latest.w + '×' + latest.h + '（' + Math.round(latest.size / 1024) + 'KB）</dd></dl>' +
        (latest.gid ? '<p class="my-ok">✔ 公開中です</p>' : '<button class="btn btn-primary" id="my-publish" type="button">公開する</button><p class="rep-note">公開のお礼 ' + me.reward.amount + 'WM（1日1回）' + (me.reward.done_today ? '。今日はもう受け取りました（公開はできます）。' : '。') + '</p>') +
        '<button class="btn-mini del" data-del="' + latest.sid + '" type="button">この画像を削除</button></div></div>';
      setImg($('my-img-latest'), latest.sid);
    }
    var others = shots.slice(1);
    $('my-others').hidden = !others.length;
    $('my-thumbs').innerHTML = others.map(function (s) {
      return '<figure class="my-th"><img data-sid="' + s.sid + '" alt="前のスクリーンショット"><figcaption>' + HS.timeLabel(s.created_at) + (s.gid ? ' ・公開中' : '') + '<button class="btn-mini del" data-del="' + s.sid + '" type="button">削除</button></figcaption></figure>';
    }).join('');
    Array.prototype.forEach.call(document.querySelectorAll('#my-thumbs img[data-sid]'), function (im) { setImg(im, im.dataset.sid); });
    // 公開中
    var pubs = me.gallery || [];
    $('my-pub').hidden = !pubs.length;
    $('my-pubs').innerHTML = pubs.map(function (g) {
      return '<figure class="my-th"><img data-gid="' + g.gid + '" alt="公開中のスクリーンショット"><figcaption>' + HS.timeLabel(g.created_at) + (g.hidden ? ' ・通報で隠れています' : '') + '<button class="btn-mini del" data-unpub="' + g.gid + '" type="button">取り下げる</button></figcaption></figure>';
    }).join('');
    HS.api().then(function (api) { Array.prototype.forEach.call(document.querySelectorAll('#my-pubs img[data-gid]'), function (im) { im.src = api + '/v1/gallery/img/' + im.dataset.gid; }); });
    // 自分の数字
    var st = $('my-stats');
    if (me.mine) {
      var sh = me.share || {};
      var pc = function (v) { return v == null ? '–' : v + '%'; };
      st.hidden = false;
      st.innerHTML = '<h2>最後に送った記録</h2><div class="st-cards">' +
        '<div class="st-card"><span>累計 wave数</span><b>' + HS.num(me.mine.total_waves) + '</b><small>みんなの ' + pc(sh.total_waves) + '</small></div>' +
        '<div class="st-card"><span>累計 キル数</span><b>' + HS.num(me.mine.total_kills) + '</b><small>みんなの ' + pc(sh.total_kills) + '</small></div>' +
        '<div class="st-card"><span>累計 スコア</span><b>' + HS.short(me.mine.total_score) + '</b><small>みんなの ' + pc(sh.total_score) + '</small></div>' +
        '<div class="st-card gold"><span>最深 wave</span><b>' + HS.num(me.mine.deepest_wave) + '</b><small>' + (me.share ? HS.dayLabel(sh.day) + ' 時点の割合' : '') + '</small></div></div>' +
        '<p class="rep-note">「みんなの○%」は、<a href="report.html">武器集計データベース</a>（' + (sh.day ? HS.dayLabel(sh.day, true) : '') + 'の集計）の合計に対する、あなたの割合です。</p>';
    } else st.hidden = true;
  }

  // ---------------------------------------------------------------- 操作
  var dlg = $('pub-dlg');
  document.addEventListener('click', function (e) {
    var t = e.target.closest('#my-publish,[data-del],[data-unpub],#my-bigimg');
    if (!t) return;
    if (t.id === 'my-bigimg') { e.preventDefault(); var im = $('my-img-latest'); if (im && im.src) window.open(im.src, '_blank'); return; }
    if (t.id === 'my-publish') {
      $('pub-reward').textContent = me.reward.amount; $('pub-agree').checked = false; $('pub-go').disabled = true;
      if (dlg.showModal) dlg.showModal(); else dlg.setAttribute('open', '');
      return;
    }
    if (t.dataset.del) {
      if (!confirm('この画像を削除します。よろしいですか？\n（公開した画像は、公開中のまま残ります。取り下げは「公開中の画像」から行います）')) return;
      t.disabled = true;
      HS.call('POST', '/v1/me/delete-shot', { sid: t.dataset.del }, auth()).then(load, function (err) { t.disabled = false; fail(err); });
    } else if (t.dataset.unpub) {
      if (!confirm('この画像の公開を取り下げます。よろしいですか？\n（すでにもらったお礼は、そのままです）')) return;
      t.disabled = true;
      HS.call('POST', '/v1/me/unpublish', { gid: t.dataset.unpub }, auth()).then(function () { msg('公開を取り下げました。', 'ok'); return load(true); }, function (err) { t.disabled = false; fail(err); });
    }
  });
  $('pub-agree').addEventListener('change', function () { $('pub-go').disabled = !this.checked; });
  $('pub-form').addEventListener('submit', function (e) {
    var v = e.submitter && e.submitter.value;
    if (v !== 'go') return;   // やめる: そのまま閉じる
    var latest = me.shots[0];
    if (!latest || !$('pub-agree').checked) { e.preventDefault(); return; }
    $('pub-go').disabled = true;
    HS.call('POST', '/v1/me/publish', { sid: latest.sid, agree: true }, auth()).then(function (j) {
      msg(j.reward.granted ? '公開しました。お礼の ' + j.reward.amount + 'WM は、アプリを起動していると受け取れます。' : '公開しました。（今日のお礼は、すでに受け取り済みです）', 'ok');
      return load(true);
    }, function (err) { fail(err); });
  });

  start();
})();
