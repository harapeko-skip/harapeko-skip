using QbSim.Core.Characters;
using QbSim.Core.Combat;

namespace QbSim.Core.Battle;

/// <summary>戦闘に入る前に決まっている構成(キャラ・能力値・愛・武器)。戦闘中は変更しない。</summary>
public sealed record Loadout(
    int CharacterId, BaseStatus Base, int Love, int Level, int StartWave,
    SimWeapon Main, WeaponBonus MainBonus, WeaponBonus SubBonus, int? SubWeaponId);

/// <summary>方向入力(複数同時指定で斜め移動)。</summary>
[Flags]
public enum Direction { None = 0, Left = 1, Right = 2, Up = 4, Down = 8 }
