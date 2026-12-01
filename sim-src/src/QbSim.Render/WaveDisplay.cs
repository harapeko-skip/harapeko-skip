using QbSim.Core.Common;

namespace QbSim.Render;

/// <summary>
/// 戦闘中のWave数字。傾いた数字画像(wave_tilted/、tools/export_wave_digits.py がPython版と同じ処理で作成)を並べ、
/// 数字が増えるときはダイヤル式にロール(下から新しい桁がせり上がる)する。Python版 simulator_app.py の
/// _start_wave_transition / _progress_wave_animation と同じ時間配分(1桁0.5秒、上位桁が半分進むと下位桁が追従)。
/// </summary>
public sealed class WaveDisplay
{
    public const double RollDurationSec = 0.5;
    public const double RollCascadeSec = RollDurationSec / 2;

    private sealed class Job { public int Slot; public char? Old; public char New; public double Delay; public bool Done; }

    private readonly Bitmap?[] _cells = new Bitmap?[10];
    private readonly Bitmap _blank;
    private readonly int _cw, _ch;
    private readonly List<char?> _chars = new();
    private int? _target;
    private double _animStart;
    private List<Job>? _jobs;

    public WaveDisplay(AssetStore assets, string tiltedDir)
    {
        var digits = new Bitmap[10];
        for (int i = 0; i < 10; i++) digits[i] = assets.Load(Path.Combine(tiltedDir, i + ".png"));
        // セルの幅は全数字の平均幅(最大幅だと幅の狭い数字の左右が間延びするため)、高さは最大
        _cw = PyMath.Round(digits.Average(d => (double)d.W));
        _ch = digits.Max(d => d.H);
        _blank = new Bitmap(_cw, _ch);
        for (int i = 0; i < 10; i++)
        {
            var cell = new Bitmap(_cw, _ch);
            // 横は中央、縦はセル下端にそろえる(ベースラインをそろえる)
            cell.Blit(digits[i], (_cw - digits[i].W) / 2, _ch - digits[i].H);
            _cells[i] = cell;
        }
    }

    private Bitmap Cell(char? c) => c is char ch && ch >= '0' && ch <= '9' ? _cells[ch - '0']! : _blank;

    /// <summary>戦闘開始時: 現在のWaveを即座に表示(桁数分のスロットだけ用意し直す)。</summary>
    public void Reset(int value)
    {
        _chars.Clear();
        _jobs = null;
        _target = null;
        SetInstant(value);
    }

    private void EnsureSlots(int n) { while (_chars.Count < n) _chars.Insert(0, null); }

    private void SetInstant(int value)
    {
        string s = value.ToString();
        EnsureSlots(s.Length);
        for (int i = 0; i < _chars.Count; i++) _chars[i] = null;
        for (int i = 0; i < s.Length; i++) _chars[_chars.Count - s.Length + i] = s[i];
        _jobs = null;
        _target = value;
    }

    /// <summary>戦闘の毎tick: 現在のWaveが変わったらロールを開始し、進行中のロールを進める。</summary>
    public void Tick(int current, double nowSec)
    {
        if (_target != current)
        {
            int? old = _target;
            if (old is null || current < old) SetInstant(current);
            else StartTransition(old.Value, current, nowSec);
            _target = current;
        }
        Progress(nowSec);
    }

    private void StartTransition(int oldVal, int newVal, double nowSec)
    {
        string os = oldVal.ToString(), ns = newVal.ToString();
        int n = ns.Length;
        EnsureSlots(n);
        string oldPadded = os.PadLeft(n, '\0');
        var jobs = new List<Job>();
        double delay = 0;
        // 桁が増えた場合、スロットは左(上位)に追加される。Python版は「新しい値の桁数」で位置を対応づける
        int offset = _chars.Count - n;
        for (int i = 0; i < n; i++)
        {
            char oc = oldPadded[i], nc = ns[i];
            if (oc == nc) continue;
            jobs.Add(new Job { Slot = offset + i, Old = oc == '\0' ? null : oc, New = nc, Delay = delay });
            delay += RollCascadeSec;
        }
        if (jobs.Count == 0) { for (int i = 0; i < n; i++) _chars[offset + i] = ns[i]; return; }
        _animStart = nowSec;
        _jobs = jobs;
    }

    private void Progress(double nowSec)
    {
        if (_jobs is null) return;
        bool allDone = true;
        foreach (var j in _jobs)
        {
            if (j.Done) continue;
            double elapsed = nowSec - _animStart - j.Delay;
            if (elapsed < 0) { allDone = false; continue; }
            if (Math.Min(1.0, elapsed / RollDurationSec) >= 1.0) { j.Done = true; _chars[j.Slot] = j.New; }
            else allDone = false;
        }
        if (allDone) _jobs = null;
    }

    /// <summary>(cx,cy) を中心に描く。</summary>
    public void Draw(Bitmap dst, int cx, int cy, double nowSec)
    {
        int n = _chars.Count;
        if (n == 0) return;
        double startX = cx - _cw * n / 2.0;
        int y0 = (int)Math.Round(cy - _ch / 2.0, MidpointRounding.AwayFromZero);
        for (int i = 0; i < n; i++)
        {
            int x0 = (int)Math.Round(startX + _cw * i, MidpointRounding.AwayFromZero);
            Job? job = _jobs?.FirstOrDefault(j => j.Slot == i && !j.Done);
            if (job != null && nowSec - _animStart - job.Delay >= 0)
            {
                double t = Math.Min(1.0, (nowSec - _animStart - job.Delay) / RollDurationSec);
                int offset = Math.Clamp(PyMath.Round(t * _ch), 0, _ch);
                // 上の段=古い桁、下の段=新しい桁。offset分だけ上へずらして見せる(古い桁を押し出して新しい桁がせり上がる)
                dst.BlitRegion(Cell(job.Old), 0, offset, _cw, _ch - offset, x0, y0);
                dst.BlitRegion(Cell(job.New), 0, 0, _cw, offset, x0, y0 + (_ch - offset));
            }
            else dst.Blit(Cell(_chars[i]), x0, y0);
        }
    }
}
