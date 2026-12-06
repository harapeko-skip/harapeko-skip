// ブラウザ版の画面・入力・保存を受け持つ(WPF版の MainWindow.cs / GameSurface.cs に当たる)。
// C#(WebAssembly)は、合成した1320x880の画像(BGRA)と文字データを present() へ渡し、ここが canvas に描く。
// 読み込む側(simulator.html)が用意する要素: #sim-stage #sim-canvas #sim-input #sim-status #sim-error
//   ボタン: #btn-right #btn-shift #btn-nagisa #btn-invincible #btn-export #btn-import(+ <input type=file id=file-import>)
import { dotnet } from './_framework/dotnet.js';

const W = 1320, H = 880;
const $ = (id) => document.getElementById(id);
const stage = $('sim-stage'), canvas = $('sim-canvas'), input = $('sim-input');
const statusEl = $('sim-status'), errEl = $('sim-error');
const ctx = canvas.getContext('2d');
const SLOTS_KEY = 'qbsim.slots.v1';

// ---------- 状態 ----------
let ex = null;               // C# の WebHost の公開メソッド
let inCalc = true;
let rightMode = false, shiftMode = false;   // 画面上のボタン(スマホ用)で切り替える「右クリック」「Shift」
let lastSlotsJson = '';
let failed = false;

// ---------- 画像の用意 ----------
const off = document.createElement('canvas');
off.width = W; off.height = H;
const offCtx = off.getContext('2d');
const imgData = offCtx.createImageData(W, H);
const out32 = new Uint32Array(imgData.data.buffer);
const tmp = new Uint8Array(W * H * 4);
const tmp32 = new Uint32Array(tmp.buffer);
const overlays = new Map();

// ---------- フォント ----------
const FALLBACK = '"Meiryo","Yu Gothic UI","Hiragino Sans","Noto Sans JP",sans-serif';
const FAMILY = ['"QbPop",' + FALLBACK, '"QbRounded",' + FALLBACK, '"QbMaru",' + FALLBACK];
const FAMILY_ROUNDED_BOLD = '"QbRoundedBold","QbRounded",' + FALLBACK;
async function loadFonts() {
  const defs = [
    ['QbPop', 'fonts/pop.ttf', '400'], ['QbRounded', 'fonts/rounded-regular.ttf', '400'],
    ['QbRoundedBold', 'fonts/rounded-bold.ttf', '400'], ['QbMaru', 'fonts/kosugi-maru.ttf', '400'],
  ];
  await Promise.all(defs.map(async ([name, url, weight]) => {
    try {
      const f = new FontFace(name, `url(${new URL(url, import.meta.url).href})`, { weight });
      await f.load();
      document.fonts.add(f);
    } catch (e) { console.warn('フォントを読めませんでした(代わりの字体を使います):', name, e); }
  }));
}

// ---------- 画面の大きさ・全画面・ピンチ(拡大縮小と移動) ----------
// canvas は、画面の幅に合わせた大きさ(縦横比は固定)。拡大は CSS の transform(左上基準)で行い、細かく見えるよう、拡大率に応じて canvas の中身も細かくする。
// 全画面は、本物の Fullscreen API(使えない環境は、画面いっぱいに広げるだけ)。1本指は今までどおりの操作、2本指だけが拡大・移動。
const frame = $('sim-frame');
let cssW = 0, cssH = 0, backW = 0, backH = 0, dpr = 1, zoomQ = 1, lastFull = false;
let full = false;                    // 全画面の表示中
let zoom = 1, panX = 0, panY = 0;    // ピンチの拡大率と、canvas の左上の位置(stage の中での CSS px。0 以下)
const ZOOM_MAX = 4;

function fitFullSize() {             // 全画面で、画面に収まる最大の幅(縦横比 W:H を保つ)
  const vw = Math.floor(window.innerWidth), vh = Math.floor(window.innerHeight);
  let w = vw, h = Math.round(w * H / W);
  if (h > vh) { h = vh; w = Math.round(h * W / H); }
  return Math.max(160, w);
}
function clampPan() {
  panX = Math.min(0, Math.max(cssW * (1 - zoom), panX));
  panY = Math.min(0, Math.max(cssH * (1 - zoom), panY));
}
function applyTransform() {
  canvas.style.transformOrigin = '0 0';
  canvas.style.transform = (zoom === 1 && panX === 0 && panY === 0) ? '' : 'translate(' + panX + 'px,' + panY + 'px) scale(' + zoom + ')';
  const rb = $('btn-zoom-reset');
  if (rb) rb.hidden = !(zoom > 1.001);
}
function resetZoom() { zoom = 1; panX = 0; panY = 0; applyTransform(); }
function layout() {
  const target = full ? fitFullSize() + 'px' : '';
  if (stage.style.width !== target) stage.style.width = target;
  const w = Math.max(160, Math.floor(stage.clientWidth));
  const d = window.devicePixelRatio || 1;
  const zq = Math.ceil(zoom * 4) / 4;
  if (w === cssW && d === dpr && zq === zoomQ && full === lastFull) return;
  const wasW = cssW;
  cssW = w; dpr = d; zoomQ = zq; lastFull = full;
  cssH = Math.round(w * H / W);
  canvas.style.width = w + 'px';
  canvas.style.height = cssH + 'px';
  stage.style.height = cssH + 'px';
  const res = Math.min(d * zq, 2 * W / w);   // 元の絵は 1320px 幅なので、2倍より細かくしても意味が無い(文字だけは細かくなる)
  backW = Math.round(w * res); backH = Math.round(cssH * res);
  canvas.width = backW; canvas.height = backH;
  if (wasW && wasW !== w) { panX = panX * w / wasW; panY = panY * w / wasW; }
  clampPan(); applyTransform();
}
window.addEventListener('resize', layout);
window.addEventListener('orientationchange', () => setTimeout(layout, 200));

// 全画面
function setFull(on) {
  if (on === full) return;
  full = on;
  frame.classList.toggle('full', on);
  document.documentElement.classList.toggle('sim-locked', on);
  const ex1 = $('btn-full-exit'); if (ex1) ex1.hidden = !on;
  const fb = $('btn-full'); if (fb) fb.setAttribute('aria-pressed', String(on));
  resetZoom();
  layout();
}
async function enterFull() {
  setFull(true);
  try { if (frame.requestFullscreen) await frame.requestFullscreen({ navigationUI: 'hide' }); } catch (e) { /* 使えない環境(iPhone など)は、画面いっぱいに広げるだけ */ }
  try { if (screen.orientation && screen.orientation.lock) await screen.orientation.lock('landscape'); } catch (e) { /* 横向きに固定できない環境は、そのまま */ }
}
function exitFull() {
  try { if (screen.orientation && screen.orientation.unlock) screen.orientation.unlock(); } catch (e) { /* 無視 */ }
  if (document.fullscreenElement && document.exitFullscreen) document.exitFullscreen().catch(() => {});
  setFull(false);
}
document.addEventListener('fullscreenchange', () => {
  if (!document.fullscreenElement && full) {   // 端末の戻る操作などで全画面が解除された
    try { if (screen.orientation && screen.orientation.unlock) screen.orientation.unlock(); } catch (e) { /* 無視 */ }
    setFull(false);
  }
  setTimeout(layout, 100);
});
window.addEventListener('keydown', (e) => { if (e.key === 'Escape' && full && !document.fullscreenElement) exitFull(); });
$('btn-full')?.addEventListener('click', () => { if (full) exitFull(); else enterFull(); });
$('btn-full-exit')?.addEventListener('click', exitFull);
$('btn-zoom-reset')?.addEventListener('click', resetZoom);

// ---------- C# から呼ばれる(描画・保存) ----------
function present(view, json) {
  if (failed) return;
  layout();
  view.copyTo(tmp);
  // BGRA → RGBA(+不透明)
  for (let i = 0, n = W * H; i < n; i++) {
    const v = tmp32[i];
    out32[i] = 0xFF000000 | ((v & 0xFF) << 16) | (v & 0xFF00) | ((v >>> 16) & 0xFF);
  }
  offCtx.putImageData(imgData, 0, 0);
  const data = JSON.parse(json);
  inCalc = data.calc;

  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.imageSmoothingEnabled = true;
  ctx.imageSmoothingQuality = 'high';
  ctx.drawImage(off, 0, 0, backW, backH);
  const k = backW / W;
  ctx.setTransform(k, 0, 0, k, 0, 0);
  for (const t of data.texts) drawText(t);
  for (const [id, x, y] of data.overlays) {
    const o = overlays.get(id);
    if (o) ctx.drawImage(o, x, y);
  }
  syncInput(data.input, cssW / W * zoom);
}

function rgb(c) { return 'rgb(' + ((c >> 16) & 255) + ',' + ((c >> 8) & 255) + ',' + (c & 255) + ')'; }

function drawText(t) {
  const [text, x, y, anchor, size, bold, color, opacity, outline, font, cx0, cy0, cx1, cy1] = t;
  const clipped = cx0 !== undefined;
  if (clipped) { ctx.save(); ctx.beginPath(); ctx.rect(cx0, cy0, cx1 - cx0, cy1 - cy0); ctx.clip(); }
  let fam = FAMILY[font] || FAMILY[0];
  let weight = bold ? 'bold ' : '';
  if (font === 1 && bold) { fam = FAMILY_ROUNDED_BOLD; weight = ''; }   // 計算機の太字は別ファイル
  if (font === 2) weight = 'bold ';                                    // 見出し(Kosugi Maru)は太字指定
  ctx.font = weight + size + 'px ' + fam;
  ctx.textAlign = anchor === 0 ? 'left' : anchor === 1 ? 'center' : 'right';
  ctx.textBaseline = 'middle';
  ctx.globalAlpha = opacity;
  if (outline >= 0) {
    // 縁取りを先に描き、その上に本体を重ねる(逆順だと細い線や濁点が縁で塗りつぶされる)
    ctx.lineJoin = 'round';
    ctx.lineWidth = size >= 18 ? 3 : 2;
    ctx.strokeStyle = rgb(outline);
    ctx.strokeText(text, x, y);
  }
  ctx.fillStyle = rgb(color);
  ctx.fillText(text, x, y);
  ctx.globalAlpha = 1;
  if (clipped) ctx.restore();
}

function regOverlay(id, w, h, bgra) {
  const c = document.createElement('canvas'); c.width = w; c.height = h;
  const cx = c.getContext('2d');
  const d = cx.createImageData(w, h);
  for (let i = 0, n = w * h * 4; i < n; i += 4) {
    d.data[i] = bgra[i + 2]; d.data[i + 1] = bgra[i + 1]; d.data[i + 2] = bgra[i]; d.data[i + 3] = bgra[i + 3];
  }
  cx.putImageData(d, 0, 0);
  overlays.set(id, c);
}

function saveSlots(json) {
  lastSlotsJson = json;
  try { localStorage.setItem(SLOTS_KEY, json); } catch (e) { /* 保存できない環境(プライベートモード等)では、この訪問の間だけ有効 */ }
}

// ---------- 名前入力欄(日本語入力のため本物の <input> を重ねる) ----------
let inputVer = -1, syncing = false;
function syncInput(info, s /* 画像の1pxが画面の何CSSpxか(拡大込み) */) {
  if (!info) { if (!input.hidden) { input.hidden = true; if (document.activeElement === input) input.blur(); } return; }
  input.style.left = (panX + (info.x + 4) * s) + 'px';   // 拡大・移動した canvas に合わせて動かす
  input.style.top = (panY + info.y * s) + 'px';
  input.style.width = Math.max(1, (info.w - 8) * s) + 'px';
  input.style.height = info.h * s + 'px';
  input.style.fontSize = info.font * s + 'px';
  input.maxLength = info.max;
  if (info.ver !== inputVer) {
    inputVer = info.ver;
    syncing = true; input.value = info.text; syncing = false;
    input.hidden = false;
    setTimeout(() => { input.focus(); input.setSelectionRange(input.value.length, input.value.length); }, 0);
  }
  input.hidden = false;
}
input.addEventListener('input', () => { if (!syncing && ex) ex.SetInputText(input.value); });
input.addEventListener('pointerdown', () => { if (ex) ex.InputClicked(); });

// ---------- マウス・タッチ ----------
function toView(e) {
  const r = canvas.getBoundingClientRect();
  return [Math.floor((e.clientX - r.left) * W / r.width), Math.floor((e.clientY - r.top) * H / r.height)];
}
let touch = null;
const NOTCH_PX = 24;       // タッチで画面をなぞったとき、これだけ動くごとにマウスホイール1目盛り
const LONGPRESS_MS = 350;  // 計算機で、動かさずに押し続けたら「押しっぱなし」にする(長押しのボタン・ドラッグ用)

canvas.addEventListener('contextmenu', (e) => e.preventDefault());
canvas.addEventListener('pointerdown', (e) => {
  if (!ex || failed) return;
  if (e.pointerType === 'touch') { pointerTouchDown(e); return; }
  if (e.button !== 0 && e.button !== 2) return;
  e.preventDefault();
  canvas.setPointerCapture(e.pointerId);
  const [x, y] = toView(e);
  ex.MouseDown(x, y, e.button === 2 || rightMode, e.shiftKey || shiftMode);
});
canvas.addEventListener('pointermove', (e) => {
  if (!ex || failed) return;
  if (e.pointerType === 'touch') { pointerTouchMove(e); return; }
  const [x, y] = toView(e);
  ex.MouseMove(x, y);
});
function pointerEnd(e) {
  if (!ex || failed) return;
  if (e.pointerType === 'touch') { pointerTouchEnd(e); return; }
  ex.MouseUp();
}
canvas.addEventListener('pointerup', pointerEnd);
canvas.addEventListener('pointercancel', pointerEnd);
canvas.addEventListener('pointerleave', (e) => { if (ex && e.pointerType !== 'touch') ex.MouseLeave(); });
canvas.addEventListener('wheel', (e) => {
  if (!ex || failed) return;
  e.preventDefault();
  const [x, y] = toView(e);
  ex.MouseWheel(x, y, e.deltaY < 0 ? 120 : -120);
}, { passive: false });

// ---- 2本指のピンチ(拡大縮小)と移動。1本指は、下の touchDown / touchMove / touchEnd(今までの操作)へ渡す ----
const pointers = new Map();     // 画面に触れている指(pointerId → {x, y})
let gesture = null;             // ピンチ中の状態
let afterGesture = false;       // ピンチのあと、指が全部離れるまでは、操作として受け付けない(残った1本の指でタップ扱いにしない)
function cancelTouch() {        // 押しかけていた1本指の操作を、取り消す(十字キーの押しっぱなしも離す)
  if (!touch) return;
  const t = touch; touch = null;
  clearTimeout(t.timer);
  if (t.down) ex.MouseUp();
}
function stagePoint(p) {
  const r = stage.getBoundingClientRect();
  return [p.x - r.left - stage.clientLeft, p.y - r.top - stage.clientTop];
}
function startGesture() {
  const [a, b] = Array.from(pointers.values());
  const [ax, ay] = stagePoint(a), [bx, by] = stagePoint(b);
  gesture = { d0: Math.hypot(a.x - b.x, a.y - b.y) || 1, z0: zoom, px0: panX, py0: panY, cx0: (ax + bx) / 2, cy0: (ay + by) / 2 };
}
function updateGesture() {
  const [a, b] = Array.from(pointers.values());
  const [ax, ay] = stagePoint(a), [bx, by] = stagePoint(b);
  const cx = (ax + bx) / 2, cy = (ay + by) / 2;
  const d = Math.hypot(a.x - b.x, a.y - b.y) || 1;
  const z = Math.min(ZOOM_MAX, Math.max(1, gesture.z0 * d / gesture.d0));
  const ix = (gesture.cx0 - gesture.px0) / gesture.z0, iy = (gesture.cy0 - gesture.py0) / gesture.z0;   // 指の中心の下にあった絵の点
  zoom = z; panX = cx - ix * z; panY = cy - iy * z;   // その点が、指の中心の下に有り続けるようにする(移動も同時)
  clampPan(); applyTransform();
}
function pointerTouchDown(e) {
  e.preventDefault();
  pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
  if (pointers.size >= 2) {
    cancelTouch(); afterGesture = true;
    startGesture();
    return;
  }
  if (afterGesture) return;
  touchDown(e);
}
function pointerTouchMove(e) {
  const p = pointers.get(e.pointerId);
  if (p) { p.x = e.clientX; p.y = e.clientY; }
  if (gesture && pointers.size >= 2) { updateGesture(); return; }
  if (afterGesture) return;
  touchMove(e);
}
function pointerTouchEnd(e) {
  pointers.delete(e.pointerId);
  if (pointers.size >= 2) startGesture(); else gesture = null;
  if (pointers.size === 0) afterGesture = false;
  touchEnd(e);   // 操作中の指(touch)が無ければ、何もしない
}

function touchDown(e) {
  if (touch) return;
  e.preventDefault();
  canvas.setPointerCapture(e.pointerId);
  const [x, y] = toView(e);
  touch = { id: e.pointerId, x0: e.clientX, y0: e.clientY, lastY: e.clientY, x, y, down: false, scroll: false, acc: 0, timer: 0 };
  if (!inCalc) pressTouch();   // 戦闘画面は、押した瞬間に反応させる(十字キーの押しっぱなし等)
  else touch.timer = setTimeout(() => { if (touch && !touch.down && !touch.scroll) pressTouch(); }, LONGPRESS_MS);
}
function pressTouch() { touch.down = true; ex.MouseDown(touch.x, touch.y, rightMode, shiftMode); }
function touchMove(e) {
  if (!touch || e.pointerId !== touch.id) return;
  [touch.x, touch.y] = toView(e);
  if (touch.down) { ex.MouseMove(touch.x, touch.y); return; }
  if (!touch.scroll && Math.hypot(e.clientX - touch.x0, e.clientY - touch.y0) > 10) { touch.scroll = true; clearTimeout(touch.timer); touch.lastY = e.clientY; }
  if (touch.scroll) {
    touch.acc += e.clientY - touch.lastY; touch.lastY = e.clientY;
    while (Math.abs(touch.acc) >= NOTCH_PX) {          // 指を下へ=上へスクロール(ホイールの向きと同じ)
      ex.MouseWheel(touch.x, touch.y, touch.acc > 0 ? 120 : -120);
      touch.acc -= Math.sign(touch.acc) * NOTCH_PX;
    }
  }
}
function touchEnd(e) {
  if (!touch || e.pointerId !== touch.id) return;
  const t = touch; touch = null;
  clearTimeout(t.timer);
  if (t.down) { ex.MouseUp(); return; }
  if (!t.scroll && e.type === 'pointerup') {            // タップ
    ex.MouseDown(t.x, t.y, rightMode, shiftMode);
    setTimeout(() => ex && ex.MouseUp(), 40);
  }
}

// ---------- キーボード ----------
const keys = new Set();
let hover = false;
stage.addEventListener('pointerenter', (e) => { if (e.pointerType !== 'touch') hover = true; });
stage.addEventListener('pointerleave', () => { hover = false; });
stage.tabIndex = 0;
const ARROWS = { ArrowLeft: 1, ArrowRight: 2, ArrowUp: 4, ArrowDown: 8 };
function typing() { return document.activeElement === input || (document.activeElement && /^(INPUT|TEXTAREA|SELECT)$/.test(document.activeElement.tagName)); }
window.addEventListener('keydown', (e) => {
  if (!ex || failed || typing()) return;
  if (!(hover || document.activeElement === stage)) return;
  if (e.code in ARROWS) { e.preventDefault(); keys.add(e.code); return; }
  if (e.ctrlKey || e.metaKey || e.altKey) { if (e.code.startsWith('Control') || e.code.startsWith('Shift')) keys.add(e.code); return; }
  if (e.code === 'ShiftLeft' || e.code === 'ShiftRight' || e.code === 'ControlLeft' || e.code === 'ControlRight') { keys.add(e.code); return; }
  if (e.repeat) return;
  if (e.code === 'KeyT') ex.PressNagisa();
  else if (e.code === 'KeyI') ex.PressInvincible();
});
window.addEventListener('keyup', (e) => { keys.delete(e.code); });
window.addEventListener('blur', () => { keys.clear(); });
function heldMask() { let m = 0; for (const k of keys) m |= ARROWS[k] || 0; return m; }
function fineHeld() { return keys.has('ShiftLeft') || keys.has('ShiftRight') || keys.has('ControlLeft') || keys.has('ControlRight'); }

// ---------- 画面上のボタン(スマホ向け) ----------
function toggle(btn, set) {
  if (!btn) return;
  btn.addEventListener('click', () => { const on = btn.getAttribute('aria-pressed') !== 'true'; btn.setAttribute('aria-pressed', String(on)); set(on); });
}
toggle($('btn-right'), (on) => { rightMode = on; });
toggle($('btn-shift'), (on) => { shiftMode = on; });
$('btn-nagisa')?.addEventListener('click', () => ex && ex.PressNagisa());
$('btn-invincible')?.addEventListener('click', () => ex && ex.PressInvincible());
// 十字キー(画面上)は画像の中にあるので、追加のボタンは作らない

// ---------- 記録(slots.json)の書き出し・読み込み ----------
$('btn-export')?.addEventListener('click', () => {
  let json = lastSlotsJson;
  if (!json) { try { json = localStorage.getItem(SLOTS_KEY) || ''; } catch (e) { /* 無視 */ } }
  if (!json) json = '{}';
  const a = document.createElement('a');
  a.href = URL.createObjectURL(new Blob([json], { type: 'application/json' }));
  a.download = 'slots.json';
  document.body.appendChild(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
});
$('file-import')?.addEventListener('change', async (e) => {
  const f = e.target.files && e.target.files[0];
  e.target.value = '';
  if (!f) return;
  try {
    const text = await f.text();
    const obj = JSON.parse(text);
    if (typeof obj !== 'object' || obj === null || Array.isArray(obj)) throw new Error('slots.json の形式ではありません');
    localStorage.setItem(SLOTS_KEY, text);
    location.reload();
  } catch (err) { alert('読み込めませんでした: ' + (err && err.message || err)); }
});

// ---------- エラー表示(WPF版の error.log に当たる) ----------
function fail(err) {
  failed = true;
  const msg = (err && (err.stack || err.message)) || String(err);
  console.error(err);
  if (statusEl) statusEl.hidden = true;
  if (errEl) { errEl.hidden = false; errEl.querySelector('pre').textContent = msg; }
}
window.addEventListener('unhandledrejection', (e) => fail(e.reason));

// ---------- 起動 ----------
async function boot() {
  const setStatus = (t) => { if (statusEl) statusEl.textContent = t; };
  setStatus('読み込み中…(初回は数十秒かかることがあります)');
  const base = new URL('.', import.meta.url);
  const zipPromise = fetch(new URL('assets.zip', base)).then((r) => { if (!r.ok) throw new Error('assets.zip を取得できません (' + r.status + ')'); return r.arrayBuffer(); });
  const [runtime, zip] = await Promise.all([dotnet.withDiagnosticTracing(false).create(), zipPromise, loadFonts()]);
  const { setModuleImports, getAssemblyExports, getConfig } = runtime;
  setModuleImports('qbsim.js', { present, regOverlay, saveSlots });
  const exports = await getAssemblyExports(getConfig().mainAssemblyName);
  ex = exports.QbSim.Web.WebHost;

  setStatus('素材を展開中…');
  await new Promise((r) => setTimeout(r, 0));   // 表示を更新させてから重い処理に入る
  ex.LoadAssets(new Uint8Array(zip));
  let slots = '';
  try { slots = localStorage.getItem(SLOTS_KEY) || ''; } catch (e) { /* 無視 */ }
  lastSlotsJson = slots;
  setStatus('起動中…');
  await new Promise((r) => setTimeout(r, 0));
  ex.Start(slots);

  layout();
  stage.classList.add('ready');
  if (statusEl) statusEl.hidden = true;
  let last = performance.now();
  const frame = (now) => {
    if (failed) return;
    requestAnimationFrame(frame);
    const dt = now - last;
    if (dt < 30) return;         // 約30fps(ゲーム本来の30FPSに合わせる。WPF版と同じ)
    last = now;
    try { ex.Tick(dt, heldMask(), fineHeld()); } catch (err) { fail(err); }
  };
  requestAnimationFrame(frame);
}
boot().catch(fail);
