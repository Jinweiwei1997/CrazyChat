using System;
using System.Text;
using UnityEngine;

namespace CrazyChat.Overlay
{
    /// <summary>聊天图片的纯逻辑：压缩、CC2 载荷编解码、JPEG 尺寸校验。不依赖 Steam，也不依赖 GPU。</summary>
    public static class OverlayChatImageCodec
    {
        public const int MaxJpegBytes = 400 * 1024;
        public const int MaxPayloadBytes = 450 * 1024;
        public const int MaxSide = 1280;
        public const int MaxDecodeSide = 2048;

        const int MaxHeaderBytes = 2048;
        const int FallbackIdLength = 1;
        static readonly int[] QualityLadder = { 85, 75, 65, 55, 45, 35, 25 };

        /// <summary>缩到最长边 ≤ 1280，转 JPEG 并逐级降质量压到 maxBytes 以内。透明像素叠白底。</summary>
        public static bool TryCompress(Texture2D source, out byte[] jpeg, int maxBytes = MaxJpegBytes)
        {
            jpeg = null;
            if (source == null || source.width <= 0 || source.height <= 0)
            {
                return false;
            }

            Color32[] pixels;
            try
            {
                pixels = source.GetPixels32();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Overlay] 读取图片像素失败: " + e.Message);
                return false;
            }

            var sw = source.width;
            var sh = source.height;
            var scale = Mathf.Min(1f, (float)MaxSide / Mathf.Max(sw, sh));
            var dw = Mathf.Max(1, Mathf.RoundToInt(sw * scale));
            var dh = Mathf.Max(1, Mathf.RoundToInt(sh * scale));
            var flat = new Texture2D(dw, dh, TextureFormat.RGB24, false);
            try
            {
                flat.SetPixels32(Downscale(pixels, sw, sh, dw, dh));
                flat.Apply(false);
                for (var i = 0; i < QualityLadder.Length; i++)
                {
                    var bytes = flat.EncodeToJPG(QualityLadder[i]);
                    if (bytes != null && bytes.Length > 0 && bytes.Length <= maxBytes)
                    {
                        jpeg = bytes;
                        return true;
                    }
                }

                return false;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(flat);
            }
        }

        // 面积平均缩放；不用 GPU，批处理和玩家端结果一致。透明度按白底合成。
        static Color32[] Downscale(Color32[] src, int sw, int sh, int dw, int dh)
        {
            var dst = new Color32[dw * dh];
            for (var y = 0; y < dh; y++)
            {
                var y0 = (int)((long)y * sh / dh);
                var y1 = Mathf.Max(y0 + 1, (int)((long)(y + 1) * sh / dh));
                for (var x = 0; x < dw; x++)
                {
                    var x0 = (int)((long)x * sw / dw);
                    var x1 = Mathf.Max(x0 + 1, (int)((long)(x + 1) * sw / dw));
                    long r = 0, g = 0, b = 0;
                    var n = 0;
                    for (var yy = y0; yy < y1; yy++)
                    {
                        var row = yy * sw;
                        for (var xx = x0; xx < x1; xx++)
                        {
                            var c = src[row + xx];
                            var a = c.a;
                            r += (c.r * a + 255 * (255 - a)) / 255;
                            g += (c.g * a + 255 * (255 - a)) / 255;
                            b += (c.b * a + 255 * (255 - a)) / 255;
                            n++;
                        }
                    }

                    dst[y * dw + x] = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255);
                }
            }

            return dst;
        }

        /// <summary>解码供聊天显示的 JPEG。缩略图和大图都只保留显示用的纹理，由调用方释放。</summary>
        internal static Texture2D DecodeForDisplay(byte[] jpeg, int maxSide = MaxDecodeSide)
        {
            if (!TryReadJpegSize(jpeg, out var width, out var height) ||
                width > MaxDecodeSide || height > MaxDecodeSide) return null;

            var longest = Mathf.Max(width, height);
            var shrink = longest > maxSide;
            var texture = new Texture2D(2, 2, TextureFormat.RGB24, longest >= maxSide * 2);
            if (!texture.LoadImage(jpeg, markNonReadable: !shrink) ||
                texture.width != width || texture.height != height)
            {
                UnityEngine.Object.Destroy(texture);
                return null;
            }
            if (!shrink) return texture;

            // 只读取最接近目标尺寸的较大 mip，避免为每条消息分配整张原图的像素数组。
            var level = 0;
            while (level + 1 < texture.mipmapCount && (longest >> (level + 1)) >= maxSide) level++;
            var scale = (float)maxSide / longest;
            var w = Mathf.Max(1, Mathf.RoundToInt(width * scale));
            var h = Mathf.Max(1, Mathf.RoundToInt(height * scale));
            var mipWidth = Mathf.Max(1, width >> level);
            var mipHeight = Mathf.Max(1, height >> level);
            var pixels = texture.GetPixels32(level);
            if (mipWidth != w || mipHeight != h)
                pixels = Downscale(pixels, mipWidth, mipHeight, w, h);

            // 原地改成缩略图，避免打开历史时一批原尺寸纹理等到帧末才销毁。
            if (!texture.Reinitialize(w, h, TextureFormat.RGBA32, false))
            {
                UnityEngine.Object.Destroy(texture);
                return null;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        /// <summary>CC2 载荷体（不含前缀）：[int32 LE 头长][UTF8 头 "m\nid\nreplyTo\nreplyText\ntext"][JPEG]。</summary>
        public static byte[] EncodeBody(string id, string replyTo, string replyText, string text, byte[] jpeg)
        {
            var header = "m\n" + SingleLine(id) + "\n" + SingleLine(replyTo) + "\n" + SingleLine(replyText) + "\n" +
                         SingleLine(text);
            var headerBytes = Encoding.UTF8.GetBytes(header);
            var image = jpeg ?? Array.Empty<byte>();
            var body = new byte[4 + headerBytes.Length + image.Length];
            BitConverter.GetBytes(headerBytes.Length).CopyTo(body, 0);
            headerBytes.CopyTo(body, 4);
            image.CopyTo(body, 4 + headerBytes.Length);
            return body;
        }

        public static bool TryDecodeBody(byte[] body, out string id, out string replyTo, out string replyText,
            out string text, out byte[] jpeg)
        {
            id = replyTo = replyText = text = null;
            jpeg = null;
            if (body == null || body.Length < 4 + 1 + 4 || body.Length > MaxPayloadBytes)
            {
                return false;
            }

            var headerLen = BitConverter.ToInt32(body, 0);
            if (headerLen < 1 || headerLen > MaxHeaderBytes || 4 + headerLen >= body.Length)
            {
                return false;
            }

            string header;
            try
            {
                header = Encoding.UTF8.GetString(body, 4, headerLen);
            }
            catch
            {
                return false;
            }

            var parts = header.Split(new[] { '\n' }, 5);
            if (parts.Length != 5 || parts[0] != "m" || string.IsNullOrEmpty(parts[1]))
            {
                return false;
            }

            var imageLen = body.Length - 4 - headerLen;
            var image = new byte[imageLen];
            Buffer.BlockCopy(body, 4 + headerLen, image, 0, imageLen);
            if (!TryReadJpegSize(image, out var width, out var height) ||
                width > MaxDecodeSide || height > MaxDecodeSide)
            {
                return false;
            }

            id = parts[1];
            replyTo = parts[2];
            replyText = parts[3];
            text = parts[4].Trim();
            jpeg = image;
            return true;
        }

        /// <summary>只扫描 JPEG 标记读取尺寸，不解码像素，避免解压炸弹。</summary>
        public static bool TryReadJpegSize(byte[] jpeg, out int width, out int height)
        {
            width = height = 0;
            if (jpeg == null || jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
            {
                return false;
            }

            var i = 2;
            while (i + 3 < jpeg.Length)
            {
                if (jpeg[i] != 0xFF)
                {
                    i++;
                    continue;
                }

                var marker = jpeg[i + 1];
                if (marker == 0xFF)
                {
                    i++;
                    continue;
                }

                if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
                {
                    i += 2;
                    continue;
                }

                if (marker == 0xD9)
                {
                    return false;
                }

                var segmentLength = (jpeg[i + 2] << 8) | jpeg[i + 3];
                if (segmentLength < 2)
                {
                    return false;
                }

                var isSof = marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
                if (isSof)
                {
                    if (i + 8 >= jpeg.Length)
                    {
                        return false;
                    }

                    height = (jpeg[i + 5] << 8) | jpeg[i + 6];
                    width = (jpeg[i + 7] << 8) | jpeg[i + 8];
                    return width > 0 && height > 0;
                }

                i += 2 + segmentLength;
            }

            return false;
        }

        /// <summary>消息 id 来自网络，用作文件名前必须只留安全字符。</summary>
        public static string SanitizeId(string id)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(id))
            {
                for (var i = 0; i < id.Length && sb.Length < 64; i++)
                {
                    var c = id[i];
                    if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' ||
                        c == '-')
                    {
                        sb.Append(c);
                    }
                }
            }

            return sb.Length > 0 ? sb.ToString() : new string('x', FallbackIdLength);
        }

        static string SingleLine(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        }
    }
}
