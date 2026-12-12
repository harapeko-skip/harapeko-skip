# sim-src(ブラウザ版シミュレーターのソース)

QB狩り オフラインバトルシミュレーター(.NET版 0.29)を、ブラウザ(WebAssembly)で動かすためのソースと素材です。
`.github/workflows/pages.yml` が、Push のたびにここをビルドして、サイトの `/sim` に置きます(手元でのビルドは不要)。

| フォルダ | 内容 |
|---|---|
| `src/QbSim.Core` | 戦闘・計算のロジック(Windows版と同じコード) |
| `src/QbSim.Render` | 画面の合成(Windows版と同じコード) |
| `src/QbSim.Web` | ブラウザ用のホスト。`WebHost.cs`(C#)と `wwwroot/qbsim-host.js`(描画・入力・保存) |
| `assets/` `data/` | 素材とゲームデータ。ビルド時に `tools/web_pack_assets.py` が `assets.zip` にまとめる |

## Windows版との違い
- **開始位置(v1.28)**: 戦闘の窓の中のキャラクターの開始位置を、Windows版より 8px 下にしています(`Arena.PlayerStartShiftDownPx`。ブラウザ版だけの違い)。
- 画面の表示と入力だけが別実装です(Windows版は WPF の `src/QbSim.App`、ブラウザ版は `src/QbSim.Web`)。
- Core / Render の変更は2か所だけです(どちらもWindows版の動作は変わりません): `SlotStore.Saved`(保存したときに通知)、`Shell.Store`(それを受け取る口)。
- 記録(slots.json)はブラウザの localStorage に保存します。ページの「書き出し/読み込み」でファイルとやり取りできます。
- スマホ: タップ=クリック、動かさず長押し=押しっぱなし。拡大中は、1本指でなぞると画面が動く(ボタン・パッド以外から始めたとき。離したあと少し滑る)。計算機のスクロールは▲▼ボタン(なぞりスクロールは廃止)。「右クリック」「Shift」は画面のボタンで切り替えます。
- 全画面(ボタン。Fullscreen API、使えない環境は画面いっぱいの表示)と、2本指のピンチ(拡大縮小・移動。最大4倍)を付けています(0.30のブラウザ版。`qbsim-host.js`)。
- 経過時間の上限(タブが裏に回ったあとに戦闘が一気に進まないよう、1フレーム100ms)を付けています。
- 描画は、合成した画像をWebGLのテクスチャとして表示し(使えない環境は2D)、文字・星だけを重ねた2D canvasに描きます。端末が間に合わないときは、描画の間隔を自動で空けます(戦闘は30FPSの固定刻みなので、結果は変わりません)。
- `simulator.html?debug` で、FPSと1回の処理時間(C#側/JS側)が画面の左上に出ます。重さの調査用です。

## 最小化(－)・終了(×)ボタンについて(★ Windows版へ移すときの注意)
- ブラウザ版では、計算機・シミュレーターの右上の「－」「×」を出していません(ブラウザでは不要なため)。
- Windows版の素材(`assets/`)は元のまま(ボタン付き)です。配信用のzipを作るときだけ、`assets-web/` の画像(ボタンを消した計算機の背景、透明なシミュレーター用ボタン画像)に差し替えています(`tools/web_pack_assets.py`、`HIDE_WINDOW_BUTTONS`)。C#のコードは変えていません(押す場所の判定は残っていますが、ブラウザ版のホストは無視します)。
- **ブラウザ版の改良をWindows版へ取り込むときは、最小化と終了のボタンを、必ず残す(再び加える)こと。** `assets-web/` の画像や `HIDE_WINDOW_BUTTONS` をWindows版へ持ち込まない。

## 手元でビルドするとき(任意)
.NET SDK 10 が必要です。
```
python3 sim-src/tools/web_pack_assets.py
dotnet publish sim-src/src/QbSim.Web -c Release -o sim-out
```
`sim-out` の中の `_framework` があるフォルダを、静的なWebサーバーで開きます(file:// では動きません)。
動きを速くするには `-p:AotBuild=true`(要 `dotnet workload install wasm-tools`)。ビルドが遅く、配信も大きくなります。
Actions のビルド(Push)は、AOTが標準です(失敗したときは、AOTなしで作り直します)。「Run workflow」で aot のチェックを外すと、AOTなしになります。

## 素材を更新するとき
`assets/` と `data/` は、Windows版のフォルダ(`assets/`・`data/`)からそのままコピーします(`assets/icons` は不要)。
