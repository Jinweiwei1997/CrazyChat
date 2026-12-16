#if UNITY_EDITOR
using System;
using System.IO;
using CrazyChat.Overlay.Interact;
using UnityEngine;

namespace CrazyChat.Overlay
{
    public static partial class OverlayCloudFiles
    {
        // Run in Edit Mode only. Never redirect a live session or touch its real storage.
        [UnityEditor.MenuItem("CrazyChat/Validate Local Saves and Tap Privacy")]
        public static void CheckLocalSaves()
        {
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode || _active)
                throw new InvalidOperationException("请退出运行模式后再检查存档。");

            var parent = Path.Combine(Path.GetTempPath(), "CrazyChatChecks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(parent);
            try
            {
                SetRoot(parent, false, 101, false);
                var first = LocalPath("overlay_chat.json");
                SetRoot(parent, false, 202, false);
                Check(first != LocalPath("overlay_chat.json"), "account paths");
                var second = Root;
                SetRoot(parent, false, 0, false);
                var offline = Root;
                SetRoot(parent, true, 101, false);
                Check(Root != offline && Root != second && AccountId == 0, "editor isolation");

                var prefs = LocalPath("overlay_prefs.json");
                Directory.CreateDirectory(Root);
                File.WriteAllText(prefs, "{broken");
                var settings = new OverlayUserSettings();
                settings.Load();
                Check(File.ReadAllText(prefs) == "{broken", "startup must not save defaults");
                settings.SetShowInputIcons(true);
                settings.Save();
                Check(Directory.GetFiles(Root, "*.corrupt.*").Length == 1, "damaged original retained");
                settings.SetShowInputIcons(false);
                settings.Save();
                File.WriteAllText(prefs, "{}");
                var restored = new OverlayUserSettings();
                restored.Load();
                Check(restored.ShowInputIcons && File.Exists(prefs + ".bak"), "valid previous settings");

                var chat = new OverlayChatStore();
                chat.Load();
                chat.Add(4, "你好", false, 4);
                var reopened = new OverlayChatStore();
                reopened.Load();
                Check(reopened.GetUnread(4) == 1 && reopened.GetLatest(4).text == "你好", "chat roundtrip");

                var history = LocalPath("overlay_chat.json");
                using (File.Open(history, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    chat.Load();
                    chat.MarkRead(4);
                    chat.Add(4, "锁定期间", false, 4);
                    Check(chat.SavePending, "locked history must wait for recovery");
                    Check(!chat.ClearHistory(4), "cannot clear partially loaded history");
                }
                RetryPending();
                reopened.Load();
                Check(reopened.GetMessages(4).Count == 2 && reopened.GetUnread(4) == 1 &&
                    reopened.GetLatest(4).text == "锁定期间", "merge history after unlock");

                Check(OverlayChatImageFiles.Root == LocalPath("chat_images"), "isolated chat image path");
                chat.SetMaxPerFriend(1);
                var a = OverlayChatImageFiles.Save(4, "A", new byte[] { 1 });
                var b = OverlayChatImageFiles.Save(4, "B", new byte[] { 2 });
                chat.Add(4, "", false, 4, "A", null, null, a);
                using (File.Open(history, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                    chat.Add(4, "", false, 4, "B", null, null, b);
                chat.Add(4, "", false, 4, "A", null, null, a);
                Check(OverlayChatImageFiles.Load(a) != null && OverlayChatImageFiles.Load(b) == null,
                    "delete only images no longer referenced");

                chat.SetOpenFriend(7);
                var notifications = 0;
                chat.Changed += (id, change) =>
                {
                    if (id == 7) notifications++;
                };
                chat.Add(7, "当前聊天", false, 7);
                chat.Add(8, "其他聊天", false, 8);
                reopened.Load();
                Check(notifications == 1 && reopened.GetUnread(7) == 0 && reopened.GetUnread(8) == 1,
                    "active chat is saved as read in one notification");
                Check(chat.ClearHistory(7) && notifications == 2, "clear active chat in one notification");
                File.WriteAllText(history, "{broken");
                reopened.Load();
                Check(reopened.GetLatest(7) == null && reopened.GetLatest(8)?.text == "其他聊天" &&
                    reopened.GetUnread(8) == 1, "backup recovery must not restore a cleared chat");
                chat.Add(7, "清空后", false, 7);
                Check(chat.GetUnread(7) == 0, "clearing history keeps the chat open");
                Check(chat.ClearHistory(4) && OverlayChatImageFiles.Load(a) == null, "cleared chat releases images");
                reopened.Load();
                Check(reopened.GetLatest(4) == null && reopened.GetUnread(4) == 0 &&
                    reopened.GetLatest(7)?.text == "清空后" && reopened.GetUnread(8) == 1,
                    "clear only the selected friend after reload");
                chat.SetOpenFriend(0);
                chat.Add(7, "关窗后", false, 7);
                Check(chat.GetUnread(7) == 1, "closed chat counts new messages");

                var stats = new OverlayTapStats();
                stats.Load();
                stats.Add(42);
                stats.SaveIfDirty();
                stats = new OverlayTapStats();
                stats.Load();
                Check(stats.Count == 42, "stats roundtrip");

                const string layout = "overlay_layout.json";
                var legacy = Path.Combine(parent, layout);
                File.WriteAllText(legacy, "{\"version\":1,\"friends\":[{\"id\":\"9\",\"x\":0.5,\"y\":0.5}]}");
                SetRoot(parent, false, 101, false);
                var positions = new OverlayLayoutStore();
                positions.Load();
                Check(!positions.Has(9), "unowned layout ignored");
                SetRoot(parent, false, 101, true);
                positions.Load();
                Check(positions.Has(9) && File.Exists(legacy), "opt-in import retains old layout");
                File.WriteAllText(Path.Combine(parent, "overlay_stats.json"), "{\"taps\":\"42\"}");
                stats = new OverlayTapStats();
                stats.Load();
                Check(stats.Count == 42, "opt-in import while cloud unavailable");

                Check(OverlayTapSync.Payload == "tap|i" && OverlayTapSync.IsTap("tap|i|65") &&
                    !OverlayTapSync.IsTap("fish|e"), "tap event has no key code");
                Debug.Log("[Overlay] 本机存档与敲击隐私检查通过");
            }
            finally
            {
                SetRoot(Application.persistentDataPath, true, 0, false);
                _nextRetry = 0;
                Baselines.Clear();
                CloudRetries.Clear();
                LocalRetries.Clear();
                Directory.Delete(parent, true);
            }
        }

        static void Check(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Overlay check failed: " + name);
        }
    }
}
#endif
