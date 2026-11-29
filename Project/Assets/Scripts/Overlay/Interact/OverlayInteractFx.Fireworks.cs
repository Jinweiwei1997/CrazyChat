using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CrazyChat.Overlay.Interact
{
    public sealed partial class OverlayInteractFx
    {
        const float FireworkShellSeconds = 0.8f;
        const float FireworkFlashSeconds = 0.16f;
        const float MaxSparkDelay = 0.05f;
        const float MaxSparkLifetime = 1.25f;
        ThrowSprites _fireworkArt;
        readonly List<FireworkParticle> _fireworkParticles = new List<FireworkParticle>();
        readonly List<FireworkShot> _fireworkShots = new List<FireworkShot>();

        static readonly Color[] FireworkColors =
        {
            new Color(1f, 0.78f, 0.18f),
            new Color(1f, 0.28f, 0.48f),
            new Color(0.25f, 0.82f, 1f),
            new Color(0.45f, 1f, 0.52f)
        };

        public void PlayFireworks(Vector2 throwerCenter)
        {
            if (_layer == null) return;
            _fireworkArt ??= new ThrowSprites(FireworksInteractAction.ActionId, impact: true, fleck: true, trail: true);
            if (!_fireworkArt.Ready) return;
            var viewport = ViewportSize();
            if (viewport.x < 1f || viewport.y < 1f) return;
            var size = ChipSize() * ShellSizeScale() * FireworkScale();
            var radius = Mathf.Min(size * 0.5f, Mathf.Min(viewport.x, viewport.y) * 0.5f);
            var origin = AvatarHead(throwerCenter);
            origin.x = Mathf.Clamp(origin.x, radius, viewport.x - radius);
            origin.y = Mathf.Clamp(origin.y, radius, viewport.y - radius);
            var landing = RandomCenterLanding(viewport);
            var rise = Mathf.Clamp(Vector2.Distance(origin, landing) * 0.45f, 140f, 360f);
            var sideBend = Mathf.Min(ChipSize() * 0.7f, viewport.x * 0.22f);
            var control = ThrowArcControl(origin, landing, viewport, rise, sideBend, radius);

            var shell = CreateFxImage(_layer, "FireworkShell", _fireworkArt.Flight);
            shell.rectTransform.anchoredPosition = origin;
            shell.rectTransform.sizeDelta = Vector2.one * size;
            _fireworkShots.Add(new FireworkShot
            {
                rect = shell.rectTransform,
                stage = ShotStage.Shell,
                origin = origin,
                control = control,
                landing = landing,
                started = Time.unscaledTime
            });
        }

        void StartBurst(FireworkShot shot)
        {
            var center = shot.landing;
            const int particleCount = 56;
            const float goldenAngle = 2.3999632f;
            var chipSize = ChipSize();
            var sizeScale = FireworkScale();
            var maxRadius = chipSize * BurstRadiusScale() * sizeScale;
            var start = shot.started + FireworkShellSeconds;
            var colorOffset = Random.Range(0, FireworkColors.Length);
            var tilt = Quaternion.Euler(-26f, Random.Range(0f, 360f), 0f);

            var burst = new GameObject("FireworkBurst", typeof(RectTransform));
            burst.transform.SetParent(_layer, false);
            var burstRt = (RectTransform)burst.transform;
            burstRt.anchorMin = burstRt.anchorMax = Vector2.zero;
            burstRt.pivot = new Vector2(0.5f, 0.5f);
            burstRt.anchoredPosition = Vector2.zero;
            burstRt.sizeDelta = Vector2.zero;

            var burstDuration = 0f;
            for (var i = 0; i < particleCount; i++)
            {
                var y = 1f - (i + 0.5f) / particleCount * 2f;
                var ring = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
                var theta = goldenAngle * i + Random.Range(-0.08f, 0.08f);
                var direction = tilt * new Vector3(Mathf.Cos(theta) * ring, y, Mathf.Sin(theta) * ring);

                var image = CreateFxImage(burstRt, "FireworkParticle", _fireworkArt.Fleck);
                var color = FireworkColors[(i + colorOffset) % FireworkColors.Length];
                image.color = color;

                var rt = image.rectTransform;
                rt.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
                var size = chipSize * Random.Range(0.08f, 0.13f) * sizeScale;
                rt.sizeDelta = new Vector2(size, size);
                rt.anchoredPosition = center;
                rt.SetSiblingIndex(Mathf.RoundToInt((direction.z + 1f) * 40f));

                var delay = Random.Range(0f, MaxSparkDelay);
                var lifetime = Random.Range(0.95f, MaxSparkLifetime);
                burstDuration = Mathf.Max(burstDuration, delay + lifetime);
                _fireworkParticles.Add(new FireworkParticle
                {
                    rect = rt,
                    image = image,
                    center = center,
                    direction = direction,
                    distance = maxRadius * Random.Range(0.72f, 1f),
                    fall = maxRadius * 0.38f,
                    duration = lifetime,
                    start = start + delay,
                    color = color
                });
            }

            var flash = CreateFxImage(burstRt, "FireworkImpact", _fireworkArt.Impact);
            flash.rectTransform.anchoredPosition = center;
            flash.rectTransform.sizeDelta = Vector2.one * (chipSize * sizeScale * 0.54f);
            shot.stage = ShotStage.Burst;
            shot.rect = burstRt;
            shot.flash = flash;
            shot.burstDuration = burstDuration;
        }

        void UpdateFireworks()
        {
            for (var i = _fireworkShots.Count - 1; i >= 0; i--)
            {
                if (!UpdateShot(_fireworkShots[i]))
                {
                    _fireworkShots.RemoveAt(i);
                }
            }

            for (var i = _fireworkParticles.Count - 1; i >= 0; i--)
            {
                var particle = _fireworkParticles[i];
                if (particle.rect == null || particle.image == null)
                {
                    _fireworkParticles.RemoveAt(i);
                    continue;
                }

                var elapsed = Time.unscaledTime - particle.start;
                if (elapsed < 0f)
                {
                    var hidden = particle.color;
                    hidden.a = 0f;
                    particle.image.color = hidden;
                    continue;
                }

                var t = Mathf.Clamp01(elapsed / particle.duration);
                var spread = particle.distance * (1f - (1f - t) * (1f - t));
                var world = particle.direction * spread;
                world.y -= particle.fall * t * t;
                var zNorm = Mathf.Clamp(world.z / Mathf.Max(1f, particle.distance), -1f, 1f);
                var perspective = 1.25f / (1.25f - zNorm * 0.72f);
                particle.rect.anchoredPosition = particle.center + new Vector2(world.x, world.y) * perspective;
                var near = (zNorm + 1f) * 0.5f;
                particle.rect.localScale = Vector3.one * (perspective * Mathf.Lerp(1.2f, 0.28f, t));
                var color = Color.Lerp(particle.color, Color.white, near * 0.2f);
                color.a = 1f - t;
                particle.image.color = color;
                if (t >= 1f)
                {
                    Destroy(particle.rect.gameObject);
                    _fireworkParticles.RemoveAt(i);
                }
            }
        }

        /// <summary>返回 false 表示这一发烟花已经走完，可以从列表里移除。</summary>
        bool UpdateShot(FireworkShot shot)
        {
            if (shot.rect == null)
            {
                return false;
            }

            var now = Time.unscaledTime;
            var age = now - shot.started;
            if (age < FireworkShellSeconds)
            {
                var t = age / FireworkShellSeconds;
                var pos = ThrowPosition(shot.origin, shot.control, shot.landing, t);
                shot.rect.anchoredPosition = pos;
                shot.rect.localScale = Vector3.one * Mathf.Lerp(1f, 0.75f, t);
                if (now >= shot.nextTrail)
                {
                    shot.nextTrail = now + 0.025f;
                    SpawnTrail(pos);
                }
                return true;
            }

            // A suspended window can skip the entire flight and burst between two frames.
            var burstAge = age - FireworkShellSeconds;
            if (shot.stage != ShotStage.Burst)
            {
                Destroy(shot.rect.gameObject);
                if (burstAge >= MaxSparkDelay + MaxSparkLifetime) return false;
                StartBurst(shot);
            }
            if (burstAge >= shot.burstDuration)
            {
                Destroy(shot.rect.gameObject);
                return false;
            }
            if (shot.flash.enabled)
            {
                var fade = Mathf.Clamp01(burstAge / FireworkFlashSeconds);
                shot.flash.canvasRenderer.SetAlpha(1f - fade);
                shot.flash.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.8f, 1.45f, fade);
                if (fade >= 1f) shot.flash.enabled = false;
            }
            return true;
        }

        void SpawnTrail(Vector2 position)
        {
            var size = ChipSize() * ShellSizeScale() * 0.5f * FireworkScale();
            var image = CreateFxImage(_layer, "FireworkTrail", _fireworkArt.Trail);
            var rt = image.rectTransform;
            rt.sizeDelta = new Vector2(size, size);
            rt.anchoredPosition = position;

            _fireworkParticles.Add(new FireworkParticle
            {
                rect = rt,
                image = image,
                center = position,
                direction = Vector3.zero,
                distance = 0f,
                fall = size * 1.5f,
                duration = 0.32f,
                start = Time.unscaledTime,
                color = Color.white
            });
        }

        static Vector2 RandomCenterLanding(Vector2 size)
        {
            return new Vector2(
                Random.Range(size.x * 0.25f, size.x * 0.75f),
                Random.Range(size.y * 0.25f, size.y * 0.75f));
        }

        void ReleaseFireworks()
        {
            foreach (var shot in _fireworkShots)
                if (shot.rect != null) Destroy(shot.rect.gameObject);
            foreach (var particle in _fireworkParticles)
                if (particle.rect != null && particle.rect.parent == _layer) Destroy(particle.rect.gameObject);
            _fireworkShots.Clear();
            _fireworkParticles.Clear();
        }

        float FireworkScale() => _settings != null ? Mathf.Max(0.1f, _settings.FireworkScale) : 1f;

        float BurstRadiusScale() => _config != null ? Mathf.Max(0.1f, _config.fireworkBurstRadius) : 2.4f;

        float ShellSizeScale() => _config != null ? Mathf.Max(0.01f, _config.fireworkShellSize) : 0.11f;

        enum ShotStage
        {
            Shell,
            Burst
        }

        sealed class FireworkShot
        {
            public RectTransform rect;
            public Image flash;
            public ShotStage stage;
            public Vector2 origin;
            public Vector2 control;
            public Vector2 landing;
            public float started;
            public float burstDuration;
            public float nextTrail;
        }

        struct FireworkParticle
        {
            public RectTransform rect;
            public Image image;
            public Vector2 center;
            public Vector3 direction;
            public float distance;
            public float fall;
            public float duration;
            public float start;
            public Color color;
        }
    }
}
