#if !(UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define DISABLESTEAMWORKS
#endif

using System;
using System.Collections.Generic;
using System.IO;
using CrazyChat.Overlay.Interact;
using UnityEngine;

namespace CrazyChat.Overlay
{
    /// <summary>
    /// Local A/B presence + channel-2 sync for desktop chips.
    /// </summary>
    public sealed class OverlayAvatarPresence : MonoBehaviour
    {
        FriendOverlayView _view;
        OverlayInteractService _interact;
        OverlayInputWatcher _input;
        OverlayUserSettings _settings;

        bool _localActive;
        float _localActiveSince;
        float _nextActiveTrace;
        int _lastFriendPressFrame = -1;
        float _sendFriendIdleAt;
        readonly Dictionary<ulong, int> _remoteVersion = new Dictionary<ulong, int>();
        readonly Dictionary<ulong, int> _requestedVersion = new Dictionary<ulong, int>();
        readonly HashSet<ulong> _awaitingVersion = new HashSet<ulong>();
        readonly HashSet<ulong> _resyncOnContact = new HashSet<ulong>();

        Sprite _localA;
        Sprite _localB;

        public void Bind(FriendOverlayView view, OverlayInteractService interact, OverlayInputWatcher input,
            OverlayUserSettings settings)
        {
            _view = view;
            _interact = interact;
            _input = input;
            _settings = settings;
            if (_interact != null)
            {
                _interact.Received += OnReceived;
                _interact.AvatarPairReceived += OnAvatarPairReceived;
                _interact.SessionFailed += OnSessionFailed;
            }

            if (_input != null)
            {
                _input.PresenceChanged += SetLocalActive;
                _input.Tapped += OnLocalTap;
                _localActive = _input.IsAnyDown;
            }

            ReloadLocalSprites();
            ApplyLocalChip();
        }

        public void Unbind()
        {
            if (_interact != null)
            {
                _interact.Received -= OnReceived;
                _interact.AvatarPairReceived -= OnAvatarPairReceived;
                _interact.SessionFailed -= OnSessionFailed;
            }

            if (_input != null)
            {
                _input.PresenceChanged -= SetLocalActive;
                _input.Tapped -= OnLocalTap;
            }
        }

        public bool LocalEnabled => _settings != null && _settings.AvatarEnabled;

        public void ReloadLocalSprites()
        {
            DestroySprite(ref _localA);
            DestroySprite(ref _localB);
            if (!LocalEnabled)
            {
                return;
            }

            _localA = OverlayAvatarCodec.LoadSprite(OverlayAvatarCodec.LocalPathA);
            _localB = OverlayAvatarCodec.LoadSprite(OverlayAvatarCodec.LocalPathB);
        }

        public void OnLocalAvatarChanged()
        {
            ReloadLocalSprites();
            ApplyLocalChip();
            if (_interact == null) return;
            var version = OverlayAvatarSync.EncodeVersion(LocalVersion);
            _view.VisitPlayingFriends(id => SendSync(id, version));
        }

        int LocalVersion => _localA != null && _localB != null ? _settings.AvatarVersion : 0;

        public void OnDesktopFriendAdded(ulong steamId)
        {
            if (steamId == 0 || PlayingFriendsService.IsTestFriend(steamId) || _interact == null) return;

            // 先显示已确认的整对缓存，再查询当前版本。重新上桌也能补上离线期间的变化。
            if (_remoteVersion.TryGetValue(steamId, out var version) && version > 0)
                ApplyRemoteChip(steamId);

            RequestVersion(steamId);
        }

        void RequestVersion(ulong id)
        {
            // 启动或重连时若没收到版本，收到对方的第一次 A/B 动作时再同步一次。
            _awaitingVersion.Add(id);
            SendSync(id, OverlayAvatarSync.EncodeRequest(0));
        }

        internal void OnSteamConnected()
        {
            _awaitingVersion.Clear();
            _resyncOnContact.Clear();
            _requestedVersion.Clear();
            _view.VisitPlayingFriends(id => ExchangeVersions(id, restart: true));
        }

        void ExchangeVersions(ulong id, bool restart)
        {
            // 通知对方清掉中断的请求，让相同版本也可以重新拉取。
            if (restart) SendSync(id, OverlayAvatarSync.Restart);
            if (_view.TryGetChip(id, out var chip) && chip != null && !chip.IsLocal)
                RequestVersion(id);

            // 对方可能把我放在桌上，即使他在我的麻袋里也要通知版本。
            SendSync(id, OverlayAvatarSync.EncodeVersion(LocalVersion));
        }

        void OnSessionFailed(ulong id)
        {
            _requestedVersion.Remove(id);
            if (_view.IsPresent(id)) _resyncOnContact.Add(id);
        }

        bool SendSync(ulong id, string payload)
        {
            if (_interact.TrySend(id, payload)) return true;
            if (_view.IsPresent(id)) _resyncOnContact.Add(id);
            return false;
        }

        internal void OnDesktopFriendRemoved(ulong steamId)
        {
            _requestedVersion.Remove(steamId);
            _awaitingVersion.Remove(steamId);
            _resyncOnContact.Remove(steamId);
            if (!_view.IsPresent(steamId)) _remoteVersion.Remove(steamId);
        }

        void SetLocalActive(bool active)
        {
            if (_localActive == active)
            {
                return;
            }

            _localActive = active;
            _localActiveSince = Time.unscaledTime;
            _nextActiveTrace = _localActiveSince + 10f;
            ApplyLocalChip();
        }

        void OnLocalTap()
        {
            if (_localA == null || _localB == null || _lastFriendPressFrame == Time.frameCount)
            {
                return;
            }

            _lastFriendPressFrame = Time.frameCount;
            _sendFriendIdleAt = Time.unscaledTime + OverlayConfig.FriendAvatarPressSeconds;
            BroadcastFriendPresence(true);
        }

        void LateUpdate()
        {
            // Older peers need an explicit idle packet at the end of the last press.
            if (_sendFriendIdleAt > 0f &&
                (Time.unscaledTime >= _sendFriendIdleAt || _localA == null || _localB == null))
            {
                _sendFriendIdleAt = 0f;
                BroadcastFriendPresence(false);
            }
        }

        void BroadcastFriendPresence(bool active)
        {
            if (_interact == null) return;
            var payload = OverlayAvatarSync.EncodePresence(active);
            _view.VisitPlayingFriends(id => _interact.Send(id, payload));
        }

        void Update()
        {
            if (_input == null) return;

            // Reconcile if a previous callback was interrupted; the poller remains authoritative.
            if (_localActive != _input.IsAnyDown)
            {
                Debug.Log("avatar-input mismatch active=" + _localActive +
                    " polled=" + _input.IsAnyDown);
                SetLocalActive(_input.IsAnyDown);
            }

            var localChip = _view != null ? _view.LocalChip : null;
            if (localChip != null && localChip.IsPresenceActive && !_localActive)
            {
                Debug.Log("avatar-input visual-mismatch polled=" + _input.IsAnyDown);
                ApplyLocalChip();
            }

            if (_localActive && Time.unscaledTime >= _nextActiveTrace)
            {
                _nextActiveTrace = Time.unscaledTime + 30f;
                Debug.Log("avatar-input active seconds=" +
                    (Time.unscaledTime - _localActiveSince).ToString("F1") +
                    " polled=" + _input.IsAnyDown + " visualB=" + (localChip != null && localChip.IsPresenceActive) + " enabled=" + LocalEnabled +
                    " focused=" + Application.isFocused);
            }
        }

        internal void ApplyLocalChip()
        {
            var chip = _view != null ? _view.LocalChip : null;
            if (chip == null)
            {
                return;
            }

            if (LocalVersion > 0)
            {
                chip.SetPresenceSprites(_localA, _localB, false);
                chip.SetPresenceActive(_localActive);
            }
            else
            {
                chip.ClearPresenceSprites();
            }
        }

        void PushImagesTo(ulong steamId, int version)
        {
            try
            {
                var a = File.ReadAllBytes(OverlayAvatarCodec.LocalPathA);
                var b = File.ReadAllBytes(OverlayAvatarCodec.LocalPathB);
                if (_interact.TrySendAvatarPair(steamId, version, a, b)) return;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Overlay] 推送形象失败: " + e.Message);
            }

            if (_view.IsPresent(steamId)) _resyncOnContact.Add(steamId);
        }

        void OnAvatarPairReceived(ulong fromId, byte[] packet)
        {
            // 只接受桌上好友当前请求的版本。换图、清空或收进麻袋后丢弃迟到包。
            if (!_requestedVersion.TryGetValue(fromId, out var requested) ||
                !_view.TryGetChip(fromId, out var target) || target == null || target.IsLocal ||
                !OverlayAvatarSync.TryDecodePair(packet, out var version, out var a, out var b) ||
                version != requested) return;

            _requestedVersion.Remove(fromId);
            ApplyIncomingPair(fromId, target, version, a, b);
        }

        void OnReceived(ulong fromId, string actionId)
        {
            if (actionId == OverlayAvatarSync.Restart)
            {
                _requestedVersion.Remove(fromId);
                _resyncOnContact.Remove(fromId);
                return;
            }

            if (OverlayAvatarSync.TryDecodeVersion(actionId, out var version))
            {
                _awaitingVersion.Remove(fromId);
                OnRemoteVersion(fromId, version);
                return;
            }

            if (OverlayAvatarSync.TryDecodeRequest(actionId, out var requested))
            {
                // 0 查询版本，正数只返回对应版本的整对 PNG。
                if (requested > 0 && requested == LocalVersion) PushImagesTo(fromId, requested);
                else SendSync(fromId, OverlayAvatarSync.EncodeVersion(LocalVersion));
                return;
            }

            var pressed = OverlayAvatarSync.TryDecodePresence(actionId, out var active) && active;
            var failed = _resyncOnContact.Contains(fromId);
            if (failed || (pressed && _awaitingVersion.Contains(fromId)))
            {
                // 非同步消息证明对方已恢复通信。只补一次，避免发送失败时每次按键都重发。
                if (_view.IsPresent(fromId)) ExchangeVersions(fromId, restart: failed);
                _awaitingVersion.Remove(fromId);
                _resyncOnContact.Remove(fromId);
            }
            if (pressed && _view.TryGetChip(fromId, out var chip) && chip != null && !chip.IsLocal)
                chip.PlayFriendPress();
        }

        void ApplyIncomingPair(ulong fromId, FriendAvatarChip target, int version, byte[] a, byte[] b)
        {
            var idle = OverlayAvatarCodec.LoadSprite(a);
            var activeSprite = OverlayAvatarCodec.LoadSprite(b);
            if (idle == null || activeSprite == null)
            {
                Debug.LogWarning($"[AvatarSync] friend=...{fromId % 1000000:D6} decodeFailed version={version}");
                DestroySprite(ref idle);
                DestroySprite(ref activeSprite);
                return;
            }

            // 缓存写入失败也能展示本次收到的整对图片，但下次上桌不能复用旧文件。
            if (OverlayAvatarCodec.TryCachePair(fromId, a, b))
                _remoteVersion[fromId] = version;
            else
            {
                _remoteVersion.Remove(fromId);
                Debug.LogWarning($"[AvatarSync] friend=...{fromId % 1000000:D6} cacheFailed version={version}");
            }
            target.SetPresenceSprites(idle, activeSprite, true);
            Debug.Log($"[AvatarSync] friend=...{fromId % 1000000:D6} applied={version}");
        }

        void OnRemoteVersion(ulong id, int version)
        {
            var onDesk = _view.TryGetChip(id, out var chip) && chip != null && !chip.IsLocal;
            if (version == 0)
            {
                _requestedVersion.Remove(id);
                _remoteVersion.Remove(id);
                if (onDesk) chip.ClearPresenceSprites();
                OverlayAvatarCodec.DeleteQuiet(OverlayAvatarCodec.CachePath(id, true));
                OverlayAvatarCodec.DeleteQuiet(OverlayAvatarCodec.CachePath(id, false));
                return;
            }

            if (!onDesk)
            {
                _requestedVersion.Remove(id);
                _remoteVersion.Remove(id);
                return;
            }

            if (_requestedVersion.TryGetValue(id, out var pending) && pending == version) return;
            _requestedVersion.Remove(id);
            if (_remoteVersion.TryGetValue(id, out var have) && have == version) return;
            if (SendSync(id, OverlayAvatarSync.EncodeRequest(version)))
                _requestedVersion[id] = version;
        }

        void ApplyRemoteChip(ulong id)
        {
            if (!_view.TryGetChip(id, out var chip) || chip == null || chip.IsLocal) return;
            var a = OverlayAvatarCodec.LoadSprite(OverlayAvatarCodec.CachePath(id, true));
            var b = OverlayAvatarCodec.LoadSprite(OverlayAvatarCodec.CachePath(id, false));
            if (a != null && b != null)
            {
                chip.SetPresenceSprites(a, b, true);
                return;
            }

            DestroySprite(ref a);
            DestroySprite(ref b);
            _remoteVersion.Remove(id);
        }

        void OnDestroy()
        {
            Unbind();
            DestroySprite(ref _localA);
            DestroySprite(ref _localB);
        }

        static void DestroySprite(ref Sprite sprite)
        {
            if (sprite == null)
            {
                return;
            }

            if (sprite.texture != null)
            {
                Destroy(sprite.texture);
            }

            Destroy(sprite);
            sprite = null;
        }
    }
}
