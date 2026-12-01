/*
  はらぺこskip 共通 (記録ページ・マイページ・広場で使います)
  ・名前の表 (アプリの表と同じ) ・サーバーの場所の読み取り (server.json) ・数字の表示 ・小さな道具
*/
(function (root) {
  'use strict';
  var HS = root.HS = root.HS || {};

  HS.PREFIX_JA = {
    kensin: '献身の', yamifuriharau: '闇をふり払う', syuuen: '終焉の', daisyou: '代償の', unmei: '運命の', hikariyobisamasu: '光を呼び覚ます', zetubouaragau: '絶望に抗う',
    inisie: '古の', jouka: '浄化の', hangyaku: '反逆の', wasuresarare: '忘れ去られた', kyoufu: '恐怖の', syokuzai: '贖罪の', majogorosi: '魔女殺しの', kuukai: '空海の',
    bannou: '万能の', saikonisiawase: '最高に幸せな', kakusei: '覚醒の', gainen: '概念の', megami: '女神の', yumekibou: '夢と希望の', madan: '魔弾の', eien: '永遠の',
    watasinosaikyou: 'わたしの最高の', kyuusai: '救済の', saigoninokotta: '最後に残った', enkan: '円環の', kiseki: '奇跡の', vswarupuru: '対ワルプルギス', syunsatu: '瞬殺の',
    tyoudokyu: '超弩級の', aijou: '愛情の', mugennni: '無限に有限の', mitibiki: '導きの', hukkatu: '復活の', zuttoissyo: 'ずっと一緒の', 'ti-zuiri': 'チーズ入りの',
    keiyaku: '契約の', jikuu: '時空の', jissyuunen: '十周年の', eigaka: '映画公開中の', uwasa: 'うわさの'
  };
  HS.QUALITY_JA = { magical: 'マジカル', ultimate: 'アルティメット' };
  HS.WEAPON_JA = {
    pistol: 'ピストル', musket: 'マスケット銃', minimi: 'ミニミ', rosebow: 'ローズボウ', blackbow: 'ブラックボウ', tiro_finale: 'ティロフィナーレ', crossbow: 'クロスボウ',
    extinguisher: '消火器', pipebomb: 'パイプ爆弾', rocketlauncher: 'ロケットランチャー', movehorn: 'モベホーン', golfclub: 'ゴルフクラブ', metalbat: '金属バット',
    saber: 'サーベル', spear: 'スピア', punch: 'パンチ'
  };
  HS.PLUS_JA = {};
  for (var i = 0; i <= 9; i++) HS.PLUS_JA['plus' + i] = '+' + i;
  HS.RECORD_JA = { total_waves: '累計 wave数', total_kills: '累計 キル数', total_score: '累計 スコア', deepest_wave: '最深 wave' };

  /** 分類ごとの { key: 日本語名 } */
  HS.NAMES = { prefix: HS.PREFIX_JA, quality: HS.QUALITY_JA, plus: HS.PLUS_JA, weapon: HS.WEAPON_JA, record: HS.RECORD_JA };

  // ---------------------------------------------------------------- サーバーの場所
  var apiPromise = null;
  HS.api = function () {
    if (!apiPromise) {
      apiPromise = fetch('server.json', { cache: 'no-store' }).then(function (r) { return r.json(); }).then(function (j) {
        var a = String((j && j.api) || '').replace(/\/+$/, '');
        if (!/^https:\/\/[^/]+$/.test(a)) throw new Error('サーバーはまだ準備中です (server.json に場所が書かれていません)');
        return a;
      });
      apiPromise.catch(function () { apiPromise = null; });
    }
    return apiPromise;
  };
  /** サーバーを呼ぶ。失敗したら { message, code, status } を投げる (message は、そのまま利用者に見せられる文) */
  HS.call = function (method, path, body, headers) {
    return HS.api().then(function (api) {
      var opt = { method: method, headers: Object.assign({}, headers || {}), cache: 'no-store' };
      if (body !== undefined && body !== null) { opt.body = JSON.stringify(body); opt.headers['Content-Type'] = 'application/json'; }
      return fetch(api + path, opt);
    }).then(function (res) {
      return res.json().catch(function () { return { ok: false, error: 'bad_response' }; }).then(function (j) {
        if (!res.ok || !j || j.ok === false) {
          var e = new Error((j && j.message) || 'サーバーからの返事が正しくありません (' + res.status + ')');
          e.code = (j && j.error) || 'error'; e.status = res.status;
          throw e;
        }
        return j;
      });
    }, function (err) {
      var e = new Error(err && /準備中/.test(err.message || '') ? err.message : 'サーバーにつながりませんでした。通信できる状態か確かめて、しばらくしてからもう一度どうぞ。');
      e.code = 'offline'; e.status = 0;
      throw e;
    });
  };
  HS.imgUrl = function (path) { return HS.api().then(function (a) { return a + path; }); };

  // ---------------------------------------------------------------- 表示
  HS.esc = function (s) {
    return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; });
  };
  /** 3桁区切り */
  HS.num = function (n) { return n == null ? '–' : Number(n).toLocaleString('ja-JP'); };
  /** 短い表示: 12,345 → 1.2万 / 1億2,000万 → 1.2億 */
  HS.short = function (n) {
    n = Number(n) || 0;
    var a = Math.abs(n), s = n < 0 ? '-' : '';
    if (a >= 1e12) return s + (a / 1e12).toFixed(a >= 1e13 ? 0 : 1).replace(/\.0$/, '') + '兆';
    if (a >= 1e8) return s + (a / 1e8).toFixed(a >= 1e9 ? 0 : 1).replace(/\.0$/, '') + '億';
    if (a >= 1e4) return s + (a / 1e4).toFixed(a >= 1e5 ? 0 : 1).replace(/\.0$/, '') + '万';
    return s + Math.round(a).toLocaleString('ja-JP');
  };
  HS.signed = function (n) { n = Number(n) || 0; return (n > 0 ? '+' : n < 0 ? '−' : '±') + HS.num(Math.abs(n)); };
  /** 日付 2026-11-30 → 11/30(月) */
  HS.dayLabel = function (d, withYear) {
    var p = String(d).split('-');
    if (p.length !== 3) return d;
    var w = '日月火水木金土'[new Date(Date.UTC(+p[0], +p[1] - 1, +p[2])).getUTCDay()];
    return (withYear ? p[0] + '/' : '') + (+p[1]) + '/' + (+p[2]) + '(' + w + ')';
  };
  HS.dayAdd = function (d, n) {
    var p = d.split('-'), t = new Date(Date.UTC(+p[0], +p[1] - 1, +p[2] + n));
    return t.toISOString().slice(0, 10);
  };
  HS.timeLabel = function (sec) {
    var d = new Date(sec * 1000);
    return d.getFullYear() + '/' + (d.getMonth() + 1) + '/' + d.getDate() + ' ' + String(d.getHours()).padStart(2, '0') + ':' + String(d.getMinutes()).padStart(2, '0');
  };
  HS.PALETTE = ['#ff7fae', '#8d73d6', '#f3c969', '#46aee6', '#6fcf97', '#ff9f7a', '#c48be8', '#4fc3c3', '#f08ac0', '#a3b86c'];
})(window);
