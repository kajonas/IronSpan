using System.Collections.Generic;
using UnityEngine;

namespace IronSpan.Cargo
{
    /// <summary>
    /// The Molten Iron load: the hopper's bulk-load shape (borrowed from the iron ore load) re-skinned with a
    /// glowing marbled surface of very bright orange, yellow and white (Keith's look). Built at runtime from
    /// copies, so the vanilla iron ore load is untouched.
    /// </summary>
    internal static class MoltenLook
    {
        private static GameObject _holder;
        private static Material _material;
        private static readonly Dictionary<GameObject, GameObject> Copies = new Dictionary<GameObject, GameObject>();

        public static Material Material
        {
            get
            {
                if (_material != null) return _material;
                var shader = Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse");
                var tex = MarbleTexture(256);
                _material = new Material(shader) { name = "IronSpan_MoltenIron" };
                _material.mainTexture = tex;
                _material.color = Color.white;
                _material.EnableKeyword("_EMISSION");
                _material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                _material.SetTexture("_EmissionMap", tex);
                _material.SetColor("_EmissionColor", new Color(2.2f, 1.6f, 1.1f));
                _material.SetFloat("_Glossiness", 0.75f);
                _material.SetFloat("_Metallic", 0f);
                return _material;
            }
        }

        /// <summary>A copy of a vanilla load prefab with every renderer showing molten metal.</summary>
        public static GameObject CopyOf(GameObject loadPrefab)
        {
            if (loadPrefab == null) return null;
            if (Copies.TryGetValue(loadPrefab, out var c) && c != null) return c;
            if (_holder == null)
            {
                _holder = new GameObject("IronSpan_MoltenLoads");
                _holder.SetActive(false); // copies stay hidden here; the game instantiates them onto cars
                Object.DontDestroyOnLoad(_holder);
            }
            c = Object.Instantiate(loadPrefab, _holder.transform);
            c.name = loadPrefab.name + "_IronSpanMolten";
            foreach (var r in c.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = Material;
                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            c.AddComponent<MoltenFlow>();
            Copies[loadPrefab] = c;
            return c;
        }

        /// <summary>Marbled molten metal: dark-orange crust veins over bright orange, yellow and white-hot streaks.</summary>
        private static Texture2D MarbleTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "IronSpan_MoltenMarble", wrapMode = TextureWrapMode.Repeat };
            var crust = new Color(0.55f, 0.12f, 0.02f);
            var orange = new Color(1f, 0.42f, 0.05f);
            var yellow = new Color(1f, 0.82f, 0.2f);
            var white = new Color(1f, 0.97f, 0.85f);
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size, v = (float)y / size;
                    // Tileable turbulence warping sine bands: the classic marble pattern.
                    float turb = Turb(u, v, 4) * 2.6f;
                    float m = 0.5f + 0.5f * Mathf.Sin((u * 3f + v * 2f) * Mathf.PI * 2f + turb * 4f);
                    Color col = m < 0.18f ? Color.Lerp(crust, orange, m / 0.18f)
                              : m < 0.6f ? Color.Lerp(orange, yellow, (m - 0.18f) / 0.42f)
                              : Color.Lerp(yellow, white, (m - 0.6f) / 0.4f);
                    px[y * size + x] = col;
                }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        private static float Turb(float u, float v, int octaves)
        {
            float sum = 0f, amp = 0.5f;
            for (int o = 0; o < octaves; o++)
            {
                int f = 4 << o; // whole periods per tile keep it seamless
                sum += amp * Mathf.Abs(TileNoise(u * f, v * f, f) * 2f - 1f);
                amp *= 0.5f;
            }
            return sum;
        }

        private static float TileNoise(float x, float y, int period)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            float a = Hash(x0, y0, period), b = Hash(x0 + 1, y0, period), c = Hash(x0, y0 + 1, period), d = Hash(x0 + 1, y0 + 1, period);
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Hash(int x, int y, int period)
        {
            x = ((x % period) + period) % period; y = ((y % period) + period) % period;
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return (h ^ (h >> 16)) / (float)uint.MaxValue;
        }
    }

    /// <summary>Slowly drifts the molten surface and flickers its glow, so it reads as liquid.</summary>
    internal sealed class MoltenFlow : MonoBehaviour
    {
        private Renderer[] _renderers;
        private MaterialPropertyBlock _block;
        private float _seed;

        private void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            _block = new MaterialPropertyBlock();
            _seed = Random.value * 100f;
        }

        private void Update()
        {
            float t = Time.time * 0.02f + _seed;
            float glow = 1f + 0.12f * Mathf.Sin(Time.time * 1.7f + _seed) + 0.06f * Mathf.Sin(Time.time * 4.3f + _seed * 2f);
            foreach (var r in _renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_block);
                _block.SetVector("_MainTex_ST", new Vector4(1f, 1f, t, t * 0.6f));
                _block.SetColor("_EmissionColor", new Color(2.2f, 1.6f, 1.1f) * glow);
                r.SetPropertyBlock(_block);
            }
        }
    }
}
