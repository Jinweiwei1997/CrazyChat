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

namespace CrazyChat.Overlay
{
    /// <summary>
    /// 本应用聊天：记录只写本地；发送走 Steam P2P，对方当时没开本游戏就送不到。
    /// </summary>
    public sealed class OverlayChatService : MonoBehaviour
    {
        const int Channel = 1;
        // Existing input limit is 200 UTF-16 characters; allow up to 800 UTF-8 bytes plus CC1|.
        const int MaxPayloadBytes = 804;
        const string Prefix = "CC1|";
        // 图片消息：CC2| + OverlayChatImageCodec 载荷；老版本只认 CC1|，会直接忽略。
        const string ImagePrefix = "CC2|";
        const string ImageTooLargeError = "图片太大，发送失败";

        public OverlayChatStore Store { get; private set; }

        readonly IntPtr[] _receiveBuffer = new IntPtr[16];
        int _nextMessageId = 1;

#if !DISABLESTEAMWORKS
        Callback<SteamNetworkingMessagesSessionRequest_t> _sessionCallback;
#endif

        internal void Initialize(OverlayConfig config)
        {
            var store = new OverlayChatStore();
            store.SetMaxPerFriend(config.maxMessagesPerFriend);
            store.SetMaxStored(config.maxStoredChatMessages);
            store.SetMaxImageBytes(config.maxChatImageMB * 1024L * 1024L);
            store.Load();
            Bind(store);
        }

        public void Bind(OverlayChatStore store)
        {
            Store = store;
        }

        internal void SimulateIncoming(ulong friendId)
        {
            Store.Add(friendId, UnityEngine.Random.Range(0, int.MaxValue).ToString(), false, friendId);
        }

        void OnEnable()
        {
            EnsureSteam();
        }

        void OnDisable()
        {
#if !DISABLESTEAMWORKS
            _sessionCallback?.Dispose();
            _sessionCallback = null;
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

        public bool Send(ulong friendId, string text)
        {
            return Send(friendId, text, null, null);
        }

        public bool Send(ulong friendId, string text, string replyTo, string replyText)
        {
            text = (text ?? string.Empty).Trim();
            if (text.Length == 0 || Store == null)
            {
                return false;
            }

            var localId = OverlayCloudFiles.AccountId;
            if (localId != 0 && !OverlayCloudFiles.IsCurrentAccount) return false;
            replyTo = SingleLine(replyTo);
            replyText = Clip(SingleLine(replyText), 36);
            var id = NextId(localId);
            var body = EncodeBody(id, replyTo, replyText, text);
            if (Encoding.UTF8.GetByteCount(body) > MaxPayloadBytes - Prefix.Length)
            {
                replyText = string.Empty;
                body = EncodeBody(id, replyTo, replyText, text);
                if (Encoding.UTF8.GetByteCount(body) > MaxPayloadBytes - Prefix.Length)
                {
                    return false;
                }
            }

            Store.Add(friendId, text, true, localId, id, replyTo, replyText);

#if !DISABLESTEAMWORKS
            if (localId != 0 && !PlayingFriendsService.IsTestFriend(friendId))
            {
                SendP2P(friendId, body);
            }
#endif
            return true;
        }

        /// <summary>发送一张图片（可带文字）。压缩、落盘、入库、发 P2P；失败时 error 是给用户看的提示。</summary>
        public bool SendImage(ulong friendId, string text, string replyTo, string replyText, Texture2D image,
            out string error)
        {
            error = null;
            text = (text ?? string.Empty).Trim();
            if (image == null || Store == null)
            {
                error = "没有可发送的图片";
                return false;
            }

            if (!OverlayChatImageCodec.TryCompress(image, out var jpeg))
            {
                error = ImageTooLargeError;
                return false;
            }

            var localId = OverlayCloudFiles.AccountId;
            if (localId != 0 && !OverlayCloudFiles.IsCurrentAccount)
            {
                error = "Steam 账号已变更，请重新启动";
                return false;
            }
            replyTo = SingleLine(replyTo);
            replyText = Clip(SingleLine(replyText), 36);
            var id = NextId(localId);
            var body = OverlayChatImageCodec.EncodeBody(id, replyTo, replyText, text, jpeg);
            if (body.Length > OverlayChatImageCodec.MaxPayloadBytes)
            {
                error = ImageTooLargeError;
                return false;
            }

            var fileName = OverlayChatImageFiles.Save(friendId, id, jpeg);
            if (fileName == null)
            {
                error = "图片保存失败";
                return false;
            }

            Store.Add(friendId, text, true, localId, id, replyTo, replyText, fileName);

#if !DISABLESTEAMWORKS
            if (localId != 0 && !PlayingFriendsService.IsTestFriend(friendId))
            {
                SendP2P(friendId, Prepend(ImagePrefix, body));
            }
#endif
            return true;
        }

        static byte[] Prepend(string prefix, byte[] body)
        {
            var head = Encoding.UTF8.GetBytes(prefix);
            var bytes = new byte[head.Length + body.Length];
            head.CopyTo(bytes, 0);
            body.CopyTo(bytes, head.Length);
            return bytes;
        }

        string NextId(ulong steamId)
        {
            var seq = _nextMessageId++;
            if (_nextMessageId > 0xFFFF)
            {
                _nextMessageId = 1;
            }

            return ((ushort)steamId).ToString("x4") +
                   DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString("x") +
                   seq.ToString("x");
        }

        static string EncodeBody(string id, string replyTo, string replyText, string text)
        {
            return "m\n" + SingleLine(id) + "\n" + SingleLine(replyTo) + "\n" +
                   SingleLine(replyText) + "\n" + SingleLine(text);
        }

        static bool TryReadEnvelope(string body, out string id, out string replyTo, out string replyText, out string text)
        {
            id = null;
            replyTo = null;
            replyText = null;
            text = null;
            if (string.IsNullOrEmpty(body) || !body.StartsWith("m\n", StringComparison.Ordinal))
            {
                return false;
            }

            var parts = body.Substring(2).Split(new[] { '\n' }, 4);
            if (parts.Length < 4 || string.IsNullOrEmpty(parts[0]))
            {
                return false;
            }

            id = parts[0];
            replyTo = parts[1];
            replyText = parts[2];
            text = (parts[3] ?? string.Empty).Trim();
            return text.Length > 0;
        }

        static string SingleLine(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }

        static string Clip(string value, int max)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= max)
            {
                return value ?? string.Empty;
            }

            return value.Substring(0, max) + "…";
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
                    var packet = CopyPacket(message.m_pData, message.m_cbSize, out var isImage);
                    if (Store == null || packet == null)
                    {
                        continue;
                    }

                    if (isImage)
                    {
                        ReceiveImage(friendId, packet);
                        continue;
                    }

                    var body = Encoding.UTF8.GetString(packet, Prefix.Length, packet.Length - Prefix.Length);
                    if (string.IsNullOrEmpty(body))
                    {
                        continue;
                    }

                    if (TryReadEnvelope(body, out var id, out var replyTo, out var replyText, out var text))
                    {
                        Store.Add(friendId, text, false, friendId, id, replyTo, replyText);
                    }
                    else
                    {
                        Store.Add(friendId, body, false, friendId);
                    }
                }
                finally
                {
                    SteamNetworkingMessage_t.Release(ptr);
                }
            }
        }

        void ReceiveImage(ulong friendId, byte[] packet)
        {
            var body = new byte[packet.Length - ImagePrefix.Length];
            Buffer.BlockCopy(packet, ImagePrefix.Length, body, 0, body.Length);
            if (!OverlayChatImageCodec.TryDecodeBody(body, out var id, out var replyTo, out var replyText,
                    out var text, out var jpeg))
            {
                Debug.LogWarning("[Overlay] 丢弃无效的图片消息（大小、格式或尺寸不符）");
                return;
            }

            var fileName = OverlayChatImageFiles.Save(friendId, id, jpeg);
            if (fileName == null)
            {
                return;
            }

            Store.Add(friendId, text, false, friendId, id, replyTo, replyText, fileName);
        }

        static void SendP2P(ulong friendId, string text)
        {
            SendP2P(friendId, Encoding.UTF8.GetBytes(Prefix + text));
        }

        static void SendP2P(ulong friendId, byte[] bytes)
        {
            var identity = new SteamNetworkingIdentity();
            identity.SetSteamID64(friendId);
            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                SteamNetworkingMessages.SendMessageToUser(
                    ref identity,
                    handle.AddrOfPinnedObject(),
                    (uint)bytes.Length,
                    Constants.k_nSteamNetworkingSend_Reliable | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession,
                    Channel);
            }
            finally
            {
                handle.Free();
            }
        }

        // 先按上限判断再拷贝，避免别人发超大包撑内存；CC1 文字上限保持不变，CC2 图片上限更大。
        static byte[] CopyPacket(IntPtr data, int size, out bool isImage)
        {
            isImage = false;
            if (data == IntPtr.Zero || size <= Prefix.Length ||
                size > ImagePrefix.Length + OverlayChatImageCodec.MaxPayloadBytes)
            {
                return null;
            }

            var bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, size);
            if (HasPrefix(bytes, ImagePrefix))
            {
                isImage = true;
                return bytes;
            }

            return size <= MaxPayloadBytes && HasPrefix(bytes, Prefix) ? bytes : null;
        }

        static bool HasPrefix(byte[] bytes, string prefix)
        {
            if (bytes.Length < prefix.Length)
            {
                return false;
            }

            for (var i = 0; i < prefix.Length; i++)
            {
                if (bytes[i] != (byte)prefix[i])
                {
                    return false;
                }
            }

            return true;
        }
#endif
    }
}
