using QbSim.Core.Battle;
using QbSim.Core.Calc;
using QbSim.Core.Common;
using QbSim.Core.Data;

namespace QbSim.Render;

/// <summary>
/// アプリ全体の画面(シミュレーター ⇔ 計算機)の切り替え。ウィンドウは1つのままで、表示する画面だけを入れ替える。
/// 保存した武器(slots.json)は両画面で共有し、計算機で変更した内容は、シミュレーターへ戻ったときに反映する。
/// </summary>
public sealed class Shell
{
    private readonly SimView _sim;
    private readonly CalcView _calc;
    private readonly SlotStore _store;

    public bool InCalculator { get; private set; }
    public SimView Simulator => _sim;
    public CalcView Calculator => _calc;
    /// <summary>保存した武器の記録(Web版が保存イベントを受けるため公開)。</summary>
    public SlotStore Store => _store;

    /// <summary>直前の Update で、画面(Frame・Texts)が描き直されたか。計算機は、変化が無いフレームは描き直さない(ホストは、描き直されなかったら表示の更新を省いてよい)。</summary>
    public bool Changed { get; private set; } = true;
    private bool _forceRender = true;

    public Bitmap Frame => InCalculator ? _calc.Frame : _sim.Frame;
    public List<TextItem> Texts => InCalculator ? _calc.Texts : _sim.Texts;
    private static readonly List<(Bitmap Img, double X, double Y)> NoOverlays = new();
    /// <summary>文字より手前に重ねる画像(シミュレーターのスロットの星)。</summary>
    public List<(Bitmap Img, double X, double Y)> Overlays => InCalculator ? NoOverlays : _sim.Overlays;

    /// <param name="assetsRoot">assets フォルダ(simulator_gui / sprites / mascot / calc / fonts を含む)</param>
    /// <param name="dataDir">data フォルダ(gamedata.json / messages.json)</param>
    /// <param name="slotsPath">保存した武器の slots.json(Python版と同じ形式。exeと同じフォルダに置く)</param>
    public Shell(string assetsRoot, string dataDir, IRng rng, string slotsPath)
    {
        var assets = new AssetStore(assetsRoot);
        // 起動を速くするため、コアが複数あるPCでは (1)ゲームデータの読み込みと (2)起動時に使う画像の展開 を同時に、画像は並列に進める。結果は従来と同じ。
        // コアが1つしかないPCでは、並列にしても速くならず(未使用の画像まで読む分だけ遅くなる)ので、従来どおり必要になったときに読む。
        GameData data;
        if (Environment.ProcessorCount > 1)
        {
            var dataTask = Task.Run(() => GameData.Load(Path.Combine(dataDir, "gamedata.json")));
            string calcDir = Path.Combine(assetsRoot, "calc");
            assets.Preload(assets.LayerFiles()
                .Concat(Directory.Exists(calcDir) ? Directory.EnumerateFiles(calcDir, "*.png") : Enumerable.Empty<string>())
                .Concat(Directory.Exists(Path.Combine(calcDir, "icons")) ? Directory.EnumerateFiles(Path.Combine(calcDir, "icons"), "*.png") : Enumerable.Empty<string>()));
            data = dataTask.GetAwaiter().GetResult();
        }
        else data = GameData.Load(Path.Combine(dataDir, "gamedata.json"));
        _store = new SlotStore(slotsPath);
        _sim = new SimView(assets, assetsRoot, data, dataDir, rng, _store);
        _calc = new CalcView(assets, data, _store, Path.Combine(assetsRoot, "calc"), Path.Combine(assetsRoot, "fonts"));
    }

    /// <summary>起動時の画面を計算機にする。</summary>
    public void StartInCalculator() => Show(true);

    public void Update(double realDtMs)
    {
        Array.Clear(Perf.Ms, 0, Perf.Ms.Length);   // 調査用の記録(Perf.cs)。画面ごとに使う欄が違うので、毎回空にする
        Perf.SimTicks = 0; Perf.Enemies = 0;
        if (InCalculator)
        {
            Perf.Begin();
            _calc.Update(realDtMs);
            Perf.Lap(0);
            bool need = _calc.ConsumeRenderNeed() || _forceRender;
            _forceRender = false;
            if (need) _calc.Render();
            Changed = need;
            Perf.Lap(9);
        }
        else { _sim.Update(realDtMs); Changed = true; }
    }

    public WindowAction MouseDown(int x, int y, bool right = false, bool shift = false)
    {
        if (InCalculator)
        {
            var a = _calc.MouseDown(x, y, right);
            if (a == WindowAction.Simulator) { Show(false); return WindowAction.None; }
            return a;
        }
        var r = _sim.MouseDown(x, y, right, shift);
        if (r == WindowAction.Calculator) { Show(true); return WindowAction.None; }
        return r;
    }

    public void MouseUp() { if (InCalculator) _calc.MouseUp(); else _sim.MouseUp(); }
    public void MouseMove(int x, int y) { if (InCalculator) _calc.MouseMove(x, y); else _sim.MouseMove(x, y); }
    /// <summary>マウスがウィンドウの外へ出た(計算機の保存枠の吹き出しを消す)。</summary>
    public void MouseLeave() { if (InCalculator) _calc.MouseLeave(); }
    public void MouseWheel(int x, int y, int delta) { if (InCalculator) _calc.MouseWheel(x, y, delta); }
    public void SetKeyboardDirections(Direction d) { if (!InCalculator) _sim.SetKeyboardDirections(d); }
    public void StepOnce(Direction d) { if (!InCalculator) _sim.StepOnce(d); }
    public void PressNagisa() { if (!InCalculator) _sim.PressNagisa(); }
    public void PressInvincible() { if (!InCalculator) _sim.PressInvincible(); }

    private void Show(bool calculator)
    {
        if (calculator) _store.Load();      // 別のプログラムで書き換えられていても最新を見る
        else _sim.ReloadSlots();            // 計算機で記録した武器を反映
        InCalculator = calculator;
        _forceRender = true;                // 画面を切り替えた直後は、必ず1回、表示を更新させる
        if (calculator) _calc.Render(); else _sim.Render();
    }
}
