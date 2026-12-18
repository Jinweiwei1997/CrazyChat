#if !(UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define DISABLESTEAMWORKS
#endif

using UnityEngine;
#if !DISABLESTEAMWORKS
using Steamworks;
#endif

namespace CrazyChat.Overlay
{
    public sealed class OverlayBootstrap : MonoBehaviour
    {
        static OverlayBootstrap _instance;
        static bool _steamSessionOpen;
        static bool _endingSession;

#if UNITY_2019_3_OR_NEWER
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _instance = null;
            _steamSessionOpen = false;
            _endingSession = false;
        }
#endif

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        static void WatchEditorPlayMode()
        {
            UnityEditor.EditorApplication.playModeStateChanged -= OnEditorPlayModeChanged;
            UnityEditor.EditorApplication.playModeStateChanged += OnEditorPlayModeChanged;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= BeforeEditorAssemblyReload;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += BeforeEditorAssemblyReload;
        }

        static void BeforeEditorAssemblyReload()
        {
            if (!UnityEditor.EditorApplication.isPlaying) return;
            EndSteamSession();
            OverlaySessionGuard.ReleaseLocalMutex();
        }

        static void OnEditorPlayModeChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode)
            {
                EndSteamSession();
                OverlaySessionGuard.ReleaseLocalMutex();
            }
        }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoStart()
        {
            if (_endingSession || _instance != null)
            {
                return;
            }

            Debug.Log("[BOOT] AutoStart begin");
            var mutexOk = OverlaySessionGuard.TryAcquireLocalMutex();
            if (!mutexOk)
            {
                Debug.Log("[BOOT] AutoStart mutex busy — quit");
                OverlaySessionGuard.BeginQuit("CrazyChat 已在本机运行");
                return;
            }

            var go = new GameObject("CrazyChatOverlay");
            go.AddComponent<OverlayBootstrap>();
            Debug.Log("[BOOT] AutoStart OverlayBootstrap attached");
        }

        void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            DontDestroyOnLoad(gameObject);

            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;

            Debug.Log("[BOOT] OverlayBootstrap.Awake begin");
            ConfigureSceneCamera();
            Debug.Log("[BOOT] EnsureSteamManager begin");
            EnsureSteamManager();
            _steamSessionOpen = SteamManager.Initialized;
            OverlayCloudFiles.BeginSession();
            Debug.Log("[BOOT] EnsureSteamManager done steam=" + _steamSessionOpen);

            Debug.Log("[BOOT] SessionGuard begin");
            var session = gameObject.AddComponent<OverlaySessionGuard>();
            session.StartLeaseIfPossible();
            Debug.Log("[BOOT] SessionGuard done");

            Debug.Log("[BOOT] Friends+View+Window begin");
            var friends = gameObject.AddComponent<PlayingFriendsService>();
            friends.BindConfig(OverlayConfig.LoadOrDefault());
            var view = gameObject.AddComponent<FriendOverlayView>();
            var window = gameObject.AddComponent<TransparentOverlayWindow>();
            Debug.Log("[BOOT] FriendOverlayView.Build begin");
            var raycaster = view.Build(friends);
            Debug.Log("[BOOT] FriendOverlayView.Build done");
            window.BindRaycaster(raycaster);
            Debug.Log("[BOOT] friends.Refresh begin");
            friends.Refresh();
            Debug.Log("[BOOT] friends.Refresh done");
#if UNITY_STANDALONE_WIN
            if (!Application.isEditor)
            {
                Debug.Log("[BOOT] TrayIcon begin");
                var tray = gameObject.AddComponent<OverlayTrayIcon>();
                tray.BindStealth(
                    () => view.Stealth != null && view.Stealth.IsHidden,
                    () => view.Stealth?.RevealNow());
                Debug.Log("[BOOT] TrayIcon done");
            }
#endif
            Debug.Log("[BOOT] OverlayBootstrap.Awake complete");
        }

        static void EnsureSteamManager()
        {
            if (FindObjectOfType<SteamManager>() != null)
            {
                return;
            }

            var steam = new GameObject("SteamManager");
            steam.AddComponent<SteamManager>();
        }

        static void ConfigureSceneCamera()
        {
            RenderSettings.skybox = null;

            var cameras = FindObjectsOfType<Camera>();
            for (var i = 0; i < cameras.Length; i++)
            {
                var cam = cameras[i];
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                cam.allowHDR = false;
                cam.allowMSAA = false;
            }

            var light = FindObjectOfType<Light>();
            if (light != null)
            {
                light.enabled = false;
            }
        }

        void OnApplicationQuit()
        {
            EndSteamSession();
            OverlaySessionGuard.ReleaseLocalMutex();
        }

        static void EndSteamSession()
        {
            if (_endingSession) return;
            _endingSession = true;

            // Release Overlay callbacks and call results while SteamManager still owns Steam.
            // Keep SteamAPI.Shutdown exclusively in SteamManager.OnDestroy.
            if (_instance != null && _instance.gameObject.activeSelf)
                _instance.gameObject.SetActive(false);
            OverlayCloudFiles.EndSession();
            if (!_steamSessionOpen)
            {
                return;
            }

            _steamSessionOpen = false;
#if !DISABLESTEAMWORKS
            if (FindObjectOfType<SteamManager>() != null)
            {
                try
                {
                    SteamFriends.ClearRichPresence();
                    PlayingFriendsService.LogPresence("shutdown ClearRichPresence completed");
                }
                catch (System.Exception e)
                {
                    PlayingFriendsService.LogPresence($"shutdown ClearRichPresence failed={e.GetType().Name}", true);
                }
            }
#endif
        }
    }
}
