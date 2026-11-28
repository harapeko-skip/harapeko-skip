/*
  QBナビィ！ 報告ページ (report.html) ｖ1  (アプリ ｖ4.57 と対)

  アプリの「表示の変更」で「撮影」して保存した画像(PNG)を選ぶと、画像の中のメタデータ(暗号化された記録)を
  このブラウザの中だけで開いて表示します。「報告する」を押した時だけ、画像の中の文字(暗号のまま)がサーバーに送られます。
  画像そのものは送りません。サーバーの場所は server.json の api に書きます。
*/
(function (root) {
  'use strict';

  var KEYWORD = 'QBNaviReport';
  var KEY_CODE = 'ナビィスクリーン';
  var SALT = 'QBNavi.Screen.salt.v1';
  var ITERATIONS = 100000;

  // ---------------------------------------------------------------- 名前 (アプリの表と同じ)
  var PREFIX_JA = {
    kensin: '献身の', yamifuriharau: '闇をふり払う', syuuen: '終焉の', daisyou: '代償の', unmei: '運命の', hikariyobisamasu: '光を呼び覚ます', zetubouaragau: '絶望に抗う',
    inisie: '古の', jouka: '浄化の', hangyaku: '反逆の', wasuresarare: '忘れ去られた', kyoufu: '恐怖の', syokuzai: '贖罪の', majogorosi: '魔女殺しの', kuukai: '空海の',
    bannou: '万能の', saikonisiawase: '最高に幸せな', kakusei: '覚醒の', gainen: '概念の', megami: '女神の', yumekibou: '夢と希望の', madan: '魔弾の', eien: '永遠の',
    watasinosaikyou: 'わたしの最高の', kyuusai: '救済の', saigoninokotta: '最後に残った', enkan: '円環の', kiseki: '奇跡の', vswarupuru: '対ワルプルギス', syunsatu: '瞬殺の',
    tyoudokyu: '超弩級の', aijou: '愛情の', mugennni: '無限に有限の', mitibiki: '導きの', hukkatu: '復活の', zuttoissyo: 'ずっと一緒の', 'ti-zuiri': 'チーズ入りの',
    keiyaku: '契約の', jikuu: '時空の', jissyuunen: '十周年の', eigaka: '映画公開中の', uwasa: 'うわさの'
  };
  var QUALITY_JA = { magical: 'マジカル', ultimate: 'アルティメット' };
  var WEAPON_JA = {
    pistol: 'ピストル', musket: 'マスケット銃', minimi: 'ミニミ', rosebow: 'ローズボウ', blackbow: 'ブラックボウ', tiro_finale: 'ティロフィナーレ', crossbow: 'クロスボウ',
    extinguisher: '消火器', pipebomb: 'パイプ爆弾', rocketlauncher: 'ロケットランチャー', movehorn: 'モベホーン', golfclub: 'ゴルフクラブ', metalbat: '金属バット',
    saber: 'サーベル', spear: 'スピア', punch: 'パンチ'
  };
  var RECORD_ROWS = [
    ['today_waves', '本日の合計 wave数'], ['today_kills', '本日の合計 キル数'], ['today_score', '本日の合計 スコア'],
    ['total_waves', '累計 wave数'], ['total_kills', '累計 キル数'], ['total_score', '累計 スコア'], ['deepest_wave', '最深 wave'],
    ['today_kill_unread', '本日 キル数を読めなかった数'], ['today_score_unread', '本日 スコアを読めなかった数'],
    ['total_kill_unread', '累計 キル数を読めなかった数'], ['total_score_unread', '累計 スコアを読めなかった数']
  ];
  var FLAG_JA = {
    decrease_total_waves: '累計wave数が前回より減っています', decrease_total_kills: '累計キル数が前回より減っています', decrease_total_score: '累計スコアが前回より減っています',
    decrease_deepest_wave: '最深waveが前回より減っています', fast_waves: 'wave数の増え方がとても速いです', fast_kills: 'キル数の増え方がとても速いです'
  };

  // ---------------------------------------------------------------- PNG
  var crcTable = null;
  function crc32(bytes, start, end) {
    if (!crcTable) {
      crcTable = new Uint32Array(256);
      for (var n = 0; n < 256; n++) {
        var c = n;
        for (var k = 0; k < 8; k++) c = (c & 1) ? (0xEDB88320 ^ (c >>> 1)) : (c >>> 1);
        crcTable[n] = c >>> 0;
      }
    }
    var crc = 0xFFFFFFFF;
    for (var i = start; i < end; i++) crc = crcTable[(crc ^ bytes[i]) & 0xFF] ^ (crc >>> 8);
    return (crc ^ 0xFFFFFFFF) >>> 0;
  }

  /** PNG(Uint8Array)の中の QBNaviReport の文字を返す。無い・PNGでない・CRCが合わない時は null。 */
  function readPngText(bytes) {
    var sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    if (!bytes || bytes.length < 20) return null;
    for (var i = 0; i < 8; i++) if (bytes[i] !== sig[i]) return null;
    var view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    var pos = 8;
    while (pos + 12 <= bytes.length) {
      var len = view.getUint32(pos);
      if (pos + 12 + len > bytes.length) return null;
      var type = String.fromCharCode(bytes[pos + 4], bytes[pos + 5], bytes[pos + 6], bytes[pos + 7]);
      if (type === 'tEXt') {
        var kl = KEYWORD.length;
        var same = len > kl && bytes[pos + 8 + kl] === 0;
        for (var j = 0; same && j < kl; j++) same = bytes[pos + 8 + j] === KEYWORD.charCodeAt(j);
        if (same) {
          if (crc32(bytes, pos + 4, pos + 8 + len) !== view.getUint32(pos + 8 + len)) return null;
          var s = '';
          for (var q = pos + 9 + kl; q < pos + 8 + len; q++) s += String.fromCharCode(bytes[q]);
          return s;
        }
      }
      if (type === 'IEND') return null;
      pos += 12 + len;
    }
    return null;
  }

  // ---------------------------------------------------------------- 復号
  function b64ToBytes(s) {
    var bin = atob(s);
    var out = new Uint8Array(bin.length);
    for (var i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
    return out;
  }

  /** 画像の中の文字 {"v":..,"id":..,"data":..,"sig":..} から、記録(JSON)を取り出す。失敗したら Error。 */
  async function openText(text) {
    var outer;
    try { outer = JSON.parse(text); } catch (e) { throw new Error('画像の中のデータを読めませんでした'); }
    if (!outer || typeof outer.id !== 'string' || typeof outer.data !== 'string') throw new Error('このデータはQBナビィ！のものではありません');
    var enc = new TextEncoder();
    var base = await crypto.subtle.importKey('raw', enc.encode(KEY_CODE + '|' + outer.id), 'PBKDF2', false, ['deriveKey']);
    var key = await crypto.subtle.deriveKey({ name: 'PBKDF2', salt: enc.encode(SALT), iterations: ITERATIONS, hash: 'SHA-256' }, base, { name: 'AES-GCM', length: 256 }, false, ['decrypt']);
    var raw = b64ToBytes(outer.data);
    if (raw.length < 5 + 12 + 16 + 2 || raw[0] !== 0x51 || raw[1] !== 0x42 || raw[2] !== 0x4E || raw[3] !== 0x53 || raw[4] !== 1) throw new Error('このデータはQBナビィ！のものではありません');
    var ct = raw.slice(33), tag = raw.slice(17, 33);
    var joined = new Uint8Array(ct.length + tag.length);
    joined.set(ct, 0);
    joined.set(tag, ct.length);
    var plain;
    try {
      plain = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: raw.slice(5, 17), additionalData: raw.slice(0, 5), tagLength: 128 }, key, joined);
    } catch (e) {
      throw new Error('開けませんでした (書き換えられたか、壊れています)');
    }
    var inner = JSON.parse(new TextDecoder().decode(plain));
    return { outer: outer, inner: inner };
  }

  var api = { readPngText: readPngText, openText: openText, crc32: crc32, PREFIX_JA: PREFIX_JA, WEAPON_JA: WEAPON_JA, QUALITY_JA: QUALITY_JA };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  root.QBReport = api;
  if (typeof document === 'undefined') return;

  // ---------------------------------------------------------------- 画面
  var $ = function (id) { return document.getElementById(id); };
  var state = { text: null, id: null };

  function el(tag, cls, text) {
    var e = document.createElement(tag);
    if (cls) e.className = cls;
    if (text != null) e.textContent = text;
    return e;
  }
  function num(v) { return typeof v === 'number' ? v.toLocaleString('ja-JP') : String(v); }
  function localTime(iso) {
    var d = new Date(iso);
    return isNaN(d.getTime()) ? String(iso) : d.toLocaleString('ja-JP', { year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', second: '2-digit' });
  }
  function setMsg(id, text, kind) {
    var m = $(id);
    m.textContent = text || '';
    m.className = 'rep-msg' + (kind ? ' ' + kind : '');
  }
  function table(rows, head) {
    var t = el('table', 'rep-table');
    if (head) {
      var tr0 = el('tr');
      head.forEach(function (h) { tr0.appendChild(el('th', null, h)); });
      t.appendChild(tr0);
    }
    rows.forEach(function (r) {
      var tr = el('tr');
      r.forEach(function (c, i) { tr.appendChild(el(head || i > 0 ? 'td' : 'th', i > 0 && typeof c === 'string' && /^[\d,]+$/.test(c) ? 'num' : null, c)); });
      t.appendChild(tr);
    });
    return t;
  }
  function group(title, rows) {
    var d = el('details', 'rep-group');
    d.appendChild(el('summary', null, title));
    d.appendChild(table(rows));
    return d;
  }

  function showRecord(inner, outer) {
    var box = $('rep-result');
    box.textContent = '';
    box.appendChild(el('h2', null, 'この画像の記録'));
    var meta = [['撮影した時刻', localTime(inner.time_utc || inner.time)], ['アプリのID', outer.id], ['署名', outer.sig ? 'あり (アプリ ｖ4.57 以降で撮影した画像)' : 'なし (サーバーは受け付けません)']];
    box.appendChild(table(meta));
    var rec = inner.record || {};
    box.appendChild(el('h3', null, 'ここまでの記録'));
    box.appendChild(table(RECORD_ROWS.map(function (r) { return [r[1], num(rec[r[0]])]; })));
    box.appendChild(el('h3', null, '累計の獲得武器情報'));
    function rowsOf(obj, names, mapFn) {
      return Object.keys(obj || {}).map(function (k) { return [names[k] || k, num(mapFn ? mapFn(obj[k]) : obj[k])]; });
    }
    box.appendChild(group('接頭語', rowsOf(inner.prefix, PREFIX_JA)));
    box.appendChild(group('クオリティ', rowsOf(inner.quality, QUALITY_JA)));
    box.appendChild(group('補正値', Object.keys(inner.plus || {}).map(function (k) { return ['+' + k.replace('plus', ''), num(inner.plus[k])]; })));
    box.appendChild(group('武器', rowsOf(inner.weapon, WEAPON_JA, function (w) { return w.count; })));
    var un = inner.unlisted || {};
    box.appendChild(el('p', 'rep-note', '名前を判別できなかった件数: 接頭語 ' + num(un.prefix || 0) + ' / クオリティ ' + num(un.quality || 0) + ' / 補正値 ' + num(un.plus || 0) + ' / 武器 ' + num(un.weapon || 0)));
    $('rep-actions').hidden = false;
  }

  async function getApi() {
    var res = await fetch('server.json', { cache: 'no-store' });
    var j = await res.json();
    var a = j && typeof j.api === 'string' ? j.api.replace(/\/+$/, '') : '';
    if (!/^https:\/\/[^/]+$/.test(a)) throw new Error('サーバーはまだ準備中です (server.json に場所が書かれていません)');
    return a;
  }

  async function callServer(path) {
    var base = await getApi();
    var res = await fetch(base + path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text: state.text }) });
    var body = null;
    try { body = await res.json(); } catch (e) { /* 本文なし */ }
    return { status: res.status, body: body || {} };
  }

  function errorText(r) {
    var b = r.body || {};
    return (b.message || b.error || ('エラー ' + r.status)) + (b.error && b.message ? '' : '');
  }

  async function onFile(file) {
    setMsg('rep-msg', '', '');
    $('rep-result').textContent = '';
    $('rep-profile').textContent = '';
    $('rep-actions').hidden = true;
    state.text = null;
    if (!file) return;
    try {
      var bytes = new Uint8Array(await file.arrayBuffer());
      var text = readPngText(bytes);
      if (text == null) throw new Error('この画像にはQBナビィ！のデータが入っていません。アプリの「表示の変更」で「撮影」して保存したPNGを選んでください (投稿用の画像や、SNSで保存した画像には入っていません)。');
      setMsg('rep-msg', '開いています…', '');
      var opened = await openText(text);
      state.text = text;
      state.id = opened.outer.id;
      showRecord(opened.inner, opened.outer);
      setMsg('rep-msg', '記録を開きました。内容を確かめて、よければ「この記録を報告する」を押してください。', 'ok');
    } catch (e) {
      setMsg('rep-msg', e.message || String(e), 'err');
    }
  }

  async function onReport() {
    if (!state.text) return;
    var btn = $('rep-send');
    btn.disabled = true;
    setMsg('rep-msg', '送っています…', '');
    try {
      var r = await callServer('/v1/report');
      if (r.status === 200 && r.body.ok) {
        var flags = (r.body.flags || []).map(function (f) { return FLAG_JA[f] || f; });
        var msg = r.body.duplicate ? 'この記録はすでに報告されています。' : '報告しました。ありがとうございます。';
        if (flags.length) msg += ' (気になる点: ' + flags.join(' / ') + ')';
        setMsg('rep-msg', msg, flags.length ? 'warn' : 'ok');
      } else {
        setMsg('rep-msg', errorText(r), 'err');
      }
    } catch (e) {
      setMsg('rep-msg', e.message || '送れませんでした', 'err');
    }
    btn.disabled = false;
  }

  async function onProfile() {
    if (!state.text) return;
    var btn = $('rep-profile-btn');
    btn.disabled = true;
    setMsg('rep-msg', '読み込んでいます…', '');
    var box = $('rep-profile');
    box.textContent = '';
    try {
      var r = await callServer('/v1/profile');
      if (r.status === 200 && r.body.ok) {
        var b = r.body;
        box.appendChild(el('h2', null, '個人ページ (報告の履歴)'));
        box.appendChild(table([['アプリのID', b.id], ['ログインした日数', num(b.login_days || 0) + ' 日']]));
        if (!b.reports || !b.reports.length) {
          box.appendChild(el('p', 'rep-note', 'まだ報告がありません。'));
        } else {
          box.appendChild(table(b.reports.map(function (x) {
            return [localTime(x.time_utc), num(x.total_waves), num(x.total_kills), num(x.total_score), num(x.deepest_wave), (x.flags || []).map(function (f) { return FLAG_JA[f] || f; }).join(' / ')];
          }), ['撮影した時刻', '累計wave', '累計キル', '累計スコア', '最深wave', '気になる点']));
        }
        setMsg('rep-msg', '', '');
      } else {
        setMsg('rep-msg', errorText(r), 'err');
      }
    } catch (e) {
      setMsg('rep-msg', e.message || '読み込めませんでした', 'err');
    }
    btn.disabled = false;
  }

  document.addEventListener('DOMContentLoaded', function () {
    var input = $('rep-file');
    var drop = $('rep-drop');
    input.addEventListener('change', function () { onFile(input.files && input.files[0]); });
    ['dragenter', 'dragover'].forEach(function (ev) { drop.addEventListener(ev, function (e) { e.preventDefault(); drop.classList.add('over'); }); });
    ['dragleave', 'drop'].forEach(function (ev) { drop.addEventListener(ev, function (e) { e.preventDefault(); drop.classList.remove('over'); }); });
    drop.addEventListener('drop', function (e) { var f = e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files[0]; if (f) onFile(f); });
    $('rep-send').addEventListener('click', onReport);
    $('rep-profile-btn').addEventListener('click', onProfile);
  });
})(typeof window !== 'undefined' ? window : globalThis);
