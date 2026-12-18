using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 던전을 지을 때 조각 안의 움직이지 않는 장식(소품, 디테일, 천장 구조물)을 재질별로 한 메시로 합친다.
    /// 물체 하나하나를 따로 그리면 맵 하나에 그리는 물체가 수만 개가 되어 느려지기 때문이다 (시험 중인 기능, 2026-12-19).
    /// 합치는 것은 조각의 Geometry 아래 <see cref="HolderNames"/> 묶음뿐이다. 벽·바닥·소켓과 다른 스크립트가 다루는 물체는 건드리지 않는다.
    /// 소켓의 "이어졌을 때/막혔을 때 켤 것"에 든 물체는 조각마다 켜짐이 달라서 합치지 않는다.
    /// 원래 물체는 지우지 않고 그리기만 끈다 (충돌체는 그대로 남는다). 같은 프리팹의 조각은 합친 메시 하나를 함께 쓴다.
    /// </summary>
    public static class TileStaticCombiner
    {
        /// <summary>끄면 합치지 않는다 (전과 비교해 볼 때).</summary>
        public static bool Enabled = true;

        /// <summary>합칠 묶음의 이름 (조각의 Geometry 바로 아래).</summary>
        public static readonly string[] HolderNames = { "InteriorProps", "Details", "Overhead" };

        /// <summary>합친 메시를 그리는 물체의 이름.</summary>
        public const string CombinedName = "CombinedStatic";

        class Baked
        {
            public Mesh mesh;
            public Material[] materials;
            public int sourceCount;
        }

        static readonly Dictionary<string, Baked> Cache = new Dictionary<string, Baked>();
        static readonly List<MeshRenderer> Sources = new List<MeshRenderer>();
        static readonly List<MeshRenderer> Found = new List<MeshRenderer>();
        static readonly HashSet<Transform> Toggled = new HashSet<Transform>();

        /// <summary>던전을 새로 짓기 전에 부른다. 그 사이에 프리팹이 바뀌었을 수 있어서 앞서 합친 메시를 다시 쓰지 않는다.</summary>
        public static void ClearCache()
        {
            Cache.Clear();
        }

        /// <summary>
        /// 놓인 조각 하나의 장식을 합친다. key 는 같은 프리팹끼리 같은 값(프리팹 이름).
        /// 소켓의 상태(켤 것)를 정한 뒤에 불러야 한다. 돌려주는 값은 그리기를 끈 물체의 수.
        /// </summary>
        public static int Combine(DungeonTile tile, string key)
        {
            if (!Enabled || tile == null) return 0;
            Transform geometry = tile.transform.Find("Geometry");
            if (geometry == null) return 0;

            Collect(tile, geometry);
            if (Sources.Count < 2) return 0;

            Baked baked;
            if (!Cache.TryGetValue(key, out baked))
            {
                baked = Bake(tile.transform, key);
                Cache[key] = baked;
            }
            // 같은 프리팹인데 물체 수가 다르면 (조각의 스크립트가 무언가를 바꿨다) 합치지 않고 그대로 둔다
            if (baked == null || baked.mesh == null || baked.sourceCount != Sources.Count) return 0;

            var holder = new GameObject(CombinedName);
            holder.transform.SetParent(tile.transform, false);
            holder.AddComponent<MeshFilter>().sharedMesh = baked.mesh;
            var renderer = holder.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = baked.materials;

            for (int i = 0; i < Sources.Count; i++) Sources[i].enabled = false;
            return Sources.Count;
        }

        static void Collect(DungeonTile tile, Transform geometry)
        {
            Sources.Clear();
            Toggled.Clear();
            TileSocket[] sockets = tile.Sockets;
            for (int s = 0; s < sockets.Length; s++)
            {
                AddToggled(sockets[s].showWhenLinked);
                AddToggled(sockets[s].showWhenBlocked);
            }

            for (int h = 0; h < HolderNames.Length; h++)
            {
                Transform holder = geometry.Find(HolderNames[h]);
                if (holder == null || !holder.gameObject.activeInHierarchy) continue;
                Found.Clear();
                holder.GetComponentsInChildren(false, Found);
                for (int i = 0; i < Found.Count; i++)
                {
                    MeshRenderer renderer = Found[i];
                    if (!renderer.enabled || IsToggled(renderer.transform, holder)) continue;
                    var filter = renderer.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null) continue;
                    Sources.Add(renderer);
                }
            }
        }

        static void AddToggled(List<GameObject> objects)
        {
            if (objects == null) return;
            for (int i = 0; i < objects.Count; i++)
                if (objects[i] != null) Toggled.Add(objects[i].transform);
        }

        static bool IsToggled(Transform t, Transform stop)
        {
            if (Toggled.Count == 0) return false;
            for (Transform p = t; p != null && p != stop; p = p.parent)
                if (Toggled.Contains(p)) return true;
            return false;
        }

        static Baked Bake(Transform root, string key)
        {
            var byMaterial = new Dictionary<Material, List<CombineInstance>>();
            var order = new List<Material>();
            Matrix4x4 toRoot = root.worldToLocalMatrix;
            for (int i = 0; i < Sources.Count; i++)
            {
                MeshRenderer renderer = Sources[i];
                Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                Material[] materials = renderer.sharedMaterials;
                Matrix4x4 matrix = toRoot * renderer.transform.localToWorldMatrix;
                int count = Mathf.Min(mesh.subMeshCount, materials.Length);
                for (int sub = 0; sub < count; sub++)
                {
                    Material material = materials[sub];
                    if (material == null) continue;
                    List<CombineInstance> list;
                    if (!byMaterial.TryGetValue(material, out list))
                    {
                        list = new List<CombineInstance>();
                        byMaterial[material] = list;
                        order.Add(material);
                    }
                    list.Add(new CombineInstance { mesh = mesh, subMeshIndex = sub, transform = matrix });
                }
            }
            if (order.Count == 0) return null;

            var parts = new CombineInstance[order.Count];
            for (int m = 0; m < order.Count; m++)
            {
                var part = new Mesh { indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
                part.CombineMeshes(byMaterial[order[m]].ToArray(), true, true);
                parts[m] = new CombineInstance { mesh = part, subMeshIndex = 0, transform = Matrix4x4.identity };
            }
            var combined = new Mesh { name = key + " (합침)", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            combined.CombineMeshes(parts, false, false);
            combined.RecalculateBounds();
            for (int m = 0; m < parts.Length; m++) DestroyMesh(parts[m].mesh);

            return new Baked { mesh = combined, materials = order.ToArray(), sourceCount = Sources.Count };
        }

        static void DestroyMesh(Mesh mesh)
        {
            if (Application.isPlaying) Object.Destroy(mesh);
            else Object.DestroyImmediate(mesh);
        }
    }
}
