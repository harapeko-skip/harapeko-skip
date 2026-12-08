using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QbSim.Core.Calc;

/// <summary>
/// 記録した武器(スロット1〜7)。Python版と同じ slots.json(exeと同じフォルダ)を読み書きする。
/// 未知のキー(edit_data等)も壊さないよう、各スロットはJSONのまま保持する。
/// </summary>
public sealed class SlotStore
{
    private readonly Dictionary<int, JsonObject> _slots = new();
    public string? Path { get; }

    /// <summary>保存に成功したとき、書き込んだJSON全文を渡す(Web版がブラウザ内に控えるため)。WPF版は使わない。</summary>
    public event Action<string>? Saved;

    /// <summary>
    /// 登録した武器・接頭語(slots.json の "registry" キー)。Python版は再起動で失っていたが、.NET版は残して次回起動時に復元する。
    /// 形: {"weapons": {"登録する(近接)": {"name": 名前, "weapon": 見た目の武器}, ...}, "prefix": 名前}
    /// 注: 数字以外のキーを含むため、Python版1.25ではこのslots.jsonを読めない(Python版は凍結)。
    /// </summary>
    public JsonObject? Registry { get; private set; }

    public void SetRegistry(JsonObject? registry)
    {
        Registry = registry;
        Save();
    }

    public SlotStore(string? path = null)
    {
        Path = path;
        if (path != null) Load();
    }

    public JsonObject? Get(int idx) => _slots.GetValueOrDefault(idx);

    public void Set(int idx, JsonObject? entry)
    {
        // 文字にして読み直した形で持つ。計算機でその場で作った値(long/doubleのまま)と、ファイルから読んだ値(JsonElement)は、
        // JsonValue.TryGetValue<double> などの読み取りの結果が違い(longをdoubleとしては読めない)、保存直後の枠だけ能力値が初期値になっていた。
        if (entry == null) _slots.Remove(idx); else _slots[idx] = (JsonObject)JsonNode.Parse(entry.ToJsonString())!;
        Save();
    }

    /// <summary>ファイルから読み直す(別の画面で変更されたときなど)。読めなければ空。</summary>
    public void Load()
    {
        _slots.Clear();
        Registry = null;
        if (Path == null) return;
        MigrateOldAppData();
        if (!File.Exists(Path)) return;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(Path)) is JsonObject root)
                foreach (var kv in root)
                {
                    if (kv.Key == "registry") { if (kv.Value is JsonObject r) Registry = (JsonObject)r.DeepClone(); }
                    else if (int.TryParse(kv.Key, out int i) && kv.Value is JsonObject o && o.Count > 0) _slots[i] = (JsonObject)o.DeepClone();
                }
        }
        catch (Exception) { _slots.Clear(); }
    }

    public void Save()
    {
        if (Path == null) return;
        try
        {
            var root = new JsonObject();
            foreach (var kv in _slots.OrderBy(k => k.Key)) root[kv.Key.ToString()] = kv.Value.DeepClone();
            if (Registry != null && Registry.Count > 0) root["registry"] = Registry.DeepClone();
            var opt = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            string json = root.ToJsonString(opt);
            File.WriteAllText(Path, json, new System.Text.UTF8Encoding(false));
            Saved?.Invoke(json);
        }
        catch (Exception) { /* 書き込めなくても動作は続ける(Python版と同じ) */ }
    }

    /// <summary>過去バージョンが %APPDATA%\QB武器計算機 に保存していたデータを、一度だけ引き継ぐ(Python版と同じ)。</summary>
    private void MigrateOldAppData()
    {
        try
        {
            if (Path == null || File.Exists(Path)) return;
            string? appdata = Environment.GetEnvironmentVariable("APPDATA");
            string oldDir = appdata != null ? System.IO.Path.Combine(appdata, "QB武器計算機")
                : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".qbcalc");
            string oldPath = System.IO.Path.Combine(oldDir, "slots.json");
            if (!File.Exists(oldPath) || oldPath == Path) return;
            File.WriteAllText(Path, File.ReadAllText(oldPath));
            File.Delete(oldPath);
            try { Directory.Delete(oldDir); } catch (IOException) { }
        }
        catch (Exception) { }
    }
}
