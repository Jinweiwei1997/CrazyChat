using UnityEngine;
using UnityEngine.UI;

namespace CrazyChat.Overlay
{
    public static class OverlaySprites
    {
        public static readonly Color Panel = new Color(0.10f, 0.11f, 0.14f, 0.94f);
        public static readonly Color Well = new Color(0f, 0f, 0f, 0.26f);
        public static readonly Color Button = new Color(1f, 1f, 1f, 0.10f);
        public static readonly Color Accent = new Color(0.36f, 0.56f, 0.93f, 1f);
        public static readonly Color Danger = new Color(0.80f, 0.33f, 0.35f, 1f);
        public static readonly Color TextMuted = new Color(1f, 1f, 1f, 0.42f);
        static Sprite _circle;
        static Sprite _arrowDown;
        static Sprite _sparkles;
        static Sprite _dashedCircle;
        static Sprite _roundedRect;
        static Sprite _roundedSquare;
        static Sprite _dashedRoundedSquare;
        static Sprite _scallopBadge;
        static Font _font;
        static Material _roundedAvatarMaterial;

        public static Material RoundedAvatarMaterial
        {
            get
            {
                if (_roundedAvatarMaterial == null)
                {
                    var shader = Resources.Load<Shader>("Overlay/UI/RoundedAvatar");
                    if (shader == null)
                    {
                        Debug.LogError("Missing shader: Overlay/UI/RoundedAvatar");
                        return null;
                    }
                    _roundedAvatarMaterial = new Material(shader)
                    {
                        name = "OverlayRoundedAvatar",
                        hideFlags = HideFlags.HideAndDontSave
                    };
                }
                return _roundedAvatarMaterial;
            }
        }

        public static Sprite Circle
        {
            get
            {
                if (_circle == null)
                {
                    _circle = CreateCircle(128);
                }

                return _circle;
            }
        }

        internal static Sprite ArrowDown
        {
            get
            {
                if (_arrowDown == null) _arrowDown = CreateArrowDown();
                return _arrowDown;
            }
        }

        public static Sprite Sparkles
        {
            get
            {
                if (_sparkles == null)
                {
                    var texture = Resources.Load<Texture2D>("Overlay/UI/selection_sparkles");
                    if (texture == null)
                    {
                        Debug.LogError("Missing selection marker: Overlay/UI/selection_sparkles");
                        return null;
                    }
                    _sparkles = Sprite.Create(texture,
                        new Rect(0f, 0f, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f), 100f);
                    _sparkles.name = "OverlaySparkles";
                }
                return _sparkles;
            }
        }
        public static Sprite DashedCircle
        {
            get
            {
                if (_dashedCircle == null)
                {
                    _dashedCircle = CreateDashedCircle(128);
                }

                return _dashedCircle;
            }
        }

        public static Sprite RoundedRect
        {
            get
            {
                if (_roundedRect == null)
                {
                    _roundedRect = CreateRoundedRect(64, 32, 10);
                }

                return _roundedRect;
            }
        }

        public static Sprite RoundedSquare
        {
            get
            {
                if (_roundedSquare == null)
                {
                    _roundedSquare = CreateRoundedRect(128, 128, 16);
                    _roundedSquare.name = "OverlayRoundedSquare";
                }

                return _roundedSquare;
            }
        }

        public static Sprite DashedRoundedSquare
        {
            get
            {
                if (_dashedRoundedSquare == null)
                {
                    _dashedRoundedSquare = CreateDashedRoundedSquare(128, 16);
                }

                return _dashedRoundedSquare;
            }
        }

        // White so callers can tint it; matches the 8 lobe badge of the check-in animation.
        public static Sprite ScallopBadge
        {
            get
            {
                if (_scallopBadge == null)
                {
                    _scallopBadge = CreateScallopBadge(128, 8);
                }

                return _scallopBadge;
            }
        }

        public static Font UiFont
        {
            get
            {
                if (_font == null)
                {
                    _font = Font.CreateDynamicFontFromOSFont(
                        new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "Arial Unicode MS", "Arial" },
                        18);
                    if (_font == null)
                    {
                        _font = Resources.Load<Font>("Overlay/Fonts/NotoSansSC");
                        if (_font == null)
                        {
                            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                        }
                    }
                }

                return _font;
            }
        }

        // 头像纹理由 PlayingFriendsService 管理，桌面和麻袋条目只持有各自的 Sprite。
        internal static Sprite UpdateAvatarSprite(Sprite current, Texture2D texture)
        {
            if (current != null)
            {
                if (texture != null && current.texture == texture) return current;
                Object.Destroy(current);
            }

            if (texture == null) return null;
            return Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        public static Texture2D CreateSolidAvatar(Color color, string initials)
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "Avatar_" + initials
            };

            var pixels = new Color[size * size];
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = color;
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return tex;
        }

        static Sprite CreateCircle(int size)
        {
            // 带 mip 链：圆底最小画到 15px，只靠双线性缩小 128px 贴图边缘会有锯齿。
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "OverlayCircle"
            };

            var r = size * 0.5f;
            var pixels = new Color[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = x + 0.5f - r;
                    var dy = y + 0.5f - r;
                    var d = Mathf.Sqrt(dx * dx + dy * dy);
                    var a = Mathf.Clamp01(r - d);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(true, false);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        static Sprite CreateArrowDown()
        {
            // 与工具栏图标同为 64 px 画布、48 px 内容区。左右对称，只计算半支箭头。
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "OverlayArrowDown",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var p = new Vector2(Mathf.Abs(x + 0.5f - size / 2f), y + 0.5f);
                    var shaft = new Vector2(0f, Mathf.Clamp(p.y, 11f, 53f));
                    // 斜边从箭尖 (0, 11) 延伸至 (20, 31)。
                    var t = Mathf.Clamp((p.x + p.y - 11f) * 0.5f, 0f, 20f);
                    var head = new Vector2(t, 11f + t);
                    var distance = Mathf.Min(Vector2.Distance(p, shaft), Vector2.Distance(p, head));
                    pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(3.5f - distance));
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(true, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        static Sprite CreateDashedCircle(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "OverlayDashedCircle"
            };

            var r = size * 0.5f;
            var outer = r - 1f;
            var inner = r - 8f;
            const int dashes = 18;
            var pixels = new Color[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = x + 0.5f - r;
                    var dy = y + 0.5f - r;
                    var d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d > outer || d < inner)
                    {
                        continue;
                    }

                    var angle = Mathf.Atan2(dy, dx);
                    if (angle < 0f)
                    {
                        angle += Mathf.PI * 2f;
                    }

                    var slot = Mathf.FloorToInt(angle / (Mathf.PI * 2f) * dashes);
                    if ((slot & 1) == 0)
                    {
                        var a = Mathf.Clamp01(Mathf.Min(outer - d, d - inner));
                        pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                    }
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        static Sprite CreateDashedRoundedSquare(int size, int radius)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "OverlayDashedRoundedSquare"
            };

            const float thickness = 7f;
            const float dash = 9f;
            var pixels = new Color[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var px = x + 0.5f;
                    var py = y + 0.5f;
                    var outer = RoundedAlpha(px, py, size, size, radius);
                    var inner = RoundedAlpha(px, py, size, size, radius, thickness);
                    if (outer <= 0f || inner > 0f)
                    {
                        continue;
                    }

                    var along = NearHorizontalEdge(py, size, radius + thickness)
                        ? px
                        : py;
                    var slot = Mathf.FloorToInt(along / dash);
                    if ((slot & 1) == 0)
                    {
                        pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(outer - inner));
                    }
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        static Sprite CreateScallopBadge(int size, int lobes)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "OverlayScallopBadge"
            };

            var c = size * 0.5f;
            var baseRadius = c - 6f;
            const float amplitude = 5f;
            var pixels = new Color[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = x + 0.5f - c;
                    var dy = y + 0.5f - c;
                    var d = Mathf.Sqrt(dx * dx + dy * dy);
                    var edge = baseRadius + amplitude * Mathf.Cos(lobes * Mathf.Atan2(dy, dx));
                    pixels[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(edge - d));
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }

        static bool NearHorizontalEdge(float y, int size, float band)
        {
            return y <= band || y >= size - band;
        }

        static Sprite CreateRoundedRect(int width, int height, int radius)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "OverlayRoundedRect"
            };

            var pixels = new Color[width * height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var a = RoundedAlpha(x + 0.5f, y + 0.5f, width, height, radius);
                    pixels[y * width + x] = new Color(1f, 1f, 1f, a);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            var edge = Mathf.Max(4, radius);
            return Sprite.Create(
                tex,
                new Rect(0, 0, width, height),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect,
                new Vector4(edge, edge, edge, edge));
        }

        public static void StyleFill(Image image, Color color)
        {
            if (image == null)
            {
                return;
            }

            image.sprite = RoundedRect;
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = 1f;
            image.color = color;
        }

        public static void StylePanel(Image image)
        {
            StyleFill(image, Panel);
            var shadow = image.GetComponent<Shadow>();
            if (shadow == null)
            {
                shadow = image.gameObject.AddComponent<Shadow>();
            }

            shadow.enabled = true;
            shadow.effectColor = new Color(0f, 0f, 0f, 0.42f);
            shadow.effectDistance = new Vector2(0f, -3f);
            shadow.useGraphicAlpha = true;

            var line = image.GetComponent<Outline>();
            if (line == null)
            {
                line = image.gameObject.AddComponent<Outline>();
            }

            line.enabled = true;
            line.effectColor = new Color(1f, 1f, 1f, 0.12f);
            line.effectDistance = new Vector2(1f, -1f);
            line.useGraphicAlpha = true;
        }

        static float RoundedAlpha(float x, float y, int width, int height, int radius, float inset = 0f)
        {
            var r = Mathf.Max(1f, radius - inset);
            var left = inset;
            var right = width - inset;
            var bottom = inset;
            var top = height - inset;
            var cx = Mathf.Clamp(x, left + r, right - r);
            var cy = Mathf.Clamp(y, bottom + r, top - r);
            var dx = x - cx;
            var dy = y - cy;
            return Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy));
        }
    }
}
