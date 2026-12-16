#if !(UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define DISABLESTEAMWORKS
#endif

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;
#if !DISABLESTEAMWORKS
using Steamworks;
#endif

namespace CrazyChat.Overlay
{
    public static partial class OverlayCloudFiles
    {
        const int MaxFileBytes = 8 * 1024 * 1024;
        const string Missing = "-";
        const string Unknown = "?";
        const string LocalOnly = "oversize";
        enum CloudRead { Failed, Missing, Found }

        // A session stays bound to its original Steam account, including during retries.
        static readonly Dictionary<string, string> Baselines = new Dictionary<string, string>();
        static readonly Dictionary<string, Action> LocalRetries = new Dictionary<string, Action>();
        static readonly Dictionary<string, string> CloudRetries = new Dictionary<string, string>();
        static readonly HashSet<string> Oversized = new HashSet<string>();
        static float _nextRetry;
        static bool _active;

        internal static void BeginSession()
        {
            ulong account = 0;
#if !UNITY_EDITOR && !DISABLESTEAMWORKS
            try
            {
                if (SteamManager.Initialized)
                {
                    var id = SteamUser.GetSteamID();
                    if (id.IsValid() && id.BIndividualAccount()) account = id.m_SteamID;
                }
            }
            catch (Exception e) { Debug.LogWarning("[Overlay] 无法确定 Steam 账号，使用离线目录 " + e.Message); }
#endif
            // Old local paths have no owner. Import only on explicit, account-specific opt-in.
            var import = Array.IndexOf(Environment.GetCommandLineArgs(), "-importLegacyFor=" + account) >= 0;
            SetRoot(Application.persistentDataPath, Application.isEditor, account, import);
            OverlayChatImageFiles.Root = null;
            Baselines.Clear();
            LocalRetries.Clear();
            CloudRetries.Clear();
            Oversized.Clear();
            _nextRetry = 0f;
            _active = true;
        }

        internal static void EndSession()
        {
            _nextRetry = 0f;
            RetryPending();
            _active = false;
        }

        static string Fingerprint(byte[] data)
        {
            if (data == null) return Missing;
            using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(data));
        }

        internal static void LoadAvatar(string name, bool allowLegacy = true)
        {
            Load(name, bytes => OverlayAvatarCodec.IsValidPng(bytes) ? bytes : null, true, allowLegacy);
        }

        static T Load<T>(string name, Func<byte[], T> parse, bool cloud, bool allowLegacy = true) where T : class
        {
            var path = LocalPath(name);
            var local = ReadLocal(path, parse, out var bytes);
            if (Unreadable.Contains(path)) return null;
            var sync = cloud && AccountId != 0;
            byte[] remote = null;
            var status = sync && !(local != null && bytes.Length > MaxFileBytes)
                ? ReadCloud(name, out remote) : CloudRead.Missing;
            var fromCloud = status == CloudRead.Found ? Parse(name, remote, parse) : null;
            if (status == CloudRead.Found && fromCloud == null) status = CloudRead.Failed;

            try
            {
                var pending = sync ? ReadBytes(path + ".pending") : null;
                if (fromCloud == null && local == null && pending == null && !File.Exists(path) &&
                    ImportLegacy && allowLegacy)
                {
                    var legacy = ReadBytes(Path.Combine(LegacyRoot, name));
                    if (legacy != null && (local = Parse(name, legacy, parse)) != null)
                    {
                        WriteAtomic(path, legacy);
                        bytes = legacy;
                    }
                }
                if (!sync) return local;

                var pair = pending != null ? Decode(pending).Split('|') : null;
                if (local != null && bytes.Length > MaxFileBytes)
                {
                    // Keep the local history. A smaller save must recheck the original cloud revision.
                    Baselines[name] = pair?.Length == 2 && pair[1] == LocalOnly ? pair[0] : Unknown;
                    Oversized.Add(name);
                    return local;
                }
                var hasTarget = local != null || (name.EndsWith(".png", StringComparison.Ordinal) &&
                    !File.Exists(path) && !Damaged.Contains(path));
                var target = hasTarget ? Fingerprint(bytes) : null;
                var retry = pair != null && pair.Length == 2 && pair[1] == target;
                if (status == CloudRead.Failed)
                {
                    // If the remote later matches our validated starting copy exactly,
                    // offline changes can be uploaded safely. Otherwise keep both copies.
                    Baselines[name] = retry ? pair[0] : pending == null && local != null ? target : Unknown;
                    if (retry || local != null) CloudRetries[name] = target;
                    Debug.LogWarning("[Overlay] 云存档不可用，暂不覆盖 " + name);
                    return local;
                }

                var current = Fingerprint(remote);
                Baselines[name] = current;
                if (retry && (pair[0] == current || status == CloudRead.Missing))
                {
                    CloudRetries[name] = target;
                    FlushPending(name, bytes, current);
                    return local;
                }

                if (fromCloud != null)
                {
                    if (local == null || target != current)
                    {
                        // A missing marker does not prove sync succeeded. Keep one pre-download
                        // copy outside the normal .bak rotation, plus any known sync conflicts.
                        var conflict = local == null ? null : pending == null
                            ? path + ".before-cloud" : path + ".conflict." + Guid.NewGuid().ToString("N");
                        WriteAtomic(path, remote, preserveAs: conflict);
                    }
                    if (pending != null) ClearPending(name);
                    return fromCloud;
                }

                if (local != null) Push(name, bytes);
            }
            catch (Exception e)
            {
                // The remote copy was not installed. Do not later overwrite it with a
                // change made against the old local file.
                if (sync) Baselines[name] = Unknown;
                Debug.LogWarning("[Overlay] 保留原存档 " + name + " " + e.Message);
            }
            return local;
        }

        internal static bool WriteText(string name, string text, bool cloud = true, Action saved = null,
            bool refreshBackup = false)
        {
            return WriteLocal(name, System.Text.Encoding.UTF8.GetBytes(text), cloud, saved, refreshBackup);
        }

        internal static bool HasLocalRetry(string name) => LocalRetries.ContainsKey(name);

        internal static bool RetryReadIfLocked(string name, Action retry)
        {
            if (!Unreadable.Contains(LocalPath(name))) return false;
            LocalRetries[name] = () =>
            {
                LocalRetries.Remove(name);
                retry();
            };
            return true;
        }

        static bool WriteLocal(string name, byte[] data, bool cloud, Action saved, bool refreshBackup)
        {
            var path = LocalPath(name);
            try
            {
                // 主动清空记录时先更新恢复副本，替换主文件时避免把旧记录写回备份。
                if (refreshBackup) WriteAtomic(path + ".bak", data, backup: false);
                WriteAtomic(path, data, backup: !refreshBackup);
            }
            catch (Exception e)
            {
                if (!Unreadable.Contains(path))
                    LocalRetries[name] = () => WriteLocal(name, data, cloud, saved, refreshBackup);
                Debug.LogWarning("[Overlay] 本地存档写入失败 " + name + " " + e.Message);
                return false;
            }
            var retry = LocalRetries.Remove(name);
            if (cloud) Push(name, data, retry);
            saved?.Invoke();
            return true;
        }

        internal static void RetryPending()
        {
            if ((LocalRetries.Count == 0 && CloudRetries.Count == 0) || Time.unscaledTime < _nextRetry) return;
            _nextRetry = Time.unscaledTime + 15f;
            foreach (var name in new List<string>(LocalRetries.Keys))
            {
                LocalRetries[name]();
            }
            foreach (var name in new List<string>(CloudRetries.Keys))
            {
                if (LocalRetries.ContainsKey(name)) continue;
                try
                {
                    var bytes = ReadBytes(LocalPath(name));
                    if (bytes != null && bytes.Length > MaxFileBytes)
                    {
                        CloudRetries.Remove(name);
                        Oversized.Add(name);
                        continue;
                    }
                    if (Fingerprint(bytes) != CloudRetries[name]) continue;
                    if (ReadCloud(name, out var remote) != CloudRead.Failed)
                        FlushPending(name, bytes, Fingerprint(remote));
                }
                catch (Exception e) { Debug.LogWarning("[Overlay] 重试存档失败 " + name + " " + e.Message); }
            }
        }

        static void FlushPending(string name, byte[] data, string current)
        {
            var target = CloudRetries[name];
            if (current != target)
            {
                if (current != Missing && current != Baselines[name]) return;
                if (!TryUpload(name, data)) return;
            }
            Baselines[name] = target;
            ClearPending(name);
        }

        internal static void Push(string name, byte[] data, bool retry = false)
        {
            if (!_active || AccountId == 0 || !Baselines.TryGetValue(name, out var basis)) return;
            string target;
            if (data != null && data.Length > MaxFileBytes)
            {
                CloudRetries.Remove(name);
                if (!Oversized.Add(name)) return;
                target = LocalOnly;
                Debug.LogWarning("[Overlay] 存档超过云端大小限制，仅保存在本地 " + name);
            }
            else
            {
                target = Fingerprint(data);
                retry |= Oversized.Remove(name) || CloudRetries.ContainsKey(name);
                if (!retry && basis != Unknown && TryUpload(name, data))
                {
                    Baselines[name] = target;
                    return;
                }
                CloudRetries[name] = target;
                if (!retry) Debug.LogWarning("[Overlay] 云写入暂缓，已保留本地存档 " + name);
            }

            try { WriteAtomic(LocalPath(name) + ".pending", Utf8.GetBytes(basis + "|" + target), false); }
            catch (Exception e) { Debug.LogWarning("[Overlay] 无法记录待同步存档 " + name + " " + e.Message); }
        }

        static void ClearPending(string name)
        {
            File.Delete(LocalPath(name) + ".pending");
            CloudRetries.Remove(name);
        }

        internal static bool IsCurrentAccount
        {
            get
            {
#if !UNITY_EDITOR && !DISABLESTEAMWORKS
                return _active && AccountId != 0 && SteamManager.Initialized &&
                    SteamUser.GetSteamID().m_SteamID == AccountId;
#else
                return false;
#endif
            }
        }

#if !UNITY_EDITOR && !DISABLESTEAMWORKS
        static bool Ready => IsCurrentAccount && SteamUser.BLoggedOn() &&
            SteamRemoteStorage.IsCloudEnabledForAccount() && SteamRemoteStorage.IsCloudEnabledForApp();
#endif

        static bool TryUpload(string name, byte[] data)
        {
#if !UNITY_EDITOR && !DISABLESTEAMWORKS
            try
            {
                if (!Ready) return false;
                if (data == null) return !SteamRemoteStorage.FileExists(name) || SteamRemoteStorage.FileDelete(name);
                return data.Length > 0 && data.Length <= MaxFileBytes &&
                    SteamRemoteStorage.FileWrite(name, data, data.Length);
            }
            catch (Exception e) { Debug.LogWarning("[Overlay] 云存档写入失败 " + name + " " + e.Message); }
#endif
            return false;
        }

        static CloudRead ReadCloud(string name, out byte[] data)
        {
            data = null;
#if !UNITY_EDITOR && !DISABLESTEAMWORKS
            try
            {
                if (!Ready) return CloudRead.Failed;
                if (!SteamRemoteStorage.FileExists(name)) return Ready ? CloudRead.Missing : CloudRead.Failed;
                var size = SteamRemoteStorage.GetFileSize(name);
                if (size <= 0 || size > MaxFileBytes) return CloudRead.Failed;
                var buffer = new byte[size];
                if (SteamRemoteStorage.FileRead(name, buffer, size) != size || !Ready) return CloudRead.Failed;
                data = buffer;
                return CloudRead.Found;
            }
            catch (Exception e) { Debug.LogWarning("[Overlay] 云存档读取失败 " + name + " " + e.Message); }
#endif
            return CloudRead.Failed;
        }
    }
}
