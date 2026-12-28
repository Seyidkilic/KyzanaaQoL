using System;
using System.Text;
using HarmonyLib;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Feature 4 - PowerupHoverStats.
    ///
    /// Vanilla: PowerupUI spawns one icon per powerup with a PowerupInfo component; PowerupInfo.OnPointerEnter
    /// shows "name + description" through ItemInfo. The postfix replaces that text with the stack count and the
    /// numbers produced by the same formulas PowerupInventory uses (CumulativeDistribution etc.).
    /// </summary>
    [HarmonyPatch(typeof(PowerupInfo), nameof(PowerupInfo.OnPointerEnter))]
    internal static class PowerupHoverStatsPatch
    {
        private static void Postfix(PowerupInfo __instance)
        {
            if (!ModConfig.PowerupHoverStats.Value || __instance == null || __instance.powerup == null || ItemInfo.Instance == null)
            {
                return;
            }
            try
            {
                ItemInfo.Instance.SetText(PowerupStats.BuildTooltip(__instance.powerup), leftCorner: true);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"PowerupHoverStats: {e.Message}");
            }
        }
    }

    internal static class PowerupStats
    {
        private static float CD(int n, float speed, float max) => PowerupInventory.CumulativeDistribution(n, speed, max);

        private static string Pct(float fraction) => $"{fraction * 100f:0.#}%";

        public static int Count(Powerup p)
        {
            if (p == null || PowerupInventory.Instance == null || ItemManager.Instance == null
                || !ItemManager.Instance.stringToPowerupId.ContainsKey(p.name))
            {
                return 0;
            }
            try
            {
                return PowerupInventory.Instance.GetAmount(p.name);
            }
            catch (Exception)
            {
                return 0;
            }
        }

        public static string BuildTooltip(Powerup p)
        {
            int n = Count(p);
            var sb = new StringBuilder();
            sb.Append("<color=").Append(p.GetColorName()).Append('>').Append(p.name).Append("</color>");
            sb.Append("  <color=#FFD966>x").Append(n).Append("</color>");
            sb.Append("\n<size=50%><i>").Append(p.description).Append("</i>");
            string stats = Describe(p.name, Math.Max(n, 1), n == 0);
            if (!string.IsNullOrEmpty(stats))
            {
                sb.Append("\n<size=55%><color=#9EE29E>").Append(stats).Append("</color>");
            }
            return sb.ToString();
        }

        /// <summary>Short stat lines for a powerup. When preview is true the numbers are for 1 stack.</summary>
        public static string Describe(string name, int n, bool preview)
        {
            string head = preview ? "(1 stack) " : string.Empty;
            switch (name)
            {
                case "Dumbbell":
                    return head + $"Damage +{Pct(n * 0.1f)}";
                case "Berserk":
                    return head + $"Damage up to +{Pct(n * 1f)} (scales with missing HP)";
                case "Danis Milk":
                    return head + $"Armor +{CD(n, 0.1f, 40f):0.#}";
                case "Orange Juice":
                    return head + $"Attack speed +{Pct(CD(n, 0.12f, 1f))}";
                case "Peanut Butter":
                    return head + $"Stamina +{Pct(n * 0.15f)}";
                case "Broccoli":
                    return head + $"Healing +{Pct(n * 0.05f)}";
                case "Checkered Shirt":
                    return head + $"Resource gain +{Pct(CD(n, 0.3f, 4f))}";
                case "Piggybank":
                    return head + $"Gold / loot +{Pct(CD(n, 0.15f, 1.25f))}";
                case "Sniper Scope":
                    return head + $"{Pct(CD(n, 0.14f, 0.15f))} chance for x{CD(n, 0.25f, 50f):0.#} damage";
                case "Knuts Hammer":
                    return head + $"{Pct(CD(n, 0.12f, 0.4f))} chance for lightning (x{2f + CD(n, 0.12f, 1f):0.##} damage)";
                case "Red Pill":
                    return head + $"Max HP +{n * 10}";
                case "Blue Pill":
                    return head + $"Max shield +{n * 10}";
                case "Dracula":
                    return head + $"+{n} max HP per kill (cap {n * 40})";
                case "Spooo Bean":
                    return head + $"Hunger drain -{Pct(CD(n, 0.2f, 0.5f))}";
                case "Juice":
                    return head + $"Attack speed +{Pct(CD(n, 0.3f, 1f))} for 2s after a hit";
                case "Robin Hood Hat":
                    return head + $"Bow damage & arrow speed +{Pct(CD(n, 0.06f, 2f))}";
                case "Enforcer":
                    return head + $"Damage up to +{Pct(CD(n, 0.4f, 2f))} per 20 m/s of your speed";
                case "Sneaker":
                    return head + $"Movement speed +{Pct(CD(n, 0.08f, 1.75f))}";
                case "Adrenaline":
                    return head + $"Below 30% HP: speed, stamina & attack speed +{Pct(CD(n, 1f, 2f))} for 5s";
                case "Horseshoe":
                    return head + $"Crit chance {Pct(0.1f + CD(n, 0.08f, 0.9f))} (base 10%)";
                case "Jetpack":
                    return head + $"Jump height +{Pct(CD(n, 0.075f, 2.5f))}";
                case "Janniks Frog":
                    return head + $"+{n} extra jump{(n == 1 ? string.Empty : "s")}";
                case "Wings of Glory":
                    return head + $"Damage while falling +{Pct(CD(n, 0.45f, 2.5f))}";
                case "Bulldozer":
                    return head + $"Knockback chance {Pct(CD(n, 0.15f, 1f))}";
                case "Crimson Dagger":
                    return head + $"Lifesteal {Pct(CD(n, 0.1f, 0.5f))} of damage";
                default:
                    return string.Empty;
            }
        }
    }
}
