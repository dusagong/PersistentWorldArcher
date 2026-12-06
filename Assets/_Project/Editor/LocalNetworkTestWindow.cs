using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    public sealed class LocalNetworkTestWindow : EditorWindow
    {
        [MenuItem("Tools/Persistent World/Multiplayer/Local Network Test...")]
        public static void Open()
        {
            var window = GetWindow<LocalNetworkTestWindow>("Local Network Test");
            window.minSize = new Vector2(360, 380);
        }

        private void OnFocus() => LocalNetworkTest.RefreshBuildInfo();
        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            EditorGUILayout.LabelField("로컬 네트워크 테스트 · 이 PC 전용", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Windows 빌드를 로컬 서버로 띄우고, 추가 클라이언트 창과 에디터 Play를 데모 캐릭터로 접속시킵니다. 저장 데이터는 Library/LocalNetwork에만 남습니다.", MessageType.Info);

            EditorGUILayout.LabelField("빌드", LocalNetworkTest.ExecutablePath, EditorStyles.miniLabel);
            if (!File.Exists(LocalNetworkTest.ExecutablePath))
                EditorGUILayout.HelpBox("Windows 빌드가 없습니다. 먼저 빌드하세요.", MessageType.Warning);
            else
            {
                EditorGUILayout.LabelField("빌드 시각", LocalNetworkTest.BuildTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
                if (LocalNetworkTest.BuildIsStale)
                    EditorGUILayout.HelpBox("빌드 이후 스크립트나 협동 씬이 바뀌었습니다. 서버 로직(보스 HP 등)과 프로토콜을 맞추려면 다시 빌드하세요.", MessageType.Warning);
            }
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || LocalNetworkTest.ServerRunning))
                if (GUILayout.Button("Windows 빌드 (협동 월드 준비 포함)"))
                {
                    NetworkGameBuild.BuildWindows();
                    LocalNetworkTest.RefreshBuildInfo();
                    GUIUtility.ExitGUI();
                }

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(LocalNetworkTest.ServerRunning))
            {
                LocalNetworkTest.Port = EditorGUILayout.IntField("게임 포트", LocalNetworkTest.Port);
                LocalNetworkTest.ExtraClients = EditorGUILayout.IntSlider("추가 클라이언트 창", LocalNetworkTest.ExtraClients, 0, 3);
                LocalNetworkTest.EditorJoins = EditorGUILayout.Toggle("에디터 Play로 접속", LocalNetworkTest.EditorJoins);
            }
            using (new EditorGUI.DisabledScope(!LocalNetworkTest.EditorJoins))
                LocalNetworkTest.EditorClass = (CharacterClass)EditorGUILayout.Popup("에디터 직업", (int)LocalNetworkTest.EditorClass,
                    Enum.GetValues(typeof(CharacterClass)).Cast<CharacterClass>().Select(SkillCatalog.ClassName).ToArray());

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || !File.Exists(LocalNetworkTest.ExecutablePath)))
                if (GUILayout.Button(LocalNetworkTest.ServerRunning ? "전부 재시작" : "테스트 시작", GUILayout.Height(30)))
                {
                    LocalNetworkTest.Start();
                    GUIUtility.ExitGUI();
                }
            using (new EditorGUI.DisabledScope(!LocalNetworkTest.ServerReady || EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button("에디터만 다시 접속")) { LocalNetworkTest.JoinFromEditor(); GUIUtility.ExitGUI(); }
            using (new EditorGUI.DisabledScope(!LocalNetworkTest.ServerReady))
                if (GUILayout.Button("클라이언트 창 1개 추가")) LocalNetworkTest.LaunchClient();
            using (new EditorGUI.DisabledScope(!LocalNetworkTest.AnyRunning))
                if (GUILayout.Button("서버·클라이언트 모두 종료")) LocalNetworkTest.StopAll();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("상태", LocalNetworkTest.Status, EditorStyles.wordWrappedLabel);
            if (LocalNetworkTest.ServerRunning)
                EditorGUILayout.LabelField("주소", LocalNetworkTest.Endpoint);
            EditorGUILayout.LabelField("실행 중인 클라이언트 창", LocalNetworkTest.RunningClients.ToString());
            if (!string.IsNullOrEmpty(LocalNetworkTest.Error)) EditorGUILayout.HelpBox(LocalNetworkTest.Error, MessageType.Error);
            if (Directory.Exists(LocalNetworkTest.Root) && GUILayout.Button("로그 폴더 열기")) EditorUtility.RevealInFinder(LocalNetworkTest.ServerLog);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("파티: 캐릭터 우클릭 → 초대. 보스 입장은 파티장이 입구에서 F.", EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Play를 꺼도 서버와 창은 남습니다. 에디터를 닫으면 함께 종료됩니다.", EditorStyles.wordWrappedLabel);
        }
    }

    // Launches the Windows cooperative build as a loopback server plus throwaway demo clients.
    [InitializeOnLoad]
    public static class LocalNetworkTest
    {
        private const string Key = "PersistentWorld.LocalNetworkTest.";
        private const string ProcessName = "PwaCoop";
        private const double ServerTimeout = 90;
        private static readonly string[] Inherited = { "PWA_DATA_DIR", "PWA_GAME_PORT", "PWA_HEALTH_PORT", "PWA_JOIN_CODE", "PWA_MAX_PLAYERS", "RAILWAY_ENVIRONMENT_ID" };
        private static DateTime buildTime, sourceTime;
        private static double nextCheck;

        public static string Root => Path.GetFullPath("Library/LocalNetwork");
        public static string ServerLog => Path.Combine(Root, "server.log");
        public static string ExecutablePath => Path.GetFullPath(Environment.GetEnvironmentVariable("PWA_WINDOWS_BUILD_PATH") ?? "Builds/CooperativeWindows/PwaCoop.exe");
        public static DateTime BuildTime => buildTime;
        public static bool BuildIsStale => buildTime != default && sourceTime > buildTime;

        public static int Port { get => EditorPrefs.GetInt(Key + "Port", 7777); set => EditorPrefs.SetInt(Key + "Port", Mathf.Clamp(value, 1024, 65535)); }
        public static int ExtraClients { get => EditorPrefs.GetInt(Key + "Clients", 1); set => EditorPrefs.SetInt(Key + "Clients", value); }
        public static bool EditorJoins { get => EditorPrefs.GetBool(Key + "EditorJoins", true); set => EditorPrefs.SetBool(Key + "EditorJoins", value); }
        public static CharacterClass EditorClass { get => (CharacterClass)EditorPrefs.GetInt(Key + "Class", 0); set => EditorPrefs.SetInt(Key + "Class", (int)value); }

        public static string Status => SessionState.GetString(Key + "Status", "대기 중");
        public static string Error => SessionState.GetString(Key + "Error", "");
        public static string Endpoint => "ws://127.0.0.1:" + SessionState.GetInt(Key + "RunPort", Port);
        private static string Code => SessionState.GetString(Key + "Code", "");
        private static int ServerId => SessionState.GetInt(Key + "Server", 0);
        public static bool ServerRunning => Alive(ServerId);
        public static bool ServerReady => ServerRunning && SessionState.GetBool(Key + "Ready", false);
        public static int RunningClients => ClientIds.Count(Alive);
        public static bool AnyRunning => ServerRunning || RunningClients > 0;
        private static List<int> ClientIds => SessionState.GetIntArray(Key + "Clients", new int[0]).ToList();

        static LocalNetworkTest()
        {
            EditorApplication.playModeStateChanged += PlayChanged;
            EditorApplication.update += Tick;
            EditorApplication.quitting += StopAll;
        }

        public static void RefreshBuildInfo()
        {
            buildTime = File.Exists(ExecutablePath) ? File.GetLastWriteTimeUtc(ExecutablePath) : default;
            sourceTime = Directory.EnumerateFiles("Assets/_Project/Scripts", "*.cs", SearchOption.AllDirectories)
                .Append(NetworkGameBuild.ScenePath).Where(File.Exists).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty().Max();
        }

        public static void Start()
        {
            try
            {
                SetError("");
                if (EditorJoins && !ScenesSaved()) throw new InvalidOperationException("열려 있는 씬을 먼저 저장하세요. 현재 작업은 그대로 두었습니다.");
                StopAll();
                int port = Port;
                if (!PortFree(port)) throw new InvalidOperationException($"포트 {port}를 다른 프로그램이 사용 중입니다. 다른 포트를 지정하세요.");
                string data = Path.Combine(Root, "Data");
                if (Directory.Exists(data)) Directory.Delete(data, true);
                Directory.CreateDirectory(data);
                string code = Guid.NewGuid().ToString("N");
                int health;
                do { health = FreePort(); } while (health == port);
                var info = StartInfo("-pwa-server -batchmode -nographics -logFile " + Quote(ServerLog));
                info.EnvironmentVariables["PWA_DATA_DIR"] = data;
                info.EnvironmentVariables["PWA_GAME_PORT"] = port.ToString();
                info.EnvironmentVariables["PWA_HEALTH_PORT"] = health.ToString();
                info.EnvironmentVariables["PWA_JOIN_CODE"] = code;
                if (File.Exists(ServerLog)) File.Delete(ServerLog);
                Process server = Process.Start(info) ?? throw new InvalidOperationException("서버 프로세스를 시작하지 못했습니다.");
                SessionState.SetInt(Key + "Server", server.Id);
                SessionState.SetInt(Key + "RunPort", port);
                SessionState.SetString(Key + "Code", code);
                SessionState.SetBool(Key + "Ready", false);
                SessionState.SetFloat(Key + "Deadline", (float)(EditorApplication.timeSinceStartup + ServerTimeout));
                SetStatus("서버 시작 중… (씬 로딩에 수십 초 걸릴 수 있습니다)");
            }
            catch (Exception error) { Fail(error); }
        }

        private static void Tick()
        {
            if (EditorApplication.timeSinceStartup < nextCheck) return;
            nextCheck = EditorApplication.timeSinceStartup + .5;
            int server = ServerId;
            if (server == 0 || SessionState.GetBool(Key + "Ready", false)) return;
            try
            {
                if (!Alive(server)) throw new InvalidOperationException("서버가 시작 중에 종료되었습니다. 로그: " + ServerLog);
                string log = ReadShared(ServerLog);
                if (log.Contains("PWA_SERVER_START_FAILED")) throw new InvalidOperationException("서버 시작 실패. 로그: " + ServerLog);
                if (!log.Contains("PWA_SERVER_READY"))
                {
                    if (EditorApplication.timeSinceStartup > SessionState.GetFloat(Key + "Deadline", 0)) throw new TimeoutException("서버 준비 시간이 초과되었습니다. 로그: " + ServerLog);
                    return;
                }
                SessionState.SetBool(Key + "Ready", true);
                SetStatus("서버 준비 완료 · " + Endpoint);
                for (int i = 0; i < ExtraClients; i++) LaunchClient();
                if (EditorJoins) JoinFromEditor();
            }
            catch (Exception error) { Fail(error); StopAll(); }
        }

        public static void LaunchClient()
        {
            try
            {
                var ids = ClientIds.Where(Alive).ToList();
                if (ids.Count >= 3) throw new InvalidOperationException("추가 클라이언트는 최대 3개입니다 (서버 정원 4명).");
                int number = SessionState.GetInt(Key + "ClientNumber", 1) + 1;
                SessionState.SetInt(Key + "ClientNumber", number);
                int characterClass = number % Enum.GetValues(typeof(CharacterClass)).Length;
                string log = Path.Combine(Root, $"client-{number}.log");
                var info = StartInfo($"-pwa-connect {Endpoint} -pwa-code {Code} -pwa-name 로컬{number} -pwa-account-mode demo -pwa-class {characterClass} " +
                    $"-screen-fullscreen 0 -screen-width 960 -screen-height 540 -logFile {Quote(log)}");
                Process client = Process.Start(info) ?? throw new InvalidOperationException("클라이언트를 시작하지 못했습니다.");
                ids.Add(client.Id);
                SessionState.SetIntArray(Key + "Clients", ids.ToArray());
            }
            catch (Exception error) { Fail(error); }
        }

        public static void JoinFromEditor()
        {
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                if (!ScenesSaved()) throw new InvalidOperationException("열려 있는 씬을 먼저 저장하세요.");
                if (!SessionState.GetBool(Key + "Joining", false))
                {
                    SessionState.SetString(Key + "Scenes", JsonUtility.ToJson(new SavedScenes { scenes = EditorSceneManager.GetSceneManagerSetup(), background = Application.runInBackground }));
                    SessionState.SetBool(Key + "Joining", true);
                }
                if (SceneManager.sceneCount != 1 || SceneManager.GetActiveScene().path != NetworkGameBuild.ScenePath)
                    EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath);
                Application.runInBackground = true; // Keep the editor client ticking while another window has focus.
                SessionState.SetBool(Key + "Connect", true);
                EditorApplication.EnterPlaymode();
            }
            catch (Exception error) { Fail(error); RestoreScenes(); }
        }

        [Serializable] private sealed class SavedScenes { public SceneSetup[] scenes; public bool background; }

        private static void PlayChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Key + "Connect", false))
            {
                SessionState.SetBool(Key + "Connect", false);
                int frames = 0;
                void Join()
                {
                    // NetworkSandbox.Start sets the default (Railway) login first; connect after it ran.
                    if (!EditorApplication.isPlaying) { EditorApplication.update -= Join; return; }
                    if (++frames < 3) return;
                    EditorApplication.update -= Join;
                    var sandbox = Object.FindFirstObjectByType<NetworkSandbox>();
                    if (sandbox == null) { SetError("NetworkSandbox를 찾지 못했습니다."); return; }
                    if (!sandbox.ConnectLocalDemo(Endpoint, Code, "에디터", (int)EditorClass)) SetError("에디터 접속 시작 실패: " + sandbox.Status);
                    else SetStatus("에디터 접속 중 · " + Endpoint);
                }
                EditorApplication.update += Join;
            }
            else if (state == PlayModeStateChange.EnteredEditMode) RestoreScenes();
        }

        private static void RestoreScenes()
        {
            if (!SessionState.GetBool(Key + "Joining", false)) return;
            SessionState.SetBool(Key + "Joining", false);
            SessionState.SetBool(Key + "Connect", false);
            var saved = JsonUtility.FromJson<SavedScenes>(SessionState.GetString(Key + "Scenes", "{}"));
            if (saved == null) return;
            Application.runInBackground = saved.background;
            if (saved.scenes != null && saved.scenes.Length > 0 && saved.scenes.All(s => !string.IsNullOrEmpty(s.path)))
                EditorSceneManager.RestoreSceneManagerSetup(saved.scenes);
        }

        public static void StopAll()
        {
            foreach (int id in ClientIds.Append(ServerId)) Kill(id);
            SessionState.SetIntArray(Key + "Clients", new int[0]);
            SessionState.SetInt(Key + "Server", 0);
            SessionState.SetInt(Key + "ClientNumber", 1);
            SessionState.SetBool(Key + "Ready", false);
            if (string.IsNullOrEmpty(Error)) SetStatus("대기 중");
        }

        private static ProcessStartInfo StartInfo(string arguments)
        {
            Directory.CreateDirectory(Root);
            var info = new ProcessStartInfo(ExecutablePath, arguments)
            { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(ExecutablePath) };
            foreach (string name in Inherited) info.EnvironmentVariables.Remove(name);
            return info;
        }

        private static bool Alive(int id)
        {
            if (id == 0) return false;
            try
            {
                using var process = Process.GetProcessById(id);
                if (process.HasExited) return false;
                // The name guards against a reused PID, but a process in its first moments cannot report it yet.
                try { return process.ProcessName == ProcessName; }
                catch (InvalidOperationException) { return true; }
                catch (System.ComponentModel.Win32Exception) { return true; }
            }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        private static void Kill(int id)
        {
            if (!Alive(id)) return;
            try { using var process = Process.GetProcessById(id); process.Kill(); process.WaitForExit(3000); }
            catch (Exception error) { Debug.LogWarning("LOCAL_NETWORK_TEST_KILL_FAILED " + id + " " + error.Message); }
        }

        private static bool ScenesSaved()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isDirty || string.IsNullOrEmpty(scene.path)) return false;
            }
            return true;
        }

        private static bool PortFree(int port)
        {
            try { var listener = new TcpListener(IPAddress.Any, port); listener.Start(); listener.Stop(); return true; }
            catch (SocketException) { return false; }
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            try { listener.Start(); return ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
        }

        private static string ReadShared(string path)
        {
            if (!File.Exists(path)) return "";
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        private static string Quote(string value) => "\"" + value + "\"";
        private static void SetStatus(string value) => SessionState.SetString(Key + "Status", value);
        private static void SetError(string value) => SessionState.SetString(Key + "Error", value);
        private static void Fail(Exception error)
        {
            SetError(error.Message);
            SetStatus("오류");
            Debug.LogError("LOCAL_NETWORK_TEST_FAILED: " + error);
        }
    }
}
