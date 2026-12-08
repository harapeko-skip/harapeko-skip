using System.Text.Json;
using QbSim.Core.Calc;

namespace QbSim.Render;

/// <summary>文字入力欄の位置と内容。WPF側はこの位置に本物の TextBox を重ねる(日本語入力のため)。Version が変わったら Text を入れ直す。</summary>
public sealed record TextInputInfo(int X, int Y, int W, int H, double FontPx, string Text, int MaxLength, int Version);

internal sealed record LFont(string Family, int Size, bool Bold, int Linespace);

/// <summary>Python版のダイアログ(tkinter)を実際に開いて書き出した部品1つ(座標はパネル左上が原点)。tools/export_edit_layout.py が作る。</summary>
internal sealed record LItem(string Cls, int X, int Y, int W, int H, string? Role, string? Field, string? Key, string? Name,
    string? Bg, string? Text, string? Fg, string? Anchor, LFont? Font, bool Image);

internal sealed record LDialog(string Name, int PanelX, int PanelY, int PanelW, int PanelH, string Backdrop, string PanelBg, List<LItem> Items)
{
    public static Dictionary<string, LDialog> Load(string path)
    {
        var res = new Dictionary<string, LDialog>();
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Object) continue;
            var o = p.Value;
            string? S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var items = new List<LItem>();
            foreach (var e in o.GetProperty("items").EnumerateArray())
            {
                LFont? f = null;
                if (e.TryGetProperty("font", out var fe))
                    f = new LFont(fe.GetProperty("family").GetString()!, fe.GetProperty("size").GetInt32(), fe.GetProperty("bold").GetBoolean(), fe.GetProperty("linespace").GetInt32());
                string cls = e.GetProperty("cls").GetString()!;
                int x = e.GetProperty("x").GetInt32(), y = e.GetProperty("y").GetInt32();
                string? role = S(e, "role");
                // 能力値編集の見出しだけが、ドラッグでパネルを動かせる
                if (role == null && cls == "Label" && x == 16 && y == 10) role = "header";
                items.Add(new LItem(cls, x, y, e.GetProperty("w").GetInt32(), e.GetProperty("h").GetInt32(), role, S(e, "field"), S(e, "key"), S(e, "name"),
                    S(e, "bg"), S(e, "text"), S(e, "fg"), S(e, "anchor"), f, e.TryGetProperty("image", out var im) && im.ValueKind == JsonValueKind.True));
            }
            res[p.Name] = new LDialog(p.Name, o.GetProperty("panelX").GetInt32(), o.GetProperty("panelY").GetInt32(), o.GetProperty("panelW").GetInt32(),
                o.GetProperty("panelH").GetInt32(), o.GetProperty("backdrop").GetString()!, o.GetProperty("panelBg").GetString()!, items);
        }
        return res;
    }
}

/// <summary>
/// 計算機のダイアログ(能力値編集・接頭語登録・武器登録)。Python版と同じく、メイン画面の上に重ねるオーバーレイ(別ウィンドウは作らない)。
/// 部品の位置は Python版の実物から書き出した edit_layout.json、状態と操作は <see cref="EditSession"/> / <see cref="CalcModel"/> が受け持つ。
/// </summary>
public sealed partial class CalcView
{
    private enum Dlg { None, Edit, Prefix, Weapon }

    private const string ColAccent = "#5A6CFF", ColGrey = "#5A5266", ColCheckOn = "#7CFFA8", ColCheckOff = "#5A5266", ColPlaceholder = "6F6580";

    private Dictionary<string, LDialog>? _layouts;
    private Bitmap? _closeBtn;
    private Dlg _dlg;
    private LDialog? _lay;
    private EditSession? _sess;
    private string? _trigger;
    private int _dragDx, _dragDy;
    private bool _dragging;
    private int _dragLastX, _dragLastY;
    private string _input = "";
    private bool _showPlaceholder;
    private string _placeholder = "";
    private string? _selWeapon;
    private string? _dlgError;
    private int _inputVersion;
    private string? _spinField;
    private int _spinDir;
    private double _spinMs, _spinNext;
    private bool _spinAccel;
    private string? _resetField;
    private double _resetMs;

    /// <summary>trueなら、入力欄の文字はホスト(WPFのTextBox)が描く。falseなら画面側が描く(画像書き出し用)。</summary>
    public bool HostHandlesTextInput { get; set; }
    public bool DialogOpen => _dlg != Dlg.None;
    public TextInputInfo? TextInput { get; private set; }

    private void LoadDialogAssets(string calcAssetsDir)
    {
        string lp = Path.Combine(calcAssetsDir, "edit_layout.json"), cp = Path.Combine(calcAssetsDir, "close_btn_26.png");
        if (File.Exists(lp)) _layouts = LDialog.Load(lp);
        if (File.Exists(cp)) _closeBtn = _a.Load(cp);
    }

    // ================== 開く・閉じる ==================
    /// <summary>「登録する(…)」の項目を選んだ直後など、モデルが開くよう求めたダイアログを開く。</summary>
    private void HandlePending()
    {
        var (kind, trigger) = Model.TakePendingDialog();
        if (kind == DialogKind.RegisterWeapon) OpenWeaponDialog(trigger!);
        else if (kind == DialogKind.RegisterPrefix) OpenPrefixDialog();
    }

    private bool Begin(string layout)
    {
        if (_layouts == null || !_layouts.TryGetValue(layout, out _lay)) { _notice = "ダイアログの配置データ(edit_layout.json)がありません。"; return false; }
        _open = null; _holdDir = 0;
        _dragDx = _dragDy = 0; _dragging = false; _dlgError = null;
        _spinField = null; _resetField = null;
        _inputVersion++;
        return true;
    }

    private void OpenEditDialog()
    {
        var s = Model.BeginEdit();
        if (s == null || !Begin("edit_" + s.WeaponType)) return;
        _sess = s; _dlg = Dlg.Edit;
    }

    private void OpenPrefixDialog()
    {
        if (!Begin("prefix")) return;
        _dlg = Dlg.Prefix; _input = Model.CustomPrefixName ?? ""; _showPlaceholder = false; _placeholder = "";
    }

    private void OpenWeaponDialog(string trigger)
    {
        if (!Begin("weapon_" + Model.TriggerWeaponType(trigger))) return;
        _dlg = Dlg.Weapon; _trigger = trigger; _selWeapon = null;
        _placeholder = Model.RegisterPlaceholder(trigger); _showPlaceholder = _placeholder != ""; _input = "";
    }

    private void CloseDialog()
    {
        _dlg = Dlg.None; _lay = null; _sess = null; _trigger = null; TextInput = null;
        _spinField = null; _resetField = null; _dragging = false; _dlgError = null;
        _notice = Model.Notice; Model.Notice = null;
        _bodyScroll = 0;
    }

    /// <summary>ホストの入力欄の文字が変わった。何か入力されたら、薄い初期名は消える。</summary>
    public void SetInputText(string text)
    {
        _dirty = true;
        _input = text;
        if (text.Length > 0) _showPlaceholder = false;
        _dlgError = null;
    }

    /// <summary>入力欄がクリックされた。薄い初期名は消えて、空の入力欄になる。</summary>
    public void InputClicked() { _dirty = true; _showPlaceholder = false; }

    // ================== 入力 ==================
    private IEnumerable<LItem> DialogItems => _lay!.Items;

    private LItem? DialogHit(int x, int y)
    {
        int ox = _lay!.PanelX + _dragDx, oy = _lay.PanelY + _dragDy;
        LItem? hit = null;
        foreach (var it in _lay.Items)
        {
            if (it.Role == null) continue;
            if (x >= ox + it.X && x < ox + it.X + it.W && y >= oy + it.Y && y < oy + it.Y + it.H) hit = it;   // 後に描かれた部品が上
        }
        return hit;
    }

    private void DialogMouseDown(int x, int y, bool right)
    {
        var it = DialogHit(x, y);
        if (it == null) return;
        switch (it.Role)
        {
            case "close": case "cancel":
                if (_dlg == Dlg.Prefix) Model.ConfirmRegisterPrefix(null);
                CloseDialog();
                break;
            case "decide": DialogDecide(); break;
            case "reset": _sess?.ResetAll(); break;
            case "spin_down": case "spin_up":
                if (right) { _resetField = it.Field; _resetMs = 0; }
                else { _spinField = it.Field; _spinDir = it.Role == "spin_up" ? 1 : -1; _spinMs = 0; _spinAccel = false; }
                break;
            case "check": _sess?.Toggle(it.Key!); break;
            case "wrow": case "wcheck": _selWeapon = it.Name; _dlgError = null; break;
            case "header": _dragging = true; _dragLastX = x; _dragLastY = y; break;
        }
    }

    private void DialogDecide()
    {
        switch (_dlg)
        {
            case Dlg.Edit:
                Model.ConfirmEdit(_sess!.Result());
                CloseDialog();
                break;
            case Dlg.Prefix:
            {
                string name = _input.Trim();
                if (name == "") { Model.ConfirmRegisterPrefix(null); CloseDialog(); break; }
                if (Model.ConfirmRegisterPrefix(name)) CloseDialog();
                else { _dlgError = Model.Notice; Model.Notice = null; }
                break;
            }
            case Dlg.Weapon:
            {
                if (_selWeapon == null) break;   // 見た目の武器を選ぶまで決定は押せない
                string name = _showPlaceholder ? _placeholder : _input.Trim();
                if (name == "") break;
                if (Model.ConfirmRegisterWeapon(_trigger!, name, _selWeapon)) CloseDialog();
                else { _dlgError = Model.Notice; Model.Notice = null; }
                break;
            }
        }
    }

    private void DialogMouseUp()
    {
        // 0.3秒未満で離した単発クリックは、ここで1段階だけ反映する(押した瞬間には反応させない)
        if (_spinField != null && !_spinAccel) _sess?.Step(_spinField, _spinDir, 1);
        _spinField = null; _resetField = null; _dragging = false;
    }

    private void DialogMouseMove(int x, int y)
    {
        if (!_dragging || _lay == null) return;
        _dragDx += x - _dragLastX; _dragDy += y - _dragLastY;
        _dragLastX = x; _dragLastY = y;
        // パネルがウィンドウの外へ出てしまわないようにする
        _dragDx = Math.Clamp(_dragDx, -_lay.PanelX, W - _lay.PanelW - _lay.PanelX);
        _dragDy = Math.Clamp(_dragDy, -_lay.PanelY, H - _lay.PanelH - _lay.PanelY);
    }

    private void DialogUpdate(double dtMs)
    {
        if (_spinField != null)
        {
            _spinMs += dtMs;
            if (!_spinAccel && _spinMs >= 300) { _spinAccel = true; _spinNext = _spinMs; }   // 0.3秒後から連続増減に切り替わる
            while (_spinAccel && _spinMs >= _spinNext) { _sess?.Step(_spinField, _spinDir, 10); _spinNext += 50; }
        }
        if (_resetField != null)
        {
            _resetMs += dtMs;
            if (_resetMs >= 300) { _sess?.ResetField(_resetField); _resetField = null; }
        }
    }

    // ================== 描画 ==================
    private void DrawDialog()
    {
        TextInput = null;
        if (_lay == null) return;
        var lay = _lay;
        uint bd = Col(lay.Backdrop);
        Frame.FillRect(0, 0, W, H, (byte)(bd >> 16), (byte)(bd >> 8), (byte)bd);   // メイン画面全体を覆う背景
        Texts.Clear();
        int ox = lay.PanelX + _dragDx, oy = lay.PanelY + _dragDy;
        uint pb = Col(lay.PanelBg);
        Frame.FillRect(ox, oy, ox + lay.PanelW, oy + lay.PanelH, (byte)(pb >> 16), (byte)(pb >> 8), (byte)pb);
        foreach (var it in lay.Items) DrawDialogItem(it, ox, oy);
        // 登録できない理由。接頭語のパネルは幅が狭くボタンと重なるので、入力欄の下に出す(武器のパネルは下の左側が空いている)
        if (_dlgError != null) Texts.Add(Txt(_dlgError, ox + 16, oy + (_dlg == Dlg.Prefix ? 165 : lay.PanelH - 28), 10, true, CalcEngine.Bad));
    }

    /// <summary>tkinterの色(「#RRGGBB」または色名)を数値にする。Python版で色名(white)を使っている所がある。</summary>
    private static uint Col(string c) => c.StartsWith('#') ? Rgb(c) : c.ToUpperInvariant() switch { "WHITE" => 0xFFFFFFu, "BLACK" => 0u, _ => 0xFFFFFFu };

    private void Fill(int x, int y, int w, int h, string hex)
    {
        uint c = Col(hex);
        Frame.FillRect(x, y, x + w, y + h, (byte)(c >> 16), (byte)(c >> 8), (byte)c);
    }

    private void DrawDialogItem(LItem it, int ox, int oy)
    {
        int x = ox + it.X, y = oy + it.Y;
        string bg = it.Bg ?? "#000000";
        if (it.Cls == "Frame") { Fill(x, y, it.W, it.H, bg); return; }

        string text = it.Text ?? "", fg = it.Fg ?? "#FFFFFF";
        switch (it.Role)
        {
            case "spin_value": text = _sess!.Display(it.Field!); break;
            case "check":
                bool on = _sess!.IsChecked(it.Key!);
                bg = on ? ColCheckOn : ColCheckOff; text = on ? "✓" : " ";
                break;
            case "wcheck":
                bool sel = _selWeapon == it.Name;
                bg = sel ? ColCheckOn : ColCheckOff; text = sel ? "✓" : " ";
                break;
            case "decide" when _dlg == Dlg.Weapon:
                bg = _selWeapon != null ? ColAccent : ColGrey;
                fg = _selWeapon != null ? "#FFFFFF" : CalcEngine.Sub;
                break;
        }
        int bw = it.W;
        if (_dlg == Dlg.Edit && _sess != null && it.Cls == "Label" && it.Role == "header" && IsEditTitleSample(text))
        {
            // 見出しは、Python版の実物から書き出したときの見本の文字(「ぼくのmelee(近接)」)が入っているので、いま編集している武器の名前に差し替える
            text = _sess.Title;
            bw = Math.Max(it.W, (int)Math.Ceiling(Width(text, it.Font!.Size, it.Font.Bold)) + 24);
            x = Math.Max(ox + 4, x - (bw - it.W) / 2);   // 中央を変えずに、文字が収まる幅へ広げる
        }
        Fill(x, y, bw, it.H, bg);

        if (it.Cls == "Entry") { DrawEntry(it, x, y); return; }
        if (it.Image && _closeBtn != null) { Frame.Blit(_closeBtn, x, y); return; }
        if (text.Trim().Length == 0 && it.Role != "check" && it.Role != "wcheck") return;
        if (text.Trim().Length == 0) return;

        var f = it.Font!;
        var lines = text.Split('\n');
        double top = y + (it.H - lines.Length * f.Linespace) / 2.0;
        bool center = it.Anchor == "center";
        for (int i = 0; i < lines.Length; i++)
        {
            double cy = top + f.Linespace * (i + 0.5);
            Texts.Add(new TextItem(lines[i], center ? x + bw / 2.0 : x + 1, cy, center ? TextAnchor.Center : TextAnchor.Left,
                Px(f.Size), f.Bold, Col(fg), 1.0, null, TextFont.Rounded, null));
        }
    }

    private static bool IsEditTitleSample(string text) =>
        text is "ぼくのmelee（近接）" or "ぼくのranged（射撃）" or "ぼくのexplosive（爆発）";

    private void DrawEntry(LItem it, int x, int y)
    {
        var f = it.Font!;
        bool placeholder = _showPlaceholder && _input.Length == 0 && _placeholder != "";
        if (!HostHandlesTextInput && (_input.Length > 0 || placeholder))
            Texts.Add(new TextItem(placeholder ? _placeholder : _input, x + 4, y + it.H / 2.0, TextAnchor.Left, Px(f.Size), f.Bold,
                Col(placeholder ? "#" + ColPlaceholder : it.Fg ?? "#EDEAF5"), 1.0, null, TextFont.Rounded, null));
        else if (HostHandlesTextInput && placeholder)
            Texts.Add(new TextItem(_placeholder, x + 4, y + it.H / 2.0, TextAnchor.Left, Px(f.Size), f.Bold, Col("#" + ColPlaceholder), 1.0, null, TextFont.Rounded, null));
        TextInput = new TextInputInfo(x, y, it.W, it.H, Px(f.Size), _input, 9, _inputVersion);
    }
}
