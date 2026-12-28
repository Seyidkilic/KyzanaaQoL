using System;
using System.Collections.Generic;
using HarmonyLib;
using KyzanaaQoL.Util;
using UnityEngine;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Feature 7 - AutoLootMagnet.
    ///
    /// Vanilla pickup: Item.OnTriggerStay fires when the dropped item touches the local player's collider
    /// ("Player" layer, "Local" tag) and then sends ClientSend.PickupItem(objectID); the host decides who gets it.
    /// The magnet measures the gap between the item and the local player's collider (ClosestPoint) and, when
    /// that gap is within ExtraPickupRadius (1.5 m by default), slides the item into the player. The vanilla
    /// trigger then does the actual pickup, so the network path, the host's authority and the inventory checks
    /// are unchanged - nothing can duplicate.
    /// </summary>
    internal class LootMagnet : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<Item, bool> PickedUp = AccessTools.FieldRefAccess<Item, bool>("pickedUp");
        private static readonly AccessTools.FieldRef<Item, bool> ReadyToPickUp = AccessTools.FieldRefAccess<Item, bool>("readyToPickUp");

        private readonly List<Item> pulling = new List<Item>();
        private readonly Dictionary<Item, bool> madeKinematic = new Dictionary<Item, bool>();
        private readonly Dictionary<int, float> firstSeen = new Dictionary<int, float>();
        private readonly List<Collider> playerColliders = new List<Collider>();
        private PlayerMovement collidersFor;
        private float nextScan;
        private float nextCleanup;
        private int playerLayer = -1;

        private void Update()
        {
            if (!ModConfig.AutoLootMagnet.Value || !Game.InGame || ItemManager.Instance == null || ItemManager.Instance.list == null
                || InventoryUI.Instance == null)
            {
                pulling.Clear();
                RestorePhysics();
                return;
            }
            try
            {
                if (Time.time >= nextScan)
                {
                    nextScan = Time.time + 0.1f;
                    Scan();
                    RestorePhysics();
                }
                Pull();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"LootMagnet: {e.Message}");
                pulling.Clear();
            }
        }

        private void RefreshPlayerColliders()
        {
            if (collidersFor == PlayerMovement.Instance && playerColliders.Count > 0 && playerColliders.TrueForAll(c => c != null))
            {
                return;
            }
            collidersFor = PlayerMovement.Instance;
            playerColliders.Clear();
            if (playerLayer < 0)
            {
                playerLayer = LayerMask.NameToLayer("Player");
            }
            foreach (Collider c in PlayerMovement.Instance.GetComponentsInChildren<Collider>())
            {
                if (c != null && c.gameObject.layer == playerLayer && c.CompareTag("Local"))
                {
                    playerColliders.Add(c);
                }
            }
        }

        /// <summary>Distance from p to the local player's pickup surface (the colliders the vanilla trigger uses).</summary>
        private float GapToPlayer(Vector3 p, Vector3 playerPos)
        {
            float best = float.MaxValue;
            foreach (Collider c in playerColliders)
            {
                if (c == null || !c.enabled)
                {
                    continue;
                }
                float d = Vector3.Distance(c.ClosestPoint(p), p);
                if (d < best)
                {
                    best = d;
                }
            }
            if (best == float.MaxValue)
            {
                best = Mathf.Max(0f, Vector3.Distance(playerPos + Vector3.up, p) - 1f);
            }
            return best;
        }

        private void Scan()
        {
            RefreshPlayerColliders();
            pulling.Clear();
            Vector3 me = PlayerMovement.Instance.transform.position;
            float extra = Mathf.Max(0f, ModConfig.ExtraPickupRadius.Value);
            float delay = Mathf.Max(0f, ModConfig.MagnetDelaySeconds.Value);
            float now = Time.time;
            float roughSq = (extra + 4f) * (extra + 4f);

            foreach (KeyValuePair<int, GameObject> kv in ItemManager.Instance.list)
            {
                GameObject go = kv.Value;
                if (go == null)
                {
                    continue;
                }
                if (!firstSeen.TryGetValue(kv.Key, out float seen))
                {
                    firstSeen[kv.Key] = now;
                    continue;
                }
                if (now - seen < delay)
                {
                    continue;
                }
                Vector3 pos = go.transform.position;
                if ((pos - me).sqrMagnitude > roughSq)
                {
                    continue;
                }
                Item item = go.GetComponent<Item>();
                if (item == null || PickedUp(item) || !ReadyToPickUp(item) || InventoryUI.Instance.pickupCooldown)
                {
                    continue;
                }
                if (item.item != null && !InventoryUI.Instance.CanPickup(item.item))
                {
                    continue;
                }
                float itemExtent = 0f;
                Collider ic = go.GetComponent<Collider>();
                if (ic != null)
                {
                    itemExtent = ic.bounds.extents.magnitude * 0.5f;
                }
                float gap = GapToPlayer(pos, me) - itemExtent;
                if (gap > 0.05f && gap <= extra)
                {
                    pulling.Add(item);
                }
            }

            if (now >= nextCleanup)
            {
                nextCleanup = now + 10f;
                List<int> dead = null;
                foreach (int id in firstSeen.Keys)
                {
                    if (!ItemManager.Instance.list.ContainsKey(id))
                    {
                        (dead ??= new List<int>()).Add(id);
                    }
                }
                if (dead != null)
                {
                    foreach (int id in dead)
                    {
                        firstSeen.Remove(id);
                    }
                }
            }
        }

        /// <summary>Items that left the magnet (moved away, inventory full) fall normally again.</summary>
        private void RestorePhysics()
        {
            if (madeKinematic.Count == 0)
            {
                return;
            }
            List<Item> done = null;
            foreach (Item item in madeKinematic.Keys)
            {
                if (item != null && pulling.Contains(item))
                {
                    continue;
                }
                (done ??= new List<Item>()).Add(item);
                if (item != null && !PickedUp(item))
                {
                    Rigidbody rb = item.GetComponent<Rigidbody>();
                    if (rb != null)
                    {
                        rb.isKinematic = false;
                    }
                }
            }
            if (done != null)
            {
                foreach (Item item in done)
                {
                    madeKinematic.Remove(item);
                }
            }
        }

        private void Pull()
        {
            if (pulling.Count == 0)
            {
                return;
            }
            Vector3 target = PlayerMovement.Instance.transform.position + Vector3.up * 0.6f;
            float step = Mathf.Max(0.1f, ModConfig.MagnetPullSpeed.Value) * Time.deltaTime;
            for (int i = pulling.Count - 1; i >= 0; i--)
            {
                Item item = pulling[i];
                if (item == null || PickedUp(item))
                {
                    pulling.RemoveAt(i);
                    continue;
                }
                Rigidbody rb = item.GetComponent<Rigidbody>();
                if (rb != null && !rb.isKinematic)
                {
                    rb.velocity = Vector3.zero;
                    rb.isKinematic = true;
                    madeKinematic[item] = true;
                }
                Transform t = item.transform;
                t.position = Vector3.MoveTowards(t.position, target, step);
            }
        }
    }
}
