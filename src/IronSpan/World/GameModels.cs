using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using IronSpan.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace IronSpan.World
{
    /// <summary>
    /// Copies of the game's own building models (e.g. the refinery's distillation tower, the giant silos, the old
    /// factory), built at runtime from the player's installed game files. Nothing from the game is shipped with the
    /// mod: Assets/game_models.json only names which mesh, materials and textures to read.
    /// Materials already loaded by the game are reused; otherwise they're rebuilt from the game's textures.
    /// </summary>
    internal static class GameModels
    {
        private static JObject _recipes;
        private static readonly Dictionary<string, Mesh> Meshes = new Dictionary<string, Mesh>();
        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();
        private static readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>();
        private static Dictionary<string, Material> _loadedMaterials;
        private static Dictionary<string, Texture2D> _loadedTextures;
        private static readonly HashSet<string> Failed = new HashSet<string>();
        private static GameObject _holder;

        public static readonly List<string> Report = new List<string>();

        private static JObject Recipes
        {
            get
            {
                if (_recipes != null) return _recipes;
                using (var s = typeof(GameModels).Assembly.GetManifestResourceStream("IronSpan.game_models.json"))
                using (var sr = new StreamReader(s ?? throw new InvalidOperationException("game_models.json missing")))
                    _recipes = JObject.Parse(sr.ReadToEnd());
                return _recipes;
            }
        }

        /// <summary>
        /// Places a copy of a game model under <paramref name="parent"/>. The model's footprint centre and base sit at
        /// <paramref name="localPos"/>. Returns null (and logs why) if it can't be built.
        /// </summary>
        public static GameObject Spawn(string meshName, Transform parent, Vector3 localPos, float yaw, float scale = 1f, bool collider = true)
        {
            var mesh = GetMesh(meshName);
            if (mesh == null) return null;
            var root = new GameObject("IronSpan_" + meshName);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPos;
            root.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            root.transform.localScale = Vector3.one * scale;
            var body = new GameObject(meshName);
            body.transform.SetParent(root.transform, false);
            var b = mesh.bounds;
            body.transform.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z);
            body.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = body.AddComponent<MeshRenderer>();
            var names = (Recipes["meshes"]?[meshName]?["materials"] as JArray)?.Select(t => (string)t).ToList() ?? new List<string>();
            var mats = new Material[mesh.subMeshCount];
            for (int i = 0; i < mats.Length; i++)
                mats[i] = GetMaterial(i < names.Count ? names[i] : null) ?? GetMaterial("MB_ConcreteRough") ?? Fallback;
            mr.sharedMaterials = mats;
            if (collider)
            {
                try { body.AddComponent<MeshCollider>().sharedMesh = mesh; } catch (Exception e) { Log.Warn($"Collider for {meshName}: {e.Message}"); }
            }
            return root;
        }

        public static bool Has(string meshName) => GetMesh(meshName) != null;

        // ---------------- meshes ----------------

        public static Mesh GetMesh(string name)
        {
            if (Meshes.TryGetValue(name, out var m) && m != null) return m;
            if (Failed.Contains("mesh:" + name)) return null;
            var sw = Stopwatch.StartNew();
            try
            {
                var file = (string)Recipes["meshes"]?[name]?["file"] ?? throw new InvalidOperationException("no recipe");
                var af = AssetFile.Open(file);
                var obj = af.FindByName(MeshDecoder.ClassMesh, name) ?? throw new InvalidOperationException($"not found in {file}");
                var md = MeshDecoder.Decode(af, obj);
                m = ToUnity(md);
                Meshes[name] = m;
                Note($"Loaded game model {name} from {file}: {md.VertexCount} vertices, {md.SubMeshIndices.Count} parts, {sw.ElapsedMilliseconds} ms.");
                return m;
            }
            catch (Exception e)
            {
                Failed.Add("mesh:" + name);
                Note($"Couldn't load game model {name}: {e.Message}");
                return null;
            }
        }

        private static Mesh ToUnity(MeshData md)
        {
            var mesh = new Mesh { name = "IronSpan_" + md.Name };
            if (md.VertexCount > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            var v = new Vector3[md.VertexCount];
            for (int i = 0; i < v.Length; i++) v[i] = new Vector3(md.Positions[i * 3], md.Positions[i * 3 + 1], md.Positions[i * 3 + 2]);
            mesh.vertices = v;
            if (md.Normals != null)
            {
                var n = new Vector3[md.VertexCount];
                for (int i = 0; i < n.Length; i++) n[i] = new Vector3(md.Normals[i * 3], md.Normals[i * 3 + 1], md.Normals[i * 3 + 2]);
                mesh.normals = n;
            }
            if (md.Tangents != null)
            {
                var t = new Vector4[md.VertexCount];
                for (int i = 0; i < t.Length; i++) t[i] = new Vector4(md.Tangents[i * 4], md.Tangents[i * 4 + 1], md.Tangents[i * 4 + 2], md.Tangents[i * 4 + 3]);
                mesh.tangents = t;
            }
            if (md.UV0 != null)
            {
                var uv = new Vector2[md.VertexCount];
                for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(md.UV0[i * 2], md.UV0[i * 2 + 1]);
                mesh.uv = uv;
            }
            mesh.subMeshCount = md.SubMeshIndices.Count;
            for (int s = 0; s < md.SubMeshIndices.Count; s++) mesh.SetTriangles(md.SubMeshIndices[s], s, false);
            if (md.Normals == null) mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false); // keep readable: the mesh collider needs it
            return mesh;
        }

        // ---------------- materials and textures ----------------

        private static Material _fallback;
        private static Material Fallback => _fallback ?? (_fallback = new Material(Shader.Find("Standard")) { name = "IronSpan_GameModelFallback", color = new Color(0.5f, 0.48f, 0.45f) });

        public static Material GetMaterial(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Materials.TryGetValue(name, out var m) && m != null) return m;
            if (Failed.Contains("mat:" + name)) return null;
            if (_loadedMaterials == null)
            {
                _loadedMaterials = new Dictionary<string, Material>();
                foreach (var lm in Resources.FindObjectsOfTypeAll<Material>())
                    if (lm != null && lm.name.StartsWith("MB_") && !_loadedMaterials.ContainsKey(lm.name)) _loadedMaterials[lm.name] = lm;
            }
            if (_loadedMaterials.TryGetValue(name, out m) && m != null)
            {
                Materials[name] = m;
                Note($"Material {name}: reused the game's own.");
                return m;
            }
            try
            {
                var def = Recipes["materials"]?[name] as JObject ?? throw new InvalidOperationException("no recipe");
                m = new Material(Shader.Find("Standard")) { name = "IronSpan_" + name };
                var floats = def["floats"] as JObject;
                float F(string k, float d) => floats?[k] != null ? (float)floats[k] : d;
                if (def["color"] is JArray c && c.Count >= 3) m.color = new Color((float)c[0], (float)c[1], (float)c[2], c.Count > 3 ? (float)c[3] : 1f);
                var tex = def["tex"] as JObject;
                int built = 0;
                foreach (var prop in new[] { "_MainTex", "_BumpMap", "_MetallicGlossMap", "_OcclusionMap" })
                {
                    var t = tex?[prop] as JObject;
                    if (t == null) continue;
                    var texture = GetTexture((string)t["name"], (string)t["file"], linear: prop != "_MainTex");
                    if (texture == null) continue;
                    m.SetTexture(prop, texture);
                    if (t["scale"] is JArray sc && sc.Count == 2) m.SetTextureScale(prop, new Vector2((float)sc[0], (float)sc[1]));
                    if (prop == "_BumpMap") m.EnableKeyword("_NORMALMAP");
                    if (prop == "_MetallicGlossMap") m.EnableKeyword("_METALLICGLOSSMAP");
                    built++;
                }
                m.SetFloat("_BumpScale", F("_BumpScale", 1f));
                m.SetFloat("_Glossiness", F("_Glossiness", 0.3f));
                m.SetFloat("_GlossMapScale", F("_GlossMapScale", 1f));
                m.SetFloat("_Metallic", F("_Metallic", 0f));
                m.SetFloat("_OcclusionStrength", F("_OcclusionStrength", 1f));
                Materials[name] = m;
                Note($"Material {name}: rebuilt from {built} game texture(s).");
                return m;
            }
            catch (Exception e)
            {
                Failed.Add("mat:" + name);
                Note($"Material {name} unavailable: {e.Message}");
                return null;
            }
        }

        private static Texture2D GetTexture(string name, string file, bool linear)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string key = name + (linear ? "#lin" : "");
            if (Textures.TryGetValue(key, out var t) && t != null) return t;
            if (Failed.Contains("tex:" + key)) return null;
            if (_loadedTextures == null)
            {
                _loadedTextures = new Dictionary<string, Texture2D>();
                foreach (var lt in Resources.FindObjectsOfTypeAll<Texture2D>())
                    if (lt != null && lt.name.StartsWith("MB_") && !_loadedTextures.ContainsKey(lt.name)) _loadedTextures[lt.name] = lt;
            }
            if (_loadedTextures.TryGetValue(name, out t) && t != null) { Textures[key] = t; return t; }
            try
            {
                var af = AssetFile.Open(file);
                var obj = af.FindByName(MeshDecoder.ClassTexture2D, name) ?? throw new InvalidOperationException($"not found in {file}");
                var td = MeshDecoder.DecodeTexture(af, obj);
                t = new Texture2D(td.Width, td.Height, (TextureFormat)td.Format, td.MipCount > 1, linear) { name = "IronSpan_" + name, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
                t.LoadRawTextureData(td.Data);
                t.Apply(false, true);
                Textures[key] = t;
                return t;
            }
            catch (Exception e)
            {
                Failed.Add("tex:" + key);
                Note($"Texture {name} unavailable: {e.Message}");
                return null;
            }
        }

        private static void Note(string s)
        {
            Log.Info(s);
            Report.Add(s);
            if (Report.Count > 60) Report.RemoveAt(0);
        }

        /// <summary>Forget cached lookups of the game's loaded materials (e.g. after a new world loads).</summary>
        public static void ResetLookups() { _loadedMaterials = null; _loadedTextures = null; Failed.Clear(); }
    }
}
