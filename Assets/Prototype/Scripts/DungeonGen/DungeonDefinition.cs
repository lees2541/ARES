using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.DungeonGen
{
    /// <summary>
    /// 던전 하나. 이 던전에 쓰는 구역을 묶는다.
    /// 주 경로의 수와 길이, 층의 범위, 규모 같은 생성 설정은 생성기를 만들 때 여기에 더한다.
    /// </summary>
    public class DungeonDefinition : ScriptableObject
    {
        [Tooltip("화면에 보이는 이름")]
        public string displayName = "던전";

        [Tooltip("폴더 이름에 쓰는 영문 이름 (예: Mall)")]
        public string codeName = "Dungeon";

        [Tooltip("이 던전의 구역. 툴이 구역을 만들고 지울 때 맞춘다.")]
        public List<ZoneDefinition> zones = new List<ZoneDefinition>();

        public string Label => string.IsNullOrEmpty(displayName) ? name : displayName;
    }
}
