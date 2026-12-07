using System.IO.Compression;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using QbSim.Core.Battle;
using QbSim.Core.Common;
using QbSim.Render;

namespace QbSim.Web;

/// <summary>
/// ブラウザ版のホスト(WPF版の MainWindow/GameSurface に当たる部分)。
/// JavaScript が ①素材zipを渡す(LoadAssets) ②起動する(Start) ③毎フレーム Tick を呼び、入力を渡す。
/// C# は Shell が合成した画像(BGRA)と文字(TextItem)を JavaScript の present() へ渡し、JavaScript が canvas に描く。
/// 素材・データは、渡されたzipをWebAssemblyの仮想ファイルシステム(メモリ上)の /app に展開し、WPF版と同じファイル読み込みのコードで読む。
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class WebHost
{
    private const string Root = "/app";
    private static Shell? _shell;
    private static Direction _prevDirs = Direction.None, _stepLatched = Direction.None;
    private static readonly Dictionary<Bitmap, int> OverlayIds = new();

    // ---------- JavaScript の関数(qbsim-host.js が登録する) ----------
    [JSImport("present", "qbsim.js")]
    private static partial void Present([JSMarshalAs<JSType.MemoryView>] Span<byte> frameBgra, string json);

    [JSImport("regOverlay", "qbsim.js")]
    private static partial void RegOverlay(int id, int w, int h, byte[] bgra);

    [JSImport("saveSlots", "qbsim.js")]
    private static partial void SaveSlots(string json);

    // ---------- 起動 ----------
    /// <summary>素材zip(assets/ と data/ を含む)を、メモリ上の /app へ展開する。</summary>
    [JSExport]
    public static int LoadAssets(byte[] zip)
    {
        using var ms = new MemoryStream(zip, writable: false);
        using var za = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false, entryNameEncoding: Encoding.UTF8);
        int n = 0;
        foreach (var e in za.Entries)
        {
            if (e.FullName.EndsWith('/')) continue;
            string path = Root + "/" + e.FullName.Replace('\\', '/');
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var src = e.Open();
            using var dst = File.Create(path);
            src.CopyTo(dst);
            n++;
        }
        return n;
    }

    /// <param name="slotsJson">ブラウザに保存されていた slots.json の内容(無ければ空文字)</param>
    [JSExport]
    public static void Start(string slotsJson)
    {
        // 単一スレッドで動くので、マスコットの裏スレッド先読みは使わない(使うときに展開される)
        MascotDirector.BackgroundPreload = false;
        string slots = Root + "/slots.json";
        if (!string.IsNullOrEmpty(slotsJson)) File.WriteAllText(slots, slotsJson, new UTF8Encoding(false));
        _shell = new Shell(Root + "/assets", Root + "/data", new SystemRng(), slots);
        _shell.Calculator.HostHandlesTextInput = true;   // 名前入力は本物の <input> を重ねる(日本語入力のため)
        _shell.Store.Saved += json => SaveSlots(json);
        _shell.StartInCalculator();                       // 起動時は計算機から始める(WPF版と同じ)
    }

    // ---------- 毎フレーム ----------
    private static bool _forcePresent = true;

    /// <summary>JavaScript 側の事情(画面の大きさが変わって文字の層が消えた、など)で、次のTickは必ず表示を更新する。</summary>
    [JSExport]
    public static void ForceRedraw() => _forcePresent = true;

    /// <param name="dtMs">前のフレームからの実時間(ms)</param>
    /// <param name="heldDirs">押されている矢印キー(Left=1 Right=2 Up=4 Down=8)</param>
    /// <param name="fine">Shift/Ctrlが押されている(押すたびに1歩だけ動く)</param>
    [JSExport]
    public static void Tick(double dtMs, int heldDirs, bool fine)
    {
        var shell = _shell;
        if (shell == null) return;
        // タブが裏に回って長く止まったあとに、戦闘が一気に進まないよう上限を付ける(WPF版にはない、ブラウザ版だけの安全策)
        // 上限は100ms(戦闘の固定刻み3回ぶん)。端末が間に合わないときに、遅れを取り戻そうとして1回の処理がさらに重くなり続けるのを防ぐ
        if (dtMs > 100) dtMs = 100;
        var d = (Direction)heldDirs;
        // Shift/Ctrlを押しながら矢印キーを押すと、押すたびに1歩だけ動く(WPF版 MainWindow.OnFrame と同じ)
        var pressed = d & ~_prevDirs;
        _prevDirs = d;
        if (fine) { _stepLatched |= pressed; shell.StepOnce(pressed); }
        _stepLatched &= d;
        d &= ~_stepLatched;
        shell.SetKeyboardDirections(d);
        long t0 = Perf.Now();
        shell.Update(dtMs);
        long t1 = Perf.Now();
        if (!shell.Changed && !_forcePresent)      // 計算機で変化が無いフレーム: JSON作成も表示の更新も省く(画面は前のまま)
        {
            Perf.Ms[10] = (t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            return;
        }
        _forcePresent = false;
        string json = BuildJson(shell);
        long t2 = Perf.Now();
        Present(shell.Frame.Px, json);
        long t3 = Perf.Now();
        var ms = Perf.Ms;
        ms[10] = (t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        ms[11] = (t2 - t1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        ms[12] = (t3 - t2) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }

    // ---------- 動作の重さの調査(?debug) ----------
    /// <summary>直前のTickの内訳(Perf.cs)を、カンマ区切りで返す。最後の2つは「進めた固定刻みの回数」と「敵の数」。</summary>
    [JSExport]
    public static string GetPerf()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new StringBuilder(160);
        foreach (var v in Perf.Ms) sb.Append(v.ToString("0.00", inv)).Append(',');
        sb.Append(Perf.SimTicks).Append(',').Append(Perf.Enemies);
        return sb.ToString();
    }

    /// <summary>端末の速さの目安(JITなしのインタープリタか、AOTかの見分けにも使う)。整数の計算ループと、画面全体への半透明の合成にかかった時間(ms)を返す。</summary>
    [JSExport]
    public static string Bench()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        long a = Perf.Now();
        uint x = 12345; long sum = 0;
        for (int i = 0; i < 3_000_000; i++) { x = x * 1664525u + 1013904223u; sum += (x >> 16) & 0xFF; }
        double loopMs = Perf.Since(a);
        var bmp = new Bitmap(1320, 880);
        long b = Perf.Now();
        bmp.FillRect(0, 0, 1320, 880, 40, 80, 120, 128);   // 半透明(1画素ずつ混ぜる)
        double blendMs = Perf.Since(b);
        var src = new Bitmap(1320, 880);
        src.Fill(10, 20, 30, 255);
        long c = Perf.Now();
        bmp.Blit(src, 0, 0);                                  // 不透明(そのまま写す)
        double copyMs = Perf.Since(c);
        return loopMs.ToString("0.0", inv) + "," + blendMs.ToString("0.0", inv) + "," + copyMs.ToString("0.0", inv) + "," + (sum & 1);
    }

    // ---------- 入力 ----------
    [JSExport] public static int MouseDown(int x, int y, bool right, bool shift) => _shell == null ? 0 : (int)_shell.MouseDown(x, y, right, shift);
    [JSExport] public static void MouseUp() => _shell?.MouseUp();
    [JSExport] public static void MouseMove(int x, int y) => _shell?.MouseMove(x, y);
    [JSExport] public static void MouseLeave() => _shell?.MouseLeave();
    [JSExport] public static void MouseWheel(int x, int y, int delta) => _shell?.MouseWheel(x, y, delta);
    [JSExport] public static void PressNagisa() => _shell?.PressNagisa();
    [JSExport] public static void PressInvincible() => _shell?.PressInvincible();
    [JSExport] public static void SetInputText(string text) => _shell?.Calculator.SetInputText(text);
    [JSExport] public static void InputClicked() => _shell?.Calculator.InputClicked();

    // ---------- 描画データ(JSON) ----------
    private static string Js(string s) => "\"" + JsonEncodedText.Encode(s, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";
    private static string Num(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static string BuildJson(Shell shell)
    {
        var sb = new StringBuilder(8192);
        sb.Append("{\"calc\":").Append(shell.InCalculator ? "true" : "false");
        sb.Append(",\"texts\":[");
        bool first = true;
        foreach (var t in shell.Texts)
        {
            if (!first) sb.Append(',');
            first = false;
            // [文字, x, y, 揃え(0左1中2右), 大きさpx, 太字, 色rgb, 不透明度, 縁取り色(-1=なし), 書体(0Pop 1Rounded 2Maru), clip x0,y0,x1,y1(無ければ省略)]
            sb.Append('[').Append(Js(t.Text)).Append(',').Append(Num(t.X)).Append(',').Append(Num(t.Y)).Append(',')
              .Append((int)t.Anchor).Append(',').Append(Num(t.SizePx)).Append(',').Append(t.Bold ? 1 : 0).Append(',')
              .Append(t.Rgb).Append(',').Append(Num(t.Opacity)).Append(',').Append(t.OutlineRgb is uint o ? (long)o : -1L).Append(',')
              .Append((int)t.Font);
            if (t.Clip is ClipRect c) sb.Append(',').Append(Num(c.X0)).Append(',').Append(Num(c.Y0)).Append(',').Append(Num(c.X1)).Append(',').Append(Num(c.Y1));
            sb.Append(']');
        }
        sb.Append("],\"overlays\":[");
        first = true;
        foreach (var (img, ox, oy) in shell.Overlays)
        {
            if (!OverlayIds.TryGetValue(img, out int id))
            {
                id = OverlayIds.Count;
                OverlayIds[img] = id;
                RegOverlay(id, img.W, img.H, img.Px);
            }
            if (!first) sb.Append(',');
            first = false;
            sb.Append('[').Append(id).Append(',').Append(Num(Math.Round(ox))).Append(',').Append(Num(Math.Round(oy))).Append(']');
        }
        sb.Append("],\"input\":");
        var info = shell.InCalculator ? shell.Calculator.TextInput : null;
        if (info == null) sb.Append("null");
        else sb.Append("{\"x\":").Append(info.X).Append(",\"y\":").Append(info.Y).Append(",\"w\":").Append(info.W).Append(",\"h\":").Append(info.H)
               .Append(",\"font\":").Append(Num(info.FontPx)).Append(",\"text\":").Append(Js(info.Text)).Append(",\"max\":").Append(info.MaxLength)
               .Append(",\"ver\":").Append(info.Version).Append('}');
        sb.Append('}');
        return sb.ToString();
    }
}
