using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonProto.DungeonGen.EditorTools
{
    /// <summary>
    /// "씬에 가져오기"와 Play 에서 걷기를 처음부터 끝까지 돌려 보는 확인용 도구. 명령줄에서만 쓴다
    /// (열려 있는 씬을 바꾸므로 메뉴에는 두지 않았다):
    /// <c>-executeMethod DungeonProto.DungeonGen.EditorTools.DungeonGenPlayCheck.RunFromCommandLine</c> (창이 있는 에디터로).
    /// 예시 던전을 만들고(내 PC 전용), 시험 씬에 가져오고, Play 에 들어가 확인용 이동이 바닥에 서서 걸을 수 있는지 본 뒤,
    /// Play 를 끝내고 맵이 다시 만들어지는지 본다. 결과는 Logs/DungeonGen/playcheck.txt 와 그림 세 장.
    /// </summary>
    [InitializeOnLoad]
    public static class DungeonGenPlayCheck
    {
        const string PhaseKey = "DungeonGen.PlayCheck.Phase";
        const string ReportKey = "DungeonGen.PlayCheck.Report";
        const string FailKey = "DungeonGen.PlayCheck.Failures";
        const string OutFolder = "Logs/DungeonGen";
        internal const string ScenePath = DungeonGenProject.LocalRoot + "/PlayCheck.unity";
        const int Seed = 20261210;

        static double phaseStart, lastWalkTick;
        static Vector3 walkFrom;
        static bool walking;
        // 시험 씬을 새로 열면(NewSceneMode.Single) Unity 가 쓰지 않는 에셋을 내린다. 지역 변수만 가리키는 에셋도 내려가
        // 그 뒤로는 null 로 보이므로, 예시 던전을 정적 필드에 잡아 둔다.
        static DungeonDefinition sample;

        static DungeonGenPlayCheck()
        {
            if (string.IsNullOrEmpty(SessionState.GetString(PhaseKey, ""))) return;
            phaseStart = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
        }

        public static void RunFromCommandLine()
        {
            try
            {
                SessionState.SetString(ReportKey, "");
                SessionState.SetInt(FailKey, 0);
                sample = DungeonGenSample.Create();
                Check(sample != null, "예시 던전을 만든다 (" + DungeonGenProject.LocalRoot + ")");
                if (sample == null) { Finish(); return; }

                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                DungeonGenProject.EnsureFolder(DungeonGenProject.LocalRoot);
                EditorSceneManager.SaveScene(scene, ScenePath);
                var sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);

                bool imported = DungeonSceneImport.Import(sceneAsset, sample, Seed, true, out string error);
                Check(imported, "시험 씬에 가져온다" + (imported ? "" : " (" + error + ")"));
                if (!imported) { Finish(); return; }
                Layout.LayoutResult result = DungeonSceneImport.LastResult;
                Check(result != null && result.Ok, $"규칙을 지킨 배치다 (조각 {result.tiles.Count}개, 고리 {result.loopCount}곳, 이음 통로 {result.bridgeCount}곳)"
                    + (result.problems.Count > 0 ? " 문제: " + result.problems[0] : ""));
                GeneratedDungeon root = DungeonSceneImport.FindRoot(scene);
                Check(root != null && root.transform.childCount == result.tiles.Count, "씬에 조각이 전부 놓였다");
                Check(!scene.isDirty, "가져온 뒤에도 씬이 고친 것으로 표시되지 않는다");
                if (root != null)
                {
                    Capture(root, true, OutFolder + "/import_top.png");
                    Capture(root, false, OutFolder + "/import_angle.png");
                }

                SessionState.SetString(PhaseKey, "play");
                phaseStart = EditorApplication.timeSinceStartup;
                EditorApplication.update += Tick;
                EditorApplication.EnterPlaymode();
            }
            catch (System.Exception e)
            {
                Check(false, "예외: " + e);
                Finish();
            }
        }

        static void Tick()
        {
            string phase = SessionState.GetString(PhaseKey, "");
            double elapsed = EditorApplication.timeSinceStartup - phaseStart;
            try
            {
                if (phase == "play")
                {
                    if (!EditorApplication.isPlaying) { if (elapsed > 120.0) { Check(false, "Play 에 들어가지 못했다"); Finish(); } return; }
                    if (!walking && elapsed < 3.0) return; // Play 에 들어가 자리를 잡을 때까지 3초 기다린다 (걷는 동안에는 기다리지 않는다)
                    DungeonWalker walker = FindWalker();
                    if (!walking)
                    {
                        Scene scene = SceneManager.GetSceneByPath(ScenePath);
                        GeneratedDungeon root = DungeonSceneImport.FindRoot(scene);
                        Check(root != null && root.tileCount > 0, "Play 에 들어가면 같은 던전이 다시 만들어진다");
                        Check(walker != null, "시작 지점에 확인용 이동이 놓인다");
                        if (walker == null || root == null) { EndPlay(); return; }
                        var controller = walker.GetComponent<CharacterController>();
                        // 바닥을 직접 눌러 보고 닿는지 본다. isGrounded 는 마지막 Move 가 바닥에 닿았을 때만 참이다. Play 가 느리게 돌면
                        // 3초를 기다려도 확인용 이동이 아직 내려앉지 않았을 수 있다. 그 PC 를 누가 쓰는 중일 때 3초에 세 프레임만 돈 적이 있다
                        // (에디터 창이 앞에 있지 않아서로 보인다)
                        controller.Move(Vector3.down * 0.5f);
                        Check(Mathf.Abs(walker.transform.position.y - root.startPosition.y) < 0.6f && controller.isGrounded,
                            $"바닥 위에 서 있다 (높이 차 {walker.transform.position.y - root.startPosition.y:0.00} m)");
                        var camera = walker.GetComponentInChildren<Camera>();
                        if (camera != null) Render(camera, 1280, 720, OutFolder + "/play_view.png");
                        walkFrom = walker.transform.position;
                        walking = true;
                        phaseStart = lastWalkTick = EditorApplication.timeSinceStartup;
                        return;
                    }
                    if (walker == null) { Check(false, "걷는 중에 확인용 이동이 사라졌다"); EndPlay(); return; }
                    // 앞으로 2초 걷는다 (입력 대신 이동을 직접 부른다. 충돌과 바닥을 확인하려는 것이다)
                    // 프레임 시간이 아니라 실제로 흐른 시간만큼 옮긴다. Play 가 느리게 돌아도 2초에 걷는 거리가 같게
                    double now = EditorApplication.timeSinceStartup;
                    float step = Mathf.Clamp((float)(now - lastWalkTick), 0f, 0.5f);
                    lastWalkTick = now;
                    walker.GetComponent<CharacterController>().Move((walker.transform.forward * 4f + Vector3.down * 2f) * step);
                    if (elapsed < 2.0) return;
                    Vector3 moved = walker.transform.position - walkFrom;
                    Check(new Vector2(moved.x, moved.z).magnitude > 1f && Mathf.Abs(moved.y) < 0.6f,
                        $"앞으로 걸어진다 (2초에 {new Vector2(moved.x, moved.z).magnitude:0.0} m, 높이 변화 {moved.y:0.00} m)");
                    EndPlay();
                }
                else if (phase == "afterplay")
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                    if (elapsed < 2.0) return;
                    Scene scene = SceneManager.GetSceneByPath(ScenePath);
                    GeneratedDungeon root = DungeonSceneImport.FindRoot(scene);
                    Check(root != null, "Play 를 끝내면 편집 화면에 던전이 다시 만들어진다");
                    Check(!scene.isDirty, "Play 를 다녀와도 씬이 고친 것으로 표시되지 않는다");
                    Check(FindWalker() == null, "확인용 이동은 Play 가 끝나면 남지 않는다");
                    string text = File.Exists(ScenePath) ? File.ReadAllText(ScenePath) : "";
                    Check(text.Length > 0 && !text.Contains("SampleBase_"), "씬 파일에 만든 던전이 들어 있지 않다");
                    Finish();
                }
            }
            catch (System.Exception e)
            {
                Check(false, "예외: " + e);
                Finish();
            }
        }

        static void EndPlay()
        {
            walking = false;
            SessionState.SetString(PhaseKey, "afterplay");
            phaseStart = EditorApplication.timeSinceStartup;
            EditorApplication.ExitPlaymode();
        }

        static DungeonWalker FindWalker()
        {
            foreach (DungeonWalker walker in Resources.FindObjectsOfTypeAll<DungeonWalker>())
                if (walker != null && !EditorUtility.IsPersistent(walker)) return walker;
            return null;
        }

        static void Check(bool ok, string what)
        {
            SessionState.SetString(ReportKey, SessionState.GetString(ReportKey, "") + (ok ? "  OK    " : "  FAIL  ") + what + "\n");
            if (!ok) SessionState.SetInt(FailKey, SessionState.GetInt(FailKey, 0) + 1);
        }

        static void Finish()
        {
            EditorApplication.update -= Tick;
            SessionState.SetString(PhaseKey, "");
            int failures = SessionState.GetInt(FailKey, 0);
            string head = failures == 0 ? "씬에 가져오기와 걷기 확인: 전부 통과" : $"씬에 가져오기와 걷기 확인: 실패 {failures}건";
            string text = head + "\n" + SessionState.GetString(ReportKey, "");
            Directory.CreateDirectory(OutFolder);
            File.WriteAllText(OutFolder + "/playcheck.txt", text, Encoding.UTF8);
            if (failures == 0) Debug.Log(text); else Debug.LogError(text);
            EditorApplication.Exit(failures == 0 ? 0 : 1);
        }

        // ───────── 그림 ─────────

        /// <summary>만든 던전 전체를 위에서(또는 비스듬히) 찍는다.</summary>
        static void Capture(GeneratedDungeon root, bool top, string path)
        {
            var bounds = new Bounds(root.transform.position, Vector3.zero);
            bool any = false;
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>())
            {
                if (!any) { bounds = renderer.bounds; any = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            var go = new GameObject("PlayCheck Camera") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.08f, 0.09f, 0.11f, 1f);
                camera.orthographic = true;
                camera.nearClipPlane = 1f;
                camera.farClipPlane = 2000f;
                float extent = Mathf.Max(bounds.extents.x, bounds.extents.z) + 4f;
                if (top)
                {
                    go.transform.SetPositionAndRotation(bounds.center + Vector3.up * 500f, Quaternion.Euler(90f, 0f, 0f));
                    camera.orthographicSize = extent;
                }
                else
                {
                    Quaternion rotation = Quaternion.Euler(40f, 35f, 0f);
                    go.transform.SetPositionAndRotation(bounds.center - rotation * Vector3.forward * 800f, rotation);
                    camera.orthographicSize = extent * 0.85f;
                }
                Render(camera, 1600, 1600, path);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        static void Render(Camera camera, int width, int height, string path)
        {
            var target = new RenderTexture(width, height, 24);
            RenderTexture before = camera.targetTexture, active = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                var image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, image.EncodeToPNG());
                Object.DestroyImmediate(image);
            }
            finally
            {
                camera.targetTexture = before;
                RenderTexture.active = active;
                target.Release();
                Object.DestroyImmediate(target);
            }
        }
    }
}
