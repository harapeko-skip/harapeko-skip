#!/usr/bin/env python3
"""ブラウザ版の配信用に、素材(assets/・data/)を1つのzip(assets.zip)にまとめ、フォントを wwwroot/fonts へ置く。
GitHub Actions(.github/workflows/pages.yml)が、dotnet publish の前に実行する。手元で試すときも同じ。
  python3 sim-src/tools/web_pack_assets.py            (リポジトリのルートから)
出力: sim-src/src/QbSim.Web/wwwroot/assets.zip と wwwroot/fonts/*.ttf (どちらもGit管理しない生成物)
zipの各エントリは UTF-8 フラグ付き(日本語のファイル名を正しく読むため)。PNGは既に圧縮済みなので、そのまま格納する。"""
import os, shutil, sys, zipfile

here = os.path.dirname(os.path.abspath(__file__))
root = os.path.dirname(here)                       # sim-src
wwwroot = os.path.join(root, 'src', 'QbSim.Web', 'wwwroot')
os.makedirs(os.path.join(wwwroot, 'fonts'), exist_ok=True)

# ブラウザ版では、最小化(－)と終了(×)のボタンを出さない。Windows版の素材(assets/)はそのまま残し、
# 配信用のzipに入れるときだけ、assets-web/ の同名ファイルで置き換える(C#のコードは変えない)。
#   assets/calc/background.png               … 計算機の背景(右上のボタンを消したもの)
#   assets/simulator_gui/080_toziru.png      … シミュレーターの右上ボタン(透明な同サイズ画像)
# ★ Windows版へ変更を移すとき: assets-web/ は使わない(assets/ の元の画像がボタン付き)。この置き換えは、下の1行を False にすれば止まる。
HIDE_WINDOW_BUTTONS = True
OVERRIDE = {}
if HIDE_WINDOW_BUTTONS:
    for dp, dns, fns in os.walk(os.path.join(root, 'assets-web')):
        for fn in fns:
            full = os.path.join(dp, fn)
            OVERRIDE['assets/' + os.path.relpath(full, os.path.join(root, 'assets-web')).replace(os.sep, '/')] = full

SKIP_DIRS = {'icons'}                              # exeのアイコン等(ブラウザ版では使わない)
n = 0
zpath = os.path.join(wwwroot, 'assets.zip')
with zipfile.ZipFile(zpath, 'w') as z:
    for top in ('assets', 'data'):
        base = os.path.join(root, top)
        for dp, dns, fns in os.walk(base):
            dns[:] = sorted(d for d in dns if not (top == 'assets' and dp == base and d in SKIP_DIRS))
            for fn in sorted(fns):
                if fn == 'golden.json' or fn.startswith('golden_'):
                    continue
                if dp.endswith(os.path.join('simulator_gui', 'font')) and fn.endswith('.ttf') and fn != 'けいなん丸ポップ体JP.ttf':
                    continue                               # 文字化けした名前の複製フォント(同じ内容)は入れない
                full = os.path.join(dp, fn)
                arc = os.path.relpath(full, root).replace(os.sep, '/')
                zi = zipfile.ZipInfo(arc, date_time=(2026, 1, 1, 0, 0, 0))
                zi.flag_bits |= 0x800                      # UTF-8
                zi.external_attr = 0o644 << 16
                # テキスト(json)は圧縮、画像・pak・フォント・.qdl(圧縮済み)は格納のみ
                zi.compress_type = zipfile.ZIP_DEFLATED if fn.endswith('.json') else zipfile.ZIP_STORED
                with open(OVERRIDE.get(arc, full), 'rb') as f:
                    z.writestr(zi, f.read())
                n += 1

fonts = {
    'pop.ttf': os.path.join(root, 'assets', 'simulator_gui', 'font', 'けいなん丸ポップ体JP.ttf'),
    'rounded-regular.ttf': os.path.join(root, 'assets', 'fonts', 'MPLUSRounded1c-Regular.ttf'),
    'rounded-bold.ttf': os.path.join(root, 'assets', 'fonts', 'MPLUSRounded1c-Bold.ttf'),
    'kosugi-maru.ttf': os.path.join(root, 'assets', 'fonts', 'KosugiMaru-Regular.ttf'),
    'FONT-LICENSE.txt': os.path.join(root, 'assets', 'simulator_gui', 'font', 'FONT-LICENSE.txt'),
}
for name, src in fonts.items():
    if not os.path.exists(src):
        sys.exit('見つかりません: ' + src)
    shutil.copyfile(src, os.path.join(wwwroot, 'fonts', name))
print(f'assets.zip: {n} files, {os.path.getsize(zpath)/1e6:.1f} MB')
