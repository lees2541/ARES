using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace DungeonProto.Expedition
{
    /// <summary>
    /// 지어진 맵에서 포탈을 놓아도 되는 자리를 찾는다. 칸 하나를 주면 그 칸 안에서 자리를 찾아 주고, 결과를 기억해 둔다.
    ///   · 설 자리: NavMesh 위이고, 던전 입구에서 걸어서 닿고, 몸이 끼지 않는 자리. 포탈이 보내는 자리로 쓴다.
    ///   · 벽 자리: 칸의 벽에 등을 붙이고 방 안쪽을 보는 자리. 문틀이 통로 한가운데를 막지 않는다.
    ///     벽이 문틀과 그 양옆만큼 평평하게 막혀 있고(출입구나 모서리가 아니고), 문틀이 들어갈 자리와 그 앞·옆이 비어 있고,
    ///     앞에 서는 자리가 입구에서 닿아야 한다.
    ///   · 트인 자리: 벽 자리가 없을 때 쓰는, 사방이 넓게 비어 있어 문틀을 세워도 옆으로 지나갈 수 있는 자리.
    /// NavMesh 와 물리로 재므로 맵을 짓고 NavMesh 를 구운 뒤에 만든다 (MapBuilder.Rebuild 뒤).
    /// </summary>
    public class PortalSiteFinder
    {
        /// <summary>포탈을 세울 자리. yaw 는 문을 지나는 방향(도)이다. 벽 자리에서는 벽을 향한다.</summary>
        public struct Site
        {
            public bool found;
            public Vector3 position;
            public float yaw;
        }

        readonly MapFrame frame;
        readonly Transform map;
        readonly PhysicsScene physics;
        readonly ExpeditionSettings settings;
        readonly Transform ignore;
        readonly Vector3 entrance;
        readonly bool hasEntrance;
        readonly NavMeshPath path = new NavMeshPath();
        readonly Dictionary<Vector3Int, Site> standSites = new Dictionary<Vector3Int, Site>();
        readonly Dictionary<Vector3Int, Site> wallSites = new Dictionary<Vector3Int, Site>();
        readonly Dictionary<Vector3Int, Site> openSites = new Dictionary<Vector3Int, Site>();
        static readonly Collider[] buffer = new Collider[16];

        /// <summary>문틀의 기둥 두께와 여유를 더한, 문틀 한쪽이 차지하는 폭(m).</summary>
        const float FrameMargin = 0.25f;
        /// <summary>벽 자리에서 문틀의 양옆으로 비어 있어야 하는 폭(m). 이만큼은 벽이 평평하고 앞이 비어 있어야 문틀을 비켜 지나갈 수 있다.</summary>
        const float SideClear = 0.95f;
        /// <summary>벽 자리에서 문틀의 양옆이 비어 있어야 하는 깊이(m, 문틀에서 방 안쪽으로).</summary>
        const float SideDepth = 1.5f;
        /// <summary>트인 자리에서 NavMesh 의 가장자리까지 떨어져 있어야 하는 거리(m). 문틀 옆으로 지나갈 틈이 남는다.</summary>
        const float OpenEdgeDistance = 1.9f;

        /// <summary>ignore 는 겹침을 볼 때 빼는 것(플레이어)이다. entranceWorld 는 던전 입구의 자리다.</summary>
        public PortalSiteFinder(MapFrame frame, Transform map, PhysicsScene physics, ExpeditionSettings settings, Vector3 entranceWorld, Transform ignore)
        {
            this.frame = frame;
            this.map = map;
            this.physics = physics;
            this.settings = settings;
            this.ignore = ignore;
            hasEntrance = NavMesh.SamplePosition(entranceWorld, out var hit, 2f, NavMesh.AllAreas);
            entrance = hit.position;
        }

        /// <summary>입구 근처에 NavMesh 가 있는지. 없으면 자리를 잴 수 없다 (편집 모드 등).</summary>
        public bool Ready => hasEntrance;

        public bool CanStand(Vector3Int cell) => Stand(cell).found;
        public bool HasWallSite(Vector3Int cell) => Wall(cell).found;
        public bool HasOpenSite(Vector3Int cell) => Open(cell).found;

        // ───────────────────────────────── 설 자리

        /// <summary>칸 안에서 설 수 있는 자리. 칸의 가운데부터 보고, 막혀 있으면 가운데와 변 사이의 네 곳을 본다.</summary>
        public Site Stand(Vector3Int cell)
        {
            if (standSites.TryGetValue(cell, out var site)) return site;
            site = default;
            float quarter = frame.cellSize * 0.25f;
            var center = frame.CellCenter(cell);
            for (int i = 0; i < 5 && !site.found; i++)
            {
                var offset = i == 0 ? Vector3.zero : new Vector3(i == 1 ? quarter : i == 2 ? -quarter : 0f, 0f, i == 3 ? quarter : i == 4 ? -quarter : 0f);
                if (!NavMesh.SamplePosition(map.TransformPoint(center + offset), out var hit, 0.6f, NavMesh.AllAreas)) continue;
                if (!InCell(hit.position, cell) || !Reachable(hit.position) || BodyBlocked(hit.position)) continue;
                site = new Site { found = true, position = hit.position, yaw = map.eulerAngles.y };
            }
            standSites[cell] = site;
            return site;
        }

        bool InCell(Vector3 world, Vector3Int cell)
        {
            var local = map.InverseTransformPoint(world);
            return Mathf.FloorToInt(local.x / frame.cellSize) == cell.x && Mathf.FloorToInt(local.z / frame.cellSize) == cell.z &&
                   Mathf.Abs(local.y - cell.y * frame.levelHeight) < 0.4f;
        }

        /// <summary>던전 입구에서 걸어서 닿는 자리인지.</summary>
        public bool Reachable(Vector3 world)
        {
            if (!hasEntrance) return true;
            return NavMesh.CalculatePath(entrance, world, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
        }

        /// <summary>그 자리에 사람이 서면 무언가와 겹치는지.</summary>
        bool BodyBlocked(Vector3 feet)
        {
            const float radius = 0.35f;
            int n = physics.OverlapCapsule(feet + Vector3.up * (radius + 0.15f), feet + Vector3.up * (1.8f - radius), radius, buffer, ~0, QueryTriggerInteraction.Ignore);
            return CountSolid(n) > 0;
        }

        int CountSolid(int n)
        {
            int solid = 0;
            for (int i = 0; i < n; i++)
                if (ignore == null || !buffer[i].transform.IsChildOf(ignore)) solid++;
            return solid;
        }

        bool Ray(Vector3 from, Vector3 dir, float distance, out RaycastHit hit) =>
            physics.Raycast(from, dir, out hit, distance, ~0, QueryTriggerInteraction.Ignore);

        // ───────────────────────────────── 벽 자리

        /// <summary>
        /// 칸의 벽에 등을 붙인 자리. 네 방향의 벽마다, 설 자리에서 벽을 따라 조금씩 옮겨 가며 본다 (가운데부터).
        /// 방향마다 처음 맞는 자리를 잡고, 그 가운데 앞이 가장 길게 트인 것을 고른다.
        /// </summary>
        public Site Wall(Vector3Int cell)
        {
            if (wallSites.TryGetValue(cell, out var site)) return site;
            site = default;
            var stand = Stand(cell);
            if (stand.found)
            {
                float best = -1f;
                for (int d = 0; d < 4; d++)
                {
                    var dir = Quaternion.Euler(0f, 90f * d, 0f) * map.forward;
                    var right = Vector3.Cross(Vector3.up, dir);
                    for (int k = 0; k < Slides.Length; k++)
                    {
                        var from = stand.position + right * Slides[k];
                        // 옮긴 자리까지 가로막는 것이 없어야 한다 (칸막이 너머의 벽을 재지 않게)
                        if (Slides[k] != 0f && Ray(stand.position + Vector3.up, right * Mathf.Sign(Slides[k]), Mathf.Abs(Slides[k]) + 0.3f, out _)) continue;
                        if (!TryWall(cell, from, dir, out var position, out float open)) continue;
                        if (open > best)
                        {
                            best = open;
                            site = new Site { found = true, position = position, yaw = map.eulerAngles.y + 90f * d };
                        }
                        break;
                    }
                }
            }
            wallSites[cell] = site;
            return site;
        }

        /// <summary>설 자리에서 벽을 따라 옮겨 보는 거리(m). 가운데부터 본다.</summary>
        static readonly float[] Slides = { 0f, 0.8f, -0.8f, 1.5f, -1.5f };

        bool TryWall(Vector3Int cell, Vector3 stand, Vector3 dir, out Vector3 position, out float open)
        {
            position = default; open = 0f;
            float width = settings.portalSize.x, height = settings.portalSize.y, gap = settings.portalWallGap, front = settings.portalFrontClear;
            var up = Vector3.up;
            var right = Vector3.Cross(up, dir);

            // 이 칸의 벽: 칸 크기 안에서 맞고, 면이 이쪽을 똑바로 보고 있어야 한다
            if (!Ray(stand + up, dir, frame.cellSize, out var wall) || Vector3.Dot(wall.normal, -dir) < 0.95f) return false;
            var spot = wall.point - dir * gap;
            spot.y = stand.y;
            if (!InCell(spot, cell)) return false;
            if (Ray(spot + up, Vector3.down, 2f, out var floor)) spot.y = floor.point.y;

            // 문틀과 그 양옆(비켜 지나갈 폭)만큼 벽이 평평하게 막혀 있어야 한다.
            // 출입구, 창, 선반의 빈칸, 모서리가 이 폭 안에 있으면 떨어진다. 출입구 바로 옆에 놓이면 드나드는 길을 막기 때문이다
            float keep = width * 0.5f + SideClear;
            for (float x = -keep; x <= keep + 0.01f; x += 0.4f)
            {
                bool onFrame = Mathf.Abs(x) <= width * 0.5f + FrameMargin;
                for (int y = 0; y < (onFrame ? 3 : 2); y++)
                {
                    float h = y == 0 ? 0.3f : y == 1 ? 1.2f : height - 0.2f;
                    var from = spot + right * x + up * h - dir * 0.2f;
                    if (!Ray(from, dir, gap + 0.5f, out var back) || Mathf.Abs(back.distance - (gap + 0.2f)) > 0.3f) return false;
                }
            }

            // 문틀의 양옆까지, 벽 앞이 비어 있어야 한다 (가구, 옆벽). 문틀을 비켜서 벽을 따라 지나갈 수 있다
            const float nearWall = 0.25f;
            var rotation = Quaternion.LookRotation(dir, up);
            var sideCenter = spot - dir * ((SideDepth - nearWall) * 0.5f) + up * 1.1f;
            var sideHalf = new Vector3(keep, 0.95f, (SideDepth + nearWall) * 0.5f);
            if (CountSolid(physics.OverlapBox(sideCenter, sideHalf, buffer, rotation, ~0, QueryTriggerInteraction.Ignore)) > 0) return false;

            // 문틀이 들어갈 자리와 그 앞이 비어 있어야 한다 (낮은 천장, 계단 밑, 좁은 통로의 맞은편 벽)
            var boxCenter = spot - dir * ((front - nearWall) * 0.5f) + up * ((height + 0.35f) * 0.5f);
            var boxHalf = new Vector3(width * 0.5f + FrameMargin, (height + 0.05f) * 0.5f, (front + nearWall) * 0.5f);
            if (CountSolid(physics.OverlapBox(boxCenter, boxHalf, buffer, rotation, ~0, QueryTriggerInteraction.Ignore)) > 0) return false;

            // 문 앞에 서는 자리가 입구에서 닿아야 한다
            if (!NavMesh.SamplePosition(spot - dir * 1.3f, out var stance, 0.5f, NavMesh.AllAreas)) return false;
            if (Mathf.Abs(stance.position.y - stand.y) > 0.4f || !Reachable(stance.position)) return false;

            position = spot;
            open = Ray(spot + up * 1.2f, -dir, 20f, out var ahead) ? ahead.distance : 20f;
            return true;
        }

        // ───────────────────────────────── 트인 자리

        /// <summary>사방이 넓게 비어 있어 문틀을 세워도 옆으로 지나갈 수 있는 자리. 벽 자리가 모자랄 때만 쓴다.</summary>
        public Site Open(Vector3Int cell)
        {
            if (openSites.TryGetValue(cell, out var site)) return site;
            site = default;
            var stand = Stand(cell);
            if (stand.found && NavMesh.FindClosestEdge(stand.position, out var edge, NavMesh.AllAreas) && edge.distance >= OpenEdgeDistance)
            {
                // 앞뒤로 더 길게 트인 쪽을 지나가는 방향으로 삼는다
                var from = stand.position + Vector3.up;
                float Free(Vector3 dir) => Ray(from, dir, 12f, out var hit) ? hit.distance : 12f;
                float alongZ = Free(map.forward) + Free(-map.forward), alongX = Free(map.right) + Free(-map.right);
                float yaw = map.eulerAngles.y + (alongZ >= alongX ? 0f : 90f);
                var half = new Vector3(settings.portalSize.x * 0.5f + FrameMargin, (settings.portalSize.y + 0.05f) * 0.5f, 0.3f);
                var center = stand.position + Vector3.up * ((settings.portalSize.y + 0.35f) * 0.5f);
                int n = physics.OverlapBox(center, half, buffer, Quaternion.Euler(0f, yaw, 0f), ~0, QueryTriggerInteraction.Ignore);
                if (CountSolid(n) == 0) site = new Site { found = true, position = stand.position, yaw = yaw };
            }
            openSites[cell] = site;
            return site;
        }
    }
}
