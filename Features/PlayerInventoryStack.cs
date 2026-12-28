using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Feature 3 - PlayerInventoryStack250.
    ///
    /// Muck stores the stack limit per item instance (InventoryItem.max, 69 by default, copied by
    /// InventoryItem.Copy). Instead of changing the shared templates, the limit is raised only on item
    /// instances that sit in (or move into) the local player's inventory / hotbar / mouse slot.
    /// Chest-type cells (chests, furnaces, cauldrons - all synced through ClientSend.ChestUpdate) are clamped
    /// back to the template's vanilla limit, and a stack larger than that is split instead of being placed whole,
    /// so the networked containers never hold more than vanilla allows.
    /// </summary>
    internal static class StackRules
    {
        public static bool Enabled => ModConfig.PlayerInventoryStack250.Value;

        public static int PlayerLimit => Mathf.Clamp(ModConfig.PlayerStackLimit.Value, 69, 999);

        /// <summary>The template limit for this item id (vanilla 69 for normal stackables).</summary>
        public static int VanillaMax(InventoryItem item)
        {
            if (item != null && ItemManager.Instance != null && ItemManager.Instance.allItems != null
                && ItemManager.Instance.allItems.TryGetValue(item.id, out InventoryItem template) && template != null)
            {
                return template.max;
            }
            return 69;
        }

        public static void Raise(InventoryItem item)
        {
            if (!Enabled || item == null || !item.stackable)
            {
                return;
            }
            if (VanillaMax(item) <= 1)
            {
                return;
            }
            int limit = PlayerLimit;
            if (item.max < limit)
            {
                item.max = limit;
            }
        }

        public static void ClampToVanilla(InventoryItem item)
        {
            if (item == null)
            {
                return;
            }
            int vanilla = VanillaMax(item);
            if (item.max > vanilla)
            {
                item.max = vanilla;
            }
        }

        public static void RaisePlayerCells()
        {
            if (!Enabled)
            {
                return;
            }
            InventoryUI ui = InventoryUI.Instance;
            if (ui == null)
            {
                return;
            }
            if (ui.cells != null)
            {
                foreach (InventoryCell cell in ui.cells)
                {
                    if (cell != null)
                    {
                        Raise(cell.currentItem);
                    }
                }
            }
            Raise(ui.currentMouseItem);
        }
    }

    [HarmonyPatch(typeof(InventoryUI), nameof(InventoryUI.AddItemToInventory))]
    internal static class StackAddItemPatch
    {
        private static void Prefix(InventoryItem item)
        {
            StackRules.RaisePlayerCells();
            StackRules.Raise(item);
        }
    }

    [HarmonyPatch(typeof(InventoryUI), nameof(InventoryUI.CanPickup))]
    internal static class StackCanPickupPatch
    {
        private static void Prefix() => StackRules.RaisePlayerCells();
    }

    [HarmonyPatch(typeof(InventoryUI), nameof(InventoryUI.CraftItem))]
    internal static class StackCraftPatch
    {
        private static void Prefix(InventoryUI __instance)
        {
            if (__instance != null)
            {
                StackRules.Raise(__instance.currentMouseItem);
            }
        }
    }

    [HarmonyPatch(typeof(InventoryCell), "DoubleClick")]
    internal static class StackDoubleClickPatch
    {
        private static void Prefix() => StackRules.RaisePlayerCells();
    }

    [HarmonyPatch(typeof(InventoryCell), nameof(InventoryCell.SetItem))]
    internal static class StackSetItemPatch
    {
        private static bool Prefix(InventoryCell __instance, InventoryItem pointerItem, PointerEventData eventData, ref InventoryItem __result, out int __state)
        {
            __state = 0;
            if (!StackRules.Enabled || __instance == null || pointerItem == null)
            {
                return true;
            }

            if (__instance.cellType == InventoryCell.CellType.Inventory)
            {
                StackRules.Raise(pointerItem);
                StackRules.Raise(__instance.currentItem);
                return true;
            }

            if (__instance.cellType != InventoryCell.CellType.Chest)
            {
                return true;
            }

            // Shared container: keep the vanilla limit.
            InventoryItem current = __instance.currentItem;
            StackRules.ClampToVanilla(current);
            int cap = StackRules.VanillaMax(pointerItem);
            bool rightClick = eventData != null && eventData.button == PointerEventData.InputButton.Right;

            if (current == null)
            {
                if (!rightClick && pointerItem.stackable && pointerItem.amount > cap)
                {
                    // Place only a vanilla-sized stack; the rest stays on the mouse (restored in the postfix).
                    __state = pointerItem.amount - cap;
                    pointerItem.amount = cap;
                }
                return true;
            }

            if ((!pointerItem.Compare(current) || !pointerItem.stackable) && pointerItem.amount > cap)
            {
                // A swap would push an oversized stack into the chest: refuse and keep holding the item.
                __result = pointerItem;
                return false;
            }
            return true;
        }

        private static void Postfix(InventoryCell __instance, InventoryItem pointerItem, ref InventoryItem __result, int __state)
        {
            if (__instance == null)
            {
                return;
            }
            if (__instance.cellType == InventoryCell.CellType.Chest)
            {
                StackRules.ClampToVanilla(__instance.currentItem);
            }
            if (__state > 0 && pointerItem != null)
            {
                if (__result == null)
                {
                    InventoryItem rest = ScriptableObject.CreateInstance<InventoryItem>();
                    rest.Copy(pointerItem, __state);
                    __result = rest;
                }
                else
                {
                    __result.amount += __state;
                }
                StackRules.Raise(__result);
            }
        }
    }
}
