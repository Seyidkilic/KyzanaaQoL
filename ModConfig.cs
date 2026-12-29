using BepInEx.Configuration;
using UnityEngine;

namespace KyzanaaQoL
{
    /// <summary>All BepInEx config entries. Every feature reads its toggle live, so edits apply without restarting.</summary>
    internal static class ModConfig
    {
        // 1. Chief chest
        public static ConfigEntry<bool> NoVillagerAggroOnChiefChest;

        // 2. Map markers and minimap
        public static ConfigEntry<bool> MapMarkers;
        public static ConfigEntry<bool> MapShowVillages;
        public static ConfigEntry<bool> MapShowBosses;
        public static ConfigEntry<bool> MinimapEnabled;
        public static ConfigEntry<KeyCode> MinimapToggleKey;
        public static ConfigEntry<float> MinimapSize;
        public static ConfigEntry<float> MinimapLargeSize;
        public static ConfigEntry<float> MinimapRange;

        // 3. Stacks
        public static ConfigEntry<bool> PlayerInventoryStack250;
        public static ConfigEntry<int> PlayerStackLimit;

        // 4. Powerup tooltip
        public static ConfigEntry<bool> PowerupHoverStats;

        // 5. Chest choices
        public static ConfigEntry<bool> ThreeChoiceChests;
        public static ConfigEntry<bool> ChestPowerupToPlayer;
        public static ConfigEntry<bool> DropChestLootAtPlayer;
        public static ConfigEntry<float> ChoiceTimeoutSeconds;

        // 6. Combat HUD
        public static ConfigEntry<bool> ShowEnemyHp;
        public static ConfigEntry<bool> ShowBossHp;
        public static ConfigEntry<bool> ShowWaveTimer;
        public static ConfigEntry<bool> ImprovedDamageNumbers;
        public static ConfigEntry<float> EnemyHpRange;
        public static ConfigEntry<int> MaxEnemyHpLabels;
        public static ConfigEntry<float> DamageNumberScale;

        // 7. Magnet
        public static ConfigEntry<bool> AutoLootMagnet;
        public static ConfigEntry<float> ExtraPickupRadius;
        public static ConfigEntry<float> MagnetPullSpeed;
        public static ConfigEntry<float> MagnetDelaySeconds;

        // 8. Buildings
        public static ConfigEntry<bool> NoChainBuildingCollapse;

        // 9. Rejoin
        public static ConfigEntry<bool> Rejoin;
        public static ConfigEntry<bool> LetKickedPlayersReturn;

        public static void Bind(ConfigFile cfg)
        {
            const string s1 = "1. Chief Chest";
            NoVillagerAggroOnChiefChest = cfg.Bind(s1, "NoVillagerAggroOnChiefChest", true,
                "Opening a village Chief chest no longer turns the villagers hostile. Enforced by the host. Hitting a villager still angers the village (vanilla).");

            const string s2 = "2. Map Markers & Minimap";
            MapMarkers = cfg.Bind(s2, "MapMarkers", true, "Add village and boss markers to the world map (M).");
            MapShowVillages = cfg.Bind(s2, "ShowVillages", true, "Show villages on the world map and minimap.");
            MapShowBosses = cfg.Bind(s2, "ShowBosses", true, "Show active bosses on the world map and minimap.");
            MinimapEnabled = cfg.Bind(s2, "MinimapEnabled", true, "Show the corner minimap when a game starts. The toggle key still cycles it.");
            MinimapToggleKey = cfg.Bind(s2, "MinimapToggleKey", KeyCode.N, "Cycles the minimap: small -> large -> hidden.");
            MinimapSize = cfg.Bind(s2, "MinimapSize", 200f, new ConfigDescription("Minimap size in pixels (small mode).", new AcceptableValueRange<float>(100f, 600f)));
            MinimapLargeSize = cfg.Bind(s2, "MinimapLargeSize", 340f, new ConfigDescription("Minimap size in pixels (large mode).", new AcceptableValueRange<float>(150f, 900f)));
            MinimapRange = cfg.Bind(s2, "MinimapRange", 160f, new ConfigDescription("World units shown from the centre to the edge of the minimap.", new AcceptableValueRange<float>(40f, 1000f)));

            const string s3 = "3. Inventory Stacks";
            PlayerInventoryStack250 = cfg.Bind(s3, "PlayerInventoryStack250", true,
                "Stackable items stack up to PlayerStackLimit in your own inventory and hotbar. Chests, furnaces and cauldrons stay at the vanilla limit (69) so multiplayer sync is unchanged.");
            PlayerStackLimit = cfg.Bind(s3, "PlayerStackLimit", 250, new ConfigDescription("Stack limit for your own inventory.", new AcceptableValueRange<int>(69, 999)));

            const string s4 = "4. Powerup Tooltip";
            PowerupHoverStats = cfg.Bind(s4, "PowerupHoverStats", true, "Hovering a powerup icon shows its stack count and exact stat bonuses.");

            const string s5 = "5. Chest Choices";
            ThreeChoiceChests = cfg.Bind(s5, "ThreeChoiceChests", true,
                "Powerup chests offer 3 powerups to pick from (keys 1/2/3 or click). Needs the host to run KyzanaaQoL; players without the mod get the vanilla random roll.");
            ChestPowerupToPlayer = cfg.Bind(s5, "ChestPowerupToPlayer", true, "The chest powerup goes straight to the player who opened the chest, nobody has to pick it up (host setting).");
            DropChestLootAtPlayer = cfg.Bind(s5, "DropChestLootAtPlayer", true, "If ChestPowerupToPlayer is off: the powerup drops at the feet of the player who opened the chest and not at the chest (host setting).");
            ChoiceTimeoutSeconds = cfg.Bind(s5, "ChoiceTimeoutSeconds", 30f, new ConfigDescription("Host only: if no choice arrives in this many seconds, the first option is given.", new AcceptableValueRange<float>(5f, 300f)));

            const string s6 = "6. Combat HUD";
            ShowEnemyHp = cfg.Bind(s6, "ShowEnemyHp", true, "Numeric HP (current / max) above nearby and targeted mobs.");
            ShowBossHp = cfg.Bind(s6, "ShowBossHp", true, "Compact panel with HP of every active boss.");
            ShowWaveTimer = cfg.Bind(s6, "ShowWaveTimer", true, "Corner timer: time until night and until the next boss night.");
            ImprovedDamageNumbers = cfg.Bind(s6, "ImprovedDamageNumbers", true, "Bigger, bold, rounded damage numbers.");
            EnemyHpRange = cfg.Bind(s6, "EnemyHpRange", 45f, new ConfigDescription("Max distance for mob HP labels.", new AcceptableValueRange<float>(5f, 200f)));
            MaxEnemyHpLabels = cfg.Bind(s6, "MaxEnemyHpLabels", 10, new ConfigDescription("Max number of mob HP labels at once (nearest first).", new AcceptableValueRange<int>(1, 50)));
            DamageNumberScale = cfg.Bind(s6, "DamageNumberScale", 1.4f, new ConfigDescription("Size multiplier for damage numbers.", new AcceptableValueRange<float>(0.5f, 4f)));

            const string s7 = "7. Loot Magnet";
            AutoLootMagnet = cfg.Bind(s7, "AutoLootMagnet", true, "Pull dropped items and powerups into you from further away.");
            ExtraPickupRadius = cfg.Bind(s7, "ExtraPickupRadius", 1.5f, new ConfigDescription("Extra pickup reach in metres beyond the vanilla pickup contact.", new AcceptableValueRange<float>(0f, 20f)));
            MagnetPullSpeed = cfg.Bind(s7, "MagnetPullSpeed", 14f, new ConfigDescription("Pull speed in metres per second.", new AcceptableValueRange<float>(1f, 100f)));
            MagnetDelaySeconds = cfg.Bind(s7, "MagnetDelaySeconds", 1.25f, new ConfigDescription("Items must exist this long before the magnet pulls them (so items you throw away are not pulled straight back).", new AcceptableValueRange<float>(0f, 10f)));

            const string s8 = "8. Buildings";
            NoChainBuildingCollapse = cfg.Bind(s8, "NoChainBuildingCollapse", true,
                "Breaking one building piece only destroys that piece; pieces resting on it no longer collapse. Enforced by the host.");

            const string s9 = "9. Rejoin";
            Rejoin = cfg.Bind(s9, "Rejoin", true,
                "Players who lose the connection or leave can come back to the running game with all their items, powerups and health. Needs the mod on the host and on the player who comes back.");
            LetKickedPlayersReturn = cfg.Bind(s9, "LetKickedPlayersReturn", false,
                "Host: players who were removed with /kick may come back too.");
        }
    }
}
