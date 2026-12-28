using System;
using HarmonyLib;
using KyzanaaQoL.Util;
using UnityEngine;

namespace KyzanaaQoL.Features
{
    /// <summary>
    /// Feature 2b - corner minimap (north up).
    ///
    /// Reuses the texture the game already builds for the world map (Map.GenerateMap ->
    /// Map.mapTextureMaterial.mainTexture), so no extra rendering or cameras are needed: one textured quad,
    /// a few dots and an arrow per frame. The world -> texture mapping is derived from the vanilla map's own
    /// transforms (markerParent / mapRender / uvRect) so it always matches what the M map shows.
    /// </summary>
    internal class MinimapHud : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<Map, float> MapRatio = AccessTools.FieldRefAccess<Map, float>("mapRatio");

        private enum Mode { Hidden, Small, Large }

        private Mode mode = Mode.Hidden;
        private GameManager session;

        private Texture mapTexture;
        private Map mappedFor;
        private float nextMappingRefresh;
        private bool mappingValid;
        private Vector2 uvOrigin;   // uv of world (0, 0)
        private Vector2 uvPerUnit;  // uv change per world unit along x / z

        private Texture2D arrow;
        private Texture2D dot;
        private GUIStyle labelStyle;

        private void Update()
        {
            if (GameManager.instance != session)
            {
                session = GameManager.instance;
                mode = ModConfig.MinimapEnabled.Value ? Mode.Small : Mode.Hidden;
                mappedFor = null;
            }
            if (!Game.InGame || Game.ChatTyping)
            {
                return;
            }
            KeyCode key = ModConfig.MinimapToggleKey.Value;
            if (key != KeyCode.None && Input.GetKeyDown(key))
            {
                mode = mode == Mode.Small ? Mode.Large : mode == Mode.Large ? Mode.Hidden : Mode.Small;
            }
        }

        private bool EnsureMapping()
        {
            Map map = Map.Instance;
            if (map == null || map.mapTextureMaterial == null)
            {
                return false;
            }
            if (map == mappedFor && mappingValid && Time.unscaledTime < nextMappingRefresh)
            {
                return true;
            }
            mappedFor = map;
            nextMappingRefresh = Time.unscaledTime + 10f;
            mapTexture = map.mapTextureMaterial.mainTexture;
            mappingValid = false;
            if (mapTexture == null)
            {
                return false;
            }

            const float probe = 500f;
            if (TryTransformUv(map, Vector2.zero, out Vector2 o)
                && TryTransformUv(map, new Vector2(probe, 0f), out Vector2 px)
                && TryTransformUv(map, new Vector2(0f, probe), out Vector2 pz))
            {
                Vector2 dx = (px - o) / probe;
                Vector2 dz = (pz - o) / probe;
                bool axisAligned = Mathf.Abs(dx.y) < Mathf.Abs(dx.x) * 0.05f && Mathf.Abs(dz.x) < Mathf.Abs(dz.y) * 0.05f;
                if (axisAligned && Mathf.Abs(dx.x) > 1e-7f && Mathf.Abs(dz.y) > 1e-7f)
                {
                    uvOrigin = o;
                    uvPerUnit = new Vector2(dx.x, dz.y);
                    mappingValid = true;
                    return true;
                }
            }

            // Fallback: the map texture covers the whole terrain, centred on the world origin.
            float worldSize = MapGenerator.mapChunkSize * (float)MapGenerator.worldScale;
            if (worldSize <= 0f)
            {
                return false;
            }
            uvOrigin = new Vector2(0.5f, 0.5f);
            uvPerUnit = new Vector2(1f / worldSize, 1f / worldSize);
            mappingValid = true;
            return true;
        }

        /// <summary>World (x, z) -> uv of the map texture, through the vanilla map's own transforms.</summary>
        private static bool TryTransformUv(Map map, Vector2 worldXZ, out Vector2 uv)
        {
            uv = Vector2.zero;
            if (map.markerParent == null || map.mapRender == null)
            {
                return false;
            }
            float ratio = MapRatio(map);
            if (ratio <= 0f || float.IsNaN(ratio))
            {
                return false;
            }
            Vector3 local = new Vector3(worldXZ.x, worldXZ.y, 0f) * ratio;
            Vector3 world = map.markerParent.TransformPoint(local);
            RectTransform rt = map.mapRender.rectTransform;
            Vector3 inRect = rt.InverseTransformPoint(world);
            Rect r = rt.rect;
            if (r.width <= 0f || r.height <= 0f)
            {
                return false;
            }
            Vector2 n = new Vector2((inRect.x - r.xMin) / r.width, (inRect.y - r.yMin) / r.height);
            Rect uvRect = map.mapRender.uvRect;
            uv = new Vector2(uvRect.x + n.x * uvRect.width, uvRect.y + n.y * uvRect.height);
            return !float.IsNaN(uv.x) && !float.IsNaN(uv.y);
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || mode == Mode.Hidden || !Game.InGame)
            {
                return;
            }
            if (Map.Instance != null && Map.Instance.active)
            {
                return; // the big map is open
            }
            try
            {
                Draw();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Minimap: {e.Message}");
                mode = Mode.Hidden;
            }
        }

        internal static Rect LastRect { get; private set; }

        private void Draw()
        {
            if (!EnsureMapping())
            {
                LastRect = Rect.zero;
                return;
            }
            EnsureTextures();

            float size = mode == Mode.Large ? ModConfig.MinimapLargeSize.Value : ModConfig.MinimapSize.Value;
            float range = Mathf.Max(10f, ModConfig.MinimapRange.Value) * (mode == Mode.Large ? 1.5f : 1f);
            var rect = new Rect(Screen.width - size - 12f, 12f, size, size);
            LastRect = rect;

            Vector3 me = PlayerMovement.Instance.transform.position;

            // Frame + terrain
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(new Rect(rect.x - 3f, rect.y - 3f, rect.width + 6f, rect.height + 6f), Texture2D.whiteTexture);
            GUI.color = Color.white;
            Vector2 uvMin = uvOrigin + new Vector2((me.x - range) * uvPerUnit.x, (me.z - range) * uvPerUnit.y);
            Vector2 uvSize = new Vector2(2f * range * uvPerUnit.x, 2f * range * uvPerUnit.y);
            GUI.DrawTextureWithTexCoords(rect, mapTexture, new Rect(uvMin, uvSize));

            // Villages, bosses, other players
            if (ModConfig.MapShowVillages.Value)
            {
                foreach (Transform v in MapMarkerTracker.Villages)
                {
                    if (v != null)
                    {
                        DrawDot(rect, me, v.position, range, new Color(1f, 0.85f, 0.3f), 9f, "V");
                    }
                }
            }
            if (ModConfig.MapShowBosses.Value)
            {
                foreach (Mob b in MapMarkerTracker.Bosses)
                {
                    if (b != null)
                    {
                        DrawDot(rect, me, b.transform.position, range, new Color(1f, 0.2f, 0.2f), 11f, "B");
                    }
                }
            }
            if (GameManager.players != null)
            {
                foreach (var kv in GameManager.players)
                {
                    if (kv.Key == Game.MyId || kv.Value == null || kv.Value.dead)
                    {
                        continue;
                    }
                    DrawDot(rect, me, kv.Value.transform.position, range, new Color(0.3f, 0.85f, 1f), 8f, null);
                }
            }

            // Player arrow
            float yaw = PlayerMovement.Instance.orientation != null ? PlayerMovement.Instance.orientation.eulerAngles.y : 0f;
            Vector2 c = rect.center;
            Matrix4x4 old = GUI.matrix;
            GUIUtility.RotateAroundPivot(yaw, c);
            GUI.DrawTexture(new Rect(c.x - 9f, c.y - 9f, 18f, 18f), arrow);
            GUI.matrix = old;

            GUI.Label(new Rect(rect.x, rect.y + 2f, rect.width, 18f), "N", labelStyle);
        }

        private void DrawDot(Rect rect, Vector3 me, Vector3 pos, float range, Color color, float px, string letter)
        {
            float dx = (pos.x - me.x) / range;
            float dz = (pos.z - me.z) / range;
            bool outside = Mathf.Abs(dx) > 1f || Mathf.Abs(dz) > 1f;
            if (outside)
            {
                // Clamp to the edge so far-away villages/bosses still show their direction.
                float m = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz));
                dx /= m;
                dz /= m;
                px *= 0.7f;
            }
            float x = rect.center.x + dx * rect.width * 0.5f;
            float y = rect.center.y - dz * rect.height * 0.5f;
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(x - px / 2f - 1f, y - px / 2f - 1f, px + 2f, px + 2f), dot);
            GUI.color = color;
            GUI.DrawTexture(new Rect(x - px / 2f, y - px / 2f, px, px), dot);
            GUI.color = Color.white;
            if (letter != null && !outside && mode == Mode.Large)
            {
                GUI.Label(new Rect(x - 10f, y - px - 14f, 20f, 16f), letter, labelStyle);
            }
        }

        private void EnsureTextures()
        {
            if (arrow != null)
            {
                return;
            }
            const int s = 32;
            arrow = new Texture2D(s, s, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            dot = new Texture2D(s, s, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var clear = new Color(0f, 0f, 0f, 0f);
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    // Arrow pointing up (texture row 0 is the bottom).
                    float t = y / (float)(s - 1);           // 0 bottom .. 1 tip
                    float half = (1f - t) * (s * 0.45f);
                    bool inArrow = Mathf.Abs(x - (s - 1) / 2f) <= half && y >= 2;
                    bool edge = inArrow && Mathf.Abs(x - (s - 1) / 2f) >= half - 2f;
                    arrow.SetPixel(x, y, inArrow ? (edge ? Color.black : Color.white) : clear);

                    float d = Vector2.Distance(new Vector2(x, y), new Vector2((s - 1) / 2f, (s - 1) / 2f));
                    dot.SetPixel(x, y, d <= s / 2f - 1f ? Color.white : clear);
                }
            }
            arrow.Apply();
            dot.Apply();
            labelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter, fontSize = 12, fontStyle = FontStyle.Bold };
            labelStyle.normal.textColor = Color.white;
        }
    }
}
