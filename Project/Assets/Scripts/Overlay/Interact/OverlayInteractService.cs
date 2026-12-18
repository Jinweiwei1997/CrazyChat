#if !(UNITY_STANDALONE_WIN || UNITY_STANDALONE_LINUX || UNITY_STANDALONE_OSX || STEAMWORKS_WIN || STEAMWORKS_LIN_OSX)
#define DISABLESTEAMWORKS
#endif

using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
#if !DISABLESTEAMWORKS
using Steamworks;
#endif

namespace CrazyChat.Overlay.Interact
{
    /// <summary>
    /// 互动走独立 P2P 通道，不进聊天记录。对方没开本游戏就收不到。
    /// </summary>
    public sealed class OverlayInteractService : MonoBehaviour
    {
        const int Channel = 2;
        // Includes the 12,000-character A/B image chunks and their protocol headers.
        const int MaxPayloadBytes = 16384;
        const string Prefix = "IX1|";

        public event Action<ulong, string> Received;
        internal event Action<ulong> SessionFailed;

        readonly IntPtr[] _receiveBuffer = new IntPtr[8];
        PlayingFriendsService _friends;
        OverlayTapStats _stats;
        OverlayInteractFx _fx;
        float _nextUse;
        float _nextTapSend;

        internal void Bind(PlayingFriendsService friends, OverlayTapStats stats, OverlayInteractFx fx)
        {
            _friends = friends;
            _stats = stats;
            _fx = fx;
        }

        internal bool CanAfford(IOverlayInteractAction action)
        {
            return _stats.Count >= _friends.Config.GetInteractCost(action.Id);
        }

        // 特效、测试消息和钓鱼按钮共享一次点击冷却，按键图标单独限频。
        internal bool TryBeginUse()
        {
            if (Time.unscaledTime < _nextUse) return false;
            _nextUse = Time.unscaledTime + Mathf.Max(0f, _friends.Config.interactCooldown);
            return true;
        }

        internal void Use(IOverlayInteractAction action, FriendAvatarChip local, FriendAvatarChip target)
        {
            if (!TryBeginUse() || !_stats.TrySpend(_friends.Config.GetInteractCost(action.Id))) return;
            action.Play(_fx, local.FollowPosition, target.FollowPosition);
            Send(target.SteamId, action.Id);
        }

        internal void PlayRemote(string actionId, FriendAvatarChip from, FriendAvatarChip local)
        {
            if (local != null && OverlayInteractCatalog.TryGet(actionId, out var action))
                action.Play(_fx, from.FollowPosition, local.FollowPosition);
        }

        internal void BroadcastTap()
        {
            if (Time.unscaledTime < _nextTapSend) return;
            if (_friends.VisitPlayingFriends(SendTap))
                _nextTapSend = Time.unscaledTime + Mathf.Max(0.05f, _friends.Config.interactCooldown);
        }

        void SendTap(ulong friendId) => Send(friendId, OverlayTapSync.Payload);

#if !DISABLESTEAMWORKS
        Callback<SteamNetworkingMessagesSessionRequest_t> _sessionCallback;
        Callback<SteamNetworkingMessagesSessionFailed_t> _failedCallback;
#endif

        void OnEnable()
        {
            EnsureSteam();
        }

        void OnDisable()
        {
#if !DISABLESTEAMWORKS
            _sessionCallback?.Dispose();
            _sessionCallback = null;
            _failedCallback?.Dispose();
            _failedCallback = null;
#endif
        }

        void Update()
        {
#if !DISABLESTEAMWORKS
            EnsureSteam();
            if (!OverlayCloudFiles.IsCurrentAccount)
            {
                return;
            }

            ReceiveP2P();
#endif
        }

        public void Send(ulong friendId, string actionId) => TrySend(friendId, actionId);

        // 成功只表示 Steam 接受了消息，之后仍可能收到会话失败回调。
        internal bool TrySend(ulong friendId, string actionId)
        {
            if (friendId == 0 || PlayingFriendsService.IsTestFriend(friendId) || string.IsNullOrEmpty(actionId))
            {
                return false;
            }

#if !DISABLESTEAMWORKS
            if (!OverlayCloudFiles.IsCurrentAccount)
            {
                return false;
            }

            var identity = new SteamNetworkingIdentity();
            identity.SetSteamID64(friendId);
            var bytes = Encoding.UTF8.GetBytes(Prefix + actionId);
            if (bytes.Length > MaxPayloadBytes) return false;
            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                var result = SteamNetworkingMessages.SendMessageToUser(
                    ref identity,
                    handle.AddrOfPinnedObject(),
                    (uint)bytes.Length,
                    Constants.k_nSteamNetworkingSend_Reliable | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession,
                    Channel);
                if (result == EResult.k_EResultOK) return true;
                if (actionId.StartsWith("ab|", StringComparison.Ordinal) &&
                    !actionId.StartsWith(OverlayAvatarSync.PresencePrefix, StringComparison.Ordinal))
                    Debug.LogWarning($"[AvatarSync] friend=...{friendId % 1000000:D6} sendFailed={result}");
                return false;
            }
            finally
            {
                handle.Free();
            }
#else
            return false;
#endif
        }

#if !DISABLESTEAMWORKS
        void EnsureSteam()
        {
            if (_sessionCallback != null || !OverlayCloudFiles.IsCurrentAccount)
            {
                return;
            }

            SteamNetworkingUtils.InitRelayNetworkAccess();
            _sessionCallback = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(OnSessionRequest);
            _failedCallback = Callback<SteamNetworkingMessagesSessionFailed_t>.Create(OnSessionFailed);
        }

        void OnSessionFailed(SteamNetworkingMessagesSessionFailed_t ev)
        {
            if (!OverlayCloudFiles.IsCurrentAccount) return;
            var id = ev.m_info.m_identityRemote.GetSteamID64();
            if (id == 0) return;
            Debug.LogWarning($"[Interact] friend=...{id % 1000000:D6} sessionFailed={ev.m_info.m_eEndReason}");
            SessionFailed?.Invoke(id);
        }

        void OnSessionRequest(SteamNetworkingMessagesSessionRequest_t ev)
        {
            if (!OverlayCloudFiles.IsCurrentAccount) return;
            var identity = ev.m_identityRemote;
            if (SteamFriends.GetFriendRelationship(new CSteamID(identity.GetSteamID64())) ==
                EFriendRelationship.k_EFriendRelationshipFriend)
            {
                SteamNetworkingMessages.AcceptSessionWithUser(ref identity);
            }
        }

        void ReceiveP2P()
        {
            var count = SteamNetworkingMessages.ReceiveMessagesOnChannel(Channel, _receiveBuffer, _receiveBuffer.Length);
            for (var i = 0; i < count; i++)
            {
                var ptr = _receiveBuffer[i];
                if (ptr == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    var message = SteamNetworkingMessage_t.FromIntPtr(ptr);
                    var identity = message.m_identityPeer;
                    var friendId = identity.GetSteamID64();
                    if (SteamFriends.GetFriendRelationship(new CSteamID(friendId)) !=
                        EFriendRelationship.k_EFriendRelationshipFriend)
                    {
                        continue;
                    }
                    var actionId = Decode(message.m_pData, message.m_cbSize);

                    if (!string.IsNullOrEmpty(actionId))
                    {
                        Received?.Invoke(friendId, actionId);
                    }
                }
                finally
                {
                    SteamNetworkingMessage_t.Release(ptr);
                }
            }
        }

        static string Decode(IntPtr data, int size)
        {
            if (data == IntPtr.Zero || size <= Prefix.Length || size > MaxPayloadBytes)
            {
                return null;
            }

            var bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, size);
            var raw = Encoding.UTF8.GetString(bytes);
            return raw.StartsWith(Prefix, StringComparison.Ordinal) ? raw.Substring(Prefix.Length) : null;
        }
#endif
    }
}
