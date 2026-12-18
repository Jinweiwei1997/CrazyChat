#if !(UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define DISABLESTEAMWORKS
#endif

using System;
using System.Collections.Generic;
using UnityEngine;
#if !DISABLESTEAMWORKS
using Steamworks;
#endif

namespace CrazyChat.Overlay
{
    public sealed class PlayingFriend
    {
        public ulong SteamId;
        public string Name;
        public Texture2D Avatar;
        public bool IsLocal;
    }

    /// <summary>
    /// 根据 Steam 好友状态和 CrazyChat 发布的 Rich Presence 更新好友列表。
    /// </summary>
    public sealed class PlayingFriendsService : MonoBehaviour
    {
        public const ulong TestFriendId1 = 2;
        public const ulong TestFriendId2 = 3;
        public const ulong TestFriendId3 = 4;

        public event Action Changed;
        internal event Action SteamConnected;

        public IReadOnlyList<PlayingFriend> Friends => _visible;

        public OverlayConfig Config { get; private set; }

        bool _testMode;

        readonly List<PlayingFriend> _visible = new List<PlayingFriend>(8);
        readonly List<PlayingFriend> _collected = new List<PlayingFriend>(8);
        readonly Dictionary<ulong, (int ImageId, Texture2D Texture)> _avatars =
            new Dictionary<ulong, (int, Texture2D)>();

#if !DISABLESTEAMWORKS
        const string RunningStatus = "Running CrazyChat";
        Callback<PersonaStateChange_t> _personaCallback;
        Callback<AvatarImageLoaded_t> _avatarCallback;
        Callback<FriendRichPresenceUpdate_t> _presenceCallback;
        Callback<SteamServersConnected_t> _connectedCallback;
        Callback<SteamServersDisconnected_t> _disconnectedCallback;
        // 只供日志对比本次扫描和原名单，不参与在玩判定。
        readonly HashSet<ulong> _unseenForLog = new HashSet<ulong>();
#endif

        void OnEnable()
        {
#if !DISABLESTEAMWORKS
            if (OverlayCloudFiles.IsCurrentAccount)
            {
                _personaCallback = Callback<PersonaStateChange_t>.Create(OnPersonaStateChange);
                _avatarCallback = Callback<AvatarImageLoaded_t>.Create(OnAvatarLoaded);
                _presenceCallback = Callback<FriendRichPresenceUpdate_t>.Create(OnRichPresenceUpdate);
                _connectedCallback = Callback<SteamServersConnected_t>.Create(OnSteamConnected);
                _disconnectedCallback = Callback<SteamServersDisconnected_t>.Create(OnSteamDisconnected);
                PublishRunningStatus("startup");
            }
            else if (!Application.isEditor) LogPresence("startup skipped=accountUnavailable");
#endif
        }

        void OnDisable()
        {
#if !DISABLESTEAMWORKS
            _personaCallback?.Dispose();
            _avatarCallback?.Dispose();
            _presenceCallback?.Dispose();
            _connectedCallback?.Dispose();
            _disconnectedCallback?.Dispose();
            _personaCallback = null;
            _avatarCallback = null;
            _presenceCallback = null;
            _connectedCallback = null;
            _disconnectedCallback = null;
#endif
        }

        void OnDestroy()
        {
            foreach (var pair in _avatars)
            {
                if (pair.Value.Texture != null)
                {
                    Destroy(pair.Value.Texture);
                }
            }

            _avatars.Clear();
        }

        public void BindConfig(OverlayConfig config)
        {
            Config = config != null ? config : OverlayConfig.LoadOrDefault();
        }

        public void SetTestMode(bool enabled)
        {
            if (_testMode == enabled)
            {
                return;
            }

            _testMode = enabled;
            Refresh();
        }

        public static bool IsTestFriend(ulong steamId)
        {
            return steamId == TestFriendId1 || steamId == TestFriendId2 || steamId == TestFriendId3;
        }

        public void OpenProfile(ulong steamId)
        {
#if !DISABLESTEAMWORKS
            if (!OverlayCloudFiles.IsCurrentAccount)
            {
                return;
            }

            SteamFriends.ActivateGameOverlayToUser("steamid", new CSteamID(steamId));
#endif
        }

        // 通道 2 的在线接收者包含麻袋里的好友，排除自己和测试帐号。
        internal bool VisitPlayingFriends(Action<ulong> visit)
        {
            var any = false;
            foreach (var friend in _visible)
            {
                if (friend.IsLocal || friend.SteamId == 0 || IsTestFriend(friend.SteamId)) continue;
                visit(friend.SteamId);
                any = true;
            }
            return any;
        }

        public string GetName(ulong steamId)
        {
            for (var i = 0; i < _visible.Count; i++)
            {
                if (_visible[i].SteamId == steamId && !string.IsNullOrEmpty(_visible[i].Name))
                {
                    return _visible[i].Name;
                }
            }

#if !DISABLESTEAMWORKS
            if (OverlayCloudFiles.IsCurrentAccount)
            {
                var name = SteamFriends.GetFriendPersonaName(new CSteamID(steamId));
                if (!string.IsNullOrEmpty(name))
                {
                    return name;
                }
            }
#endif
            return "好友";
        }

        public void Refresh() => RefreshFriends(0);

        void RefreshFriends(ulong changedId, string source = null)
        {
            _collected.Clear();

#if !DISABLESTEAMWORKS
            if (OverlayCloudFiles.IsCurrentAccount)
            {
                CollectSteamFriends(changedId, source);
            }
            else
#endif
            {
#if !DISABLESTEAMWORKS
                if (_connectedCallback != null)
                    LogPresence($"{source ?? "Refresh"} skipped=accountUnavailable");
#endif
                CollectEditorPlaceholders();
            }

            if (_testMode)
            {
                CollectTestFriends();
            }

            if (!HasChanges()) return;
            _visible.Clear();
            _visible.AddRange(_collected);
            Changed?.Invoke();
        }

#if !DISABLESTEAMWORKS
        internal static void LogPresence(string message, bool warning = false)
        {
            var line = $"[Friends] {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}";
            if (warning) Debug.LogWarning(line);
            else Debug.Log(line);
        }

        static string FriendTag(ulong id) => $"...{id % 1000000:D6}";

        static void PublishRunningStatus(string source)
        {
            var ok = SteamFriends.SetRichPresence("status", RunningStatus);
            LogPresence($"{source} SetRichPresence status='{RunningStatus}' ok={ok}", !ok);
        }

        void CollectSteamFriends(ulong changedId, string source)
        {
            var localId = SteamUser.GetSteamID();
            AddFriend(localId, SteamFriends.GetPersonaName(), true, changedId);

            _unseenForLog.Clear();
            foreach (var friend in _visible)
                if (!friend.IsLocal && !IsTestFriend(friend.SteamId)) _unseenForLog.Add(friend.SteamId);

            var previousCount = _unseenForLog.Count;
            var targetSeen = false;
            var scanned = 0;
            var onlineCount = 0;
            var emptyStatusCount = 0;
            var maxCollect = Config != null ? Config.maxCollectFriends : 64;
            var count = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
            for (; scanned < count && _collected.Count < maxCollect; scanned++)
            {
                var id = SteamFriends.GetFriendByIndex(scanned, EFriendFlags.k_EFriendFlagImmediate);
                if (id == localId)
                {
                    continue;
                }

                var state = SteamFriends.GetFriendPersonaState(id);
                var online = state != EPersonaState.k_EPersonaStateOffline && state != EPersonaState.k_EPersonaStateInvisible;
                var status = online ? SteamFriends.GetFriendRichPresence(id, "status") : null;
                var playing = status == RunningStatus;
                if (online) onlineCount++;
                if (online && string.IsNullOrEmpty(status)) emptyStatusCount++;
                var key = id.m_SteamID;
                var wasPlaying = _unseenForLog.Remove(key);
                var target = key == changedId;
                targetSeen |= target;
                // 仅记录进出名单和本次状态事件的目标，避免每次头像更新都打印整张好友表。
                if (playing != wasPlaying || (target && source != null))
                {
                    var presence = !online ? "notRead" : playing ? "match" :
                        string.IsNullOrEmpty(status) ? "empty" : "mismatch";
                    var result = playing ? (wasPlaying ? "kept" : "added") : (wasPlaying ? "removed" : "filtered");
                    var trigger = target && source != null ? source : "Refresh";
                    LogPresence($"{trigger} friend={FriendTag(key)} state={state} status={presence} result={result}");
                }
                if (!playing) continue;

                SteamFriends.RequestUserInformation(id, false);
                AddFriend(id, SteamFriends.GetFriendPersonaName(id), false, changedId);
            }

            var reason = count < 0 ? "listUnavailable" : scanned < count ? "collectionLimit" : "notInList";
            foreach (var key in _unseenForLog)
                LogPresence($"Refresh friend={FriendTag(key)} result=removed reason={reason}");
            if (source != null && !targetSeen)
            {
                if (changedId == localId.m_SteamID) LogPresence($"{source} target=self");
                else LogPresence($"{source} friend={FriendTag(changedId)} result=notScanned reason={reason}");
            }

            var playingCount = _collected.Count - 1; // 不含自己，测试好友在扫描后才追加。
            if (changedId == 0 || previousCount != playingCount)
                LogPresence($"Refresh scanned={scanned}/{count} online={onlineCount} statusEmpty={emptyStatusCount}" +
                            $" playing={previousCount}->{playingCount} limited={scanned < count}");
        }

        void AddFriend(CSteamID id, string name, bool isLocal, ulong changedId)
        {
            var key = id.m_SteamID;
            name = string.IsNullOrEmpty(name) ? "好友" : name;
            // Steam 事件带有目标 ID。顺序和资料都没变的其他好友无需重复查询头像。
            if (changedId != 0 && key != changedId && _collected.Count < _visible.Count)
            {
                var current = _visible[_collected.Count];
                if (current.SteamId == key && current.Name == name && current.IsLocal == isLocal)
                {
                    _collected.Add(current);
                    return;
                }
            }

            _collected.Add(new PlayingFriend
            {
                SteamId = key,
                Name = name,
                Avatar = GetOrLoadAvatar(id),
                IsLocal = isLocal
            });
        }

        Texture2D GetOrLoadAvatar(CSteamID id)
        {
            var key = id.m_SteamID;
            _avatars.TryGetValue(key, out var cached);
            var imageId = SteamFriends.GetLargeFriendAvatar(id);
            // -1 表示新头像还在下载，等加载回调再替换；0 表示已清除头像。
            if (imageId < 0 || imageId == cached.ImageId) return cached.Texture;
            if (imageId == 0)
            {
                _avatars.Remove(key);
                Destroy(cached.Texture);
                return null;
            }

            if (!SteamUtils.GetImageSize(imageId, out var width, out var height) || width == 0 || height == 0)
            {
                return cached.Texture;
            }

            var buffer = new byte[width * height * 4];
            if (!SteamUtils.GetImageRGBA(imageId, buffer, buffer.Length))
            {
                return cached.Texture;
            }

            FlipVertical(buffer, (int)width, (int)height);
            var tex = new Texture2D((int)width, (int)height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "SteamAvatar_" + key
            };
            tex.LoadRawTextureData(buffer);
            tex.Apply(false, false);

            _avatars[key] = (imageId, tex);
            if (cached.Texture != null) Destroy(cached.Texture);
            return tex;
        }

        static void FlipVertical(byte[] rgba, int width, int height)
        {
            var stride = width * 4;
            var row = new byte[stride];
            for (var y = 0; y < height / 2; y++)
            {
                var top = y * stride;
                var bottom = (height - 1 - y) * stride;
                Buffer.BlockCopy(rgba, top, row, 0, stride);
                Buffer.BlockCopy(rgba, bottom, rgba, top, stride);
                Buffer.BlockCopy(row, 0, rgba, bottom, stride);
            }
        }

        void OnSteamConnected(SteamServersConnected_t ev)
        {
            if (!OverlayCloudFiles.IsCurrentAccount)
            {
                LogPresence("SteamServersConnected_t skipped=accountUnavailable");
                return;
            }
            PublishRunningStatus("SteamServersConnected_t");
            Refresh();
            // 重连后名单可能完全没变，桌上的好友仍需重新协商 A/B 版本。
            SteamConnected?.Invoke();
        }

        static void OnSteamDisconnected(SteamServersDisconnected_t ev)
        {
            LogPresence($"SteamServersDisconnected_t reason={ev.m_eResult}");
        }

        void OnPersonaStateChange(PersonaStateChange_t ev)
        {
            const EPersonaChange presenceFlags = EPersonaChange.k_EPersonaChangeGamePlayed |
                                                EPersonaChange.k_EPersonaChangeComeOnline |
                                                EPersonaChange.k_EPersonaChangeGoneOffline;
            if ((ev.m_nChangeFlags & (presenceFlags | EPersonaChange.k_EPersonaChangeName |
                                      EPersonaChange.k_EPersonaChangeAvatar)) != 0)
            {
                var source = (ev.m_nChangeFlags & presenceFlags) != 0
                    ? $"PersonaStateChange_t flags={ev.m_nChangeFlags}" : null;
                RefreshFriends(ev.m_ulSteamID, source);
            }
        }

        void OnAvatarLoaded(AvatarImageLoaded_t ev)
        {
            RefreshFriends(ev.m_steamID.m_SteamID);
        }

        void OnRichPresenceUpdate(FriendRichPresenceUpdate_t ev)
        {
            if (ev.m_nAppID == SteamUtils.GetAppID())
                RefreshFriends(ev.m_steamIDFriend.m_SteamID, "FriendRichPresenceUpdate_t");
            else
                LogPresence($"FriendRichPresenceUpdate_t friend={FriendTag(ev.m_steamIDFriend.m_SteamID)} ignored=otherApp");
        }
#endif

        void CollectEditorPlaceholders()
        {
            if (!Application.isEditor && !_testMode)
            {
                return;
            }

            _collected.Add(new PlayingFriend
            {
                SteamId = 1,
                Name = "你",
                Avatar = Placeholder(1, new Color(0.35f, 0.62f, 0.95f)),
                IsLocal = true
            });
        }

        void CollectTestFriends()
        {
            _collected.Add(new PlayingFriend
            {
                SteamId = TestFriendId1,
                Name = "测试好友 1",
                Avatar = Placeholder(TestFriendId1, new Color(0.95f, 0.55f, 0.35f)),
                IsLocal = false
            });
            _collected.Add(new PlayingFriend
            {
                SteamId = TestFriendId2,
                Name = "测试好友 2",
                Avatar = Placeholder(TestFriendId2, new Color(0.45f, 0.78f, 0.55f)),
                IsLocal = false
            });
            _collected.Add(new PlayingFriend
            {
                SteamId = TestFriendId3,
                Name = "测试好友 3",
                Avatar = Placeholder(TestFriendId3, new Color(0.72f, 0.48f, 0.88f)),
                IsLocal = false
            });
        }

        Texture2D Placeholder(ulong id, Color color)
        {
            if (_avatars.TryGetValue(id, out var cached) && cached.Texture != null)
            {
                return cached.Texture;
            }

            var tex = OverlaySprites.CreateSolidAvatar(color, id.ToString());
            _avatars[id] = (0, tex);
            return tex;
        }

        bool HasChanges()
        {
            if (_visible.Count != _collected.Count) return true;
            for (var i = 0; i < _visible.Count; i++)
            {
                var current = _visible[i];
                var next = _collected[i];
                if (current.SteamId != next.SteamId || current.Name != next.Name ||
                    current.IsLocal != next.IsLocal || current.Avatar != next.Avatar) return true;
            }

            return false;
        }
    }
}
