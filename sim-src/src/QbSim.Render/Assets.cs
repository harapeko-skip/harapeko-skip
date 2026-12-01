using System.Text.Json;

namespace QbSim.Render;

/// <summary>assets フォルダの画像を読み込み、結果をキャッシュする。レイヤーの貼り付け位置は layer_manifest.json から取る。</summary>
public sealed class AssetStore
{
    public string Root { get; }
    public string GuiDir { get; }
    private readonly Dictionary<string, Bitmap> _cache = new();
    private readonly Dictionary<string, (int X, int Y, int W, int H)> _layers = new();
    private readonly Dictionary<string, int[]> _chibiOffsets, _nameOffsets;
    private readonly MotionPack? _motionPack;
    private readonly string _motionDir;

    public AssetStore(string assetsRoot)
    {
        Root = assetsRoot;
        GuiDir = Path.Combine(assetsRoot, "simulator_gui");
        // 「キャラ+武器」事前合成画像は sprites/weapons_motion.pak にまとめてある。pakが無い/読めないときは、従来どおり sprites/weapons_motion/ のPNGを使う。
        _motionDir = Path.GetFullPath(Path.Combine(assetsRoot, "sprites", "weapons_motion"));
        string packPath = Path.Combine(assetsRoot, "sprites", "weapons_motion.pak");
        if (File.Exists(packPath))
        {
            try { _motionPack = new MotionPack(packPath); } catch (Exception) { _motionPack = null; }
        }
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(GuiDir, "layer_manifest.json")));
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            var off = p.Value.GetProperty("offset"); var size = p.Value.GetProperty("size");
            _layers[p.Name] = (off[0].GetInt32(), off[1].GetInt32(), size[0].GetInt32(), size[1].GetInt32());
        }
        _chibiOffsets = ReadOffsets(Path.Combine(GuiDir, "character", "chibi", "manifest.json"));
        _nameOffsets = ReadOffsets(Path.Combine(GuiDir, "character", "name", "manifest.json"));
    }

    private static Dictionary<string, int[]> ReadOffsets(string path)
    {
        var d = new Dictionary<string, int[]>();
        if (!File.Exists(path)) return d;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            var v = p.Value;
            var arr = v.ValueKind == JsonValueKind.Array ? v : v.GetProperty("offset");
            d[p.Name] = new[] { arr[0].GetInt32(), arr[1].GetInt32() };
        }
        return d;
    }

    /// <summary>読み込んだ画像の数・ファイルの合計バイト数・かかった時間(起動時間の調査用)。</summary>
    public int LoadCount { get; private set; }
    public long LoadBytes { get; private set; }
    public double LoadMs { get; private set; }
    public List<(string Path, int PngBytes, int W, int H)> Loaded { get; } = new();

    /// <summary>pakの中にある事前合成画像なら、その名前(ファイル名)。それ以外はnull。</summary>
    private string? PackName(string path)
    {
        if (_motionPack == null) return null;
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        return dir != null && string.Equals(dir, _motionDir, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(path) : null;
    }

    private bool FileOrPackExists(string path) =>
        (PackName(path) is { } n && _motionPack!.Contains(n)) || File.Exists(path);

    private byte[] ReadBytes(string path) =>
        (PackName(path) is { } n ? _motionPack!.Get(n) : null) ?? File.ReadAllBytes(path);

    public Bitmap Load(string path)
    {
        if (_cache.TryGetValue(path, out var b)) return b;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var bytes = ReadBytes(path);
        var bmp = Png.Decode(bytes);
        LoadMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        LoadCount++; LoadBytes += bytes.Length; Loaded.Add((path, bytes.Length, bmp.W, bmp.H));
        return _cache[path] = bmp;
    }

    /// <summary>
    /// 起動時に使う画像をまとめて、複数のコアで同時に展開してキャッシュに入れる(1枚ずつ読むより、コアが複数あるPCで速い)。
    /// 展開そのものは他と共有する状態を持たないので並列に行い、キャッシュへの登録だけを呼び出し側のスレッドで行う。存在しないファイルは無視する。
    /// </summary>
    public void Preload(IEnumerable<string> paths)
    {
        var todo = paths.Distinct().Where(p => !_cache.ContainsKey(p) && FileOrPackExists(p)).ToList();
        var decoded = new (Bitmap Bmp, int Bytes)[todo.Count];
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        void One(int i) { var bytes = ReadBytes(todo[i]); decoded[i] = (Png.Decode(bytes), bytes.Length); }
        // コアが1つしかないPCでは、並列にしても速くならず切り替えの分だけ遅くなるので、順に読む
        if (Environment.ProcessorCount <= 1) { for (int i = 0; i < todo.Count; i++) One(i); }
        else Parallel.For(0, todo.Count, One);
        LoadMs += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        for (int i = 0; i < todo.Count; i++)
        {
            _cache[todo[i]] = decoded[i].Bmp;
            LoadCount++; LoadBytes += decoded[i].Bytes; Loaded.Add((todo[i], decoded[i].Bytes, decoded[i].Bmp.W, decoded[i].Bmp.H));
        }
    }

    /// <summary>layer_manifest.json にある全レイヤー画像のパス(シミュレーター画面が起動時に使う)。</summary>
    public IEnumerable<string> LayerFiles() => _layers.Keys.Select(n => Path.Combine(GuiDir, n));

    private readonly Dictionary<string, bool> _existsCache = new();
    public bool Exists(string path) =>
        _existsCache.TryGetValue(path, out var e) ? e : _existsCache[path] = FileOrPackExists(path);

    /// <summary>レイヤー画像と、そのフルキャンバス(1320x880)上での貼り付け位置。</summary>
    public (Bitmap Img, int X, int Y) Layer(string name)
    {
        var l = _layers[name];
        return (Load(Path.Combine(GuiDir, name)), l.X, l.Y);
    }

    public bool HasLayer(string name) => _layers.ContainsKey(name);

    private readonly Dictionary<string, string?> _globCache = new();
    private string? Glob(string dir, string prefix, string suffix)
    {
        string key = dir + "|" + prefix + "|" + suffix;
        if (_globCache.TryGetValue(key, out var hit)) return hit;
        string? found = Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, prefix + "_*" + suffix).OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault()
            : null;
        return _globCache[key] = found;
    }

    public Bitmap? Face(string stem) =>
        Glob(Path.Combine(GuiDir, "character", "face"), stem.Split('_')[0], "_F.png") is { } p ? Load(p) : null;

    public (Bitmap Img, int X, int Y)? Chibi(string stem)
    {
        var p = Glob(Path.Combine(GuiDir, "character", "chibi"), stem.Split('_')[0], "_chibi.png");
        if (p == null) return null;
        var off = _chibiOffsets.GetValueOrDefault(Path.GetFileName(p)) ?? new[] { 0, 0 };
        return (Load(p), off[0], off[1]);
    }

    public (Bitmap Img, int X, int Y)? Name(string stem)
    {
        var p = Glob(Path.Combine(GuiDir, "character", "name"), stem.Split('_')[0], "_N.png");
        if (p == null) return null;
        var off = _nameOffsets.GetValueOrDefault(Path.GetFileName(p)) ?? new[] { 0, 0 };
        return (Load(p), off[0], off[1]);
    }

    private readonly Dictionary<(string, int, bool), Bitmap> _spriteCache = new();
    /// <summary>ドット絵スプライトを整数倍に拡大して返す(キャッシュ)。darkenは復帰直後の無敵点滅用(RGB×0.45)。</summary>
    public Bitmap Sprite(string path, int scale, bool darken = false)
    {
        var key = (path, scale, darken);
        if (_spriteCache.TryGetValue(key, out var b)) return b;
        var img = Load(path);
        if (scale != 1) img = img.ScaleNearest(scale);
        if (darken) img = img.Darken(0.45);
        return _spriteCache[key] = img;
    }
}
