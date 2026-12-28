using System;
using HarmonyLib;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Feature 1 - NoVillagerAggroOnChiefChest (host-authoritative).
    ///
    /// Vanilla: ServerHandle.RequestChest -> ChestInteract.ServerExecute -> ChiefChestInteract.WhenOpened,
    /// which calls WoodmanBehaviour.MakeAggressive on every villager of the camp's MobZone. That path only
    /// runs on the host, and villager AI (MobServerNeutral / MobServerEnemy) also only runs on the host, so
    /// skipping the aggro call here keeps every client peaceful as well.
    /// Damaging a villager still angers the camp through WoodmanBehaviour.SlowUpdate (vanilla behaviour).
    /// </summary>
    [HarmonyPatch(typeof(ChiefChestInteract), "WhenOpened")]
    internal static class ChiefChestPeacePatch
    {
        private static bool Prefix(ChiefChestInteract __instance)
        {
            if (!ModConfig.NoVillagerAggroOnChiefChest.Value || __instance == null)
            {
                return true;
            }
            try
            {
                if (__instance.alreadyOpened)
                {
                    return false;
                }
                __instance.alreadyOpened = true;
                if (AchievementManager.Instance != null)
                {
                    AchievementManager.Instance.OpenChiefChest();
                }
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"ChiefChestPeace: {e.Message}");
                return true;
            }
        }
    }
}
