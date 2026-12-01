using QbSim.Core.Characters;

namespace QbSim.Render;

/// <summary>「キャラ+武器」事前合成画像(assets/sprites/weapons_motion.pak にまとめてある。元のPNGは assets_src/weapons_motion/)のファイル名規則と、キャラ・武器の素材名の対応。</summary>
public static class WeaponMotion
{
    public static readonly IReadOnlyDictionary<int, string> CharSprite = new Dictionary<int, string>
    {
        [0] = "madoka", [3] = "homura", [6] = "sayaka", [9] = "mami", [12] = "kyoko", [18] = "madogami", [21] = "megahomu",
        [24] = "charlotte", [27] = "hitomi", [30] = "kurosaya", [33] = "oriko", [36] = "kirika", [39] = "yuma",
        [42] = "ribohomu", [45] = "akuhomu", [48] = "nagisa", [54] = "iroha",
    };

    private static readonly Dictionary<int, (int Bbb, string Name)> CharInfo = new()
    {
        [0] = (1, "Madoka"), [3] = (2, "Homura"), [6] = (3, "Aosaya"), [9] = (4, "Mami"), [12] = (5, "Kyoko"),
        [18] = (6, "Madokami"), [21] = (7, "Megahomu"), [30] = (8, "Kurosaya"), [24] = (9, "Charlo"), [27] = (10, "Harapan"),
        [33] = (11, "Oriko"), [36] = (12, "Kirika"), [39] = (13, "Yuma"), [42] = (14, "Ribohomu"), [45] = (15, "Akuhomu"),
        [48] = (16, "Nagisa"), [54] = (17, "Iroha"),
    };

    private static readonly string[] WeaponSpriteBase =
    {
        "00_0_pistol", "01_1_musket", "02_2_minimi", "03_3_rosebow", "04_4_blackbow", "05_5_extinguisher", "06_6_pipebomb",
        "07_7_rocketlauncher", "08_8_golfclub", "09_9_metalbat", "010_10_saber", "011_11_spear", "012_12_tirofinale",
        "013_13_punch", "014_14_mobehorn", "015_15_crossbow",
    };

    private static readonly int[] MeleeOrder = { 8, 9, 10, 11, 13 };
    private static readonly (int Angle, string Pose)[] MeleePoses = { (-75, "01"), (0, "02"), (75, "03") };
    private static readonly int[] OtherOrder = { 0, 1, 2, 3, 4, 5, 6, 7, 12, 14, 15 };
    private static readonly (int Angle, string Pose)[] OtherPoses = { (0, "01"), (5, "02") };
    private static readonly Dictionary<(int, int), (int Aa, string Pose)> Index = BuildIndex();

    private static Dictionary<(int, int), (int, string)> BuildIndex()
    {
        var d = new Dictionary<(int, int), (int, string)>();
        int n = 0;
        foreach (var w in MeleeOrder) foreach (var (a, p) in MeleePoses) d[(w, a)] = (++n, p);
        foreach (var w in OtherOrder) foreach (var (a, p) in OtherPoses) d[(w, a)] = (++n, p);
        return d;
    }

    public static string WeaponFile(int weaponId) => WeaponSpriteBase[weaponId] + ".png";

    /// <summary>事前合成画像のファイル名。対象外はnull。variantは "a"(待機) / "b"(歩行)。</summary>
    public static string? FileName(int charId, int weaponId, int angleDeg, string variant)
    {
        if (!CharInfo.TryGetValue(charId, out var info) || !Index.TryGetValue((weaponId, angleDeg), out var e)) return null;
        string ff = variant == "b" ? "01" : "00";
        string wname = WeaponSpriteBase[weaponId].Split('_', 3)[^1];
        return $"{e.Aa:00}_{ff}_{info.Bbb:000}{info.Name}_{weaponId}_{wname}_{e.Pose}.png";
    }

    /// <summary>武器を振る/撃つ動作の角度(攻撃開始からの経過msで決まる)。近接=振り下ろし(-75=上げる→+75=下ろす→通常。0.29から。0.28までは+75→-75→通常で、下ろしてから上げる順だった)、射撃/爆発=反動(+5→通常)。</summary>
    public static int Angle(AttackType type, double elapsedMs)
    {
        if (elapsedMs < 0) return 0;
        if (type == AttackType.Melee) return elapsedMs < 50 ? -75 : elapsedMs < 100 ? 75 : 0;
        return elapsedMs < 50 ? 5 : 0;
    }
}
