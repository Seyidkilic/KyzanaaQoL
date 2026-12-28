using HarmonyLib;
using UnityEngine;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Muck fix - the same chest contents for everybody. Every machine builds the island from the shared seed, but the game
    /// rolls the number of items in a chest with the machine's own dice, so one player saw 3 of something where another saw
    /// 5. Here the roll follows from the seed as well. The generator's own random numbers are not touched: the island stays
    /// exactly the same as for players without the mod.
    /// </summary>
    internal static class ChestAmounts
    {
        private static int rolls;

        [HarmonyPatch(typeof(ResourceManager), "Awake")]
        internal static class ChestAmountsResetPatch
        {
            private static void Postfix() { rolls = 0; }
        }

        [HarmonyPatch(typeof(LootDrop), nameof(LootDrop.GetLoot), typeof(ConsistentRandom))]
        internal static class ChestAmountsPatch
        {
            private static void Prefix(out Random.State __state)
            {
                __state = Random.state;
                if (GameManager.gameSettings != null) Random.InitState(unchecked(GameManager.gameSettings.Seed * 486187739 + ++rolls));
            }

            private static void Postfix(Random.State __state) { Random.state = __state; }
        }
    }
}
