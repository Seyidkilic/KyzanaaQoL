using System;
using System.Collections.Generic;
using HarmonyLib;
using KyzanaaQoL.Util;
using TMPro;
using UnityEngine;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Feature 6 - CombatAndBossHud.
    ///  - Mob HP labels: Hitable.hp / maxHp of MobManager mobs near the camera (values are kept in sync on every
    ///    peer by ClientHandle damage packets), nearest first, plus the mob under the crosshair.
    ///  - Boss panel: every active boss (see MapMarkerTracker.IsBoss).
    ///  - Wave timer: from DayCycle.time / timeSpeed / dayDuration / nightDuration and
    ///    GameSettings.BossDay() (GameLoop.StartNight spawns a boss when currentDay % BossDay() == 0).
    /// Mob list refresh is throttled to 5 times per second; drawing is IMGUI on Repaint only.
    /// </summary>
    internal class CombatHud : MonoBehaviour
    {
        private readonly List<Mob> nearby = new List<Mob>();
        private readonly List<float> nearbyDist = new List<float>();
        private Mob targeted;
        private float nextScan;
        private DayCycle dayCycle;
        private GUIStyle hpStyle, panelStyle, targetStyle;

        private void Update()
        {
            if (!Game.InGame || Time.unscaledTime < nextScan)
            {
                return;
            }
            nextScan = Time.unscaledTime + 0.2f;
            try
            {
                Scan();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"CombatHud scan: {e.Message}");
            }
        }

        private void Scan()
        {
            nearby.Clear();
            nearbyDist.Clear();
            targeted = null;
            if (!ModConfig.ShowEnemyHp.Value || MobManager.Instance == null || MobManager.Instance.mobs == null)
            {
                return;
            }
            Camera cam = Game.Cam;
            if (cam == null)
            {
                return;
            }
            Vector3 cp = cam.transform.position;
            float range = ModConfig.EnemyHpRange.Value;
            float rangeSq = range * range;
            foreach (Mob m in MobManager.Instance.mobs.Values)
            {
                if (m == null || m.hitable == null)
                {
                    continue;
                }
                float d = (m.transform.position - cp).sqrMagnitude;
                if (d > rangeSq)
                {
                    continue;
                }
                // insertion sort by distance, keep the nearest N
                int i = nearbyDist.Count;
                while (i > 0 && nearbyDist[i - 1] > d)
                {
                    i--;
                }
                nearby.Insert(i, m);
                nearbyDist.Insert(i, d);
            }
            int max = Mathf.Max(1, ModConfig.MaxEnemyHpLabels.Value);
            if (nearby.Count > max)
            {
                nearby.RemoveRange(max, nearby.Count - max);
                nearbyDist.RemoveRange(max, nearbyDist.Count - max);
            }

            if (Physics.SphereCast(cp, 0.6f, cam.transform.forward, out RaycastHit hit, 120f, ~0, QueryTriggerInteraction.Ignore))
            {
                targeted = hit.collider.GetComponentInParent<Mob>();
            }
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || !Game.InGame)
            {
                return;
            }
            try
            {
                EnsureStyles();
                if (ModConfig.ShowEnemyHp.Value)
                {
                    DrawMobLabels();
                }
                float y = MinimapHud.LastRect.height > 0f ? MinimapHud.LastRect.yMax + 10f : 12f;
                if (ModConfig.ShowWaveTimer.Value)
                {
                    y = DrawWaveTimer(y);
                }
                if (ModConfig.ShowBossHp.Value)
                {
                    DrawBossPanel(y);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"CombatHud draw: {e.Message}");
            }
        }

        private static string HpText(Hitable h) => $"{Mathf.Max(0, h.hp)} / {h.maxHp}";

        private static string MobName(Mob m)
        {
            if (m.hitable != null && !string.IsNullOrEmpty(m.hitable.entityName))
            {
                return m.hitable.entityName;
            }
            return m.mobType != null ? m.mobType.name : "Mob";
        }

        private void DrawMobLabels()
        {
            Camera cam = Game.Cam;
            if (cam == null)
            {
                return;
            }
            bool targetDrawn = false;
            foreach (Mob m in nearby)
            {
                if (m == null || m.hitable == null)
                {
                    continue;
                }
                bool isTarget = m == targeted;
                targetDrawn |= isTarget;
                DrawLabelAbove(cam, m, isTarget);
            }
            if (targeted != null && !targetDrawn && targeted.hitable != null)
            {
                DrawLabelAbove(cam, targeted, true);
            }
            if (targeted != null && targeted.hitable != null)
            {
                Hitable h = targeted.hitable;
                string txt = $"{MobName(targeted)}   <color=#FF7070>{HpText(h)}</color>";
                var r = new Rect(Screen.width / 2f - 160f, 52f, 320f, 26f);
                DrawBox(r);
                GUI.Label(r, txt, targetStyle);
            }
        }

        private void DrawLabelAbove(Camera cam, Mob m, bool highlight)
        {
            Vector3 top = m.transform.position + Vector3.up * 2.2f;
            Collider col = m.GetComponent<Collider>();
            if (col != null)
            {
                top = new Vector3(col.bounds.center.x, col.bounds.max.y + 0.4f, col.bounds.center.z);
            }
            Vector3 sp = cam.WorldToScreenPoint(top);
            if (sp.z <= 0f)
            {
                return;
            }
            float x = sp.x, y = Screen.height - sp.y;
            if (x < -50f || x > Screen.width + 50f || y < -20f || y > Screen.height + 20f)
            {
                return;
            }
            Hitable h = m.hitable;
            float frac = h.maxHp > 0 ? Mathf.Clamp01(h.hp / (float)h.maxHp) : 0f;
            var bar = new Rect(x - 40f, y, 80f, 6f);
            GUI.color = new Color(0f, 0f, 0f, 0.75f);
            GUI.DrawTexture(new Rect(bar.x - 1f, bar.y - 1f, bar.width + 2f, bar.height + 2f), Texture2D.whiteTexture);
            GUI.color = Color.Lerp(new Color(0.9f, 0.15f, 0.15f), new Color(0.3f, 0.9f, 0.3f), frac);
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * frac, bar.height), Texture2D.whiteTexture);
            GUI.color = highlight ? new Color(1f, 0.95f, 0.5f) : Color.white;
            GUI.Label(new Rect(x - 70f, y - 18f, 140f, 18f), HpText(h), hpStyle);
            GUI.color = Color.white;
        }

        private float DrawWaveTimer(float y)
        {
            if (dayCycle == null)
            {
                dayCycle = FindObjectOfType<DayCycle>();
                if (dayCycle == null)
                {
                    return y;
                }
            }
            float dayRate = dayCycle.timeSpeed / Mathf.Max(0.0001f, DayCycle.dayDuration);
            float nightRate = dayRate / Mathf.Max(0.0001f, dayCycle.nightDuration);
            if (dayRate <= 0f)
            {
                return y;
            }
            float t = DayCycle.time;
            int day = GameManager.instance.currentDay;
            bool night = t > 0.5f;

            string line1 = night
                ? $"Day {day}  <color=#9FB7FF>Night</color> - dawn in {Fmt((1f - t) / nightRate)}"
                : $"Day {day}  Night in {Fmt((0.5f - t) / dayRate)}";

            string line2 = null;
            if (GameManager.gameSettings != null && GameManager.gameSettings.gameMode == GameSettings.GameMode.Survival)
            {
                int bossDay = Mathf.Max(1, GameManager.gameSettings.BossDay());
                int next = Mathf.Max(1, day);
                if (next % bossDay != 0)
                {
                    next += bossDay - next % bossDay;
                }
                if (next == day && night)
                {
                    line2 = "<color=#FF6060>Boss night: NOW</color>";
                }
                else
                {
                    if (next == day && !night)
                    {
                        line2 = $"<color=#FF9060>Boss tonight</color> in {Fmt((0.5f - t) / dayRate)}";
                    }
                    else
                    {
                        if (next == day)
                        {
                            next += bossDay;
                        }
                        float dayLen = 0.5f / dayRate + 0.5f / nightRate;
                        float untilEndOfToday = night ? (1f - t) / nightRate : (0.5f - t) / dayRate + 0.5f / nightRate;
                        float secs = untilEndOfToday + (next - day - 1) * dayLen + 0.5f / dayRate;
                        line2 = $"Boss night: day {next} (in {Fmt(secs)})";
                    }
                }
            }

            float h = line2 == null ? 26f : 44f;
            var r = new Rect(Screen.width - 262f, y, 250f, h);
            DrawBox(r);
            GUI.Label(new Rect(r.x + 8f, r.y + 4f, r.width - 16f, 18f), line1, panelStyle);
            if (line2 != null)
            {
                GUI.Label(new Rect(r.x + 8f, r.y + 22f, r.width - 16f, 18f), line2, panelStyle);
            }
            return r.yMax + 6f;
        }

        private void DrawBossPanel(float y)
        {
            List<Mob> bosses = MapMarkerTracker.Bosses;
            if (bosses.Count == 0 || PlayerMovement.Instance == null)
            {
                return;
            }
            Vector3 me = PlayerMovement.Instance.transform.position;
            int shown = 0;
            foreach (Mob b in bosses)
            {
                if (b == null || b.hitable == null || shown >= 4)
                {
                    continue;
                }
                shown++;
                Hitable h = b.hitable;
                float frac = h.maxHp > 0 ? Mathf.Clamp01(h.hp / (float)h.maxHp) : 0f;
                var r = new Rect(Screen.width - 262f, y, 250f, 40f);
                DrawBox(r);
                string name = (b.IsBuff() ? "Buff " : string.Empty) + MobName(b);
                float dist = Vector3.Distance(me, b.transform.position);
                GUI.Label(new Rect(r.x + 8f, r.y + 3f, r.width - 16f, 18f), $"<b>{name}</b>  <color=#BBBBBB>{dist:0}m</color>", panelStyle);
                var bar = new Rect(r.x + 8f, r.y + 23f, r.width - 16f, 12f);
                GUI.color = new Color(0.25f, 0f, 0f, 0.9f);
                GUI.DrawTexture(bar, Texture2D.whiteTexture);
                GUI.color = new Color(0.9f, 0.15f, 0.15f);
                GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * frac, bar.height), Texture2D.whiteTexture);
                GUI.color = Color.white;
                GUI.Label(new Rect(bar.x, bar.y - 3f, bar.width, 16f), HpText(h), hpStyle);
                y = r.yMax + 4f;
            }
        }

        private static string Fmt(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0f)
            {
                seconds = 0f;
            }
            int s = Mathf.CeilToInt(seconds);
            return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
        }

        private static void DrawBox(Rect r)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        private void EnsureStyles()
        {
            if (hpStyle != null)
            {
                return;
            }
            hpStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 12, fontStyle = FontStyle.Bold, richText = true };
            hpStyle.normal.textColor = Color.white;
            panelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, fontSize = 13, richText = true };
            panelStyle.normal.textColor = Color.white;
            targetStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Bold, richText = true };
            targetStyle.normal.textColor = Color.white;
        }
    }

    /// <summary>Damage numbers: Hitable.Damage spawns numberFx and calls HitNumber.SetTextAndDir.</summary>
    [HarmonyPatch(typeof(HitNumber), nameof(HitNumber.SetTextAndDir))]
    internal static class DamageNumberPatch
    {
        private static readonly AccessTools.FieldRef<HitNumber, TextMeshProUGUI> TextRef = AccessTools.FieldRefAccess<HitNumber, TextMeshProUGUI>("text");
        private static readonly AccessTools.FieldRef<HitNumber, Vector3> DefaultScaleRef = AccessTools.FieldRefAccess<HitNumber, Vector3>("defaultScale");

        private static void Postfix(HitNumber __instance, float damage, HitEffect hitEffect)
        {
            if (!ModConfig.ImprovedDamageNumbers.Value || __instance == null)
            {
                return;
            }
            try
            {
                TextMeshProUGUI text = TextRef(__instance);
                if (text == null)
                {
                    return;
                }
                int dmg = Mathf.RoundToInt(damage);
                text.richText = true;
                string suffix = hitEffect == HitEffect.Crit ? "!" : string.Empty;
                text.text = $"<b><color={ColorName(hitEffect)}>{dmg}{suffix}</color></b>";
                float scale = Mathf.Clamp(ModConfig.DamageNumberScale.Value, 0.5f, 4f);
                __instance.transform.localScale *= scale;
                DefaultScaleRef(__instance) *= scale;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"DamageNumbers: {e.Message}");
            }
        }

        /// <summary>Same colours as the game's (internal) HitEffectExtension.GetColorName.</summary>
        private static string ColorName(HitEffect effect)
        {
            switch (effect)
            {
                case HitEffect.Crit: return "yellow";
                case HitEffect.Big: return "red";
                case HitEffect.Falling: return "#00FFFF";
                case HitEffect.Electro: return "#FFEB04";
                default: return "white";
            }
        }
    }
}
