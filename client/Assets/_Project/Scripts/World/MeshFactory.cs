// Kings of Cricket — procedural meshes for the grey-box stadium (replace with Blender models later).
using UnityEngine;

namespace KingsOfCricket.World
{
    public static class MeshFactory
    {
        /// <summary>Flat disc on XZ, UVs in world metres / uvMetres (for tiling grass).</summary>
        public static Mesh Disc(float radius, int segments, float uvMetres)
        {
            var v = new Vector3[segments + 1];
            var uv = new Vector2[segments + 1];
            var tri = new int[segments * 3];
            v[0] = Vector3.zero; uv[0] = Vector2.zero;
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                v[i + 1] = new Vector3(Mathf.Sin(a) * radius, 0, Mathf.Cos(a) * radius);
                uv[i + 1] = new Vector2(v[i + 1].x, v[i + 1].z) / uvMetres;
                tri[i * 3] = 0; tri[i * 3 + 1] = i + 1; tri[i * 3 + 2] = (i + 1) % segments + 1;
            }
            return Build("Disc", v, uv, tri);
        }

        /// <summary>Ring band between two radii at given heights (sloped if heights differ). Faces the centre/up.</summary>
        public static Mesh Ring(float innerR, float outerR, float innerY, float outerY, int segments, float uRepeat = 1f, float vRepeat = 1f)
        {
            var v = new Vector3[(segments + 1) * 2];
            var uv = new Vector2[(segments + 1) * 2];
            var tri = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                float s = Mathf.Sin(a), c = Mathf.Cos(a);
                v[i * 2] = new Vector3(s * innerR, innerY, c * innerR);
                v[i * 2 + 1] = new Vector3(s * outerR, outerY, c * outerR);
                float u = (float)i / segments * uRepeat;
                uv[i * 2] = new Vector2(u, 0); uv[i * 2 + 1] = new Vector2(u, vRepeat);
            }
            for (int i = 0; i < segments; i++)
            {
                int k = i * 2, t = i * 6;
                tri[t] = k; tri[t + 1] = k + 1; tri[t + 2] = k + 2;
                tri[t + 3] = k + 1; tri[t + 4] = k + 3; tri[t + 5] = k + 2;
            }
            return Build("Ring", v, uv, tri);
        }

        /// <summary>Vertical cylinder wall (inside-facing when inward = true).</summary>
        public static Mesh Wall(float radius, float y0, float y1, int segments, bool inward, float uRepeat = 1f)
        {
            var v = new Vector3[(segments + 1) * 2];
            var uv = new Vector2[(segments + 1) * 2];
            var tri = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                float s = Mathf.Sin(a) * radius, c = Mathf.Cos(a) * radius;
                v[i * 2] = new Vector3(s, y0, c); v[i * 2 + 1] = new Vector3(s, y1, c);
                float u = (float)i / segments * uRepeat;
                uv[i * 2] = new Vector2(u, 0); uv[i * 2 + 1] = new Vector2(u, 1);
            }
            for (int i = 0; i < segments; i++)
            {
                int k = i * 2, t = i * 6;
                // Unity front faces are clockwise as seen by the viewer.
                if (inward) { tri[t] = k; tri[t + 1] = k + 1; tri[t + 2] = k + 2; tri[t + 3] = k + 1; tri[t + 4] = k + 3; tri[t + 5] = k + 2; }
                else { tri[t] = k; tri[t + 1] = k + 2; tri[t + 2] = k + 1; tri[t + 3] = k + 1; tri[t + 4] = k + 2; tri[t + 5] = k + 3; }
            }
            return Build("Wall", v, uv, tri);
        }

        static Mesh Build(string name, Vector3[] v, Vector2[] uv, int[] tri)
        {
            var m = new Mesh { name = name, vertices = v, uv = uv, triangles = tri };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        public static GameObject MeshObject(string name, Mesh mesh, Material mat, Transform parent, bool castShadows = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = castShadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        /// <summary>Primitive without a collider (gameplay does not use PhysX).</summary>
        public static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool shadows = true)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }
    }
}
