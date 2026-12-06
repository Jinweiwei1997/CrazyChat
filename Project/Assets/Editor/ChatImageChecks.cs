using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CrazyChat.Overlay;
using UnityEditor;
using UnityEngine;

namespace CrazyChat.Overlay.EditorChecks
{
    /// <summary>
    /// 聊天图片的纯逻辑自动检查。运行：
    /// Unity.exe -batchmode -nographics -quit -projectPath Project -executeMethod CrazyChat.Overlay.EditorChecks.ChatImageChecks.Run
    /// 日志里出现 CHAT_IMAGE_CHECKS PASS/FAIL。
    /// </summary>
    public static class ChatImageChecks
    {
        static int _total;
        static int _failed;

        public static void Run()
        {
            _total = 0;
            _failed = 0;
            var root = Path.Combine(Path.GetTempPath(), "crazychat_chat_image_checks_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var previousRoot = OverlayChatImageFiles.Root;
            OverlayChatImageFiles.Root = root;
            try
            {
                Check("compress large smooth image", CompressLarge);
                Check("compress tiny image", CompressTiny);
                Check("compress fails when over budget", CompressOverBudget);
                Check("codec round trip", CodecRoundTrip);
                Check("codec round trip empty text", CodecRoundTripEmptyText);
                Check("decode rejects bad payloads", DecodeRejects);
                Check("sanitize id", SanitizeIdCase);
                Check("image files save/load/delete", FilesCase);
                Check("image files stay inside root", FilesInsideRoot);
                Check("summary text", SummaryCase);
                Check("store allows image without text", StoreAllowsImageOnly);
                Check("store ignores empty text without image", StoreIgnoresEmpty);
                Check("store trimming deletes image files", StoreTrimDeletesFiles);
                Check("store image budget evicts oldest", StoreBudgetEvicts);
                Check("store text regression", StoreTextRegression);
                Check("dib 24-bit bottom-up", Dib24BottomUp);
                Check("dib 32-bit top-down", Dib32TopDown);
                Check("dib rejects bad data", DibRejects);
                Check("chat prefab image nodes wired", PrefabWired);
                Check("service sends image locally", ServiceSendImage);
                Check("service receives valid and rejects invalid CC2", ServiceReceiveImage);
            }
            finally
            {
                OverlayChatImageFiles.Root = previousRoot;
                try { Directory.Delete(root, true); } catch { }
            }

            var verdict = _failed == 0 ? "PASS" : "FAIL";
            Debug.Log("CHAT_IMAGE_CHECKS " + verdict + " " + (_total - _failed) + "/" + _total);
            if (Application.isBatchMode)
                EditorApplication.Exit(_failed == 0 ? 0 : 1);
        }

        static void Check(string name, Action body)
        {
            _total++;
            try
            {
                body();
                Debug.Log("CHAT_IMAGE_CHECK ok: " + name);
            }
            catch (Exception e)
            {
                _failed++;
                Debug.Log("CHAT_IMAGE_CHECK FAIL: " + name + " -> " + e.GetType().Name + ": " + e.Message);
            }
        }

        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        // 平滑渐变 + 少量噪声，保证可被压到 400KB 内。
        static Texture2D SmoothTexture(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color32[w * h];
            var rng = new System.Random(7);
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var n = rng.Next(0, 6);
                pixels[y * w + x] = new Color32(
                    (byte)Mathf.Clamp(x * 255 / w + n, 0, 255),
                    (byte)Mathf.Clamp(y * 255 / h + n, 0, 255),
                    (byte)Mathf.Clamp((x + y) * 255 / (w + h) + n, 0, 255),
                    255);
            }

            tex.SetPixels32(pixels);
            tex.Apply(false);
            return tex;
        }

        static Texture2D NoiseTexture(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color32[w * h];
            var rng = new System.Random(11);
            var buf = new byte[3];
            for (var i = 0; i < pixels.Length; i++)
            {
                rng.NextBytes(buf);
                pixels[i] = new Color32(buf[0], buf[1], buf[2], 255);
            }

            tex.SetPixels32(pixels);
            tex.Apply(false);
            return tex;
        }

        static byte[] SampleJpeg(int w = 64, int h = 48)
        {
            var tex = SmoothTexture(w, h);
            var bytes = tex.EncodeToJPG(80);
            UnityEngine.Object.DestroyImmediate(tex);
            return bytes;
        }

        static void CompressLarge()
        {
            var tex = SmoothTexture(4000, 3000);
            try
            {
                Assert(OverlayChatImageCodec.TryCompress(tex, out var jpeg), "TryCompress 返回 false");
                Assert(jpeg != null && jpeg.Length > 0 && jpeg.Length <= OverlayChatImageCodec.MaxJpegBytes,
                    "大小超限: " + (jpeg != null ? jpeg.Length : -1));
                Assert(OverlayChatImageCodec.TryReadJpegSize(jpeg, out var w, out var h), "读不到 JPEG 尺寸");
                Assert(Mathf.Max(w, h) <= OverlayChatImageCodec.MaxSide, "长边超过 1280: " + w + "x" + h);
                Assert(w == 1280 && h == 960, "缩放比例不对: " + w + "x" + h);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        static void CompressTiny()
        {
            var tex = SmoothTexture(1, 1);
            try
            {
                Assert(OverlayChatImageCodec.TryCompress(tex, out var jpeg), "TryCompress 返回 false");
                Assert(OverlayChatImageCodec.TryReadJpegSize(jpeg, out var w, out var h) && w == 1 && h == 1,
                    "1x1 尺寸不对");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        static void CompressOverBudget()
        {
            var tex = NoiseTexture(512, 512);
            try
            {
                Assert(!OverlayChatImageCodec.TryCompress(tex, out _, 1024), "超预算仍返回 true");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        static void CodecRoundTrip()
        {
            var jpeg = SampleJpeg();
            var body = OverlayChatImageCodec.EncodeBody("abc123", "peerId", "引用", "你好，世界", jpeg);
            Assert(OverlayChatImageCodec.TryDecodeBody(body, out var id, out var replyTo, out var replyText,
                out var text, out var decoded), "解码失败");
            Assert(id == "abc123", "id 不一致: " + id);
            Assert(replyTo == "peerId", "replyTo 不一致");
            Assert(replyText == "引用", "replyText 不一致");
            Assert(text == "你好，世界", "text 不一致");
            Assert(decoded.Length == jpeg.Length, "jpeg 长度不一致");
            for (var i = 0; i < jpeg.Length; i++)
                Assert(decoded[i] == jpeg[i], "jpeg 内容不一致 @" + i);
        }

        static void CodecRoundTripEmptyText()
        {
            var jpeg = SampleJpeg();
            var body = OverlayChatImageCodec.EncodeBody("id1", "", "", "", jpeg);
            Assert(OverlayChatImageCodec.TryDecodeBody(body, out _, out var replyTo, out var replyText,
                out var text, out var decoded), "空文字解码失败");
            Assert(text == "" && replyTo == "" && replyText == "", "空字段不为空");
            Assert(decoded.Length == jpeg.Length, "jpeg 长度不一致");
        }

        static byte[] Body(int declaredHeaderLen, string header, byte[] image)
        {
            var headerBytes = Encoding.UTF8.GetBytes(header);
            var result = new byte[4 + headerBytes.Length + image.Length];
            BitConverter.GetBytes(declaredHeaderLen).CopyTo(result, 0);
            headerBytes.CopyTo(result, 4);
            image.CopyTo(result, 4 + headerBytes.Length);
            return result;
        }

        static void DecodeRejects()
        {
            var jpeg = SampleJpeg();
            var header = "m\nid\n\n\ntext";
            var headerLen = Encoding.UTF8.GetByteCount(header);

            Assert(!OverlayChatImageCodec.TryDecodeBody(Body(headerLen + 9999, header, jpeg), out _, out _, out _,
                out _, out _), "头长越界应被拒绝");
            Assert(!OverlayChatImageCodec.TryDecodeBody(Body(-1, header, jpeg), out _, out _, out _, out _,
                out _), "负头长应被拒绝");
            Assert(!OverlayChatImageCodec.TryDecodeBody(Body(headerLen, header, new byte[] { 1, 2, 3, 4 }), out _,
                out _, out _, out _, out _), "非 JPEG 应被拒绝");
            Assert(!OverlayChatImageCodec.TryDecodeBody(new byte[3], out _, out _, out _, out _, out _),
                "过短载荷应被拒绝");
            Assert(!OverlayChatImageCodec.TryDecodeBody(null, out _, out _, out _, out _, out _), "null 应被拒绝");

            var huge = new byte[OverlayChatImageCodec.MaxPayloadBytes + 1];
            Assert(!OverlayChatImageCodec.TryDecodeBody(huge, out _, out _, out _, out _, out _), "超大载荷应被拒绝");

            var big = SampleJpeg(OverlayChatImageCodec.MaxDecodeSide + 1, 8);
            Assert(!OverlayChatImageCodec.TryDecodeBody(Body(headerLen, header, big), out _, out _, out _, out _,
                out _), "边长超过 2048 应被拒绝");
        }

        static void SanitizeIdCase()
        {
            var s = OverlayChatImageCodec.SanitizeId("../x\\y:z");
            Assert(s.Length > 0, "不应为空");
            foreach (var c in s)
                Assert(char.IsLetterOrDigit(c) || c == '_' || c == '-', "含非法字符: " + c);
            Assert(OverlayChatImageCodec.SanitizeId(new string('a', 500)).Length <= 64, "未截断");
            Assert(OverlayChatImageCodec.SanitizeId("").Length > 0, "空串应有后备");
            Assert(OverlayChatImageCodec.SanitizeId(null).Length > 0, "null 应有后备");
        }

        static void FilesCase()
        {
            var jpeg = SampleJpeg();
            var name = OverlayChatImageFiles.Save(42UL, "abc", jpeg);
            Assert(name == "42_abc.jpg", "文件名不对: " + name);
            Assert(OverlayChatImageFiles.FileSize(name) == jpeg.Length, "大小不对");
            var loaded = OverlayChatImageFiles.Load(name);
            Assert(loaded != null && loaded.Length == jpeg.Length, "读回失败");
            OverlayChatImageFiles.Delete(name);
            Assert(OverlayChatImageFiles.Load(name) == null, "删除后仍可读");
            Assert(OverlayChatImageFiles.FileSize(name) == 0, "删除后大小应为 0");
        }

        static void FilesInsideRoot()
        {
            var jpeg = SampleJpeg();
            var name = OverlayChatImageFiles.Save(7UL, "../../evil", jpeg);
            Assert(name.IndexOf('/') < 0 && name.IndexOf('\\') < 0 && name.IndexOf("..", StringComparison.Ordinal) < 0,
                "文件名含路径: " + name);
            var full = Path.GetFullPath(Path.Combine(OverlayChatImageFiles.Root, name));
            Assert(full.StartsWith(Path.GetFullPath(OverlayChatImageFiles.Root), StringComparison.OrdinalIgnoreCase),
                "文件逃出了 Root");
            Assert(OverlayChatImageFiles.Load("../" + name) == null, "含路径的文件名不应可读取");
            OverlayChatImageFiles.Delete(name);
        }

        static void SummaryCase()
        {
            Assert(new OverlayChatMessage { text = "hi" }.SummaryText() == "hi", "文字优先");
            Assert(new OverlayChatMessage { text = "hi", image = "a.jpg" }.SummaryText() == "hi", "带文字的图片显示文字");
            Assert(new OverlayChatMessage { text = "", image = "a.jpg" }.SummaryText() == "[图片]", "无文字显示 [图片]");
            Assert(new OverlayChatMessage { text = "", image = "", imageGone = true }.SummaryText() == "[图片已清理]",
                "已清理占位");
            Assert(new OverlayChatMessage { text = "" }.SummaryText() == "", "空消息为空");
        }

        static OverlayChatStore NewStore()
        {
            return new OverlayChatStore { PersistToDisk = false };
        }

        static string SaveImage(ulong friend, string id, byte[] jpeg)
        {
            return OverlayChatImageFiles.Save(friend, id, jpeg);
        }

        static void StoreAllowsImageOnly()
        {
            var store = NewStore();
            var jpeg = SampleJpeg();
            var file = SaveImage(1UL, "m1", jpeg);
            store.Add(1UL, "", true, 1UL, "m1", "", "", file);
            var msgs = store.GetMessages(1UL);
            Assert(msgs.Count == 1, "无文字的图片消息应入库");
            Assert(msgs[0].image == file && msgs[0].text == "", "字段不对");
            OverlayChatImageFiles.Delete(file);
        }

        static void StoreIgnoresEmpty()
        {
            var store = NewStore();
            store.Add(2UL, "   ", true, 1UL, "m1", "", "", "");
            Assert(store.GetMessages(2UL).Count == 0, "空文字无图不应入库");
        }

        static void StoreTrimDeletesFiles()
        {
            var store = NewStore();
            store.SetMaxPerFriend(2);
            var jpeg = SampleJpeg();
            var files = new List<string>();
            for (var i = 0; i < 3; i++)
            {
                var file = SaveImage(3UL, "t" + i, jpeg);
                files.Add(file);
                store.Add(3UL, "", true, 1UL, "t" + i, "", "", file);
            }

            Assert(store.GetMessages(3UL).Count == 2, "应只留 2 条");
            Assert(OverlayChatImageFiles.Load(files[0]) == null, "被挤掉的消息其图片应被删除");
            Assert(OverlayChatImageFiles.Load(files[1]) != null && OverlayChatImageFiles.Load(files[2]) != null,
                "仍在的消息图片不应被删");
            OverlayChatImageFiles.Delete(files[1]);
            OverlayChatImageFiles.Delete(files[2]);
        }

        static OverlayChatService NewService(out OverlayChatStore store, out GameObject host)
        {
            host = new GameObject("ChatImageChecksHost");
            host.hideFlags = HideFlags.HideAndDontSave;
            var service = host.AddComponent<OverlayChatService>();
            store = NewStore();
            service.Bind(store);
            return service;
        }

        static void ServiceSendImage()
        {
            var service = NewService(out var store, out var host);
            var tex = SmoothTexture(3000, 2000);
            try
            {
                Assert(service.SendImage(9UL, "  带文字  ", "peer", "引用内容", tex, out var error), "发送失败: " + error);
                var msgs = store.GetMessages(9UL);
                Assert(msgs.Count == 1, "应入库 1 条");
                var m = msgs[0];
                Assert(m.mine && m.text == "带文字", "文字或方向不对: " + m.text);
                Assert(!string.IsNullOrEmpty(m.image) && OverlayChatImageFiles.FileSize(m.image) > 0, "图片文件未落盘");
                Assert(m.replyTo == "peer" && m.replyText == "引用内容", "回复字段丢失");
                Assert(OverlayChatImageFiles.FileSize(m.image) <= OverlayChatImageCodec.MaxJpegBytes, "文件超过 400KB");

                Assert(service.SendImage(9UL, "", null, null, tex, out error), "纯图片发送失败");
                Assert(store.GetMessages(9UL).Count == 2 && store.GetLatest(9UL).text == "", "纯图片应入库且无文字");
                Assert(!service.SendImage(9UL, "x", null, null, null, out error) && !string.IsNullOrEmpty(error),
                    "空图片应失败并带提示");
                foreach (var message in store.GetMessages(9UL)) OverlayChatImageFiles.Delete(message.image);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        static void ServiceReceiveImage()
        {
            var service = NewService(out var store, out var host);
            try
            {
                var receive = typeof(OverlayChatService).GetMethod("ReceiveImage",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert(receive != null, "找不到 ReceiveImage");
                byte[] Packet(byte[] body)
                {
                    var head = Encoding.UTF8.GetBytes("CC2|");
                    var packet = new byte[head.Length + body.Length];
                    head.CopyTo(packet, 0);
                    body.CopyTo(packet, head.Length);
                    return packet;
                }

                var jpeg = SampleJpeg();
                var good = Packet(OverlayChatImageCodec.EncodeBody("../evil", "", "", "收到", jpeg));
                receive.Invoke(service, new object[] { 77UL, good });
                var msgs = store.GetMessages(77UL);
                Assert(msgs.Count == 1 && !msgs[0].mine && msgs[0].text == "收到", "合法图片消息应入库");
                Assert(msgs[0].image == "77_evil.jpg" && OverlayChatImageFiles.FileSize(msgs[0].image) == jpeg.Length,
                    "落盘文件名不安全或缺失: " + msgs[0].image);
                Assert(store.GetUnread(77UL) == 1, "应计入未读");

                receive.Invoke(service, new object[] { 77UL, Packet(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9, 9 }) });
                Assert(store.GetMessages(77UL).Count == 1, "非法载荷不应入库");
                OverlayChatImageFiles.Delete(msgs[0].image);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        static void PrefabWired()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Prefab/UI/ChatPanel.prefab");
            Assert(prefab != null, "找不到 ChatPanel.prefab");
            var ui = prefab.GetComponent<OverlayChatUi>();
            Assert(ui != null, "Prefab 缺少 OverlayChatUi");
            var so = new SerializedObject(ui);
            foreach (var field in new[] { "_imageStrip", "_imageThumb", "_imageInfo", "_imageViewer", "_viewerImage" })
            {
                var property = so.FindProperty(field);
                Assert(property != null && property.objectReferenceValue != null, "序列化引用丢失: " + field);
            }

            var card = prefab.transform.Find("ChatCard");
            Assert(card != null, "缺少 ChatCard");
            Assert(card.Find("ImageStrip/ImageRemove") != null, "缺少 ImageStrip/ImageRemove");
            Assert(card.Find("ImageStrip/ImageRemove/Icon") != null, "缺少移除按钮图标");
            Assert(card.Find("ImageStrip/ImageThumb") != null && card.Find("ImageStrip/ImageInfo") != null,
                "缺少预览条缩略图或说明");
            var viewer = prefab.transform.Find("ImageViewer");
            Assert(viewer != null && viewer.Find("ViewerImage") != null, "缺少 ImageViewer/ViewerImage");
            Assert(!viewer.gameObject.activeSelf, "大图层默认应隐藏");
            Assert(!card.Find("ImageStrip").gameObject.activeSelf, "预览条默认应隐藏");
        }

        static byte[] DibHeader(int width, int height, int bitCount, int pixelBytes)
        {
            var dib = new byte[40 + pixelBytes];
            BitConverter.GetBytes(40).CopyTo(dib, 0);
            BitConverter.GetBytes(width).CopyTo(dib, 4);
            BitConverter.GetBytes(height).CopyTo(dib, 8);
            BitConverter.GetBytes((short)1).CopyTo(dib, 12);
            BitConverter.GetBytes((short)bitCount).CopyTo(dib, 14);
            return dib;
        }

        static void AssertPixel(Texture2D tex, int x, int y, Color32 expected, string name)
        {
            var c = tex.GetPixel(x, y);
            var actual = (Color32)c;
            Assert(actual.r == expected.r && actual.g == expected.g && actual.b == expected.b,
                name + " 颜色不对: " + actual + " 期望 " + expected);
        }

        static void Dib24BottomUp()
        {
            // 2x2，每行 6 字节像素 + 2 字节对齐；文件第 0 行是图像最下一行。BGR 顺序。
            var dib = DibHeader(2, 2, 24, 16);
            var p = 40;
            // 下行：蓝、绿
            dib[p + 0] = 255; dib[p + 1] = 0; dib[p + 2] = 0;
            dib[p + 3] = 0; dib[p + 4] = 255; dib[p + 5] = 0;
            p += 8;
            // 上行：红、白
            dib[p + 0] = 0; dib[p + 1] = 0; dib[p + 2] = 255;
            dib[p + 3] = 255; dib[p + 4] = 255; dib[p + 5] = 255;

            Assert(OverlayClipboardImage.TryParseDib(dib, out var tex), "解析失败");
            try
            {
                Assert(tex.width == 2 && tex.height == 2, "尺寸不对");
                AssertPixel(tex, 0, 0, new Color32(0, 0, 255, 255), "左下");
                AssertPixel(tex, 1, 0, new Color32(0, 255, 0, 255), "右下");
                AssertPixel(tex, 0, 1, new Color32(255, 0, 0, 255), "左上");
                AssertPixel(tex, 1, 1, new Color32(255, 255, 255, 255), "右上");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        static void Dib32TopDown()
        {
            // 高度为负：文件第 0 行是图像最上一行。32 位 BGRA，alpha 应被忽略。
            var dib = DibHeader(2, -2, 32, 16);
            var p = 40;
            // 上行：红(alpha=0)、绿
            dib[p + 0] = 0; dib[p + 1] = 0; dib[p + 2] = 255; dib[p + 3] = 0;
            dib[p + 4] = 0; dib[p + 5] = 255; dib[p + 6] = 0; dib[p + 7] = 0;
            p += 8;
            // 下行：蓝、白
            dib[p + 0] = 255; dib[p + 1] = 0; dib[p + 2] = 0; dib[p + 3] = 0;
            dib[p + 4] = 255; dib[p + 5] = 255; dib[p + 6] = 255; dib[p + 7] = 0;

            Assert(OverlayClipboardImage.TryParseDib(dib, out var tex), "解析失败");
            try
            {
                AssertPixel(tex, 0, 1, new Color32(255, 0, 0, 255), "左上");
                AssertPixel(tex, 1, 1, new Color32(0, 255, 0, 255), "右上");
                AssertPixel(tex, 0, 0, new Color32(0, 0, 255, 255), "左下");
                AssertPixel(tex, 1, 0, new Color32(255, 255, 255, 255), "右下");
                Assert(tex.GetPixel(0, 1).a > 0.99f, "alpha 应按不透明处理");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        static void DibRejects()
        {
            Assert(!OverlayClipboardImage.TryParseDib(null, out _), "null 应被拒绝");
            Assert(!OverlayClipboardImage.TryParseDib(new byte[10], out _), "过短应被拒绝");
            Assert(!OverlayClipboardImage.TryParseDib(DibHeader(2, 2, 8, 16), out _), "8 位应被拒绝");
            Assert(!OverlayClipboardImage.TryParseDib(DibHeader(2, 2, 24, 4), out _), "像素数据不足应被拒绝");
            Assert(!OverlayClipboardImage.TryParseDib(DibHeader(100000, 2, 24, 16), out _), "过宽应被拒绝");
        }

        static void StoreTextRegression()
        {
            var store = NewStore();
            store.SetMaxPerFriend(2);
            store.Add(5UL, "a", false, 5UL);
            store.Add(5UL, "b", false, 5UL, "idb", "", "");
            store.Add(5UL, "c", true, 1UL, "idc", "p", "引用");
            var msgs = store.GetMessages(5UL);
            Assert(msgs.Count == 2 && msgs[0].text == "b" && msgs[1].text == "c", "文字裁剪结果不对");
            Assert(msgs[1].mine && msgs[1].replyTo == "p" && msgs[1].replyText == "引用", "回复字段丢失");
            Assert(string.IsNullOrEmpty(msgs[0].image) && !msgs[0].imageGone, "文字消息不应带图片字段");
            Assert(store.GetUnread(5UL) == 1, "未读应为 1: " + store.GetUnread(5UL));
            store.MarkRead(5UL);
            Assert(store.GetUnread(5UL) == 0, "已读后应为 0");
            Assert(store.GetLatest(5UL).text == "c" && store.GetLatestPeer(5UL).text == "b", "最新消息不对");
        }

        static void StoreBudgetEvicts()
        {
            var store = NewStore();
            var jpeg = SampleJpeg();
            store.SetMaxImageBytes(jpeg.Length * 2L + 1);
            var files = new List<string>();
            for (var i = 0; i < 3; i++)
            {
                var file = SaveImage(4UL, "b" + i, jpeg);
                files.Add(file);
                store.Add(4UL, "t" + i, true, 1UL, "b" + i, "", "", file);
            }

            var msgs = store.GetMessages(4UL);
            Assert(msgs.Count == 3, "消息应全部保留");
            Assert(OverlayChatImageFiles.Load(files[0]) == null, "最旧图片应被清理");
            Assert(msgs[0].imageGone && string.IsNullOrEmpty(msgs[0].image), "最旧消息应标记 imageGone 并清空 image");
            Assert(msgs[0].text == "t0", "文字应保留");
            Assert(!msgs[1].imageGone && !msgs[2].imageGone, "较新消息不应被清理");
            Assert(OverlayChatImageFiles.Load(files[1]) != null && OverlayChatImageFiles.Load(files[2]) != null,
                "较新图片应保留");
            OverlayChatImageFiles.Delete(files[1]);
            OverlayChatImageFiles.Delete(files[2]);
        }
    }
}
