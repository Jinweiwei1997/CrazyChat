using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace CrazyChat.Overlay.Interact
{
    /// <summary>
    /// 通道 2 的 A/B 形象协议。文本由互动服务加 IX1|，二进制包自带完整前缀。
    /// </summary>
    public static class OverlayAvatarSync
    {
        public const string PresencePrefix = "ab|p|";
        public const string VersionPrefix = "ab|v|";
        public const string RequestPrefix = "ab|r|";
        public const string Restart = "ab|restart";
        internal const string PairPrefix = "IX1|ab|b|";
        static readonly byte[] PairMagic = Encoding.ASCII.GetBytes(PairPrefix);
        static readonly int PairHeaderBytes = PairMagic.Length + 3 * sizeof(int);
        internal static readonly int MaxPairBytes = PairHeaderBytes + 2 * OverlayAvatarRules.MaxBytes;

        public static string EncodePresence(bool active)
        {
            return PresencePrefix + (active ? "1" : "0");
        }

        public static bool TryDecodePresence(string actionId, out bool active)
        {
            active = false;
            if (string.IsNullOrEmpty(actionId) || !actionId.StartsWith(PresencePrefix, StringComparison.Ordinal))
            {
                return false;
            }

            active = actionId.Length > PresencePrefix.Length && actionId[PresencePrefix.Length] == '1';
            return true;
        }

        public static string EncodeVersion(int version) => VersionPrefix + version;

        public static bool TryDecodeVersion(string actionId, out int version) =>
            TryDecodeNumber(actionId, VersionPrefix, out version);

        public static string EncodeRequest(int version) => RequestPrefix + version;

        public static bool TryDecodeRequest(string actionId, out int version) =>
            TryDecodeNumber(actionId, RequestPrefix, out version);

        static bool TryDecodeNumber(string actionId, string prefix, out int version)
        {
            version = 0;
            return actionId != null && actionId.StartsWith(prefix, StringComparison.Ordinal) &&
                   int.TryParse(actionId.Substring(prefix.Length), NumberStyles.None,
                       CultureInfo.InvariantCulture, out version);
        }

        // IX1|ab|b| + 小端 int32 版本、A 长度、B 长度 + 两张原始 PNG。
        internal static byte[] EncodePair(int version, byte[] a, byte[] b)
        {
            if (version <= 0 || a == null || b == null || !ValidLength(a.Length) || !ValidLength(b.Length))
                return null;

            var packet = new byte[PairHeaderBytes + a.Length + b.Length];
            using (var writer = new BinaryWriter(new MemoryStream(packet)))
            {
                writer.Write(PairMagic);
                writer.Write(version);
                writer.Write(a.Length);
                writer.Write(b.Length);
                writer.Write(a);
                writer.Write(b);
            }
            return packet;
        }

        internal static bool TryDecodePair(byte[] packet, out int version, out byte[] a, out byte[] b)
        {
            version = 0;
            a = b = null;
            if (packet == null || packet.Length <= PairHeaderBytes || packet.Length > MaxPairBytes) return false;
            for (var i = 0; i < PairMagic.Length; i++)
                if (packet[i] != PairMagic[i]) return false;

            using (var reader = new BinaryReader(new MemoryStream(packet, false)))
            {
                reader.BaseStream.Position = PairMagic.Length;
                var ver = reader.ReadInt32();
                var sizeA = reader.ReadInt32();
                var sizeB = reader.ReadInt32();
                if (ver <= 0 || !ValidLength(sizeA) || !ValidLength(sizeB) ||
                    PairHeaderBytes + sizeA + sizeB != packet.Length) return false;

                version = ver;
                a = reader.ReadBytes(sizeA);
                b = reader.ReadBytes(sizeB);
                return true;
            }
        }

        static bool ValidLength(int size) => size > 0 && size <= OverlayAvatarRules.MaxBytes;
    }
}
