using System.Text.Json;

namespace QbSim.Core.Data;

/// <summary>エディット武器の追加効果1項目の定義(Python版 data.EDIT_OPTION_DEFS の1件)。</summary>
public sealed record EditOptionDef(string Key, string Unit, double Default, double Step, double Min, double Max, bool Checked)
{
    /// <summary>表示・丸めの小数桁。増減幅と初期値がどちらも整数なら0、そうでなければ1(Python版の編集パネルと同じ規則)。</summary>
    public int Decimals => IsInt(Step) && IsInt(Default) ? 0 : 1;
    private static bool IsInt(double v) => Math.Abs(v - Math.Round(v)) < 1e-9;
}

/// <summary>ユーザーが登録したカスタム武器(見た目として選んだ武器と、基本値/追加効果のテンプレート)。</summary>
public sealed record CustomWeapon(string Name, string Template, string Weapon, int Id);

/// <summary>エディット機能のデータ(gamedata.json の "edit")。</summary>
public sealed class EditDefs
{
    /// <summary>テンプレート名→(基本値キー→初期値)。キー順は定義順。</summary>
    public Dictionary<string, List<KeyValuePair<string, double>>> BaseDefaults { get; init; } = new();
    public Dictionary<string, double> BaseStep { get; init; } = new();
    public Dictionary<string, Dictionary<string, (double Lo, double Hi)>> BaseLimits { get; init; } = new();
    public Dictionary<string, List<EditOptionDef>> OptionDefs { get; init; } = new();
    public Dictionary<string, List<string>> CategoryWeapons { get; init; } = new();
    public Dictionary<string, int> CategoryWeaponId { get; init; } = new();
    public int[] CustomPrefixReq { get; init; } = { 40, 40, 1100 };
    public int[] CustomPrefixScores { get; init; } = { 0, 100, 200, 300, 400 };

    public static EditDefs Parse(JsonElement e)
    {
        var baseDefaults = new Dictionary<string, List<KeyValuePair<string, double>>>();
        foreach (var t in e.GetProperty("baseDefaults").EnumerateObject())
            baseDefaults[t.Name] = t.Value.EnumerateObject().Select(p => new KeyValuePair<string, double>(p.Name, p.Value.GetDouble())).ToList();
        var limits = new Dictionary<string, Dictionary<string, (double, double)>>();
        foreach (var t in e.GetProperty("baseLimits").EnumerateObject())
            limits[t.Name] = t.Value.EnumerateObject().ToDictionary(p => p.Name, p => (p.Value[0].GetDouble(), p.Value[1].GetDouble()));
        var opts = new Dictionary<string, List<EditOptionDef>>();
        foreach (var t in e.GetProperty("optionDefs").EnumerateObject())
            opts[t.Name] = t.Value.EnumerateArray().Select(o => new EditOptionDef(
                o.GetProperty("key").GetString()!, o.GetProperty("unit").GetString()!, o.GetProperty("default").GetDouble(),
                o.GetProperty("step").GetDouble(), o.GetProperty("min").GetDouble(), o.GetProperty("max").GetDouble(),
                o.GetProperty("checked").GetBoolean())).ToList();
        return new EditDefs
        {
            BaseDefaults = baseDefaults,
            BaseStep = e.GetProperty("baseStep").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble()),
            BaseLimits = limits,
            OptionDefs = opts,
            CategoryWeapons = e.GetProperty("categoryWeapons").EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.EnumerateArray().Select(x => x.GetString()!).ToList()),
            CategoryWeaponId = e.GetProperty("categoryWeaponId").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32()),
            CustomPrefixReq = e.GetProperty("customPrefixReq").EnumerateArray().Select(x => x.GetInt32()).ToArray(),
            CustomPrefixScores = e.GetProperty("customPrefixScores").EnumerateArray().Select(x => x.GetInt32()).ToArray(),
        };
    }
}
