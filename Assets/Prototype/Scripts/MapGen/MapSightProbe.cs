using UnityEngine;

namespace DungeonProto.MapGen
{
    /// <summary>지은 맵에서 잰 시야의 값.</summary>
    public struct MapSight
    {
        /// <summary>바닥 층에서, 눈높이로 사방을 봤을 때 막히기까지의 거리의 평균(m).</summary>
        public float groundAverage;
        /// <summary>바닥 층에서, 멀리(기준 거리 넘게) 트인 방향의 비율 (0 ~ 1).</summary>
        public float groundLongShare;
        /// <summary>윗길 위에서 잰 평균(m). 윗길이 없으면 0.</summary>
        public float upperAverage;
        /// <summary>잰 자리의 수.</summary>
        public int groundPoints, upperPoints;
        /// <summary>구역마다의 바닥 층 평균(m). 던전 설정의 구역 순서다. 잰 자리가 없는 구역은 0.</summary>
        public float[] zoneAverage;
    }

    /// <summary>
    /// 시야 재기 (5단계). 지은 맵의 칸마다 눈높이에서 수평으로 여러 방향의 광선을 쏘아, 무엇인가에 막히기까지의 거리를 잰다.
    /// 문으로 세는 고리와 막다른 끝은 트인 공간에서 "길을 잃는 정도"를 말해 주지 못해서 따로 재는 값이다.
    /// 콜라이더로 재므로, 콜라이더가 없는 소품은 눈에는 가려 보여도 여기서는 뚫려 있다. 손전등과 안개가 가리는 것도 넣지 않았다.
    /// </summary>
    public static class MapSightProbe
    {
        /// <summary>눈높이(m). 걷는 플레이어의 카메라 높이와 비슷하게 둔다.</summary>
        public const float EyeHeight = 1.6f;
        const int Directions = 16;

        static readonly Vector3[] Rays = BuildRays();
        static readonly Collider[] Overlap = new Collider[1];
        // 칸 가운데가 선반이나 가구 속이면 옆으로 조금 옮겨서 잰다
        static readonly Vector2[] Offsets =
        {
            Vector2.zero, new Vector2(1f, 1f), new Vector2(-1f, 1f), new Vector2(1f, -1f), new Vector2(-1f, -1f),
        };

        static Vector3[] BuildRays()
        {
            var rays = new Vector3[Directions];
            for (int i = 0; i < Directions; i++)
            {
                float a = i * Mathf.PI * 2f / Directions;
                rays[i] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            }
            return rays;
        }

        /// <summary>
        /// 지은 맵의 시야를 잰다. mapOrigin 은 MapBuilder 가 붙은 오브젝트다.
        /// 재는 칸: 바닥 층의 칸 전부와, 윗길 조각(위층에만 놓인 조각)의 칸. 여러 층 조각의 위층 칸은 바닥이 있는지 알 수 없어서 재지 않는다.
        /// 옮긴 직후에는 Physics.SyncTransforms() 를 먼저 부른다.
        /// </summary>
        public static MapSight Measure(MapLayout layout, Transform mapOrigin, PhysicsScene physics, float maxDistance, float longDistance)
        {
            var sight = new MapSight();
            if (layout == null || layout.settings == null || mapOrigin == null) return sight;
            float cs = layout.settings.CellSize, lh = layout.settings.LevelHeight;
            double groundSum = 0, upperSum = 0;
            int groundRays = 0, groundLong = 0, upperRays = 0;
            int zoneCount = layout.settings.zones.Count;
            var zoneSum = new double[zoneCount]; var zoneRays = new int[zoneCount];

            for (int m = 0; m < layout.modules.Count; m++)
            {
                var module = layout.modules[m];
                bool upperPiece = true;
                for (int c = 0; c < module.cells.Count; c++) if (module.cells[c].y == 0) { upperPiece = false; break; }

                for (int c = 0; c < module.cells.Count; c++)
                {
                    var cell = module.cells[c];
                    if (cell.y != 0 && !upperPiece) continue;
                    if (!FindEye(physics, mapOrigin, cell, cs, lh, out var eye)) continue;

                    for (int r = 0; r < Rays.Length; r++)
                    {
                        var dir = mapOrigin.TransformDirection(Rays[r]);
                        float d = physics.Raycast(eye, dir, out var hit, maxDistance, ~0, QueryTriggerInteraction.Ignore) ? hit.distance : maxDistance;
                        if (cell.y == 0)
                        {
                            groundSum += d; groundRays++;
                            if (d >= longDistance) groundLong++;
                            if (module.zoneIndex >= 0 && module.zoneIndex < zoneCount) { zoneSum[module.zoneIndex] += d; zoneRays[module.zoneIndex]++; }
                        }
                        else { upperSum += d; upperRays++; }
                    }
                    if (cell.y == 0) sight.groundPoints++; else sight.upperPoints++;
                }
            }
            if (groundRays > 0)
            {
                sight.groundAverage = (float)(groundSum / groundRays);
                sight.groundLongShare = (float)groundLong / groundRays;
            }
            if (upperRays > 0) sight.upperAverage = (float)(upperSum / upperRays);
            sight.zoneAverage = new float[zoneCount];
            for (int z = 0; z < zoneCount; z++) if (zoneRays[z] > 0) sight.zoneAverage[z] = (float)(zoneSum[z] / zoneRays[z]);
            return sight;
        }

        /// <summary>칸 안에서 눈을 둘 자리를 찾는다. 무엇인가의 속이 아닌 첫 자리를 쓴다.</summary>
        static bool FindEye(PhysicsScene physics, Transform mapOrigin, Vector3Int cell, float cs, float lh, out Vector3 eye)
        {
            for (int o = 0; o < Offsets.Length; o++)
            {
                var local = new Vector3((cell.x + 0.5f) * cs + Offsets[o].x, cell.y * lh + EyeHeight, (cell.z + 0.5f) * cs + Offsets[o].y);
                eye = mapOrigin.TransformPoint(local);
                if (physics.OverlapSphere(eye, 0.25f, Overlap, ~0, QueryTriggerInteraction.Ignore) == 0) return true;
            }
            eye = default;
            return false;
        }
    }
}
