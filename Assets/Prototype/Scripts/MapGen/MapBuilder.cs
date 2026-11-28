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
    /// 조각 프리팹을 놓고, 장면 자리에 장면을 넣고, 막힌 연결부에는 막음을, 빈 곳을 본 변에는 벽을 세우고, 지붕을 덮는다.
    /// 막음·벽의 모양은 구역 설정의 풀에서 뽑고, 풀이 비어 있으면 상자로 대신한다.
    /// 인스펙터의 Generate / New Seed / Clear 로 미리 볼 수 있고, Play 를 누르면 다시 만들고 NavMesh 를 굽는다.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class MapBuilder : MonoBehaviour
    {
        public MapGenSettings settings;

        [Tooltip("Play 를 누르면 지형을 새로 만든다.")]
        public bool generateOnPlay = true;
        [Tooltip("Play 할 때마다 새 시드를 쓴다. 끄면 설정의 시드로 항상 같은 맵을 만든다.")]
        public bool randomSeedOnPlay;
        [Tooltip("구역 설정에 지붕 높이가 있으면 지붕을 덮는다. 위에서 내려다보려면 끈다.")]
        public bool buildCeiling = true;

        [Header("분위기 (Play 할 때만 적용)")]
        [Tooltip("맵을 어둡게 한다: 주변광을 낮추고, 안개를 켜고, 방향광을 끈다. 손전등으로 다닌다. 기본값은 구조 루프 프로토타입과 같다.")]
        public bool darkAtmosphere = true;
        public Color ambientColor = new Color(0.06f, 0.065f, 0.08f);
        public Color fogColor = new Color(0.03f, 0.035f, 0.045f);
        [Range(0f, 0.1f)] public float fogDensity = 0.022f;

        [Header("값 바꿔 걷기 (5단계)")]
        [Tooltip("Play 할 때 값을 바꿔 가며 맵을 다시 만들어 보는 패널(MapGenTuner)을 붙인다. F1 로 열고 닫는다. 설정 에셋은 바뀌지 않는다.")]
        public bool tuningPanel = true;

        const string RootName = "__Map";

        /// <summary>마지막으로 지은 지형. 씬을 다시 열면 비어 있다.</summary>
        public MapLayout LastLayout { get; private set; }
        public float LastBuildMs { get; private set; }
        public float LastBakeMs { get; private set; }

        void Awake()
        {
            if (!generateOnPlay || settings == null) return;
            int seed = randomSeedOnPlay ? Random.Range(1, 999999) : settings.seed;
            Rebuild(settings, seed);
            if (tuningPanel && GetComponent<MapGenTuner>() == null) gameObject.AddComponent<MapGenTuner>();
        }

        /// <summary>
        /// 주어진 설정과 시드로 지형을 만들어 짓고, NavMesh 를 굽고, 분위기를 입힌다. 플레이 중에 맵을 통째로 다시 만들 때 쓴다.
        /// 설정은 연결된 에셋이 아니어도 된다 (MapGenTuner 는 에셋을 복사해 값을 바꾼 것을 넘긴다).
        /// </summary>
        public MapLayout Rebuild(MapGenSettings useSettings, int seed)
        {
            var layout = MapLayoutGenerator.Generate(useSettings, seed);
            Build(layout);
            BakeNavMesh();
            // 씬의 조명 설정을 바꾸므로 플레이 중에만 한다
            if (darkAtmosphere && Application.isPlaying) ApplyDarkAtmosphere();
            Rebuilt?.Invoke(layout);
            return layout;
        }

        /// <summary>
        /// Rebuild 가 끝났을 때 (지형을 짓고 NavMesh 를 구운 뒤). 맵 위에 무언가를 얹는 쪽(포탈, 기록한 지도 등)이
        /// 플레이 중에 맵이 통째로 바뀐 것을 알고 다시 준비하는 데 쓴다.
        /// </summary>
        public event System.Action<MapLayout> Rebuilt;

        /// <summary>
        /// 맵을 어둡게 한다. 플레이 중에만 부른다 (씬의 조명 설정을 바꾸므로, 플레이를 끝내면 원래대로 돌아간다).
        /// 주변광을 낮추고, 안개를 켜고, 하늘의 반사를 끄고, 방향광을 끄고, 카메라의 배경을 안개 색으로 채운다.
        /// </summary>
        public void ApplyDarkAtmosphere()
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = ambientColor;
            RenderSettings.reflectionIntensity = 0f;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogDensity = fogDensity;
            foreach (var light in FindObjectsByType<Light>(FindObjectsInactive.Exclude))
                if (light.type == LightType.Directional) light.enabled = false;
            foreach (var cam in FindObjectsByType<Camera>(FindObjectsInactive.Include))
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = fogColor;
            }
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
            // 모양을 고르는 난수는 지형의 난수와 갈라 쓴다. 모양 풀을 바꿔도 길은 그대로다.
            var dress = new System.Random(MapLayoutGenerator.Mix(layout.seed, layout.attempt, 3));

            var root = new GameObject(RootName).transform;
            root.SetParent(transform, false);
            var moduleRoot = new GameObject("Modules").transform; moduleRoot.SetParent(root, false);
            var closeRoot = new GameObject("Closures").transform; closeRoot.SetParent(root, false);

            // 조각과 장면
            var slots = new List<MapSlot>();
            var upperClears = new List<MapUpperClear>();
            for (int i = 0; i < layout.modules.Count; i++)
            {
                var m = layout.modules[i];
                if (m.prefab == null) continue;
                var go = Spawn(m.prefab.gameObject, moduleRoot);
                go.name = $"{i:000}_{m.prefab.name}";
                go.transform.localPosition = new Vector3(m.pivotCell.x * cs, m.pivotCell.y * lh, m.pivotCell.z * cs);
                go.transform.localRotation = Quaternion.Euler(0f, 90f * m.rotation, 0f);

                // 위층에 길이 얹힌 칸에서는, 그 칸의 "길이 얹히면 치울 것"(선반 윗단의 짐 등)을 끈다
                go.GetComponentsInChildren(true, upperClears);
                for (int k = 0; k < upperClears.Count; k++)
                {
                    int ci = m.prefab.cells.IndexOf(upperClears[k].cell);
                    if (ci < 0 || ci >= m.cells.Count) continue;
                    if (layout.occupancy.TryGetValue(m.cells[ci] + Vector3Int.up, out int above) && above != i) upperClears[k].gameObject.SetActive(false);
                }

                var zone = ZoneOf(s, m.zoneIndex);
                if (zone == null || zone.sceneries.Count == 0) continue;
                go.GetComponentsInChildren(slots);
                for (int k = 0; k < slots.Count; k++)
                {
                    var slot = slots[k];
                    if (slot.kind != MapSlotKind.Scene || slot.transform.childCount > 0) continue;
                    if (dress.NextDouble() < zone.emptySlotChance) continue;
                    var scenery = PickScenery(zone, slot.size, dress);
                    if (scenery == null) continue;
                    var sc = Spawn(scenery, slot.transform);
                    sc.transform.localPosition = Vector3.zero;
                    sc.transform.localRotation = Quaternion.identity;
                }
            }

            // 변: 막음, 이어진 연결부의 모양, 벽 세움
            for (int i = 0; i < layout.faces.Count; i++)
            {
                var f = layout.faces[i];
                bool connector = f.result == FaceResult.Connected && f.kind == EdgeKind.Socket && (f.other < 0 || i < f.other || layout.faces[f.other].kind != EdgeKind.Socket);
                if (f.result != FaceResult.Blocked && f.result != FaceResult.Closure && !connector) continue;
                var zone = ZoneOf(s, layout.modules[f.module].zoneIndex);
                var step = MapLayoutGenerator.Step(f.dir);
                var outward = new Vector3(step.x, 0f, step.z);
                var center = new Vector3((f.cell.x + 0.5f) * cs, f.cell.y * lh, (f.cell.z + 0.5f) * cs) + outward * (cs * 0.5f);
                var inward = Quaternion.LookRotation(-outward, Vector3.up);   // 모양 프리팹의 +Z 가 조각 안쪽을 본다
                var look = zone != null ? zone.FindLook(f.socket) : null;

                if (connector)
                {
                    var prefab = look != null ? Pick(look.connectors, dress) : null;
                    if (prefab != null) Place(prefab, closeRoot, center, inward);
                }
                else if (f.result == FaceResult.Blocked)
                {
                    var prefab = look != null ? Pick(look.blockers, dress) : null;
                    if (prefab != null) { Place(prefab, closeRoot, center, inward); continue; }
                    // 상자 막음: 구멍을 채운다. 경계선 바로 안쪽에 둔다.
                    float w = f.socket != null ? f.socket.width : 1.5f;
                    float h = f.socket != null ? f.socket.height : 2.3f;
                    Box(closeRoot, "Blocker", center - outward * 0.15f + Vector3.up * (h * 0.5f), inward, new Vector3(w, h, 0.3f), s.blockerMaterial);
                }
                else
                {
                    var prefab = zone != null ? Pick(zone.closureWalls, dress) : null;
                    if (prefab != null) { Place(prefab, closeRoot, center, inward); continue; }
                    // 상자 벽: 칸 폭. 경계선 위에 둔다.
                    float h = zone != null && zone.closureWallHeight > 0f ? zone.closureWallHeight : s.closureWallHeight;
                    Box(closeRoot, "Closure", center + Vector3.up * (h * 0.5f), inward, new Vector3(cs, h, 0.2f), s.closureMaterial);
                }
            }

            // 관문: 구역이 바뀌는 자리에 문틀을 세운다. 변의 쌍마다 한 번만, 번호가 큰 구역(들어가는 쪽)의 색으로.
            if (s.gateFrames)
            {
                for (int i = 0; i < layout.faces.Count; i++)
                {
                    var f = layout.faces[i];
                    if (!f.gate || !f.Passable || f.other < i) continue;
                    var g = layout.faces[f.other];
                    int zf = layout.modules[f.module].zoneIndex, zg = layout.modules[g.module].zoneIndex;
                    var zone = ZoneOf(s, Mathf.Max(zf, zg));
                    var step = MapLayoutGenerator.Step(f.dir);
                    var outward = new Vector3(step.x, 0f, step.z);
                    var center = new Vector3((f.cell.x + 0.5f) * cs, f.cell.y * lh, (f.cell.z + 0.5f) * cs) + outward * (cs * 0.5f);
                    // 구멍의 크기: 연결부가 끼어 있으면 그 가운데 좁은 쪽, 트인 변끼리면 칸 폭
                    float w = cs - 0.6f, h = 3f;
                    if (f.socket != null) { w = Mathf.Min(w, f.socket.width); h = Mathf.Min(h, f.socket.height); }
                    if (g.socket != null) { w = Mathf.Min(w, g.socket.width); h = Mathf.Min(h, g.socket.height); }
                    BuildGateFrame(closeRoot, center, Quaternion.LookRotation(outward, Vector3.up), w, h, zone != null ? zone.color : Color.white);
                }
            }

            // 지붕: 맵 전체를 덮는 판 하나. 구역마다 높이가 다르면 가장 높은 것을 쓴다
            ZoneSettings firstZone = null;
            for (int z = 0; z < s.zones.Count; z++)
                if (s.zones[z] != null && (firstZone == null || s.zones[z].ceilingHeight > firstZone.ceilingHeight)) firstZone = s.zones[z];
            if (buildCeiling && firstZone != null && firstZone.ceilingHeight > 0f)
            {
                var min = new Vector3Int(int.MaxValue, 0, int.MaxValue); var max = new Vector3Int(int.MinValue, 0, int.MinValue);
                foreach (var c in layout.occupancy.Keys) { min = Vector3Int.Min(min, c); max = Vector3Int.Max(max, c); }
                var size = new Vector3((max.x - min.x + 1) * cs, 0.2f, (max.z - min.z + 1) * cs);
                var pos = new Vector3((min.x + max.x + 1) * 0.5f * cs, firstZone.ceilingHeight + 0.1f, (min.z + max.z + 1) * 0.5f * cs);
                var ceiling = Box(root, "Ceiling", pos, Quaternion.identity, size, firstZone.ceilingMaterial);
                DestroyImmediate(ceiling.GetComponent<Collider>());   // 걷는 데 필요 없다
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

        static ZoneSettings ZoneOf(MapGenSettings s, int index) =>
            index >= 0 && index < s.zones.Count ? s.zones[index] : null;

        static GameObject Pick(List<GameObject> pool, System.Random rng)
        {
            if (pool == null || pool.Count == 0) return null;
            return pool[rng.Next(pool.Count)];
        }

        /// <summary>자리에 들어가는 장면 가운데 하나를 고른다. 들어가는 것이 없으면 null.</summary>
        static GameObject PickScenery(ZoneSettings zone, Vector3 slotSize, System.Random rng)
        {
            int fitting = 0;
            for (int i = 0; i < zone.sceneries.Count; i++) if (Fits(zone.sceneries[i], slotSize)) fitting++;
            if (fitting == 0) return null;
            int pick = rng.Next(fitting);
            for (int i = 0; i < zone.sceneries.Count; i++)
                if (Fits(zone.sceneries[i], slotSize) && pick-- == 0) return zone.sceneries[i];
            return null;
        }

        static bool Fits(GameObject scenery, Vector3 slotSize)
        {
            if (scenery == null) return false;
            var info = scenery.GetComponent<MapScenery>();
            return info != null && info.size.x <= slotSize.x + 0.01f && info.size.z <= slotSize.z + 0.01f && info.size.y <= slotSize.y + 0.01f;
        }

        static void Place(GameObject prefab, Transform parent, Vector3 position, Quaternion rotation)
        {
            var go = Spawn(prefab, parent);
            go.transform.localPosition = position;
            go.transform.localRotation = rotation;
        }

        static GameObject Spawn(GameObject prefab, Transform parent)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying) return (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
#endif
            return Instantiate(prefab, parent);
        }

        /// <summary>
        /// 관문의 문틀. 기둥 둘과 윗막이를 구역 색으로 빛나게 만들고, 같은 색의 약한 빛을 둔다.
        /// 구멍의 가장자리에 세우므로 지나가는 길을 막지 않는다. 콜라이더는 두지 않는다.
        /// </summary>
        static void BuildGateFrame(Transform parent, Vector3 center, Quaternion rotation, float width, float height, Color color)
        {
            var frame = new GameObject("Gate").transform;
            frame.SetParent(parent, false);
            frame.localPosition = center; frame.localRotation = rotation;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            Material material = null;
            if (shader != null)
            {
                material = new Material(shader) { name = "Gate" };
                material.SetColor("_BaseColor", color * 0.4f);
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * 1.3f);
            }
            const float t = 0.16f;
            foreach (float side in new[] { -1f, 1f })
                DestroyImmediate(Box(frame, "Post", new Vector3(side * (width * 0.5f - t * 0.5f), height * 0.5f, 0f), Quaternion.identity, new Vector3(t, height, t), material).GetComponent<Collider>());
            DestroyImmediate(Box(frame, "Lintel", new Vector3(0f, height - t * 0.5f, 0f), Quaternion.identity, new Vector3(width, t, t), material).GetComponent<Collider>());
            var light = new GameObject("Light").AddComponent<Light>();
            light.transform.SetParent(frame, false);
            light.transform.localPosition = new Vector3(0f, Mathf.Max(1.2f, height - 0.6f), 0f);
            light.type = LightType.Point; light.color = color; light.range = 6f; light.intensity = 2.5f; light.shadows = LightShadows.None;
        }

        static GameObject Box(Transform parent, string name, Vector3 center, Quaternion rotation, Vector3 size, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = rotation;
            go.transform.localScale = size;
            if (material != null) go.GetComponent<Renderer>().sharedMaterial = material;
            return go;
        }
    }
}
