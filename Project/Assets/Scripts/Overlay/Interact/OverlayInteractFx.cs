using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CrazyChat.Overlay.Interact
{
    public sealed partial class OverlayInteractFx : MonoBehaviour
    {
        RectTransform _layer;
        OverlayConfig _config;
        OverlayUserSettings _settings;

        public static OverlayInteractFx Create(Transform canvas, OverlayConfig config, OverlayUserSettings settings)
        {
            var root = new GameObject("InteractFx", typeof(RectTransform));
            root.transform.SetParent(canvas, false);
            var fx = root.AddComponent<OverlayInteractFx>();
            fx._config = config;
            fx._settings = settings;
            fx._layer = (RectTransform)root.transform;
            Stretch(fx._layer);
            return fx;
        }

        void Update()
        {
            UpdateTomatoes();
            UpdateSnowballs();
            UpdateFireworks();
            UpdateHearts();
            UpdateGhosts();
        }

        // A throwing action loads its sprites once, before showing any stage of the effect.
        sealed class ThrowSprites
        {
            public readonly Sprite Flight;
            public readonly Sprite Impact;
            public readonly Sprite Fleck;
            public readonly Sprite Trail;
            public readonly bool Ready;

            public ThrowSprites(string actionId, bool impact = false, bool fleck = false, bool trail = false)
            {
                var folder = "Overlay/Interact/" + actionId + "/";
                var missing = new List<string>();
                Sprite Load(string role)
                {
                    var sprite = Resources.Load<Sprite>(folder + role);
                    if (sprite == null) missing.Add(role);
                    return sprite;
                }

                Flight = Load("flight");
                if (impact) Impact = Load("impact");
                if (fleck) Fleck = Load("fleck");
                if (trail) Trail = Load("trail");
                Ready = missing.Count == 0;
                if (!Ready) Debug.LogError("[Overlay] Missing sprites under Resources/" + folder + " " + string.Join(", ", missing));
            }
        }

        Vector2 ViewportSize()
        {
            var size = _layer.rect.size;
            return size.x >= 1f && size.y >= 1f ? size : new Vector2(Screen.width, Screen.height);
        }

        float AvatarDiameter() => ChipSize() * (_settings != null ? _settings.Scale : 1f);

        Vector2 AvatarHead(Vector2 center) => center + Vector2.up * (AvatarDiameter() * 0.5f);

        static Vector2 ThrowArcControl(Vector2 from, Vector2 to, Vector2 viewport, float rise, float sideBendWidth, float topMargin)
        {
            var control = (from + to) * 0.5f;
            // Keep nearly vertical throws legible and reserve space above the arc for the sprite.
            var sideBend = Mathf.Max(0f, sideBendWidth - Mathf.Abs(to.x - from.x));
            control.y = Mathf.Min(Mathf.Max(from.y, to.y) + 2f * rise, viewport.y - topMargin);
            control.x += control.x < viewport.x * 0.5f ? sideBend : -sideBend;
            return control;
        }

        static Vector2 ThrowPosition(Vector2 from, Vector2 control, Vector2 to, float t)
        {
            var remaining = 1f - t;
            return from * (remaining * remaining) + control * (2f * remaining * t) + to * (t * t);
        }

        static T CreateFxGraphic<T>(RectTransform parent, string name) where T : Graphic
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(T)).GetComponent<T>();
            image.rectTransform.SetParent(parent, false);
            image.rectTransform.anchorMin = image.rectTransform.anchorMax = Vector2.zero;
            image.raycastTarget = false;
            return image;
        }

        static Image CreateFxImage(RectTransform parent, string name, Sprite sprite)
        {
            var image = CreateFxGraphic<Image>(parent, name);
            image.sprite = sprite;
            return image;
        }

        float ChipSize() => _config != null ? Mathf.Max(32f, _config.chipSize) : 128f;

        void OnDestroy()
        {
            ReleaseTomatoes();
            ReleaseSnowballs();
            ReleaseFireworks();
            ReleaseHearts();
            ReleaseGhosts();
        }

        static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }
    }
}
