using System;
using System.Collections.Generic;
using DungeonProto.MapGen;
using UnityEngine;

namespace DungeonProto.Expedition
{
    /// <summary>포탈을 탄 결과.</summary>
    public enum PortalResult
    {
        /// <summary>차례가 틀렸다. 처음부터 다시 타야 한다.</summary>
        Wrong,
        /// <summary>차례가 틀렸지만, 탄 포탈이 첫째 차례의 포탈이라 여기서부터 다시 센다.</summary>
        Restart,
        /// <summary>차례가 맞았다.</summary>
        Correct,
        /// <summary>마지막 차례까지 맞췄다. 탈출한다.</summary>
        Escaped,
    }

    /// <summary>지도에 꽂은 핀 하나. 자리는 맵 기준 좌표(m)다.</summary>
    public struct MapPin
    {
        public Vector3 position;
        public MapPin(Vector3 position) { this.position = position; }
    }

    /// <summary>기록된 지도: 밝혀진 칸의 모음.</summary>
    public class MapKnowledge
    {
        public readonly HashSet<Vector3Int> cells = new HashSet<Vector3Int>();
        public int Count => cells.Count;
        public bool Contains(Vector3Int cell) => cells.Contains(cell);
        public bool Add(Vector3Int cell) => cells.Add(cell);
        public void Clear() => cells.Clear();

        /// <summary>다른 기록을 합친다. 새로 더해진 칸의 수를 돌려준다.</summary>
        public int UnionWith(MapKnowledge other)
        {
            int before = cells.Count;
            cells.UnionWith(other.cells);
            return cells.Count - before;
        }

        public void CopyFrom(MapKnowledge other)
        {
            cells.Clear();
            cells.UnionWith(other.cells);
        }
    }

    /// <summary>출력한 지도. 출력한 순간의 기지 지도와 핀을 복사해 둔 것이라, 그 뒤에 기지 지도가 바뀌어도 그대로다.</summary>
    public class PrintedMap
    {
        public readonly MapKnowledge map = new MapKnowledge();
        public readonly List<MapPin> pins = new List<MapPin>();
        /// <summary>몇 번째로 출력한 것인지 (1 부터).</summary>
        public int number;
    }

    /// <summary>
    /// 프로토타입의 게임 상태 전부. 포탈의 차례와 진행, 작성기의 기록, 기지에 백업된 지도, 핀, 출력한 지도.
    /// 상태는 여기 있는 메서드로만 바꾼다. 화면과 오브젝트(지도 그림, 웨이포인트, 손에 든 것)는 이벤트를 듣고 따라간다.
    /// 씬의 오브젝트를 모른다. 편집 모드에서도 그대로 돌려 볼 수 있다.
    /// </summary>
    public class ExpeditionState
    {
        public readonly MapLayout layout;
        public readonly PortalPlan plan;
        public readonly ExpeditionSettings settings;

        /// <summary>차례에서 지금까지 맞춘 수.</summary>
        public int Progress { get; private set; }
        /// <summary>탈출한 횟수.</summary>
        public int Escapes { get; private set; }
        /// <summary>지도 작성기의 전원.</summary>
        public bool RecorderOn { get; private set; }

        /// <summary>작성기에 담긴 기록. 기지에 업데이트하기 전에는 지도에 나오지 않는다.</summary>
        public readonly MapKnowledge recorder = new MapKnowledge();
        /// <summary>기지에 백업된 지도. 벽 지도가 이것을 보여 준다.</summary>
        public readonly MapKnowledge baseMap = new MapKnowledge();
        public readonly List<MapPin> pins = new List<MapPin>();
        /// <summary>갖고 있는 출력 지도. 없으면 null.</summary>
        public PrintedMap Printed { get; private set; }

        public event Action RecorderChanged;
        public event Action BaseMapChanged;
        public event Action PinsChanged;
        public event Action PrintedChanged;

        public ExpeditionState(MapLayout layout, PortalPlan plan, ExpeditionSettings settings)
        {
            this.layout = layout;
            this.plan = plan;
            this.settings = settings;
        }

        // ───────────────────────────────── 포탈

        /// <summary>포탈을 탔다. 차례를 따져 진행을 바꾸고 결과를 돌려준다.</summary>
        public PortalResult EnterPortal(int index)
        {
            var seq = plan.sequence;
            if (seq.Length == 0) return PortalResult.Wrong;
            if (index == seq[Progress])
            {
                Progress++;
                if (Progress < seq.Length) return PortalResult.Correct;
                Progress = 0;
                Escapes++;
                return PortalResult.Escaped;
            }
            if (index == seq[0]) { Progress = 1; return PortalResult.Restart; }
            Progress = 0;
            return PortalResult.Wrong;
        }

        /// <summary>다음에 타야 하는 포탈의 번호 (시험용 글쇠가 쓴다).</summary>
        public int NextPortal => plan.sequence.Length > 0 ? plan.sequence[Progress] : -1;

        // ───────────────────────────────── 지도 작성기

        public void SetRecorderPower(bool on)
        {
            if (RecorderOn == on) return;
            RecorderOn = on;
            RecorderChanged?.Invoke();
        }

        /// <summary>작성기에 칸 하나를 기록한다. 지형에 없는 칸은 받지 않는다. 새로 기록됐으면 true.</summary>
        public bool RecordCell(Vector3Int cell)
        {
            if (!layout.occupancy.ContainsKey(cell)) return false;
            return recorder.Add(cell);
        }

        /// <summary>RecordCell 을 여러 번 부른 뒤 한 번 알린다.</summary>
        public void NotifyRecorded() => RecorderChanged?.Invoke();

        /// <summary>
        /// 작성기의 기록을 기지에 업데이트(백업)한다. 새로 백업된 칸의 수를 돌려준다.
        /// 설정에 따라 작성기를 비운다.
        /// </summary>
        public int UploadRecorder()
        {
            int added = baseMap.UnionWith(recorder);
            if (settings.clearRecorderOnUpload && recorder.Count > 0)
            {
                recorder.Clear();
                RecorderChanged?.Invoke();
            }
            BaseMapChanged?.Invoke();
            return added;
        }

        // ───────────────────────────────── 핀

        /// <summary>핀을 꽂을 때의 결과.</summary>
        public enum PinResult { Added, Removed, NotRevealed, Full }

        /// <summary>
        /// 기지 지도의 한 자리(맵 기준 좌표)에 핀을 꽂는다. 밝혀진 칸에만 꽂힌다.
        /// 이미 있는 핀 가까이를 찍으면 그 핀을 뽑는다.
        /// </summary>
        public PinResult TogglePin(Vector3 mapPosition)
        {
            float cs = layout.settings.CellSize, lh = layout.settings.LevelHeight;
            for (int i = 0; i < pins.Count; i++)
            {
                var d = pins[i].position - mapPosition; d.y = 0f;
                if (d.magnitude > settings.pinRemoveDistance) continue;
                pins.RemoveAt(i);
                PinsChanged?.Invoke();
                return PinResult.Removed;
            }
            var cell = new Vector3Int(Mathf.FloorToInt(mapPosition.x / cs), Mathf.Max(0, Mathf.FloorToInt((mapPosition.y + 0.5f) / lh)), Mathf.FloorToInt(mapPosition.z / cs));
            if (!baseMap.Contains(cell)) return PinResult.NotRevealed;
            if (pins.Count >= settings.maxPins) return PinResult.Full;
            pins.Add(new MapPin(mapPosition));
            PinsChanged?.Invoke();
            return PinResult.Added;
        }

        // ───────────────────────────────── 출력

        /// <summary>지금의 기지 지도와 핀으로 작은 지도를 출력한다. 갖고 있던 출력 지도는 새것으로 바뀐다.</summary>
        public PrintedMap Print()
        {
            var printed = new PrintedMap { number = (Printed != null ? Printed.number : 0) + 1 };
            printed.map.CopyFrom(baseMap);
            printed.pins.AddRange(pins);
            Printed = printed;
            PrintedChanged?.Invoke();
            return printed;
        }
    }
}
