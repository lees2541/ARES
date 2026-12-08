using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.TileGen
{
    /// <summary>조각 묶음의 한 줄. 조각과 뽑힐 확률.</summary>
    [Serializable]
    public class TileSetEntry
    {
        public DungeonTile tile;

        [Tooltip("주 경로에서 뽑힐 가중치. 0 이면 주 경로에는 나오지 않는다")]
        [Min(0f)] public float mainWeight = 1f;

        [Tooltip("가지 경로에서 뽑힐 가중치. 0 이면 가지에는 나오지 않는다")]
        [Min(0f)] public float branchWeight = 1f;

        [Tooltip("켜면 경로의 깊이에 따라 가중치에 아래 곡선의 값을 곱한다")]
        public bool useDepthCurve;

        [Tooltip("가로축은 경로의 시작(0)부터 끝(1), 세로축은 가중치에 곱하는 값")]
        public AnimationCurve depthScale = AnimationCurve.Constant(0f, 1f, 1f);
    }

    /// <summary>
    /// 조각 묶음. 무작위로 뽑을 조각들의 모음과 뽑힐 확률이다.
    /// 구간 규칙(PathArchetype)과 던전 흐름의 노드가 이 묶음에서 조각을 뽑는다.
    /// </summary>
    [CreateAssetMenu(menuName = "Dungeon Prototype/Tile Gen/Tile Set", fileName = "Set_New")]
    public class TileSet : ScriptableObject
    {
        public List<TileSetEntry> entries = new List<TileSetEntry>();
    }
}
