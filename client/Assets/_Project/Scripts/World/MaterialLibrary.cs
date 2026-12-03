// Kings of Cricket — runtime materials & procedural textures.
// Uses Resources/Materials/KOC_Lit (+ KOC_Unlit) created by the Setup menu with the URP Lit/Unlit shaders,
// so the shaders are always included in Android builds. Falls back to Shader.Find for quick editor tests.
using System.Collections.Generic;
using UnityEngine;

namespace KingsOfCricket.World
{
    public static class MaterialLibrary
    {
        static Material _lit, _unlit;
        static readonly Dictionary<int, Material> Cache = new Dictionary<int, Material>();

        static Shader FindShader(params string[] names)
        {
            foreach (var n in names) { var s = Shader.Find(n); if (s != null) return s; }
            return null;
        }

        public static Material LitBase
        {
            get
            {
                if (_lit == null) _lit = Resources.Load<Material>("Materials/KOC_Lit");
                if (_lit == null) _lit = new Material(FindShader("Universal Render Pipeline/Lit", "Standard"));
                return _lit;
            }
        }

        public static Material UnlitBase
        {
            get
            {
                if (_unlit == null) _unlit = Resources.Load<Material>("Materials/KOC_Unlit");
                if (_unlit == null) _unlit = new Material(FindShader("Universal Render Pipeline/Unlit", "Sprites/Default", "Unlit/Color"));
                return _unlit;
            }
        }

        static void SetSmooth(Material m, float s)
        {
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", s);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", s);
        }

        public static Material Solid(Color c, float smoothness = 0.15f)
        {
            int key = ((Color32)c).GetHashCode() * 31 + (int)(smoothness * 100);
            if (Cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(LitBase) { color = c, enableInstancing = true };
            SetSmooth(m, smoothness);
            Cache[key] = m;
            return m;
        }

        public static Material Textured(Texture2D tex, Color tint, Vector2 tiling, float smoothness = 0.05f)
        {
            var m = new Material(LitBase) { color = tint, mainTexture = tex, mainTextureScale = tiling };
            SetSmooth(m, smoothness);
            return m;
        }

        public static Material Glow(Color c)
        {
            var m = new Material(UnlitBase) { color = c };
            return m;
        }

        public static Color Hex(string hex, Color fallback = default)
        {
            return ColorUtility.TryParseHtmlString(hex, out var c) ? c : fallback;
        }

        // ---------------- procedural textures ----------------
        /// <summary>Mowed grass with alternating stripes and slight noise.</summary>
        public static Texture2D GrassTexture(Color a, Color b, int size = 256, int stripes = 8)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, anisoLevel = 4 };
            var px = new Color32[size * size];
            var rnd = new System.Random(7);
            for (int y = 0; y < size; y++)
            {
                bool band = (y * stripes / size) % 2 == 0;
                Color baseC = band ? a : Color.Lerp(a, b, 0.55f);
                for (int x = 0; x < size; x++)
                {
                    float n = (float)rnd.NextDouble() * 0.08f - 0.04f;
                    px[y * size + x] = new Color(baseC.r + n, baseC.g + n * 1.4f, baseC.b + n, 1);
                }
            }
            t.SetPixels32(px); t.Apply(true);
            return t;
        }

        /// <summary>Crowd: dense random coloured "heads" in rows, team colours mixed in.</summary>
        public static Texture2D CrowdTexture(Color team1, Color team2, int w = 512, int h = 128)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            var px = new Color32[w * h];
            var rnd = new System.Random(11);
            Color[] palette = { team1, team2, Color.white, new Color(.95f, .8f, .2f), new Color(.85f, .2f, .25f), new Color(.2f, .35f, .8f), new Color(.15f, .15f, .18f), new Color(.9f, .55f, .2f) };
            Color seat = new Color(.16f, .14f, .2f);
            for (int i = 0; i < px.Length; i++) px[i] = seat;
            for (int row = 0; row < h; row += 4)
                for (int col = (row / 4) % 2 * 2; col < w; col += 4)
                {
                    if (rnd.NextDouble() < 0.12) continue; // empty seat
                    Color c = palette[rnd.Next(palette.Length)];
                    if (rnd.NextDouble() < 0.35) c = rnd.NextDouble() < 0.5 ? team1 : team2;
                    for (int dy = 0; dy < 3 && row + dy < h; dy++)
                        for (int dx = 0; dx < 3 && col + dx < w; dx++)
                            px[(row + dy) * w + col + dx] = Color.Lerp(c, Color.black, dy * 0.18f);
                }
            t.SetPixels32(px); t.Apply(true);
            return t;
        }

        /// <summary>Pitch strip with worn ends and slight speckle.</summary>
        public static Texture2D PitchTexture(Color a, Color b, int w = 64, int h = 512)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[w * h];
            var rnd = new System.Random(3);
            for (int y = 0; y < h; y++)
            {
                float endWear = Mathf.Clamp01(1f - Mathf.Min(y, h - 1 - y) / (h * 0.18f));
                for (int x = 0; x < w; x++)
                {
                    float n = (float)rnd.NextDouble() * 0.06f;
                    Color c = Color.Lerp(b, a, 0.5f + n * 4f);
                    c = Color.Lerp(c, new Color(.62f, .5f, .33f), endWear * 0.45f);
                    float edge = Mathf.Abs(x - w * 0.5f) / (w * 0.5f);
                    if (edge > 0.9f) c = Color.Lerp(c, new Color(.35f, .55f, .25f), (edge - 0.9f) * 6f);
                    px[y * w + x] = c;
                }
            }
            t.SetPixels32(px); t.Apply(true);
            return t;
        }

        /// <summary>Rounded rectangle sprite (9-sliced) for UI panels and buttons.</summary>
        public static Sprite RoundedSprite(int size = 64, int radius = 18)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Max(0, Mathf.Max(radius - x, x - (size - 1 - radius)));
                    float dy = Mathf.Max(0, Mathf.Max(radius - y, y - (size - 1 - radius)));
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(radius - d + 0.5f);
                    px[y * size + x] = new Color(1, 1, 1, a);
                }
            t.SetPixels32(px); t.Apply();
            return Sprite.Create(t, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        public static Sprite CircleSprite(int size = 64)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                    px[y * size + x] = new Color(1, 1, 1, Mathf.Clamp01(r - d));
                }
            t.SetPixels32(px); t.Apply();
            return Sprite.Create(t, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }
    }
}
