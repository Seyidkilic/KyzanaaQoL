using System;
using System.Collections.Generic;
using HarmonyLib;
using KyzanaaQoL.Util;
using UnityEngine;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Feature 2a - world map markers.
    ///
    /// Villages are GenerateCamp objects (CampSpawner -> GenerateCamp.MakeCamp, seeded, so every peer has them).
    /// Bosses are Mob instances in MobManager.Instance.mobs whose mobType.boss is set or that were spawned as a
    /// boss (Mob.bossType != None). Markers go through the game's own Map.AddMarker / Map.RemoveMarker, so they
    /// pan and zoom with the vanilla map.
    /// </summary>
    internal class MapMarkerTracker : MonoBehaviour
    {
        internal static readonly List<Transform> Villages = new List<Transform>();
        internal static readonly List<Mob> Bosses = new List<Mob>();

        private static readonly Color VillageColor = new Color(1f, 0.85f, 0.3f);
        private static readonly Color BossColor = new Color(1f, 0.25f, 0.25f);

        private readonly Dictionary<int, Map.MapMarker> villageMarkers = new Dictionary<int, Map.MapMarker>();
        private readonly Dictionary<int, Map.MapMarker> bossMarkers = new Dictionary<int, Map.MapMarker>();
        private Map boundMap;
        private float nextBossScan;
        private float nextVillageScan;
        private int villageScans;

        internal static void RegisterVillage(Transform t)
        {
            if (t != null && !Villages.Contains(t))
            {
                Villages.Add(t);
            }
        }

        public static bool IsBoss(Mob m) =>
            m != null && ((m.mobType != null && m.mobType.boss) || m.bossType != Mob.BossType.None);

        private void Update()
        {
            if (Map.Instance != boundMap)
            {
                // New world (or back to menu): markers of the old map are gone with it.
                boundMap = Map.Instance;
                villageMarkers.Clear();
                bossMarkers.Clear();
                Villages.Clear();
                Bosses.Clear();
                villageScans = 0;
                nextVillageScan = Time.unscaledTime + 2f;
            }
            if (!Game.InGame || boundMap == null)
            {
                return;
            }

            float now = Time.unscaledTime;
            if (now >= nextVillageScan && villageScans < 6)
            {
                villageScans++;
                nextVillageScan = now + 5f;
                ScanVillages();
            }
            if (now >= nextBossScan)
            {
                nextBossScan = now + 1f;
                ScanBosses();
                SyncMarkers();
            }
        }

        private static void ScanVillages()
        {
            try
            {
                foreach (GenerateCamp camp in FindObjectsOfType<GenerateCamp>())
                {
                    RegisterVillage(camp.transform);
                }
                Villages.RemoveAll(v => v == null);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Village scan: {e.Message}");
            }
        }

        private static void ScanBosses()
        {
            Bosses.Clear();
            if (MobManager.Instance == null || MobManager.Instance.mobs == null)
            {
                return;
            }
            foreach (Mob m in MobManager.Instance.mobs.Values)
            {
                if (m != null && IsBoss(m))
                {
                    Bosses.Add(m);
                }
            }
        }

        private void SyncMarkers()
        {
            bool on = ModConfig.MapMarkers.Value;
            Sync(villageMarkers, on && ModConfig.MapShowVillages.Value ? Villages : null, _ => "Village", VillageColor, 1.1f);
            var bossTransforms = new List<Transform>(Bosses.Count);
            foreach (Mob b in Bosses)
            {
                bossTransforms.Add(b.transform);
            }
            Sync(bossMarkers, on && ModConfig.MapShowBosses.Value ? bossTransforms : null, BossName, BossColor, 1.4f);
        }

        private static string BossName(Transform t)
        {
            Hitable h = t != null ? t.GetComponent<Hitable>() : null;
            return h != null && !string.IsNullOrEmpty(h.entityName) ? h.entityName : "Boss";
        }

        private void Sync(Dictionary<int, Map.MapMarker> markers, List<Transform> wanted, Func<Transform, string> name, Color color, float scale)
        {
            var keep = new HashSet<int>();
            if (wanted != null)
            {
                foreach (Transform t in wanted)
                {
                    if (t == null)
                    {
                        continue;
                    }
                    int key = t.GetInstanceID();
                    keep.Add(key);
                    if (!markers.ContainsKey(key))
                    {
                        Map.MapMarker marker = AddMarker(t, name(t), color, scale);
                        if (marker != null)
                        {
                            markers[key] = marker;
                        }
                    }
                }
            }
            List<int> remove = null;
            foreach (KeyValuePair<int, Map.MapMarker> kv in markers)
            {
                if (!keep.Contains(kv.Key))
                {
                    (remove ??= new List<int>()).Add(kv.Key);
                }
            }
            if (remove == null)
            {
                return;
            }
            foreach (int key in remove)
            {
                try
                {
                    boundMap.RemoveMarker(markers[key]);
                }
                catch (Exception)
                {
                    // marker object already destroyed with its target
                }
                markers.Remove(key);
            }
        }

        private Map.MapMarker AddMarker(Transform t, string label, Color color, float scale)
        {
            try
            {
                Map.MarkerType type = boundMap.markerTextures != null && boundMap.markerTextures.Length > (int)Map.MarkerType.Other
                    ? Map.MarkerType.Other
                    : Map.MarkerType.Ping;
                return boundMap.AddMarker(t, type, null, color, label, scale);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Map marker '{label}': {e.Message}");
                return null;
            }
        }
    }

    [HarmonyPatch(typeof(GenerateCamp), nameof(GenerateCamp.MakeCamp))]
    internal static class VillageRegisterPatch
    {
        private static void Postfix(GenerateCamp __instance)
        {
            if (__instance != null)
            {
                MapMarkerTracker.RegisterVillage(__instance.transform);
            }
        }
    }
}
