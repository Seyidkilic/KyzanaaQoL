# KyzanaaQoL

Quality of life mod for **Muck** (BepInEx 5 + Harmony). Features 1 to 9 can each be turned off in
`BepInEx/config/com.kyzanaa.kyzanaaqol.cfg`.

| # | Feature | Who needs the mod |
|---|---------|-------------------|
| 1 | **Peaceful Chief chests**: opening a village Chief chest no longer makes the villagers hostile | Host |
| 2 | **Map markers & minimap**: villages and live bosses on the M map, plus a corner minimap (`N` cycles small / large / hidden) | Each player |
| 3 | **250 stacks** in your own inventory and hotbar. Chests, furnaces and cauldrons stay at the vanilla 69 | Each player |
| 4 | **Powerup tooltips**: hover a powerup icon to see its stack count and exact bonuses | Each player |
| 5 | **3-choice chests**: powerup chests let you pick 1 of 3 (keys 1/2/3 or click). You get it at once, nothing to pick up | Host (plus the opener to get the choice window) |
| 6 | **Combat HUD**: `HP / max` over nearby and targeted mobs, a boss HP panel, a night/boss timer, bigger damage numbers | Each player |
| 7 | **Loot magnet**: items and powerups within 1.5 m of your pickup reach are pulled into you | Each player |
| 8 | **No chain building collapse**: breaking one piece only removes that piece | Host |
| 9 | **Rejoin**: come back to a running game with all your items after a crash, a lost connection or leaving | Host and the player who comes back |
| 10 | **Same chest contents for everybody**: Muck rolled the amounts in the island's chests separately on every PC | Each player |

## Multiplayer

- **Host-authoritative features** (1, 5, 8) are decided by the host. When the host runs the mod they work for
  everyone, including players without it.
- **Chest choices** use the normal game drop and pickup. Only the host spawns the chosen powerup and hands it to
  the opener, so nothing can be duplicated and nobody else can grab it. Players without the mod get theirs at once
  too. With `ChestPowerupToPlayer` off it drops at the opener's feet instead. A modded host says it is running KyzanaaQoL with one chat line at the
  start of a game. Modded clients hide that line, but players without the mod see it once. If the opener
  doesn't have the mod, or doesn't answer within `ChoiceTimeoutSeconds`, they get the normal random powerup
  or the first option.
- **Stacks**: networked containers never go over 69. If you put a stack larger than 69 into a chest, it is split
  and you keep holding the rest.

## Rejoin

Muck closes the lobby when a game starts, so whoever drops out is gone for good. With this mod (1.1.0 or newer) on the host
and on your PC:

1. Your game tells the host once a second what you own.
2. When you drop out, the host keeps your seat and opens the lobby again.
3. Press **Rejoin** at the bottom of the main menu. It is still there after a crash or a restart, for 6 hours.
4. You load the same island as it is now, with its buildings, chests, day and mobs, and get back your items, armor,
   powerups, health and place.

Good to know:

- Only players who were in that game are let in; anybody else who enters the open lobby is sent back.
- After a lost connection the host can take up to a minute to notice. The button keeps trying meanwhile.
- After a crash or a lost connection, changes from the last second before it can be missing.
- If you were dead, you come back alive. Your items are where you died, as usual.
- Players removed with `/kick` stay out unless the host turns on `LetKickedPlayersReturn`.
- The game has to be still running: when the host leaves, it is over for everybody.
- This mod is made to be played on its own. You can combine it with other big mods, but expect bugs.

## Config (`BepInEx/config/com.kyzanaa.kyzanaaqol.cfg`)

| Section | Key | Default |
|---|---|---|
| 1. Chief Chest | `NoVillagerAggroOnChiefChest` | `true` |
| 2. Map Markers & Minimap | `MapMarkers`, `ShowVillages`, `ShowBosses`, `MinimapEnabled` | `true` |
| | `MinimapToggleKey` | `N` |
| | `MinimapSize` / `MinimapLargeSize` / `MinimapRange` | `200` / `340` / `160` |
| 3. Inventory Stacks | `PlayerInventoryStack250` / `PlayerStackLimit` | `true` / `250` |
| 4. Powerup Tooltip | `PowerupHoverStats` | `true` |
| 5. Chest Choices | `ThreeChoiceChests` / `ChestPowerupToPlayer` / `DropChestLootAtPlayer` / `ChoiceTimeoutSeconds` | `true` / `true` / `true` / `30` |
| 6. Combat HUD | `ShowEnemyHp`, `ShowBossHp`, `ShowWaveTimer`, `ImprovedDamageNumbers` | `true` |
| | `EnemyHpRange` / `MaxEnemyHpLabels` / `DamageNumberScale` | `45` / `10` / `1.4` |
| 7. Loot Magnet | `AutoLootMagnet` / `ExtraPickupRadius` / `MagnetPullSpeed` / `MagnetDelaySeconds` | `true` / `1.5` / `14` / `1.25` |
| 8. Buildings | `NoChainBuildingCollapse` | `true` |
| 9. Rejoin | `Rejoin` / `LetKickedPlayersReturn` | `true` / `false` |

## Install

With r2modman / Thunderstore Mod Manager: install the package. By hand: put `KyzanaaQoL.dll` in
`Muck/BepInEx/plugins/`.

## Building from source

```
dotnet build -c Release
python package.py
```

The project looks for Muck in the usual Steam library folders and for BepInEx in the game folder or in your
r2modman / Thunderstore Mod Manager `Default` profile. If it can't find them, pass the paths yourself:
`-p:MuckDir="D:\Games\Muck"` and `-p:BepInExCore="...\BepInEx\core"`. Add `-p:DeployToGame=true` to copy the
DLL into `BepInEx/plugins` after the build. `package.py` writes `release/KyzanaaQoL-1.1.0.zip`.
