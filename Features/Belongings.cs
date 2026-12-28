using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KyzanaaQoL.Features
{
    /// <summary>Everything the local player owns: items, armor, powerups, recipes, health and place in the world.</summary>
    internal static class Belongings
    {
        private const byte Format = 1;
        private static readonly AccessTools.FieldRef<PowerupInventory, int[]> powerups = AccessTools.FieldRefAccess<PowerupInventory, int[]>("powerups");
        private static readonly AccessTools.FieldRef<PowerupUI, Dictionary<int, GameObject>> icons = AccessTools.FieldRefAccess<PowerupUI, Dictionary<int, GameObject>>("powerups");
        private static readonly AccessTools.FieldRef<UiEvents, bool[]>[] unlocks =
        {
            AccessTools.FieldRefAccess<UiEvents, bool[]>("unlockedHard"),
            AccessTools.FieldRefAccess<UiEvents, bool[]>("unlockedSoft"),
            AccessTools.FieldRefAccess<UiEvents, bool[]>("stationsUnlocked")
        };

        public static bool Ready
        {
            get
            {
                InventoryUI ui = InventoryUI.Instance;
                return PlayerStatus.Instance != null && PlayerMovement.Instance != null && ui != null && ui.allCells != null && ui.cells != null && ui.cells.Count > 0
                    && PowerupInventory.Instance != null && powerups(PowerupInventory.Instance) != null && PowerupUI.Instance != null
                    && UiEvents.Instance != null && unlocks[0](UiEvents.Instance) != null;
            }
        }

        // Every slot once, in an order that is the same on every machine.
        private static List<InventoryCell> Cells()
        {
            InventoryUI ui = InventoryUI.Instance;
            var list = new List<InventoryCell>();
            var seen = new HashSet<InventoryCell>();
            foreach (InventoryCell[] group in new[] { ui.allCells, ui.armorCells, new[] { ui.leftHand, ui.arrows } })
                if (group != null)
                    foreach (InventoryCell cell in group)
                        if (cell != null && seen.Add(cell)) list.Add(cell);
            return list;
        }

        public static void Write(BinaryWriter w)
        {
            PlayerStatus status = PlayerStatus.Instance;
            w.Write(Format);
            w.Write(status.IsPlayerDead());
            Vector3 place = PlayerMovement.Instance.transform.position;
            w.Write(place.x); w.Write(place.y); w.Write(place.z);
            w.Write(status.hp); w.Write(status.shield); w.Write(status.stamina); w.Write(status.hunger);
            w.Write(status.draculaStacks);
            List<InventoryCell> cells = Cells();
            w.Write(cells.Count);
            foreach (InventoryCell cell in cells) WriteItem(w, cell.currentItem);
            WriteItem(w, InventoryUI.Instance.currentMouseItem);
            int[] owned = powerups(PowerupInventory.Instance);
            w.Write(owned.Length);
            foreach (int n in owned) w.Write(n);
            foreach (AccessTools.FieldRef<UiEvents, bool[]> field in unlocks)
            {
                bool[] flags = field(UiEvents.Instance);
                w.Write(flags.Length);
                foreach (bool flag in flags) w.Write(flag);
            }
        }

        private static void WriteItem(BinaryWriter w, InventoryItem item)
        {
            bool any = item != null && item.amount > 0;
            w.Write(any ? item.id : -1);
            w.Write(any ? item.amount : 0);
        }

        private static InventoryItem ReadItem(BinaryReader r)
        {
            int id = r.ReadInt32(), amount = r.ReadInt32();
            InventoryItem template;
            if (id < 0 || amount <= 0 || !ItemManager.Instance.allItems.TryGetValue(id, out template) || template == null) return null;
            InventoryItem item = ScriptableObject.CreateInstance<InventoryItem>();
            item.Copy(template, amount);
            StackRules.Raise(item);
            return item;
        }

        /// <summary>
        /// Replaces everything the player has with the stored state (never adds to it) and puts them back in their place.
        /// Returns the number of item stacks and powerups that came back.
        /// </summary>
        public static string Apply(BinaryReader r)
        {
            if (r.ReadByte() != Format) throw new InvalidDataException("unknown format");
            PlayerStatus status = PlayerStatus.Instance;
            bool dead = r.ReadBoolean();
            var place = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float hp = r.ReadSingle(), shield = r.ReadSingle(), stamina = r.ReadSingle(), hunger = r.ReadSingle();
            int dracula = r.ReadInt32();

            List<InventoryCell> cells = Cells();
            int count = r.ReadInt32(), stacks = 0;
            if (count != cells.Count) throw new InvalidDataException("the inventory has another size");
            var items = new InventoryItem[count];
            for (int i = 0; i < count; i++)
            {
                items[i] = ReadItem(r);
                if (items[i] != null) stacks++;
            }
            InventoryItem held = ReadItem(r);
            var owned = new int[r.ReadInt32()];
            int total = 0;
            for (int i = 0; i < owned.Length; i++) total += owned[i] = r.ReadInt32();

            var armor = new HashSet<InventoryCell>(InventoryUI.Instance.armorCells ?? new InventoryCell[0]);
            for (int i = 0; i < count; i++)
            {
                cells[i].currentItem = items[i];
                cells[i].UpdateCell();
                int slot = cells[i].transform.GetSiblingIndex();
                if (armor.Contains(cells[i]) && slot < status.armor.Length) status.UpdateArmor(slot, items[i] != null ? items[i].id : -1);
            }
            // What was on the mouse goes into the bag, or to the ground if there is no room.
            if (held != null)
            {
                stacks++;
                int amount = held.amount, left = InventoryUI.Instance.AddItemToInventory(held);
                if (left > 0 && left <= amount)
                {
                    InventoryItem rest = ScriptableObject.CreateInstance<InventoryItem>();
                    rest.Copy(ItemManager.Instance.allItems[held.id], left);
                    InventoryUI.Instance.DropItemIntoWorld(rest);
                }
            }
            int[] mine = powerups(PowerupInventory.Instance);
            for (int i = 0; i < mine.Length; i++) mine[i] = i < owned.Length ? owned[i] : 0;
            Dictionary<int, GameObject> shown = icons(PowerupUI.Instance);
            foreach (GameObject icon in shown.Values) if (icon != null) Object.Destroy(icon);
            shown.Clear();
            for (int id = 0; id < mine.Length; id++)
                if (mine[id] > 0)
                {
                    PowerupUI.Instance.AddPowerup(id);
                    shown[id].GetComponentInChildren<TMPro.TextMeshProUGUI>().text = mine[id].ToString();
                }
            status.draculaStacks = dracula;
            status.UpdateStats();
            status.hp = dead ? status.maxHp : Mathf.Clamp(hp, 1f, status.maxHp);
            status.shield = dead ? status.maxShield : Mathf.Clamp(shield, 0f, status.maxShield);
            status.stamina = Mathf.Clamp(stamina, 0f, status.maxStamina);
            status.hunger = Mathf.Clamp(hunger, dead ? status.maxHunger * 0.5f : 0f, status.maxHunger);
            if (Hotbar.Instance != null) Hotbar.Instance.UpdateHotbar();
            ClientSend.PlayerHp((int)status.hp, status.maxHp);
            foreach (AccessTools.FieldRef<UiEvents, bool[]> field in unlocks)
            {
                bool[] flags = field(UiEvents.Instance);
                int size = r.ReadInt32();
                for (int i = 0; i < size; i++)
                    if (r.ReadBoolean() && i < flags.Length) flags[i] = true;
            }
            if (!dead && World.Instance != null && place.y > World.Instance.water.position.y - 3f) MoveTo(place + Vector3.up * 0.5f);
            return stacks + " item stacks, " + total + " powerups";
        }

        private static void MoveTo(Vector3 place)
        {
            Rigidbody body = PlayerMovement.Instance.GetRb();
            if (body != null)
            {
                body.velocity = Vector3.zero;
                body.position = place;
            }
            PlayerMovement.Instance.transform.position = place;
        }
    }
}
