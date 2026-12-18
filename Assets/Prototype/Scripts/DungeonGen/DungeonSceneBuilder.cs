using System.Collections.Generic;
using DungeonProto.DungeonGen.Layout;
using UnityEngine;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 배치 계산의 결과대로 조각 프리팹을 실제로 놓는다. 편집 중에도, Play 중에도 쓸 수 있다.
    /// 이어진 소켓에는 한쪽 조각의 문틀을 켜고, 이어지지 않은 소켓에는 막음을 놓는다.
    /// 막음과 문틀은 소켓의 자리와 방향 그대로 놓는다. 다만 천장 소켓(위를 보는 바닥·천장 소켓)의 막음은
    /// 툴이 만드는 천장 판의 자리까지 내려 놓는다 (<see cref="DungeonGenSettings.CeilingDrop"/>). 천장의 높이가 다른 조각은
    /// 소켓의 "막혔을 때 켤 것"으로 직접 막는다.
    /// </summary>
    public static class DungeonSceneBuilder
    {
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int LegacyColor = Shader.PropertyToID("_Color");

        /// <summary>
        /// 던전을 만든다. 돌려주는 오브젝트의 아래에 조각이 전부 들어 있다.
        /// tintFloors 를 켜면 툴이 만든 바닥판("Floor")을 구역 색으로 칠해 구역을 구분해 볼 수 있다 (재질은 바꾸지 않는다).
        /// </summary>
        public static GeneratedDungeon Build(DungeonDefinition dungeon, DungeonLayoutSource source, LayoutResult result, bool tintFloors)
        {
            var rootObject = new GameObject($"생성된 던전: {dungeon.Label} (시드 {result.seed}, 저장되지 않음)");
            var root = rootObject.AddComponent<GeneratedDungeon>();
            root.dungeon = dungeon;
            root.seed = result.seed;
            root.tileCount = result.tiles.Count;

            float cell = source.CellSize, levelHeight = source.LevelHeight;
            // 천장 소켓의 막음을 내려 놓는 거리: 막음 판(바닥 판 두께)이 천장 판과 같은 높이에 오게 한다
            float ceilingDrop = source.settings != null ? source.settings.CeilingDrop + source.settings.floorThickness : 0.4f;
            MaterialPropertyBlock block = tintFloors ? new MaterialPropertyBlock() : null;
            bool startFound = false;
            TileStaticCombiner.ClearCache();

            for (int i = 0; i < result.tiles.Count; i++)
            {
                PlacedTile placed = result.tiles[i];
                DungeonTile prefab = source.tilePrefabs[placed.spec.id];
                GameObject instance = Object.Instantiate(prefab.gameObject, rootObject.transform);
                instance.name = $"{i:000} {prefab.name}";
                instance.transform.localPosition = new Vector3(placed.OriginX * cell, placed.level * levelHeight, placed.OriginZ * cell);
                instance.transform.localRotation = Quaternion.Euler(0f, 90f * placed.rotation, 0f);

                var tile = instance.GetComponent<DungeonTile>();

                // 소켓: 프리팹과 같은 순서로 나온다
                TileSocket[] sockets = tile.Sockets;

                // 이웃 조각과 이어진 소켓을 먼저 알리고, 그 다음에 시드를 준다 (열린 입구를 보고 안쪽을 배치하는 조각이 있다)
                var linked = new List<TileSocket>();
                for (int s = 0; s < placed.spec.sockets.Count; s++)
                {
                    int at = placed.spec.sockets[s].sourceIndex;
                    if (at >= 0 && at < sockets.Length && placed.linkTile[s] >= 0) linked.Add(sockets[at]);
                }
                tile.ApplyLinks(linked);
                tile.ApplySeed(LayoutRandom.Mix(result.seed, 1000 + i));

                var handled = new bool[sockets.Length];
                for (int s = 0; s < placed.spec.sockets.Count; s++)
                {
                    int at = placed.spec.sockets[s].sourceIndex;
                    if (at < 0 || at >= sockets.Length) continue;
                    handled[at] = true;
                    FinishSocket(sockets[at], placed.linkTile[s] >= 0, placed.showsFrame[s], ceilingDrop);
                }
                for (int s = 0; s < sockets.Length; s++)
                    if (!handled[s]) FinishSocket(sockets[s], false, false, ceilingDrop);

                // 소켓의 상태를 정한 뒤에 조각 안의 움직이지 않는 장식을 재질별로 합친다 (시험 중, TileStaticCombiner)
                TileStaticCombiner.Combine(tile, prefab.name);

                if (tintFloors && placed.zoneId >= 0 && placed.zoneId < source.zones.Count)
                    TintFloors(instance, source.zones[placed.zoneId].color, block);

                if (placed.role == TileRole.Start && !startFound)
                {
                    startFound = true;
                    root.startPosition = instance.transform.TransformPoint(new Vector3(placed.spec.width * cell * 0.5f, 0f, placed.spec.depth * cell * 0.5f));
                    root.startYaw = instance.transform.eulerAngles.y;
                    foreach (SpawnMarker marker in instance.GetComponentsInChildren<SpawnMarker>(true))
                    {
                        if (marker.kind != SpawnKind.PlayerSpawn) continue;
                        root.startPosition = marker.transform.position;
                        root.startYaw = marker.transform.eulerAngles.y;
                        break;
                    }
                }
            }
            return root;
        }

        static void FinishSocket(TileSocket socket, bool connected, bool showsFrame, float ceilingDrop)
        {
            // 반투명 상자는 조각을 만들 때만 본다
            Transform visual = socket.transform.Find(TileSocket.VisualName);
            if (visual != null) visual.gameObject.SetActive(false);

            // 상태에 따라 켤 것: 이어졌을 때 켜는 물체와 막혔을 때 켜는 물체
            SetActiveAll(socket.showWhenLinked, connected);
            SetActiveAll(socket.showWhenBlocked, !connected);
            if (!socket.gameObject.activeInHierarchy) return;

            GameObject prefab = null;
            if (!connected) prefab = socket.Blocker;
            else if (showsFrame && socket.type != null) prefab = socket.type.connectedPrefab;
            if (prefab == null) return;
            GameObject piece = Object.Instantiate(prefab, socket.transform);
            piece.name = (connected ? "Frame " : "Blocker ") + prefab.name;
            // 천장 소켓의 앞(+Z)은 위다. 막음은 그 반대쪽(조각 안쪽)으로 천장 판의 자리까지 내린다
            bool ceiling = !connected && socket.IsVertical && socket.transform.forward.y > 0.5f;
            piece.transform.localPosition = ceiling ? new Vector3(0f, 0f, -ceilingDrop) : Vector3.zero;
            piece.transform.localRotation = Quaternion.identity;
        }

        static void SetActiveAll(List<GameObject> objects, bool active)
        {
            if (objects == null) return;
            for (int i = 0; i < objects.Count; i++)
                if (objects[i] != null && objects[i].activeSelf != active) objects[i].SetActive(active);
        }

        static void TintFloors(GameObject instance, Color zoneColor, MaterialPropertyBlock block)
        {
            Color color = Color.Lerp(zoneColor, Color.white, 0.25f);
            color.a = 1f;
            foreach (MeshRenderer renderer in instance.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer.gameObject.name != "Floor") continue;
                renderer.GetPropertyBlock(block);
                block.SetColor(BaseColor, color);
                block.SetColor(LegacyColor, color);
                renderer.SetPropertyBlock(block);
            }
        }
    }
}
