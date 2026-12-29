using System;
using System.Collections.Generic;
using HarmonyLib;
using KyzanaaQoL.Util;
using UnityEngine;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Feature 5 - ThreeChoiceChestDropAtPlayer.
    ///
    /// Vanilla: LootContainerInteract.Interact -> ClientSend.PickupInteract -> ServerHandle.ItemInteract, which
    /// calls LocalExecute (opener, if host), AllExecute (open/destroy chest) and ServerExecute (host rolls
    /// ItemManager.GetRandomPowerup and drops it at the chest with ItemManager.DropPowerupAtPosition +
    /// ServerSend.DropPowerupAtPosition). Remote openers get LocalExecute from ClientHandle.PickupInteract.
    ///
    /// Mod: the host replaces ServerExecute. Options are rolled deterministically from (world seed, chest id)
    /// so host and opener compute the same 3 powerups without extra packets. The opener picks in a small UI;
    /// the host then spawns exactly one powerup through the normal vanilla drop path at the opener's feet and, unless
    /// switched off, picks it up for the opener at once.
    /// Only the host ever spawns, so nothing can be duplicated. Openers without the mod get the vanilla roll.
    /// </summary>
    internal static class ChestChoiceLogic
    {
        public static Powerup[] Roll(LootContainerInteract chest)
        {
            ItemManager im = ItemManager.Instance;
            int seed = unchecked(GameManager.GetSeed() * 486187739 + chest.GetId() * 16777619 + 0x51ED);
            var rng = new System.Random(seed);
            var picks = new List<Powerup>(3);

            if (chest.testPowerup && chest.powerupToTest != null)
            {
                picks.Add(chest.powerupToTest);
            }
            float w = Mathf.Max(0f, chest.white), b = Mathf.Max(0f, chest.blue), g = Mathf.Max(0f, chest.gold);
            float total = w + b + g;
            for (int attempt = 0; attempt < 60 && picks.Count < 3; attempt++)
            {
                Powerup[] pool;
                double r = rng.NextDouble() * (total > 0f ? total : 1f);
                if (total <= 0f || r < w)
                {
                    pool = im.powerupsWhite;
                }
                else if (r < w + b)
                {
                    pool = im.powerupsBlue;
                }
                else
                {
                    pool = im.powerupsOrange;
                }
                if (pool == null || pool.Length == 0)
                {
                    continue;
                }
                Powerup p = pool[rng.Next(pool.Length)];
                if (p != null && !picks.Contains(p))
                {
                    picks.Add(p);
                }
            }
            return picks.ToArray();
        }

        public static Vector3 DropPosition(int clientId, Vector3 chestPos)
        {
            if (ModConfig.DropChestLootAtPlayer.Value && Game.TryGetPlayerPosition(clientId, out Vector3 feet))
            {
                return feet + Vector3.up * 0.6f;
            }
            return chestPos;
        }

        /// <summary>
        /// Host only: spawn one powerup through the vanilla drop path (local + broadcast) and let the opener pick it up
        /// in the same moment. Both messages are reliable and in order, so it also works for openers without the mod.
        /// </summary>
        public static void Give(int powerupId, int clientId, Vector3 chestPos)
        {
            Vector3 pos = DropPosition(clientId, chestPos);
            int objectId = ItemManager.Instance.GetNextId();
            ItemManager.Instance.DropPowerupAtPosition(powerupId, pos, objectId);
            ServerSend.DropPowerupAtPosition(powerupId, objectId, pos);
            // Somebody who died or left meanwhile finds it on the ground.
            if (ModConfig.ChestPowerupToPlayer.Value && CanReceive(clientId))
            {
                using (var packet = new Packet(BitConverter.GetBytes(objectId)))
                {
                    ServerHandle.ItemPickedUp(clientId, packet);
                }
            }
        }

        private static bool CanReceive(int clientId)
        {
            return GameManager.players != null && GameManager.players.TryGetValue(clientId, out PlayerManager body) && body != null && !body.dead
                && Server.clients.TryGetValue(clientId, out Client client) && client != null && client.player != null && !client.player.dead;
        }
    }

    /// <summary>Host side: waits for the opener's choice, with a timeout fallback.</summary>
    internal class ChestChoiceHost : MonoBehaviour
    {
        private class Pending
        {
            public int ObjectId;
            public int ClientId;
            public Powerup[] Options;
            public Vector3 ChestPos;
            public float Deadline;
        }

        private static readonly Dictionary<int, Pending> PendingByObject = new Dictionary<int, Pending>();
        private static GameManager session;

        public static float Seconds => Mathf.Max(5f, ModConfig.ChoiceTimeoutSeconds.Value);

        public static void Register(LootContainerInteract chest, int clientId, Powerup[] options)
        {
            PendingByObject[chest.GetId()] = new Pending
            {
                ObjectId = chest.GetId(),
                ClientId = clientId,
                Options = options,
                ChestPos = chest.transform.position,
                Deadline = Time.unscaledTime + Seconds,
            };
        }

        public static void Resolve(int objectId, int clientId, int index)
        {
            if (!Game.IsHost || !PendingByObject.TryGetValue(objectId, out Pending p))
            {
                return;
            }
            if (p.ClientId != clientId)
            {
                Plugin.Log.LogWarning($"Client {clientId} tried to pick for chest {objectId} opened by {p.ClientId}; ignored.");
                return;
            }
            PendingByObject.Remove(objectId);
            index = Mathf.Clamp(index, 0, p.Options.Length - 1);
            Give(p, index);
        }

        private static void Give(Pending p, int index)
        {
            try
            {
                Powerup chosen = p.Options[index];
                ChestChoiceLogic.Give(chosen.id, p.ClientId, p.ChestPos);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"ChestChoice give failed: {e}");
            }
        }

        private void Update()
        {
            if (GameManager.instance != session)
            {
                session = GameManager.instance;
                PendingByObject.Clear();
            }
            if (PendingByObject.Count == 0 || !Game.IsHost)
            {
                return;
            }
            float now = Time.unscaledTime;
            List<Pending> expired = null;
            foreach (Pending p in PendingByObject.Values)
            {
                bool gone = p.ClientId != Game.MyId && (GameManager.players == null || !GameManager.players.ContainsKey(p.ClientId));
                if (now >= p.Deadline || gone)
                {
                    (expired ??= new List<Pending>()).Add(p);
                }
            }
            if (expired == null)
            {
                return;
            }
            foreach (Pending p in expired)
            {
                PendingByObject.Remove(p.ObjectId);
                Give(p, 0);
            }
        }
    }

    [HarmonyPatch(typeof(LootContainerInteract), nameof(LootContainerInteract.ServerExecute))]
    internal static class ChestServerExecutePatch
    {
        private static bool Prefix(LootContainerInteract __instance, int fromClient)
        {
            if (!Game.IsHost || __instance == null)
            {
                return true;
            }
            bool choice = ModConfig.ThreeChoiceChests.Value;
            bool feet = ModConfig.DropChestLootAtPlayer.Value;
            if (!choice && !feet && !ModConfig.ChestPowerupToPlayer.Value)
            {
                return true;
            }
            try
            {
                if (choice && (fromClient == Game.MyId || QoLNet.ClientWantsChoice(fromClient)))
                {
                    Powerup[] options = ChestChoiceLogic.Roll(__instance);
                    if (options.Length > 0)
                    {
                        ChestChoiceHost.Register(__instance, fromClient, options);
                        return false;
                    }
                }

                // Vanilla roll, optionally at the opener's feet.
                Powerup p = ItemManager.Instance.GetRandomPowerup(__instance.white, __instance.blue, __instance.gold);
                if (__instance.testPowerup && __instance.powerupToTest != null)
                {
                    p = __instance.powerupToTest;
                }
                ChestChoiceLogic.Give(p.id, fromClient, __instance.transform.position);
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"ChestChoice ServerExecute: {e}");
                return true;
            }
        }
    }

    /// <summary>Opener side (host or client): show the choice window.</summary>
    [HarmonyPatch(typeof(LootContainerInteract), nameof(LootContainerInteract.LocalExecute))]
    internal static class ChestLocalExecutePatch
    {
        private static void Postfix(LootContainerInteract __instance)
        {
            if (!ModConfig.ThreeChoiceChests.Value || __instance == null)
            {
                return;
            }
            if (!Game.IsHost && !(QoLNet.HostHasMod && QoLNet.HostChoiceEnabled))
            {
                return;
            }
            try
            {
                Powerup[] options = ChestChoiceLogic.Roll(__instance);
                if (options.Length > 0)
                {
                    ChestChoiceUI.Enqueue(__instance.GetId(), options);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"ChestChoice LocalExecute: {e.Message}");
            }
        }
    }

    /// <summary>While the choice window is open, Muck treats it like any other menu (no movement/attacks).</summary>
    [HarmonyPatch(typeof(OtherInput), nameof(OtherInput.OtherUiActive))]
    internal static class ChestChoiceBlocksInputPatch
    {
        private static void Postfix(ref bool __result)
        {
            if (ChestChoiceUI.IsOpen)
            {
                __result = true;
            }
        }
    }

    internal class ChestChoiceUI : MonoBehaviour
    {
        private class Entry
        {
            public int ObjectId;
            public Powerup[] Options;
            public float Closes;
        }

        private static readonly Queue<Entry> Queue = new Queue<Entry>();

        public static bool IsOpen => Queue.Count > 0;

        private GUIStyle title, button, small;
        private bool hadCursorControl;
        private CursorLockMode prevLock;
        private bool prevVisible;

        public static void Enqueue(int objectId, Powerup[] options)
        {
            foreach (Entry e in Queue)
            {
                if (e.ObjectId == objectId)
                {
                    return;
                }
            }
            float seconds = Game.IsHost ? ChestChoiceHost.Seconds : QoLNet.HostChoiceSeconds;
            Queue.Enqueue(new Entry { ObjectId = objectId, Options = options, Closes = seconds > 0f ? Time.unscaledTime + seconds : float.MaxValue });
        }

        private void Update()
        {
            if (Queue.Count == 0)
            {
                ReleaseCursor();
                return;
            }
            if (!Game.InGame)
            {
                Queue.Clear();
                ReleaseCursor();
                return;
            }
            // The host has given the first card by now; a later pick would do nothing.
            if (Time.unscaledTime >= Queue.Peek().Closes)
            {
                Queue.Dequeue();
                return;
            }
            if (!hadCursorControl)
            {
                hadCursorControl = true;
                prevLock = Cursor.lockState;
                prevVisible = Cursor.visible;
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (Game.ChatTyping)
            {
                return;
            }
            Entry top = Queue.Peek();
            for (int i = 0; i < top.Options.Length && i < 3; i++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
                {
                    Choose(i);
                    return;
                }
            }
        }

        private void ReleaseCursor()
        {
            if (!hadCursorControl)
            {
                return;
            }
            hadCursorControl = false;
            bool otherMenuOpen = (Map.Instance != null && Map.Instance.active)
                || (OtherInput.Instance != null && OtherInput.Instance.OtherUiActive())
                || (InventoryUI.Instance != null && InventoryUI.Instance.gameObject.activeInHierarchy);
            if (!otherMenuOpen)
            {
                Cursor.lockState = prevLock == CursorLockMode.None ? CursorLockMode.Locked : prevLock;
                Cursor.visible = prevLock == CursorLockMode.None ? false : prevVisible;
            }
        }

        private void Choose(int index)
        {
            if (Queue.Count == 0)
            {
                return;
            }
            Entry e = Queue.Dequeue();
            if (Game.IsHost)
            {
                ChestChoiceHost.Resolve(e.ObjectId, Game.MyId, index);
            }
            else
            {
                // Chat travels over UDP: send twice, the host ignores duplicates.
                QoLNet.SendToHost($"pick:{e.ObjectId}:{index}");
                QoLNet.SendToHost($"pick:{e.ObjectId}:{index}");
            }
        }

        private void OnGUI()
        {
            if (Queue.Count == 0 || !Game.InGame)
            {
                return;
            }
            EnsureStyles();
            Entry top = Queue.Peek();
            int n = Mathf.Min(3, top.Options.Length);
            const float cardW = 230f, cardH = 190f, gap = 14f;
            float totalW = n * cardW + (n - 1) * gap + 30f;
            float totalH = cardH + 80f;
            var area = new Rect((Screen.width - totalW) / 2f, (Screen.height - totalH) / 2f, totalW, totalH);

            GUI.color = new Color(0f, 0f, 0f, 0.85f);
            GUI.DrawTexture(area, Texture2D.whiteTexture);
            GUI.color = Color.white;
            string extra = Queue.Count > 1 ? $"  ({Queue.Count} chests)" : string.Empty;
            GUI.Label(new Rect(area.x, area.y + 10f, area.width, 30f), "Choose a powerup" + extra, title);

            for (int i = 0; i < n; i++)
            {
                Powerup p = top.Options[i];
                var r = new Rect(area.x + 15f + i * (cardW + gap), area.y + 50f, cardW, cardH);
                string stats = PowerupStats.Describe(p.name, PowerupStats.Count(p) + 1, false);
                string label = $"<size=13><b>[{i + 1}]</b></size>\n<b><color={TierColor(p)}>{p.name}</color></b>\n<size=11><i>{p.description}</i></size>";
                if (!string.IsNullOrEmpty(stats))
                {
                    label += $"\n\n<size=11><color=#9EE29E>After pick: {stats}</color></size>";
                }
                if (GUI.Button(r, label, button))
                {
                    Choose(i);
                    return;
                }
                if (p.sprite != null && p.sprite.texture != null)
                {
                    GUI.DrawTexture(new Rect(r.xMax - 42f, r.y + 6f, 36f, 36f), p.sprite.texture, ScaleMode.ScaleToFit);
                }
            }
            GUI.Label(new Rect(area.x, area.yMax - 26f, area.width, 20f), "Press 1 / 2 / 3 or click.", small);
        }

        private static string TierColor(Powerup p)
        {
            switch (p.tier)
            {
                case Powerup.PowerTier.Blue: return "#00C0FF";
                case Powerup.PowerTier.Orange: return "orange";
                default: return "white";
            }
        }

        private void EnsureStyles()
        {
            if (title != null)
            {
                return;
            }
            title = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 20, fontStyle = FontStyle.Bold, richText = true };
            title.normal.textColor = Color.white;
            button = new GUIStyle(GUI.skin.button) { alignment = TextAnchor.UpperLeft, wordWrap = true, richText = true, fontSize = 15, padding = new RectOffset(10, 10, 8, 8) };
            small = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 12, richText = true };
            small.normal.textColor = new Color(0.8f, 0.8f, 0.8f);
        }
    }
}
