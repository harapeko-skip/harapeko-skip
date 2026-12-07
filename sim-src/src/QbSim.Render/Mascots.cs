using System.Text.Json;
using QbSim.Core.Common;

namespace QbSim.Render;

/// <summary>決まった時間後に処理を実行する簡易スケジューラ(画面の演出用の時計。台詞の間合いなど)。</summary>
internal sealed class Scheduler
{
    private readonly List<(double Due, long Seq, Action Act)> _q = new();
    private long _seq;
    public double Now { get; private set; }

    public void After(double delayMs, Action act) => _q.Add((Now + delayMs, _seq++, act));

    public void Advance(double dtMs)
    {
        Now += dtMs;
        while (true)
        {
            int best = -1;
            for (int i = 0; i < _q.Count; i++)
                if (_q[i].Due <= Now && (best < 0 || (_q[i].Due, _q[i].Seq).CompareTo((_q[best].Due, _q[best].Seq)) < 0)) best = i;
            if (best < 0) return;
            var a = _q[best].Act;
            _q.RemoveAt(best);
            a(); // 実行中に新しい予約が増えてもよい
        }
    }
}

/// <summary>
/// 吹き出しの文字。1文字ずつ表示(既定75ms/文字)し、幅を超えたら折り返す。
/// 新しい発話が始まると表示中の発話は中断される。ただし「遅延付きで予約済みの発話」は取り消されない(Python版と同じ)。
/// </summary>
public sealed class SpeechBubble
{
    public const int FontPx = 17, LinePitch = 26, TopTrim = 15;
    private readonly Scheduler _s;
    private int _token;
    public int X { get; }
    public int Y { get; }
    public int Width { get; }
    public List<string> Lines { get; } = new();

    internal SpeechBubble(Scheduler s, int x, int y, int w) { _s = s; X = x; Y = y - TopTrim; Width = w; }

    public void Say(string text, double delayMs = 0, double charMs = 75, Action? onDone = null) =>
        _s.After(delayMs, () => { _token++; Lines.Clear(); Type(text, 0, charMs, onDone, _token); });

    private void Type(string text, int i, double charMs, Action? onDone, int token)
    {
        if (token != _token) return; // 別の発話に置き換えられた
        if (i > text.Length) { onDone?.Invoke(); return; }
        Lines.Clear();
        Lines.AddRange(Wrap(text[..i]));
        if (charMs <= 0) Type(text, i + 1, charMs, onDone, token);
        else _s.After(charMs, () => Type(text, i + 1, charMs, onDone, token));
    }

    /// <summary>折り返し(文字幅は全角17px・半角9pxで概算)。</summary>
    private List<string> Wrap(string s)
    {
        var lines = new List<string>();
        var cur = new System.Text.StringBuilder();
        double w = 0;
        foreach (char ch in s)
        {
            if (ch == '\n') { lines.Add(cur.ToString()); cur.Clear(); w = 0; continue; }
            double cw = ch > 0x7F ? FontPx : 9;
            if (w + cw > Width && cur.Length > 0) { lines.Add(cur.ToString()); cur.Clear(); w = 0; }
            cur.Append(ch); w += cw;
        }
        lines.Add(cur.ToString());
        return lines;
    }
}

/// <summary>マスコット1体のアニメ(連番ストリップPNGを一定間隔で送る。15fps)。</summary>
public sealed class MascotAnimator
{
    // クリップ(連番ストリップ)は、初めて使うときに1回だけ展開する。起動時に必要なのは待機用の2本だけで、残りは起動後に裏で先読みする
    private readonly Dictionary<string, Lazy<(Bitmap Strip, int Frames)>> _clips = new();
    private readonly double _intervalMs;
    private string _clip;
    private int _idx;
    private bool _loop = true, _running;
    private Action? _onFinish;
    private double _acc;
    public int X { get; }
    public int Y { get; }
    public int W { get; }
    public int H { get; }

    internal MascotAnimator(AssetStore a, string dir, JsonElement spec, int fps)
    {
        X = spec.GetProperty("x").GetInt32(); Y = spec.GetProperty("y").GetInt32();
        W = spec.GetProperty("w").GetInt32(); H = spec.GetProperty("h").GetInt32();
        _intervalMs = (int)(1000.0 / fps);
        foreach (var c in spec.GetProperty("clips").EnumerateObject())
        {
            string path = Path.Combine(dir, c.Value.GetProperty("file").GetString()!), name = c.Name;
            _clips[name] = new Lazy<(Bitmap, int)>(() =>
            {
                var (strip, cw, ch, frames) = ClipCodec.Load(path);
                if (cw != W || ch != H) throw new InvalidDataException($"クリップ {name} の大きさが設定と合いません");
                return (strip, frames);
            }, LazyThreadSafetyMode.ExecutionAndPublication);
        }
        _clip = _clips.Keys.First();
    }

    public string Clip => _clip;
    /// <summary>いま表示しているコマの番号(描画の使い回しの判定に使う)。</summary>
    public int FrameIndex => _idx;
    public void SetClip(string name, bool loop = true, Action? onFinish = null) { _clip = name; _idx = 0; _loop = loop; _onFinish = onFinish; }
    public void Start() { _running = true; _acc = 0; Tick(); }

    public void Update(double dtMs)
    {
        if (!_running) return;
        _acc += dtMs;
        while (_acc >= _intervalMs) { _acc -= _intervalMs; Tick(); }
    }

    private void Tick()
    {
        _idx++;
        int n = _clips[_clip].Value.Frames;
        if (_idx >= n)
        {
            if (_loop) _idx = 0;
            else { _idx = n - 1; var cb = _onFinish; _onFinish = null; cb?.Invoke(); }
        }
    }

    public void Draw(Bitmap dst) => dst.BlitRegion(_clips[_clip].Value.Strip, 0, _idx * H, W, H, X, Y);

    /// <summary>まだ展開していないクリップをすべて展開する(起動後に裏の処理から呼ぶ。使う側が先に要れば、そちらが展開を終えるまで待つだけで、二重には展開しない)。</summary>
    public void PreloadAll() { foreach (var c in _clips.Values) _ = c.Value; }
}

/// <summary>ゆゆま(右上)とびーびー(左下)の演出。台詞を言うきっかけと確率・順序は Python版 simulator_app.py と同じ。</summary>
public sealed class MascotDirector
{
    private readonly Scheduler _s = new();
    private readonly IRng _rng;
    private readonly Dictionary<string, List<string>> _msg;
    public MascotAnimator Yuyuma { get; }
    public MascotAnimator Biibii { get; }
    public SpeechBubble YuyumaBubble { get; }
    public SpeechBubble BiibiiBubble { get; }

    public MascotDirector(AssetStore assets, string mascotDir, string messagesPath, IRng rng)
    {
        _rng = rng;
        _msg = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(messagesPath))!;
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(mascotDir, "mascots.json")));
        var root = doc.RootElement;
        int fps = root.GetProperty("fps").GetInt32();
        Yuyuma = new MascotAnimator(assets, mascotDir, root.GetProperty("yuyuma"), fps);
        Biibii = new MascotAnimator(assets, mascotDir, root.GetProperty("biibii"), fps);
        var bub = root.GetProperty("bubbles");
        YuyumaBubble = new SpeechBubble(_s, bub.GetProperty("yuyuma").GetProperty("x").GetInt32(), bub.GetProperty("yuyuma").GetProperty("y").GetInt32(), bub.GetProperty("yuyuma").GetProperty("w").GetInt32());
        BiibiiBubble = new SpeechBubble(_s, bub.GetProperty("biibii").GetProperty("x").GetInt32(), bub.GetProperty("biibii").GetProperty("y").GetInt32(), bub.GetProperty("biibii").GetProperty("w").GetInt32());
        Yuyuma.SetClip("00_def"); Yuyuma.Start();
        Biibii.SetClip("010_def"); Biibii.Start();
    }

    /// <summary>残りのクリップを裏のスレッドで展開しておく(戦闘開始のときに待たされないようにする)。失敗しても起動には影響させない(使うときに同じ例外が出る)。</summary>
    public void PreloadInBackground()
    {
        if (!BackgroundPreload) return;
        ThreadPool.QueueUserWorkItem(_ => { try { Yuyuma.PreloadAll(); Biibii.PreloadAll(); } catch (Exception) { } });
    }

    /// <summary>起動後の先読みを行うか。起動の「表の処理」だけを測る調査用に切れるようにしてある(通常は常に有効)。</summary>
    public static bool BackgroundPreload { get; set; } = true;

    private bool Chance(double p) => _rng.NextDouble() < p;
    private string Pick(string key) { var l = _msg[key]; return l[(int)(_rng.NextDouble() * l.Count)]; }

    public void Update(double dtMs) { _s.Advance(dtMs); Yuyuma.Update(dtMs); Biibii.Update(dtMs); }

    public void Draw(Bitmap dst) { Yuyuma.Draw(dst); Biibii.Draw(dst); }

    public IEnumerable<TextItem> Texts()
    {
        foreach (var b in new[] { YuyumaBubble, BiibiiBubble })
            for (int i = 0; i < b.Lines.Count; i++)
                yield return new TextItem(b.Lines[i], b.X, b.Y + i * SpeechBubble.LinePitch + 12, TextAnchor.Left, SpeechBubble.FontPx, false, 0x333333);
    }

    // ---- きっかけごとの演出 ----
    public void OnStartup() =>
        YuyumaBubble.Say("まずは準備から！今日はどれにしよう？", 500, onDone: () => BiibiiBubble.Say("遊んでくれるの？やったー！", 2000));

    public void OnFaceHover()
    {
        if (!Chance(0.10)) return;
        YuyumaBubble.Say(Pick("hover"), 0, onDone: () => { if (Chance(0.20)) BiibiiBubble.Say(Pick("hover_followup"), 2000); });
    }

    public void OnFaceClick() { if (Chance(0.20)) YuyumaBubble.Say(Pick("click"), 0); }

    /// <summary>武器を選んだときのダメージ表示(1文字ずつではなく一度に表示)。</summary>
    public void SayNow(string text) => YuyumaBubble.Say(text, 0, 0);

    public void OnBattleStart()
    {
        Yuyuma.SetClip("01_smile"); Yuyuma.Start();
        YuyumaBubble.Say("いっくよー！ もう何も怖くない！", 0, onDone: () =>
            BiibiiBubble.Say(Pick("start_biibii"), 2000, onDone: () => { Biibii.SetClip("011_attack"); Biibii.Start(); }));
    }

    /// <param name="rollDrop">台詞の最後で武器排出を行い、表示名を返す。</param>
    public void OnBattleStop(Func<string> rollDrop)
    {
        Yuyuma.SetClip("01_smile"); Yuyuma.Start();
        YuyumaBubble.Say(Pick("stop"), 0, onDone: () =>
            BiibiiBubble.Say("いい運動になったよ。", 2000, onDone: () =>
            {
                string name = rollDrop();
                Yuyuma.SetClip("00_def"); Yuyuma.Start();
                YuyumaBubble.Say($"\"{name}\"が出たみたい。", 2000);
            }));
        Biibii.SetClip("010_def"); Biibii.Start();
    }

    /// <summary>被ダメージ時の反応(HPの残り割合で、台詞の確率と表情が変わる)。</summary>
    public void OnDamaged(int hp, int maxHp)
    {
        double ratio = hp / (double)Math.Max(1, maxHp);
        if (hp <= 0) { YuyumaBubble.Say(Pick("hp_0"), 0); Yuyuma.SetClip("02_sap"); Yuyuma.Start(); }
        else if (ratio <= 0.39)
        {
            if (Chance(0.30)) YuyumaBubble.Say(Pick("hp_1_39"), 0);
            Yuyuma.SetClip("02_sap"); Yuyuma.Start();
        }
        else if (ratio <= 0.69)
        {
            if (Chance(0.30)) YuyumaBubble.Say(Pick("hp_40_69"), 0);
            if (Chance(0.50)) { Yuyuma.SetClip("02_sap"); Yuyuma.Start(); }
        }
        else if (Chance(0.30)) YuyumaBubble.Say(Pick("hp_70_99"), 0);
    }
}
