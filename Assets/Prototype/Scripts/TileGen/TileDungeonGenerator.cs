using System;
using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using DungeonProto.TileGen.Core;

namespace DungeonProto.TileGen
{
    /// <summary>
    /// 조각 잇기 생성기. 던전 흐름과 시드로 지형을 계산하고(LayoutGenerator), 그 지형대로 조각 프리팹을 씬에 놓는다.
    /// 빈 오브젝트에 붙이고 던전 흐름을 넣은 뒤 Generate 를 누른다. 같은 흐름과 같은 시드는 같은 맵을 만든다.
    /// DunGen 의 방식을 참고했다. 원리는 Docs/02_시스템/프로토타입-조각-잇기-생성.md 에 있다.
    /// </summary>
    public class TileDungeonGenerator : MonoBehaviour
    {
        [Header("입력")]
        public DungeonFlow flow;
        public int seed = 1;
        [Tooltip("켜면 생성할 때마다 시드를 새로 뽑는다")]
        public bool randomizeSeed;
        [Tooltip("던전 흐름에 적은 길이에 곱하는 값. 흐름을 고치지 않고 던전 크기만 바꾼다")]
        [Range(0.25f, 3f)] public float lengthMultiplier = 1f;
        [Tooltip("실패하면 처음부터 다시 만드는 횟수의 상한")]
        [Min(1)] public int maxAttempts = 20;
        [Tooltip("켜면 플레이를 시작할 때 생성한다")]
        public bool generateOnAwake;

        [Header("막음")]
        [Tooltip("문 자리에 '막혔을 때 켜는 것'이 없으면 생성기가 이 재질의 벽으로 막는다")]
        public Material fallbackBlockerMaterial;
        [Min(0.02f)] public float fallbackBlockerThickness = 0.2f;

        [Header("포탈 (시험용)")]
        [Tooltip("걸어서 이어지지 않는 조각 사이에 시험용 포탈을 만든다")]
        public bool createTestPortals = true;
        public Material portalMaterial;

        [Header("내비메시")]
        [Tooltip("켜면 생성한 뒤 걸을 수 있는 영역을 굽는다 (콜라이더 기준)")]
        public bool bakeNavMesh;

        /// <summary>마지막으로 계산한 지형. 다시 컴파일하면 사라진다.</summary>
        public DungeonLayout LastLayout { get; private set; }

        /// <summary>놓인 조각. 지형의 조각 번호와 같은 차례다.</summary>
        public IReadOnlyList<DungeonTile> Tiles => tiles;

        /// <summary>마지막 생성의 요약 (인스펙터와 로그에 쓴다).</summary>
        public string LastSummary { get; private set; } = "";

        /// <summary>생성이 끝나면 부른다. 구역의 기믹이나 스폰 로직이 여기서 시작하면 된다.</summary>
        public event Action<TileDungeonGenerator> Generated;

        const string RootName = "Generated";
        readonly List<DungeonTile> tiles = new List<DungeonTile>();

        void Awake()
        {
            if (generateOnAwake) Generate();
        }

        /// <summary>지금 시드로 맵을 만든다. 실패하면 false 를 돌려주고 이유를 로그에 남긴다.</summary>
        public bool Generate()
        {
            if (randomizeSeed) seed = new System.Random().Next(1, 999999);
            Clear();

            CompiledFlow compiled = FlowCompiler.Compile(flow);
            if (!compiled.Ok)
            {
                LastSummary = "설정 문제로 생성하지 못했다.";
                foreach (string p in compiled.problems) Debug.LogError($"[TileGen] {p}", this);
                return false;
            }

            var options = new GeneratorOptions { seed = seed, lengthMultiplier = lengthMultiplier, maxAttempts = maxAttempts };
            DungeonLayout layout = LayoutGenerator.Generate(compiled.spec, compiled.shapes, options);
            LastLayout = layout;
            if (layout == null || !layout.valid)
            {
                LastSummary = $"시드 {seed}: 생성에 실패했다.";
                Debug.LogError($"[TileGen] 시드 {seed}: {maxAttempts}번 시도했지만 지형을 만들지 못했다.", this);
                if (layout != null)
                    foreach (string p in layout.problems) Debug.LogError($"[TileGen] {p}", this);
                return false;
            }

            Build(layout, compiled);
            LayoutStats s = layout.stats;
            LastSummary = $"시드 {seed}: 조각 {s.tileCount}, 주 경로 {s.mainPathLength}, 고리 {s.loops}, 막다른 끝 {s.deadEnds}, 막은 문 자리 {s.blockedDoorways}, 시도 {layout.attempts}";
            Generated?.Invoke(this);
            return true;
        }

        /// <summary>만든 맵을 지운다.</summary>
        public void Clear()
        {
            tiles.Clear();
            Transform root = transform.Find(RootName);
            if (root == null) return;
            if (Application.isPlaying)
            {
                // Destroy 는 프레임 끝에 지우므로, 먼저 꺼서 표식 목록(SpawnMarker.All)에서 바로 빠지게 한다
                root.gameObject.SetActive(false);
                root.name = RootName + " (지우는 중)";
                Destroy(root.gameObject);
            }
            else
            {
                DestroyImmediate(root.gameObject);
            }
        }

        void Build(DungeonLayout layout, CompiledFlow compiled)
        {
            var rootGo = new GameObject(RootName);
            Transform root = rootGo.transform;
            root.SetParent(transform, false);

            // 1. 조각을 놓는다
            var doorways = new TileDoorway[layout.tiles.Count][];
            for (int i = 0; i < layout.tiles.Count; i++)
            {
                PlacedTile p = layout.tiles[i];
                DungeonTile prefab = compiled.prefabs[p.tile];
                GameObject go = InstantiateTile(prefab.gameObject, root);
                go.name = $"{p.index:000}_{prefab.name}";
                go.transform.SetPositionAndRotation(
                    transform.TransformPoint(new Vector3(p.position.x, p.position.y, p.position.z)),
                    transform.rotation * Quaternion.Euler(0f, 90f * p.rotation, 0f));

                DungeonTile tile = go.GetComponent<DungeonTile>();
                tile.placedIndex = p.index;
                tile.placedZone = p.zone;
                tile.placedLabel = p.label;
                tile.onMainPath = p.onMainPath;
                tile.depth = p.depth;
                tiles.Add(tile);
                doorways[i] = tile.Doorways;
            }

            // 2. 문 자리: 이어진 곳은 연결물을, 남은 곳은 막음을 켠다
            for (int i = 0; i < layout.tiles.Count; i++)
            {
                PlacedTile p = layout.tiles[i];
                TileDoorway[] doors = doorways[i];
                for (int d = 0; d < doors.Length && d < p.linkTile.Length; d++)
                {
                    bool connected = p.linkTile[d] >= 0;
                    TileDoorway other = connected ? doorways[p.linkTile[d]][p.linkDoorway[d]] : null;
                    doors[d].Apply(connected, other);
                    if (!connected && IsEmpty(doors[d].unusedObjects)) AddFallbackBlocker(doors[d]);
                }
            }

            // 3. 조각 안의 내용물. 조각마다 따로 난수를 써서 한 조각을 고쳐도 다른 조각의 결과가 바뀌지 않게 한다
            for (int i = 0; i < tiles.Count; i++)
            {
                var rng = new System.Random(LayoutGenerator.TileSeed(layout.seed, i));
                foreach (ITileRandomized r in tiles[i].GetComponentsInChildren<ITileRandomized>(true))
                    r.Randomize(rng);
            }

            // 4. 포탈
            if (createTestPortals)
                foreach (PortalLink link in layout.portals)
                    AddTestPortals(tiles[link.fromTile], tiles[link.toTile]);

            // 5. 내비메시
            if (bakeNavMesh)
            {
                var surface = rootGo.AddComponent<NavMeshSurface>();
                surface.collectObjects = CollectObjects.Children;
                surface.useGeometry = UnityEngine.AI.NavMeshCollectGeometry.PhysicsColliders;
                surface.BuildNavMesh();
            }
        }

        static GameObject InstantiateTile(GameObject prefab, Transform parent)
        {
#if UNITY_EDITOR
            // 편집 모드에서는 프리팹 연결을 유지해서, 프리팹을 고치면 씬의 맵에도 반영되게 한다
            if (!Application.isPlaying)
                return (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(prefab, parent);
#endif
            return Instantiate(prefab, parent);
        }

        static bool IsEmpty(GameObject[] objects)
        {
            if (objects == null) return true;
            for (int i = 0; i < objects.Length; i++)
                if (objects[i] != null) return false;
            return true;
        }

        void AddFallbackBlocker(TileDoorway door)
        {
            Vector2 size = door.socket != null ? door.socket.size : new Vector2(2f, 2.6f);
            GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Blocker (자동)";
            wall.transform.SetParent(door.transform, false);
            // 문 자리는 조각의 경계 위에 있다. 벽은 경계 안쪽에 둔다
            wall.transform.localPosition = new Vector3(0f, size.y * 0.5f, -fallbackBlockerThickness * 0.5f);
            wall.transform.localScale = new Vector3(size.x, size.y, fallbackBlockerThickness);
            if (fallbackBlockerMaterial != null) wall.GetComponent<MeshRenderer>().sharedMaterial = fallbackBlockerMaterial;
        }

        void AddTestPortals(DungeonTile from, DungeonTile to)
        {
            Vector3 fromCenter = FloorCenter(from);
            Vector3 toCenter = FloorCenter(to);
            // 도착한 사람이 포탈 안에 서지 않도록 가는 포탈과 돌아오는 포탈을 조각 가운데에서 조금 비켜 둔다
            Vector3 fromSpot = fromCenter + from.transform.forward * 1.2f;
            Vector3 toSpot = toCenter - to.transform.forward * 1.2f;
            CreatePortal(from.transform, $"Portal → {to.name}", fromSpot, toCenter, to.transform.eulerAngles.y);
            CreatePortal(to.transform, $"Portal → {from.name}", toSpot, fromCenter, from.transform.eulerAngles.y + 180f);
        }

        static Vector3 FloorCenter(DungeonTile tile)
        {
            Vector3 size = tile.Size;
            return tile.transform.TransformPoint(new Vector3(size.x * 0.5f, 0f, size.z * 0.5f));
        }

        void CreatePortal(Transform parent, string name, Vector3 position, Vector3 target, float targetYaw)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, true);
            go.transform.SetPositionAndRotation(position + Vector3.up * 1.1f, parent.rotation);
            go.transform.localScale = new Vector3(1.2f, 2.2f, 0.4f);
            go.GetComponent<BoxCollider>().isTrigger = true;
            if (portalMaterial != null) go.GetComponent<MeshRenderer>().sharedMaterial = portalMaterial;
            var portal = go.AddComponent<TileGenPortal>();
            portal.targetPosition = target + Vector3.up * 0.05f;
            portal.targetYaw = targetYaw;
        }
    }
}
