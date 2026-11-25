using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace DungeonProto.MapGen
{
    /// <summary>
    /// 지형(MapLayout)을 씬에 짓는다. 빈 오브젝트에 붙이고 던전 설정을 연결한다.
    /// 조각 프리팹을 놓고, 막힌 연결부에는 막음 상자를, 빈 곳을 본 변에는 벽 상자를 세운다 (1단계는 상자로만 닫는다).
    /// 인스펙터의 Generate / New Seed / Clear 로 미리 볼 수 있고, Play 를 누르면 다시 만들고 NavMesh 를 굽는다.
    /// </summary>
    public class MapBuilder : MonoBehaviour
    {
        public MapGenSettings settings;

        [Tooltip("Play 를 누르면 지형을 새로 만든다.")]
        public bool generateOnPlay = true;
        [Tooltip("Play 할 때마다 새 시드를 쓴다. 끄면 설정의 시드로 항상 같은 맵을 만든다.")]
        public bool randomSeedOnPlay;

        const string RootName = "__Map";

        /// <summary>마지막으로 지은 지형. 씬을 다시 열면 비어 있다.</summary>
        public MapLayout LastLayout { get; private set; }
        public float LastBuildMs { get; private set; }
        public float LastBakeMs { get; private set; }

        void Awake()
        {
            if (!generateOnPlay || settings == null) return;
            int seed = randomSeedOnPlay ? Random.Range(1, 999999) : settings.seed;
            Build(MapLayoutGenerator.Generate(settings, seed));
            BakeNavMesh();
        }

        /// <summary>설정의 시드로 지형을 만들어 짓는다.</summary>
        public MapLayout Generate()
        {
            if (settings == null) { Debug.LogWarning("[MapGen] 던전 설정이 연결돼 있지 않습니다.", this); return null; }
            var layout = MapLayoutGenerator.Generate(settings, settings.seed);
            Build(layout);
            return layout;
        }

        public void Clear()
        {
            var old = transform.Find(RootName);
            if (old == null) return;
            if (Application.isPlaying) Destroy(old.gameObject); else DestroyImmediate(old.gameObject);
        }

        /// <summary>지형을 씬에 짓는다. 전에 지은 것은 지운다.</summary>
        public void Build(MapLayout layout)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var old = transform.Find(RootName);
            if (old != null) DestroyImmediate(old.gameObject);
            LastLayout = layout;
            if (layout == null || layout.modules.Count == 0) return;

            var s = layout.settings;
            float cs = s.CellSize, lh = s.LevelHeight;
            var root = new GameObject(RootName).transform;
            root.SetParent(transform, false);
            var moduleRoot = new GameObject("Modules").transform; moduleRoot.SetParent(root, false);
            var closeRoot = new GameObject("Closures").transform; closeRoot.SetParent(root, false);

            for (int i = 0; i < layout.modules.Count; i++)
            {
                var m = layout.modules[i];
                if (m.prefab == null) continue;
                var go = Spawn(m.prefab.gameObject, moduleRoot);
                go.name = $"{i:000}_{m.prefab.name}";
                go.transform.localPosition = new Vector3(m.pivotCell.x * cs, m.pivotCell.y * lh, m.pivotCell.z * cs);
                go.transform.localRotation = Quaternion.Euler(0f, 90f * m.rotation, 0f);
            }

            for (int i = 0; i < layout.faces.Count; i++)
            {
                var f = layout.faces[i];
                if (f.result != FaceResult.Blocked && f.result != FaceResult.Closure) continue;
                var step = MapLayoutGenerator.Step(f.dir);
                var outward = new Vector3(step.x, 0f, step.z);
                var center = new Vector3((f.cell.x + 0.5f) * cs, f.cell.y * lh, (f.cell.z + 0.5f) * cs) + outward * (cs * 0.5f);
                var rot = Quaternion.LookRotation(outward, Vector3.up);
                if (f.result == FaceResult.Blocked)
                {
                    // 막음: 구멍을 채우는 상자. 경계선 바로 안쪽에 둔다.
                    float w = f.socket != null ? f.socket.width : 1.5f;
                    float h = f.socket != null ? f.socket.height : 2.3f;
                    Box(closeRoot, "Blocker", center - outward * 0.15f + Vector3.up * (h * 0.5f), rot, new Vector3(w, h, 0.3f), s.blockerMaterial);
                }
                else
                {
                    // 벽 세움: 칸 폭의 벽. 경계선 위에 둔다.
                    float h = s.closureWallHeight;
                    Box(closeRoot, "Closure", center + Vector3.up * (h * 0.5f), rot, new Vector3(cs, h, 0.2f), s.closureMaterial);
                }
            }
            LastBuildMs = (float)watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>지은 맵 전체의 NavMesh 를 굽는다 (플레이 중).</summary>
        public void BakeNavMesh()
        {
            var root = transform.Find(RootName);
            if (root == null) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var surface = root.gameObject.GetComponent<NavMeshSurface>();
            if (surface == null) surface = root.gameObject.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.Children;
            surface.useGeometry = UnityEngine.AI.NavMeshCollectGeometry.PhysicsColliders;
            surface.BuildNavMesh();
            LastBakeMs = (float)watch.Elapsed.TotalMilliseconds;
        }

        static GameObject Spawn(GameObject prefab, Transform parent)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying) return (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
#endif
            return Instantiate(prefab, parent);
        }

        static void Box(Transform parent, string name, Vector3 center, Quaternion rotation, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = rotation;
            go.transform.localScale = size;
            if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;
        }
    }
}
