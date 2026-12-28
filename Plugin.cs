using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using KyzanaaQoL.Features;
using KyzanaaQoL.Util;
using UnityEngine;

namespace KyzanaaQoL
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.kyzanaa.kyzanaaqol";
        public const string Name = "KyzanaaQoL";
        public const string Version = "1.1.0";

        internal static ManualLogSource Log;
        internal static Harmony HarmonyInstance;

        private void Awake()
        {
            Log = Logger;
            ModConfig.Bind(Config);
            ItemManagerRepair.Init();

            HarmonyInstance = new Harmony(Guid);
            PatchAllSafely();

            // Runtime behaviours live on their own persistent object so they survive scene loads.
            var runtime = new GameObject("KyzanaaQoL.Runtime");
            DontDestroyOnLoad(runtime);
            runtime.hideFlags = HideFlags.HideAndDontSave;
            runtime.AddComponent<QoLNet>();
            runtime.AddComponent<ChestChoiceHost>();
            runtime.AddComponent<ChestChoiceUI>();
            runtime.AddComponent<MapMarkerTracker>();
            runtime.AddComponent<MinimapHud>();
            runtime.AddComponent<CombatHud>();
            runtime.AddComponent<LootMagnet>();
            runtime.AddComponent<Rejoin>();

            Log.LogInfo($"{Name} {Version} loaded.");
        }

        /// <summary>
        /// Applies every [HarmonyPatch] class on its own so one failing patch (e.g. after a game update)
        /// only disables that hook instead of the whole mod.
        /// </summary>
        private static void PatchAllSafely()
        {
            int ok = 0, failed = 0;
            foreach (Type type in AccessTools.GetTypesFromAssembly(typeof(Plugin).Assembly))
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0)
                {
                    continue;
                }
                try
                {
                    HarmonyInstance.CreateClassProcessor(type).Patch();
                    ok++;
                }
                catch (Exception e)
                {
                    failed++;
                    Log.LogError($"Patch {type.Name} failed: {e}");
                }
            }
            Log.LogInfo($"Harmony patches applied: {ok}, failed: {failed}.");
        }
    }
}
