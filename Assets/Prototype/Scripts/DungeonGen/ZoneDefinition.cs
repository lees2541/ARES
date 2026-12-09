using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.DungeonGen
{
    /// <summary>구역의 유형.</summary>
    public enum ZoneType
    {
        /// <summary>기본 구역: 통로와 이동 동선의 대부분. 다른 구역은 모두 여기에 붙는다.</summary>
        Base,
        /// <summary>테마 구역: 테마 하나를 맡고 던전에 하나만 있다.</summary>
        Theme,
        /// <summary>특수 구역: 완성된 조각 하나가 구역 전체.</summary>
        Special,
    }

    /// <summary>구역의 조각 목록 한 줄. 가중치는 조각이 뽑힐 확률의 무게다.</summary>
    [Serializable]
    public class ZoneTileEntry
    {
        public DungeonTile tile;

        [Tooltip("주 경로에서 뽑힐 무게. 0이면 주 경로에 놓지 않는다.")]
        public float mainWeight = 1f;

        [Tooltip("가지에서 뽑힐 무게. 0이면 가지에 놓지 않는다.")]
        public float branchWeight = 1f;
    }

    /// <summary>
    /// 구역 하나의 설정과 조각 목록. 구역마다 파일이 하나라서, 각자 자기 구역만 고치면 Git에서 부딪히지 않는다.
    /// 관리 툴의 "구역과 조각" 탭에서 만들고 고친다.
    /// </summary>
    public class ZoneDefinition : ScriptableObject
    {
        [Tooltip("화면에 보이는 이름")]
        public string displayName = "구역";

        [Tooltip("파일 이름에 쓰는 영문 이름 (예: Mart)")]
        public string codeName = "Zone";

        public ZoneType zoneType = ZoneType.Theme;

        [Tooltip("미리보기와 씬의 테두리 색")]
        public Color color = new Color(0.45f, 0.5f, 0.56f, 1f);

        [Header("놓이는 방식")]
        [Tooltip("출입구 수의 최소")]
        public int minEntrances = 1;
        [Tooltip("출입구 수의 최대")]
        public int maxEntrances = 1;

        [Tooltip("맵의 바깥 가장자리에만 놓이고 주 경로의 목표가 된다")]
        public bool edgeOnly;

        [Tooltip("근처에 생성되어야 하는 구역")]
        public List<ZoneDefinition> relatedZones = new List<ZoneDefinition>();

        [Tooltip("연관 구역과의 사이에 올 수 있는 조각 수의 상한")]
        public int maxTilesBetweenRelated = 6;

        [Header("안쪽 생성 설정 (생성기 단계에서 쓴다)")]
        public int tileCountMin = 6;
        public int tileCountMax = 9;
        public int branchCountMin = 1;
        public int branchCountMax = 2;
        public int branchDepthMin = 1;
        public int branchDepthMax = 3;
        [Range(0f, 1f)] public float straightness = 0.5f;
        [Range(0f, 1f)] public float loopChance = 0.7f;

        [Header("조각")]
        public List<ZoneTileEntry> tiles = new List<ZoneTileEntry>();

        public string Label => string.IsNullOrEmpty(displayName) ? name : displayName;

        public ZoneTileEntry FindEntry(DungeonTile tile)
        {
            for (int i = 0; i < tiles.Count; i++)
                if (tiles[i] != null && tiles[i].tile == tile) return tiles[i];
            return null;
        }
    }
}
