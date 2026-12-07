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
let overlayDirty = true, inputDirty = true, lastJson = '', lastData = null;   // 文字・星の層は、内容か大きさが変わったときだけ描き直す
let presentMs = 0;           // ?debug 用: present() にかかった時間
const ph = { copy: 0, gl: 0, ovl: 0 };   // ?debug 用: present() の内訳(画像のコピー / WebGLへ渡す / 文字の層)

// ---------- 画像の用意 ----------
let off = null, offCtx = null;   // 2D描画に切り替わったときだけ使う
const tmp = new Uint8Array(W * H * 4);
// 2D描画に切り替わったとき(WebGLが使えない環境)だけ使う変換用の領域。使うまで確保しない
let imgData = null, out32 = null, tmp32 = null;
const DEBUG = /[?&]debug(=|&|$)/.test(location.search);   // simulator.html?debug … 動作の重さの調査用に、FPSと処理時間を画面に出す
const COARSE = !!(window.matchMedia && matchMedia('(pointer: coarse)').matches);   // スマホ・タブレット
const overlays = new Map();

// ---------- 画面の合成結果の表示(WebGL。使えない環境は従来の2D) ----------
// 合成した1320x880の画像(BGRA)を、GPUのテクスチャとして渡して表示する(色の並べ替え・拡大縮小はGPUに任せる)。
// 文字・星の画像は、その上に重ねた透明な2D canvas(#sim-canvas。入力もこちらで受ける)に描く。
let glCanvas = null, gl = null, glTex = null, useGL = false;
function initGL() {
  try {
    const c = document.createElement('canvas');
    c.width = W; c.height = H;
    c.setAttribute('aria-hidden', 'true');
    c.style.cssText = 'position:absolute;left:0;top:0;display:block;pointer-events:none;z-index:0;';
    const g = c.getContext('webgl', { alpha: false, antialias: false, depth: false, stencil: false, premultipliedAlpha: false, powerPreference: 'high-performance' });
    if (!g) return false;
    const mk = (type, src) => {
      const sh = g.createShader(type); g.shaderSource(sh, src); g.compileShader(sh);
      if (!g.getShaderParameter(sh, g.COMPILE_STATUS)) throw new Error(g.getShaderInfoLog(sh) || 'shader');
      return sh;
    };
    const prog = g.createProgram();
    g.attachShader(prog, mk(g.VERTEX_SHADER, 'attribute vec2 p;varying vec2 uv;void main(){uv=vec2(p.x*.5+.5,.5-p.y*.5);gl_Position=vec4(p,0.,1.);}'));
    // 受け取る並びは B,G,R,A。R と B を入れ替えて表示する(アルファは使わない)
    g.attachShader(prog, mk(g.FRAGMENT_SHADER, 'precision mediump float;varying vec2 uv;uniform sampler2D t;void main(){vec4 c=texture2D(t,uv);gl_FragColor=vec4(c.b,c.g,c.r,1.);}'));
    g.linkProgram(prog);
    if (!g.getProgramParameter(prog, g.LINK_STATUS)) throw new Error(g.getProgramInfoLog(prog) || 'link');
    g.useProgram(prog);
    const buf = g.createBuffer();
    g.bindBuffer(g.ARRAY_BUFFER, buf);
    g.bufferData(g.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), g.STATIC_DRAW);   // 画面全体を覆う三角形1枚
    const loc = g.getAttribLocation(prog, 'p');
    g.enableVertexAttribArray(loc);
    g.vertexAttribPointer(loc, 2, g.FLOAT, false, 0, 0);
    glTex = g.createTexture();
    g.bindTexture(g.TEXTURE_2D, glTex);
    g.texParameteri(g.TEXTURE_2D, g.TEXTURE_MIN_FILTER, g.LINEAR);
    g.texParameteri(g.TEXTURE_2D, g.TEXTURE_MAG_FILTER, g.LINEAR);
    g.texParameteri(g.TEXTURE_2D, g.TEXTURE_WRAP_S, g.CLAMP_TO_EDGE);
    g.texParameteri(g.TEXTURE_2D, g.TEXTURE_WRAP_T, g.CLAMP_TO_EDGE);
    g.texImage2D(g.TEXTURE_2D, 0, g.RGBA, W, H, 0, g.RGBA, g.UNSIGNED_BYTE, null);
    g.viewport(0, 0, W, H);
    c.addEventListener('webglcontextlost', (e) => { e.preventDefault(); useGL = false; c.style.display = 'none'; overlayDirty = true; });
    // 重なり順: position を持つ要素は、持たない要素より手前に描かれる。WebGLの画面だけ position があると、文字の層が隠れる(拡大して transform が付くと見えるようになる)。
    // 文字の層(canvas)にも position と z-index を付けて、必ずWebGLの画面より手前にする
    canvas.style.position = 'relative'; canvas.style.zIndex = '1';
    stage.insertBefore(c, canvas);
    glCanvas = c; gl = g;
    return true;
  } catch (e) {
    console.warn('WebGLを使えないので、2D描画に切り替えます:', e);
    return false;
  }
}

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
  const tf = (zoom === 1 && panX === 0 && panY === 0) ? '' : 'translate(' + panX + 'px,' + panY + 'px) scale(' + zoom + ')';
  canvas.style.transformOrigin = '0 0';
  canvas.style.transform = tf;
  if (glCanvas) { glCanvas.style.transformOrigin = '0 0'; glCanvas.style.transform = tf; }
  inputDirty = true;
  const rb = $('btn-zoom-reset');
  if (rb) rb.hidden = !(zoom > 1.001);
}
function resetZoom() { zoom = 1; panX = 0; panY = 0; applyTransform(); }
function layout() {
  const target = full ? fitFullSize() + 'px' : '';
  if (stage.style.width !== target) stage.style.width = target;
  const w = Math.max(160, Math.floor(stage.clientWidth));
  const d = Math.min(window.devicePixelRatio || 1, COARSE ? 2 : 3);   // スマホは、2倍より細かくしても負担が増えるだけ
  const zq = Math.ceil(zoom * 4) / 4;
  if (w === cssW && d === dpr && zq === zoomQ && full === lastFull) return;
  const wasW = cssW;
  cssW = w; dpr = d; zoomQ = zq; lastFull = full;
  cssH = Math.round(w * H / W);
  canvas.style.width = w + 'px';
  canvas.style.height = cssH + 'px';
  if (glCanvas) { glCanvas.style.width = w + 'px'; glCanvas.style.height = cssH + 'px'; }
  stage.style.height = cssH + 'px';
  const res = Math.min(d * zq, 2 * W / w);   // 元の絵は 1320px 幅なので、2倍より細かくしても意味が無い(文字だけは細かくなる)
  backW = Math.round(w * res); backH = Math.round(cssH * res);
  canvas.width = backW; canvas.height = backH;
  overlayDirty = true;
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
  const t0 = DEBUG ? performance.now() : 0;
  layout();
  view.copyTo(tmp);
  const t1 = DEBUG ? performance.now() : 0;
  if (DEBUG) ph.copy += t1 - t0;
  if (useGL) {
    // BGRAのまま渡し、色の並べ替えと拡大縮小はGPUが行う
    gl.bindTexture(gl.TEXTURE_2D, glTex);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, W, H, gl.RGBA, gl.UNSIGNED_BYTE, tmp);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    if (DEBUG) ph.gl += performance.now() - t1;
    const t2 = DEBUG ? performance.now() : 0;
    if (json !== lastJson || overlayDirty) {
      lastJson = json;
      lastData = JSON.parse(json);
      inCalc = lastData.calc;
      inputDirty = true;
      drawOverlay(lastData, false);
      overlayDirty = false;
    }
    if (DEBUG) ph.ovl += performance.now() - t2;
  } else {
    // 2D描画(WebGLが使えない環境)。BGRA → RGBA(+不透明)
    if (!imgData) { off = document.createElement('canvas'); off.width = W; off.height = H; offCtx = off.getContext('2d'); imgData = offCtx.createImageData(W, H); out32 = new Uint32Array(imgData.data.buffer); tmp32 = new Uint32Array(tmp.buffer); }
    for (let i = 0, n = W * H; i < n; i++) {
      const v = tmp32[i];
      out32[i] = 0xFF000000 | ((v & 0xFF) << 16) | (v & 0xFF00) | ((v >>> 16) & 0xFF);
    }
    offCtx.putImageData(imgData, 0, 0);
    lastJson = json;
    lastData = JSON.parse(json);
    inCalc = lastData.calc;
    inputDirty = true;
    drawOverlay(lastData, true);
    overlayDirty = false;
    if (DEBUG) ph.ovl += performance.now() - t1;
  }
  if (inputDirty && lastData) { syncInput(lastData.input, cssW / W * zoom); inputDirty = false; }
  if (DEBUG) presentMs += performance.now() - t0;
}

// 文字・星の層(withFrame が true のときは、合成した画像も一緒に描く)
function drawOverlay(data, withFrame) {
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  if (withFrame) {
    ctx.imageSmoothingEnabled = true;
    ctx.imageSmoothingQuality = COARSE ? 'low' : 'high';
    ctx.drawImage(off, 0, 0, backW, backH);
  } else {
    ctx.clearRect(0, 0, backW, backH);
  }
  const k = backW / W;
  ctx.setTransform(k, 0, 0, k, 0, 0);
  for (const t of data.texts) drawText(t);
  for (const [id, x, y] of data.overlays) {
    const o = overlays.get(id);
    if (o) ctx.drawImage(o, x, y);
  }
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
const MOVE_PX = 10;        // 1本指がこれより動いたら「なぞった」とみなす(タップ・長押しは取り消し)
const LONGPRESS_MS = 350;  // 計算機で、動かさずに押し続けたら「押しっぱなし」にする(長押しのボタン・ドラッグ用)
const WD_DRAG = 3;         // C# の WindowAction.Drag(何も押さなかった)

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
  stopInertia();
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

// 1本指の操作:
//   タップ=クリック / 動かさず長押し=押しっぱなし(計算機) / 戦闘画面は、押した瞬間に反応(十字パッドなど)
//   拡大しているとき、ボタン・パッド以外から始めた指をなぞると、画面が動く(離したあとも少し滑る)。拡大していないときは、なぞっても何も起きない
let panTrack = null;       // 1本指で画面を動かしている間の、直前の位置
let inertia = { vx: 0, vy: 0, raf: 0 };
function stopInertia() { if (inertia.raf) cancelAnimationFrame(inertia.raf); inertia.raf = 0; }
function startInertia(vx, vy) {      // vx, vy: CSS px / ms
  stopInertia();
  if (Math.hypot(vx, vy) < 0.15) return;
  inertia.vx = vx; inertia.vy = vy;
  let last = performance.now();
  const step = (now) => {
    const dt = Math.min(50, now - last); last = now;
    const f = Math.pow(0.9, dt / 16.7);
    inertia.vx *= f; inertia.vy *= f;
    const bx = panX, by = panY;
    panX += inertia.vx * dt; panY += inertia.vy * dt;
    clampPan(); applyTransform();
    if (Math.hypot(inertia.vx, inertia.vy) < 0.03 || (panX === bx && panY === by)) { inertia.raf = 0; return; }
    inertia.raf = requestAnimationFrame(step);
  };
  inertia.raf = requestAnimationFrame(step);
}
function touchDown(e) {
  if (touch) return;
  e.preventDefault();
  stopInertia();
  canvas.setPointerCapture(e.pointerId);
  const [x, y] = toView(e);
  touch = { id: e.pointerId, x0: e.clientX, y0: e.clientY, x, y, down: false, moved: false, pan: false, timer: 0, lastX: e.clientX, lastY: e.clientY, lastT: performance.now(), vx: 0, vy: 0 };
  if (!inCalc) {
    // 戦闘画面は、押した瞬間に反応させる(十字キーの押しっぱなし等)。拡大中は、何も押さなかった場所なら、その指は画面移動に使う
    const act = ex.MouseDown(x, y, rightMode, shiftMode);
    if (zoom > 1.001 && act === WD_DRAG) { ex.MouseUp(); touch.panReady = true; }
    else touch.down = true;
  } else touch.timer = setTimeout(() => { if (touch && !touch.down && !touch.moved) pressTouch(); }, LONGPRESS_MS);
}
function pressTouch() { touch.down = true; ex.MouseDown(touch.x, touch.y, rightMode, shiftMode); }
function touchMove(e) {
  if (!touch || e.pointerId !== touch.id) return;
  [touch.x, touch.y] = toView(e);
  if (touch.down) { ex.MouseMove(touch.x, touch.y); return; }
  if (!touch.moved && Math.hypot(e.clientX - touch.x0, e.clientY - touch.y0) > MOVE_PX) {
    touch.moved = true; clearTimeout(touch.timer);   // タップ・長押しは取り消し
    if (zoom > 1.001) { touch.pan = true; touch.lastX = e.clientX; touch.lastY = e.clientY; touch.lastT = performance.now(); }
  }
  if (touch.pan) {
    const now = performance.now(), dt = Math.max(1, now - touch.lastT);
    const dx = e.clientX - touch.lastX, dy = e.clientY - touch.lastY;
    panX += dx; panY += dy; clampPan(); applyTransform();
    touch.vx = 0.6 * touch.vx + 0.4 * dx / dt; touch.vy = 0.6 * touch.vy + 0.4 * dy / dt;
    touch.lastX = e.clientX; touch.lastY = e.clientY; touch.lastT = now;
  }
}
function touchEnd(e) {
  if (!touch || e.pointerId !== touch.id) return;
  const t = touch; touch = null;
  clearTimeout(t.timer);
  if (t.down) { ex.MouseUp(); return; }
  if (t.pan) { if (e.type === 'pointerup' && performance.now() - t.lastT < 80) startInertia(t.vx, t.vy); return; }
  if (!t.moved && !t.panReady && e.type === 'pointerup') {            // タップ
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

// ---------- ?debug: 動作の重さの記録 ----------
// simulator.html?debug で開くと、左上に記録が出ます。戦闘を30秒ほど動かしてから「コピー」(または「保存」)を押すと、
// 重さの内訳(C#のどの処理か・JSの描画か)と端末の情報がまとまった文章が取れます。ブラウザの中にだけ保存し、外へは送りません。
const PERF_NAMES = ['戦闘の計算', '(予備)', '背景のコピー', 'マスコット', '能力値・スロット・ちび絵', 'フィールド(敵・自機)', 'バー・パッド・DPS・波', '攻撃の演出', 'ダメージ表示・赤フラッシュ', '計算機の描画', 'C#の処理の合計', 'JSON作成', 'JSへ渡す(受け渡し+JS)'];
function createPerfLog() {
  const NJ = 3;                                   // JS側の内訳の数(copy, gl, ovl)
  const NC = PERF_NAMES.length;
  const mk = () => ({ n: 0, cost: 0, dt: 0, js: new Float64Array(NJ), cs: new Float64Array(NC), ticks: 0, enemies: 0, costs: [], long: 0 });
  let agg = { battle: mk(), calc: mk() };
  let series = [], cur = null, curT = 0;
  const T0 = Date.now();
  const env = {
    ua: navigator.userAgent, secure: window.isSecureContext,
    screen: screen.width + 'x' + screen.height, inner: innerWidth + 'x' + innerHeight, dpr: window.devicePixelRatio || 1,
    cpu: navigator.hardwareConcurrency || '?', mem: navigator.deviceMemory || '?',
    brands: (navigator.userAgentData && navigator.userAgentData.brands ? navigator.userAgentData.brands.map((b) => b.brand + ' ' + b.version).join(', ') : '?'),
    touch: COARSE, gpu: '?', bench: '(未実施)',
  };
  let rafGaps = 0, rafMax = 0, lastRaf = 0, lt = { n: 0, ms: 0, max: 0 };
  try {
    new PerformanceObserver((l) => { for (const e of l.getEntries()) { lt.n++; lt.ms += e.duration; lt.max = Math.max(lt.max, e.duration); } }).observe({ entryTypes: ['longtask'] });
  } catch (e) { /* 未対応のブラウザでは記録しない */ }
  const f1 = (v) => (Number.isFinite(v) ? v.toFixed(1) : '-');
  const pct = (arr, p) => { if (!arr.length) return NaN; const a = arr.slice().sort((x, y) => x - y); return a[Math.min(a.length - 1, Math.floor(a.length * p))]; };
  return {
    setBench(text) { env.bench = text; },
    setGpu(text) { env.gpu = text; },
    raf(now) { if (lastRaf) { const g = now - lastRaf; if (g > 80) { rafGaps++; rafMax = Math.max(rafMax, g); } } lastRaf = now; },
    record(now, mode, level, dt, cost, perf) {
      const a = agg[mode];
      a.n++; a.cost += cost; a.dt += dt;
      a.js[0] += ph.copy; a.js[1] += ph.gl; a.js[2] += ph.ovl;
      for (let k = 0; k < NC; k++) a.cs[k] += perf[k] || 0;
      a.ticks += perf[PERF_LEN] || 0; a.enemies += perf[PERF_LEN + 1] || 0;
      a.costs.push(cost); if (a.costs.length > 900) a.costs.shift();
      if (cost > 50) a.long++;
      if (!cur || now - curT >= 500) {                 // 0.5秒ごとの記録(最新の約3分ぶん)
        if (cur && cur.n) series.push(cur);
        if (series.length > 360) series.shift();
        cur = { t: (Date.now() - T0) / 1000, mode, n: 0, cost: 0, max: 0, cs: 0, js: 0, ticks: 0, enemies: 0, level };
        curT = now;
      }
      cur.n++; cur.cost += cost; cur.max = Math.max(cur.max, cost); cur.cs += perf[10] || 0; cur.js += perf[12] || 0;
      cur.ticks += perf[PERF_LEN] || 0; cur.enemies = perf[PERF_LEN + 1] || 0; cur.mode = mode; cur.level = level;
    },
    live(mode, level) {                                 // 画面に出す短い要約
      const a = agg[mode]; if (!a.n) return '計測中…';
      const n = a.n;
      const top = []; for (let k = 0; k < NC; k++) if (k !== 10 && k !== 12 && a.cs[k] / n >= 0.05) top.push([a.cs[k] / n, PERF_NAMES[k]]);
      top.sort((x, y) => y[0] - x[0]);
      return (mode === 'battle' ? '戦闘' : '計算機') + ' ' + n + '回  目標 ' + (1000 / INTERVALS_FOR_LOG[level]).toFixed(0) + 'fps\n'
        + '1回 平均' + f1(a.cost / n) + ' / 95% ' + f1(pct(a.costs, 0.95)) + ' / 最大' + f1(Math.max(...a.costs)) + ' ms\n'
        + 'C# ' + f1(a.cs[10] / n) + '  JSON ' + f1(a.cs[11] / n) + '  渡す ' + f1(a.cs[12] / n) + '  JS描画 ' + f1((a.js[0] + a.js[1] + a.js[2]) / n) + '\n'
        + top.slice(0, 3).map((t) => t[1] + ' ' + f1(t[0])).join(' / ');
    },
    reset() { agg = { battle: mk(), calc: mk() }; series = []; cur = null; rafGaps = 0; rafMax = 0; lt = { n: 0, ms: 0, max: 0 }; },
    report(level) {
      const L = [];
      const now = new Date();
      L.push('=== QBシミュレーター 動作ログ ===');
      L.push('作成: ' + now.toLocaleString('ja-JP') + '   記録開始から ' + ((Date.now() - T0) / 1000).toFixed(0) + ' 秒');
      L.push('ページ: ' + location.href);
      L.push('');
      L.push('[環境]');
      L.push('ブラウザ: ' + env.ua);
      L.push('ブランド: ' + env.brands);
      L.push('画面: ' + env.screen + '  表示領域: ' + env.inner + '  dpr: ' + env.dpr + '  タッチ端末: ' + (env.touch ? 'はい' : 'いいえ'));
      L.push('CPUのコア数: ' + env.cpu + '  メモリ(目安GB): ' + env.mem + '  GPU: ' + env.gpu);
      L.push('描画: ' + (useGL ? 'WebGL' : '2D') + '  文字の層のcanvas: ' + backW + 'x' + backH + '  拡大: ' + zoom.toFixed(2) + '  現在の目標fps: ' + (1000 / INTERVALS_FOR_LOG[level]).toFixed(0));
      L.push('簡易ベンチ(整数ループ300万回 / 画面全体の半透明合成 / 画面全体のコピー): ' + env.bench + '   ※端末どうし・PCとの比較用の数字。1つ目が極端に大きいときは、AOTが効いていない(インタープリタ)可能性がある');
      for (const mode of ['battle', 'calc']) {
        const a = agg[mode]; if (!a.n) continue;
        const n = a.n, sec = a.dt / 1000;
        L.push('');
        L.push('[' + (mode === 'battle' ? '戦闘中' : '計算機') + ']  ' + n + '回  実測 ' + (n / Math.max(0.001, sec)).toFixed(1) + ' fps');
        L.push('1回の処理(ms): 平均 ' + f1(a.cost / n) + '  中央 ' + f1(pct(a.costs, 0.5)) + '  95% ' + f1(pct(a.costs, 0.95)) + '  最大 ' + f1(Math.max(...a.costs)) + '  50ms超 ' + a.long + '回');
        L.push('呼び出しの間隔(ms): 平均 ' + f1(a.dt / n));
        L.push('C#側の内訳(ms/回の平均):');
        for (let k = 0; k < NC; k++) if (a.cs[k] > 0) L.push('  ' + PERF_NAMES[k] + ': ' + f1(a.cs[k] / n));
        L.push('JS側の内訳(ms/回の平均): 画像のコピー ' + f1(a.js[0] / n) + '  WebGLへ渡す ' + f1(a.js[1] / n) + '  文字の層 ' + f1(a.js[2] / n) + '   (※WebGLの実際の描画はGPUで行うので、ここには含まれません)');
        L.push('1回に進めた戦闘の刻み: 平均 ' + (a.ticks / n).toFixed(2) + ' 回  画面上の敵: 平均 ' + (a.enemies / n).toFixed(1) + ' 体');
      }
      L.push('');
      L.push('[ブラウザの様子]');
      L.push('描画のタイミングが80ms以上空いた回数: ' + rafGaps + '(最大 ' + f1(rafMax) + ' ms)');
      L.push('50ms以上かかった長い処理(longtask): ' + lt.n + ' 回 / 合計 ' + f1(lt.ms) + ' ms / 最大 ' + f1(lt.max) + ' ms');
      if (performance.memory) L.push('JSのメモリ: ' + (performance.memory.usedJSHeapSize / 1048576).toFixed(0) + ' / ' + (performance.memory.totalJSHeapSize / 1048576).toFixed(0) + ' MB');
      L.push('');
      L.push('[0.5秒ごとの記録]  秒, 画面, 回数, 平均ms, 最大ms, C#ms, JS+渡すms, 刻み/回, 敵, 目標fps');
      for (const r of series) L.push([r.t.toFixed(1), r.mode === 'battle' ? '戦闘' : '計算機', r.n, f1(r.cost / r.n), f1(r.max), f1(r.cs / r.n), f1(r.js / r.n), (r.ticks / r.n).toFixed(1), r.enemies, (1000 / INTERVALS_FOR_LOG[r.level]).toFixed(0)].join(', '));
      return L.join('\n');
    },
  };
}
const PERF_LEN = 14;   // C#の Perf.Ms の長さ(GetPerf は、これに続けて「進めた刻みの回数」「敵の数」を返す)
const INTERVALS_FOR_LOG = [33.3, 50, 66.7, 100];

function makeDebugBox(perfLog, getLevel) {
  const box = document.createElement('div');
  box.style.cssText = 'position:absolute;left:6px;top:6px;z-index:6;max-width:calc(100% - 12px);padding:6px 8px;border-radius:8px;background:rgba(0,0,0,.76);color:#9dffb0;font:11px/1.5 monospace;pointer-events:none';
  const pre = document.createElement('pre');
  pre.style.cssText = 'margin:0;white-space:pre-wrap;word-break:break-all;font:inherit';
  pre.textContent = '計測中…';
  const row = document.createElement('div');
  row.style.cssText = 'display:flex;gap:6px;margin-top:5px;pointer-events:auto;flex-wrap:wrap';
  const mkBtn = (label, fn) => {
    const b = document.createElement('button');
    b.type = 'button'; b.textContent = label;
    b.style.cssText = 'font:12px/1 sans-serif;padding:7px 10px;border-radius:8px;border:1px solid #9dffb0;background:#10241a;color:#9dffb0;cursor:pointer';
    b.addEventListener('click', (e) => { e.stopPropagation(); fn(b, label); });
    row.appendChild(b); return b;
  };
  const flash = (b, label, msg) => { b.textContent = msg; setTimeout(() => { b.textContent = label; }, 1500); };
  mkBtn('コピー', async (b, label) => {
    const text = perfLog.report(getLevel());
    try { await navigator.clipboard.writeText(text); flash(b, label, 'コピーしました'); return; } catch (e) { /* 次の方法へ */ }
    try {
      const ta = document.createElement('textarea'); ta.value = text; ta.style.cssText = 'position:fixed;left:-9999px';
      document.body.appendChild(ta); ta.select(); const ok = document.execCommand('copy'); ta.remove();
      flash(b, label, ok ? 'コピーしました' : 'できませんでした(保存を使ってください)');
    } catch (e) { flash(b, label, 'できませんでした(保存を使ってください)'); }
  });
  mkBtn('保存', (b, label) => {
    const text = perfLog.report(getLevel());
    const d = new Date(), z = (n) => String(n).padStart(2, '0');
    const name = 'qbsim-log-' + d.getFullYear() + z(d.getMonth() + 1) + z(d.getDate()) + '-' + z(d.getHours()) + z(d.getMinutes()) + '.txt';
    const url = URL.createObjectURL(new Blob([text], { type: 'text/plain;charset=utf-8' }));
    const a = document.createElement('a'); a.href = url; a.download = name; document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 5000);
    flash(b, label, '保存しました');
  });
  mkBtn('リセット', (b, label) => { perfLog.reset(); flash(b, label, 'リセットしました'); });
  let hidden = false;
  mkBtn('小さく', (b) => { hidden = !hidden; pre.hidden = hidden; b.textContent = hidden ? '大きく' : '小さく'; });
  box.appendChild(pre); box.appendChild(row);
  stage.appendChild(box);
  return { setText(t) { if (!hidden) pre.textContent = t; } };
}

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

  useGL = initGL();
  layout();
  stage.classList.add('ready');
  if (statusEl) statusEl.hidden = true;
  // 約30fps(ゲーム本来の30FPSに合わせる。WPF版と同じ)。端末が間に合わないときは、処理時間に合わせて間隔を空ける
  // (戦闘は30FPSの固定刻みで進むので、描画の間隔が空いても進み方は変わらない。ずっと全力で回し続けて画面が固まるのを防ぐ)
  const INTERVALS = INTERVALS_FOR_LOG;
  let level = 0, costAvg = 0, frames = 0;
  const perfLog = DEBUG ? createPerfLog() : null;
  const dbg = DEBUG ? makeDebugBox(perfLog, () => level) : null;
  if (perfLog) {
    try {
      const g = gl && gl.getExtension('WEBGL_debug_renderer_info');
      if (g) perfLog.setGpu(gl.getParameter(g.UNMASKED_RENDERER_WEBGL));
    } catch (e) { /* 取れない端末もある */ }
    try {   // 端末の速さの目安(AOTかインタープリタかの見分けにも使う)。数百ms〜数秒かかることがある
      const [a, b, c] = ex.Bench().split(',');
      perfLog.setBench(a + ' / ' + b + ' / ' + c + ' ms');
    } catch (e) { perfLog.setBench('(取れませんでした)'); }
  }
  let last = performance.now(), liveT = last;
  const frame = (now) => {
    if (failed) return;
    requestAnimationFrame(frame);
    if (perfLog) perfLog.raf(now);
    const dt = now - last;
    if (dt < INTERVALS[level] - 3) return;
    last = now;
    const t0 = performance.now();
    presentMs = 0; ph.copy = 0; ph.gl = 0; ph.ovl = 0;
    try {
      if (overlayDirty || inputDirty) ex.ForceRedraw();   // 大きさ・拡大の変更などで、文字の層や入力欄を描き直す必要があるとき(C#は、変化が無い計算機のフレームの表示更新を省くため)
      ex.Tick(dt, heldMask(), fineHeld());
    } catch (err) { fail(err); return; }
    const cost = performance.now() - t0;
    costAvg = frames++ === 0 ? cost : costAvg * 0.9 + cost * 0.1;
    if (frames > 8) {
      if (level < INTERVALS.length - 1 && costAvg > INTERVALS[level] * 0.75) { level++; frames = 1; }
      else if (level > 0 && costAvg < INTERVALS[level - 1] * 0.5) { level--; frames = 1; }
    }
    if (perfLog) {
      const mode = inCalc ? 'calc' : 'battle';
      let perf = [];
      try { perf = ex.GetPerf().split(',').map(Number); } catch (err) { /* 古いビルドでは取れない */ }
      perfLog.record(now, mode, level, dt, cost, perf);
      if (now - liveT >= 500) { liveT = now; dbg.setText(perfLog.live(mode, level)); }
    }
  };
  requestAnimationFrame(frame);
}
boot().catch(fail);
