using System;
using HarmonyLib;
using KyzanaaQoL.Util;
using UnityEngine;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Feature 8 - NoChainBuildingCollapse (host-authoritative).
    ///
    /// Vanilla: when a build piece is destroyed, BuildDestruction.OnDestroy runs on every peer. Each neighbour
    /// that is no longer connected to a directly-grounded piece calls BuildDestruction.DestroyBuild, which does
    /// Hitable.Hit(hp, 1f, hitEffect: 1, transform.position, weaponType: -1) -> ClientSend.PlayerHitObject.
    /// The host applies those hits in ServerHandle.PlayerHitObject, so the whole floating structure falls.
    ///
    /// Client side: the OnDestroy chain is skipped. Host side: collapse hits sent by players without the mod
    /// are recognised by their signature and ignored, so the base stays intact for everyone.
    /// </summary>
    [HarmonyPatch(typeof(BuildDestruction), "OnDestroy")]
    internal static class NoChainCollapseOnDestroyPatch
    {
        private static bool Prefix(BuildDestruction __instance)
        {
            if (!ModConfig.NoChainBuildingCollapse.Value)
            {
                return true;
            }
            if (__instance != null)
            {
                __instance.destroyed = true;
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(ServerHandle), nameof(ServerHandle.PlayerHitObject))]
    internal static class NoChainCollapseHostGuardPatch
    {
        private static bool Prefix(int fromClient, Packet packet)
        {
            if (!ModConfig.NoChainBuildingCollapse.Value || !Game.IsHost || packet == null)
            {
                return true;
            }
            int start = PacketPeek.Save(packet);
            try
            {
                packet.ReadInt();                 // damage
                int objectId = packet.ReadInt();
                int hitEffect = packet.ReadInt();
                Vector3 pos = packet.ReadVector3();
                int weaponType = packet.ReadInt();

                if (weaponType != (int)PlayerStatus.WeaponHitType.Undefined || hitEffect != 1)
                {
                    return true;
                }
                if (ResourceManager.Instance == null || !ResourceManager.Instance.list.TryGetValue(objectId, out GameObject go) || go == null)
                {
                    return true;
                }
                if (go.GetComponent<BuildDestruction>() == null)
                {
                    return true;
                }
                // DestroyBuild always hits at the exact pivot of the piece; real weapon hits land on the collider surface.
                if ((go.transform.position - pos).sqrMagnitude > 0.0025f)
                {
                    return true;
                }
                Plugin.Log.LogDebug($"Blocked chain-collapse hit on build {objectId} from client {fromClient}.");
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"NoChainCollapse guard: {e.Message}");
                return true;
            }
            finally
            {
                PacketPeek.Restore(packet, start);
            }
        }
    }
}
