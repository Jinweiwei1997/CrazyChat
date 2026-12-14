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
        readonly Dictionary<ulong, OverlayAvatarSync.IncomingPair> _incoming =
            new Dictionary<ulong, OverlayAvatarSync.IncomingPair>();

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
            _view.VisitPlayingFriends(id => _interact.Send(id, version));
        }

        int LocalVersion => _localA != null && _localB != null ? _settings.AvatarVersion : 0;

        public void OnDesktopFriendAdded(ulong steamId)
        {
            if (steamId == 0 || _interact == null) return;

            // 先显示已确认的整对缓存，再查询当前版本。重新上桌也能补上离线期间的变化。
            if (_remoteVersion.TryGetValue(steamId, out var version) && version > 0)
                ApplyRemoteChip(steamId);
            _interact.Send(steamId, OverlayAvatarSync.EncodeRequest(0));
        }

        internal void OnDesktopFriendRemoved(ulong steamId)
        {
            _incoming.Remove(steamId);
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

        void PushImagesTo(ulong steamId)
        {
            if (!LocalEnabled || _interact == null)
            {
                return;
            }

            try
            {
                var bytesA = File.ReadAllBytes(OverlayAvatarCodec.LocalPathA);
                var bytesB = File.ReadAllBytes(OverlayAvatarCodec.LocalPathB);
                var ver = _settings.AvatarVersion;
                SendChunks(steamId, 'A', ver, bytesA);
                SendChunks(steamId, 'B', ver, bytesB);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Overlay] 推送形象失败: " + e.Message);
            }
        }

        void SendChunks(ulong steamId, char slot, int version, byte[] png)
        {
            var list = OverlayAvatarSync.EncodeChunks(slot, version, png);
            for (var i = 0; i < list.Count; i++)
            {
                _interact.Send(steamId, list[i]);
            }
        }

        void OnReceived(ulong fromId, string actionId)
        {
            if (OverlayAvatarSync.TryDecodeVersion(actionId, out var version))
            {
                OnRemoteVersion(fromId, version);
                return;
            }

            // 旧端复用版本号时，图片和版本通知必须相邻。按键等无关消息不能确认换图。
            var isChunk = OverlayAvatarSync.TryDecodeChunk(actionId, out var slot, out var ver, out var index,
                out var total, out var piece);
            if (_incoming.TryGetValue(fromId, out var pair) &&
                (pair.Complete || (!isChunk && _remoteVersion.TryGetValue(fromId, out var cached) && pair.Version == cached)))
            {
                _incoming.Remove(fromId);
                pair = null;
            }

            if (OverlayAvatarSync.TryDecodePresence(actionId, out var active))
            {
                if (active && _view != null && _view.TryGetChip(fromId, out var chip) && chip != null && !chip.IsLocal)
                {
                    chip.PlayFriendPress();
                }
                return;
            }

            if (OverlayAvatarSync.TryDecodeRequest(actionId, out var requested))
            {
                // r|0 查询版本，r|正数 只传对应的两张图，避免版本通知和图片相互触发重发。
                if (requested > 0 && requested == LocalVersion) PushImagesTo(fromId);
                else _interact.Send(fromId, OverlayAvatarSync.EncodeVersion(LocalVersion));
                return;
            }

            if (!isChunk) return;

            const int maxEncodedChars = (OverlayAvatarCodec.MaxBytes + 2) / 3 * 4;
            if (total > (maxEncodedChars + OverlayAvatarSync.ChunkChars - 1) / OverlayAvatarSync.ChunkChars) return;
            if (!_view.TryGetChip(fromId, out var target) || target == null || target.IsLocal) return;

            if (_remoteVersion.TryGetValue(fromId, out var applied) && applied == 0 && pair?.Version != ver)
                return;
            if (pair != null && ver < pair.Version && pair.Version > applied) return;
            if (pair == null || ver != pair.Version)
                _incoming[fromId] = pair = new OverlayAvatarSync.IncomingPair(ver);
            pair.Add(slot, index, total, piece);
            if (!pair.Complete || (!pair.Announced && ver <= applied)) return;
            _incoming.Remove(fromId);
            ApplyIncomingPair(fromId, target, pair);
        }

        void ApplyIncomingPair(ulong fromId, FriendAvatarChip target, OverlayAvatarSync.IncomingPair pair)
        {
            if (!pair.TryAssemblePair(out var a, out var b)) return;

            var idle = OverlayAvatarCodec.LoadSprite(a);
            var activeSprite = OverlayAvatarCodec.LoadSprite(b);
            if (idle == null || activeSprite == null || !OverlayAvatarCodec.TryCachePair(fromId, a, b))
            {
                DestroySprite(ref idle);
                DestroySprite(ref activeSprite);
                return;
            }

            _remoteVersion[fromId] = pair.Version;
            target.SetPresenceSprites(idle, activeSprite, true);
        }

        void OnRemoteVersion(ulong id, int version)
        {
            if (version < 0) return;
            var onDesk = _view.TryGetChip(id, out var chip) && chip != null && !chip.IsLocal;
            if (version == 0)
            {
                _incoming.Remove(id);
                _remoteVersion[id] = 0;
                if (onDesk) chip.ClearPresenceSprites();
                OverlayAvatarCodec.DeleteQuiet(OverlayAvatarCodec.CachePath(id, true));
                OverlayAvatarCodec.DeleteQuiet(OverlayAvatarCodec.CachePath(id, false));
                return;
            }

            if (!onDesk)
            {
                _remoteVersion.Remove(id);
                return;
            }

            _remoteVersion.TryGetValue(id, out var have);
            if (_incoming.TryGetValue(id, out var pair))
            {
                // 旧端主动换图先发分片，最后才报版本。
                if (pair.Complete && version == pair.Version)
                {
                    _incoming.Remove(id);
                    ApplyIncomingPair(id, chip, pair);
                    return;
                }
                if (pair.Announced && version == pair.Version) return;
                if (pair.Version > have && version < pair.Version) return;
            }

            // 旧端回复查询时先报版本再附图。同号也接收随包图片，但不主动重传。
            _incoming[id] = new OverlayAvatarSync.IncomingPair(version, announced: true);
            if (version != have) _interact.Send(id, OverlayAvatarSync.EncodeRequest(version));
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
