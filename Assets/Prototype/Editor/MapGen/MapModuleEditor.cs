using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DungeonProto.MapGen.EditorTools
{
    /// <summary>
    /// 맵 조각(MapModule)의 인스펙터와 씬 화면 조작.
    /// 인스펙터에서 발자국의 칸을 켜고 끄고 변의 값을 고른다.
    /// 씬 화면에서는 바깥쪽 변마다 뜨는 점을 누르면 벽 → 개방 → 연결부(유형별) → 가로막이 순으로 바뀐다.
    /// </summary>
    [CustomEditor(typeof(MapModule))]
    public class MapModuleEditor : Editor
    {
        int boxX = 2, boxZ = 2, boxLevels = 1;
        bool sizeRead;
        List<ModuleIssue> lastIssues;
        readonly List<KeyValuePair<Vector3Int, EdgeDir>> faces = new List<KeyValuePair<Vector3Int, EdgeDir>>();
        static bool showEdges = true;

        MapModule Module => (MapModule)target;

        public override void OnInspectorGUI()
        {
            var module = Module;
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("grid"), new GUIContent("격자 규격"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("allowUpperPath"), new GUIContent("위에 길을 얹을 수 있음"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("isLandmark"), new GUIContent("기준점"));
            serializedObject.ApplyModifiedProperties();

            module.GetCellRange(out _, out var range);
            if (!sizeRead) { boxX = Mathf.Max(1, range.x); boxZ = Mathf.Max(1, range.z); boxLevels = Mathf.Max(1, range.y); sizeRead = true; }
            EditorGUILayout.LabelField("크기",
                $"칸 {module.CellSize:0.##} m · 층 {module.LevelHeight:0.##} m → {range.x * module.CellSize:0.##} × {range.z * module.CellSize:0.##} m, {range.y}층");

            DrawFootprint(module, range);
            DrawEdges(module);
            DrawTools(module);
        }

        void DrawFootprint(MapModule module, Vector3Int range)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("발자국", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUIUtility.labelWidth = 34f;
                boxX = Mathf.Clamp(EditorGUILayout.IntField("가로", boxX), 1, 12);
                boxZ = Mathf.Clamp(EditorGUILayout.IntField("세로", boxZ), 1, 12);
                boxLevels = Mathf.Clamp(EditorGUILayout.IntField("층", boxLevels), 1, 4);
                EditorGUIUtility.labelWidth = 0f;
                if (GUILayout.Button("상자로 채우기", GUILayout.Width(100f)))
                    Change(module, "발자국 채우기", () => module.FillBox(boxX, boxLevels, boxZ));
            }

            // 층마다 칸을 켜고 끈다. 위가 +Z(북), 오른쪽이 +X(동)이다.
            int sx = Mathf.Max(boxX, range.x), sz = Mathf.Max(boxZ, range.z), sy = Mathf.Max(boxLevels, range.y);
            for (int y = 0; y < sy; y++)
            {
                EditorGUILayout.LabelField($"{y}층 (위가 +Z, 오른쪽이 +X)", EditorStyles.miniLabel);
                for (int z = sz - 1; z >= 0; z--)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        GUILayout.Space(12f);
                        for (int x = 0; x < sx; x++)
                        {
                            var c = new Vector3Int(x, y, z);
                            bool has = module.HasCell(c);
                            bool now = GUILayout.Toggle(has, $"{x},{z}", "Button", GUILayout.Width(40f), GUILayout.Height(22f));
                            if (now != has)
                                Change(module, "발자국 고치기", () =>
                                {
                                    if (now) module.cells.Add(c); else module.cells.Remove(c);
                                    module.CleanEdges();
                                });
                        }
                    }
                }
            }
        }

        void DrawEdges(MapModule module)
        {
            EditorGUILayout.Space();
            module.GetOuterFaces(faces);
            showEdges = EditorGUILayout.Foldout(showEdges, $"바깥쪽 변 ({faces.Count}개)", true, EditorStyles.foldoutHeader);
            if (!showEdges) return;
            EditorGUILayout.HelpBox("벽: 조각의 벽이 막는다.  가로막이: 못 지나가지만 보인다 (선반, 난간).  연결부: 유형의 크기대로 구멍을 비운다.  개방: 변 전체가 트였다.\n씬 화면에서 변의 점을 눌러도 바뀐다.", MessageType.None);

            foreach (var f in faces)
            {
                var edge = module.FindEdge(f.Key, f.Value);
                var kind = edge != null ? edge.kind : EdgeKind.Wall;
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(MapModuleValidator.EdgeName(f.Key, f.Value), GUILayout.Width(130f));
                    var newKind = (EdgeKind)EditorGUILayout.Popup((int)kind, KindNames, GUILayout.Width(80f));
                    SocketType socket = edge != null ? edge.socket : null;
                    int group = edge != null ? edge.walkGroup : 0;
                    SocketType newSocket = socket;
                    int newGroup = group;
                    if (newKind == EdgeKind.Socket)
                        newSocket = (SocketType)EditorGUILayout.ObjectField(socket, typeof(SocketType), false);
                    else
                        GUILayout.FlexibleSpace();
                    if (newKind != EdgeKind.Wall)
                    {
                        EditorGUIUtility.labelWidth = 30f;
                        newGroup = EditorGUILayout.IntField(new GUIContent("묶음", "걷는 묶음. 조각 안에서 서로 걸어서 닿는 변끼리 같은 번호."), group, GUILayout.Width(60f));
                        EditorGUIUtility.labelWidth = 0f;
                    }
                    if (newKind != kind || newSocket != socket || newGroup != group)
                    {
                        if (newKind == EdgeKind.Socket && newSocket == null) newSocket = MapGenAssets.NarrowDoor;
                        var cell = f.Key; var dir = f.Value;
                        Change(module, "변의 값 고치기", () => module.SetEdge(cell, dir, newKind, newSocket, newGroup));
                    }
                }
            }
        }

        static readonly string[] KindNames = { "벽", "가로막이", "연결부", "개방" };

        void DrawTools(MapModule module)
        {
            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("변 정리"))
                    Change(module, "변 정리", () => module.CleanEdges());
                if (GUILayout.Button("조각 검사"))
                {
                    var prefab = FindPrefabAsset(module);
                    if (prefab == null) lastIssues = new List<ModuleIssue> { new ModuleIssue(IssueLevel.Warning, "프리팹으로 저장한 뒤에 검사할 수 있다.") };
                    else
                    {
                        // 프리팹을 열어 고치는 중이면 먼저 저장해야 고친 내용으로 검사한다
                        var stage = PrefabStageUtility.GetCurrentPrefabStage();
                        if (stage != null && stage.scene.isDirty)
                            lastIssues = new List<ModuleIssue> { new ModuleIssue(IssueLevel.Warning, "프리팹에 저장하지 않은 변경이 있다. 저장한 뒤 다시 검사한다.") };
                        else lastIssues = MapModuleValidator.Validate(prefab);
                    }
                }
            }
            if (lastIssues == null) return;
            foreach (var issue in lastIssues)
            {
                var type = issue.level == IssueLevel.Error ? MessageType.Error : issue.level == IssueLevel.Warning ? MessageType.Warning : MessageType.Info;
                EditorGUILayout.HelpBox(issue.message, type);
            }
        }

        static GameObject FindPrefabAsset(MapModule module)
        {
            var go = module.gameObject;
            if (PrefabUtility.IsPartOfPrefabAsset(go)) return go.transform.root.gameObject;
            var stage = PrefabStageUtility.GetPrefabStage(go);
            if (stage != null) return AssetDatabase.LoadAssetAtPath<GameObject>(stage.assetPath);
            var instanceRoot = PrefabUtility.GetNearestPrefabInstanceRoot(go);
            return instanceRoot != null ? PrefabUtility.GetCorrespondingObjectFromSource(instanceRoot) : null;
        }

        void Change(MapModule module, string undoName, System.Action action)
        {
            Undo.RecordObject(module, undoName);
            action();
            EditorUtility.SetDirty(module);
            if (PrefabUtility.IsPartOfPrefabInstance(module)) PrefabUtility.RecordPrefabInstancePropertyModifications(module);
            lastIssues = null;
            SceneView.RepaintAll();
        }

        // ───────────────────────────────── 씬 화면

        void OnSceneGUI()
        {
            var module = Module;
            if (module.cells == null || module.cells.Count == 0) return;
            var sockets = MapGenAssets.AllSocketTypes();
            module.GetOuterFaces(faces);

            for (int i = 0; i < faces.Count; i++)
            {
                var cell = faces[i].Key; var dir = faces[i].Value;
                var edge = module.FindEdge(cell, dir);
                var kind = edge != null ? edge.kind : EdgeKind.Wall;
                module.GetEdgeFrame(cell, dir, out var center, out _, out _);
                var world = module.transform.TransformPoint(center + Vector3.up * 1.2f);
                float size = HandleUtility.GetHandleSize(world) * 0.09f;

                Handles.color = kind == EdgeKind.Wall ? new Color(0.7f, 0.7f, 0.7f)
                    : kind == EdgeKind.Barrier ? new Color(1f, 0.6f, 0.1f)
                    : kind == EdgeKind.Open ? new Color(0.2f, 0.95f, 0.3f)
                    : edge.socket != null ? edge.socket.gizmoColor : Color.magenta;
                string label = kind == EdgeKind.Socket ? (edge.socket != null ? edge.socket.label : "연결부(유형 없음)") : KindNames[(int)kind];
                Handles.Label(world + Vector3.up * size * 2.2f, label);

                if (Handles.Button(world, Quaternion.identity, size, size * 1.4f, Handles.DotHandleCap))
                {
                    // 벽 → 개방 → 연결부(유형마다) → 가로막이 → 벽
                    EdgeKind nextKind; SocketType nextSocket = null;
                    if (kind == EdgeKind.Wall) nextKind = EdgeKind.Open;
                    else if (kind == EdgeKind.Open) { nextKind = sockets.Count > 0 ? EdgeKind.Socket : EdgeKind.Barrier; nextSocket = sockets.Count > 0 ? sockets[0] : null; }
                    else if (kind == EdgeKind.Socket)
                    {
                        int index = sockets.IndexOf(edge.socket);
                        if (index >= 0 && index + 1 < sockets.Count) { nextKind = EdgeKind.Socket; nextSocket = sockets[index + 1]; }
                        else nextKind = EdgeKind.Barrier;
                    }
                    else nextKind = EdgeKind.Wall;
                    int group = edge != null ? edge.walkGroup : 0;
                    Change(module, "변의 값 고치기", () => module.SetEdge(cell, dir, nextKind, nextSocket, group));
                    Repaint();
                }
            }
        }
    }
}
