using UnityEngine;

namespace CrazyChat.Overlay.Interact
{
    public sealed class SnowballInteractAction : IOverlayInteractAction
    {
        internal const string ActionId = "snowball";
        public string Id => ActionId;
        public string Label => "扔雪球";

        public void Play(OverlayInteractFx fx, Vector2 from, Vector2 to)
        {
            if (fx != null) fx.PlaySnowball(from);
        }
    }
}
