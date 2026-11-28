using System.Collections.Generic;
using UnityEngine;

namespace DungeonProto.Expedition
{
    /// <summary>기지에서 E 로 쓰는 것의 종류.</summary>
    public enum InteractKind
    {
        /// <summary>지도 업데이트 기기. 작성기의 기록을 기지에 백업한다.</summary>
        UploadStation,
        /// <summary>지도 출력기. 지금의 기지 지도로 작은 지도를 뽑는다.</summary>
        Printer,
        /// <summary>벽 지도. 핀 도구를 들고 누르면 핀이 꽂힌다.</summary>
        MapBoard,
    }

    /// <summary>
    /// 바라보고 쓸 수 있는 것에 붙이는 표시. 콜라이더가 있는 오브젝트(또는 그 부모)에 붙인다.
    /// 무슨 일이 일어나는지는 ExpeditionGame 이 종류를 보고 정한다.
    /// </summary>
    public class ExpeditionInteractable : MonoBehaviour
    {
        public InteractKind kind;

        /// <summary>씬에 켜져 있는 것 전부.</summary>
        public static readonly List<ExpeditionInteractable> All = new List<ExpeditionInteractable>();

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);
    }
}
