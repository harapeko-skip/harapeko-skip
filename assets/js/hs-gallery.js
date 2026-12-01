/*
  スクリーンショット広場 (gallery.html)
  公開された画像 (メタデータは取り除いてあります) を新しい順に並べます。通報は3人で自動的に隠れます。
  「管理人用」は、サーバーの変数 ADMIN_KEY の合言葉を知っている人だけが、画像の削除・復活ができます。
*/
(function () {
  'use strict';
  var HS = window.HS, $ = function (id) { return document.getElementById(id); };
  var next = null, api = '', adminKey = '', busy = false;
  try { adminKey = sessionStorage.getItem('hs-gal-admin') || ''; } catch (e) {}

  function msg(text, kind) { var m = $('gal-msg'); m.textContent = text || ''; m.className = 'rep-msg' + (kind ? ' ' + kind : ''); m.hidden = !text; }
  function card(it) {
    return '<figure class="gal-card" data-gid="' + it.gid + '"><button type="button" class="gal-open" data-open="' + it.gid + '" aria-label="大きく見る"><img loading="lazy" src="' + api + '/v1/gallery/img/' + it.gid + '" alt="公開されたスクリーンショット" width="' + it.w + '" height="' + it.h + '"></button>' +
      '<figcaption><span>' + HS.dayLabel(it.day, true) + '</span>' +
      (adminKey ? '<button type="button" class="btn-mini del" data-admin-del="' + it.gid + '">削除</button>' : '<button type="button" class="btn-mini" data-complain="' + it.gid + '">通報</button>') + '</figcaption></figure>';
  }
  function load(more) {
    if (busy) return; busy = true;
    $('gal-status').hidden = false; $('gal-status').textContent = '読み込んでいます…'; $('gal-more').hidden = true;
    HS.api().then(function (a) { api = a; return HS.call('GET', '/v1/gallery' + (more && next ? '?before=' + next : '')); }).then(function (j) {
      busy = false;
      var g = $('gal');
      if (!more) g.innerHTML = '';
      g.insertAdjacentHTML('beforeend', j.items.map(card).join(''));
      next = j.next;
      $('gal-more').hidden = !j.more;
      $('gal-status').hidden = g.children.length > 0;
      if (!g.children.length) { $('gal-status').hidden = false; $('gal-status').textContent = 'まだ公開された画像がありません。'; }
      msg('', '');
    }, function (err) { busy = false; $('gal-status').hidden = true; msg(err.message, 'err'); });
  }
  function admin(action, extra) {
    return HS.call('POST', '/v1/admin', Object.assign({ key: adminKey, action: action }, extra || {}));
  }
  function loadHidden() {
    admin('list_hidden').then(function (j) {
      $('gal-hidden').hidden = false;
      $('gal-hidden-list').innerHTML = j.items.length ? j.items.map(function (r) {
        return '<li>' + HS.dayLabel(r.day, true) + '・通報 ' + r.complaints + '件 <button class="btn-mini" data-restore="' + r.gid + '" type="button">復活</button> <button class="btn-mini del" data-admin-del="' + r.gid + '" type="button">削除</button></li>';
      }).join('') : '<li>隠れている画像はありません。</li>';
    }, function (err) { msg(err.message, 'err'); });
  }

  document.addEventListener('click', function (e) {
    var t = e.target.closest('[data-open],[data-complain],[data-admin-del],[data-restore],#gal-more,#gal-admin,#gal-lb-x,#gal-lb');
    if (!t) return;
    if (t.dataset.open) { $('gal-lb-img').src = api + '/v1/gallery/img/' + t.dataset.open; $('gal-lb').hidden = false; return; }
    if (t.id === 'gal-lb-x' || (t.id === 'gal-lb' && e.target === t)) { $('gal-lb').hidden = true; return; }
    if (t.id === 'gal-more') { load(true); return; }
    if (t.dataset.complain) {
      if (!confirm('この画像を通報しますか？\n（3人から通報があると、自動で隠れます）')) return;
      t.disabled = true;
      HS.call('POST', '/v1/gallery/complain', { gid: t.dataset.complain }).then(function (j) {
        msg('通報しました。ありがとうございます。' + (j.hidden ? '（この画像は隠れました）' : ''), 'ok');
        if (j.hidden) { var c = document.querySelector('.gal-card[data-gid="' + t.dataset.complain + '"]'); if (c) c.remove(); }
      }, function (err) { t.disabled = false; msg(err.message, 'err'); });
      return;
    }
    if (t.id === 'gal-admin') {
      if (adminKey) { adminKey = ''; try { sessionStorage.removeItem('hs-gal-admin'); } catch (e2) {} $('gal-hidden').hidden = true; t.textContent = '管理人用'; load(false); return; }
      var k = prompt('管理人の合言葉を入れてください');
      if (!k) return;
      adminKey = k;
      admin('check').then(function () {
        try { sessionStorage.setItem('hs-gal-admin', k); } catch (e3) {}
        t.textContent = '管理人モードをやめる'; msg('管理人モードです。画像の「削除」が使えます。', 'ok'); load(false); loadHidden();
      }, function (err) { adminKey = ''; msg(err.message, 'err'); });
      return;
    }
    if (t.dataset.adminDel) {
      if (!confirm('この画像を削除します（元に戻せません）。よろしいですか？')) return;
      admin('delete_gallery', { gid: t.dataset.adminDel }).then(function () { msg('削除しました。', 'ok'); load(false); loadHidden(); }, function (err) { msg(err.message, 'err'); });
      return;
    }
    if (t.dataset.restore) {
      admin('restore_gallery', { gid: t.dataset.restore }).then(function () { msg('復活しました。', 'ok'); load(false); loadHidden(); }, function (err) { msg(err.message, 'err'); });
    }
  });
  document.addEventListener('keydown', function (e) { if (e.key === 'Escape') $('gal-lb').hidden = true; });

  if (adminKey) {
    admin('check').then(function () { $('gal-admin').textContent = '管理人モードをやめる'; loadHidden(); load(false); }, function () { adminKey = ''; try { sessionStorage.removeItem('hs-gal-admin'); } catch (e) {} load(false); });
  } else load(false);
})();
