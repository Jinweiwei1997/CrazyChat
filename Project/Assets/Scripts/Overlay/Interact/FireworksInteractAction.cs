using UnityEngine;

namespace CrazyChat.Overlay.Interact
{
    public sealed class FireworksInteractAction : IOverlayInteractAction
    {
        internal const string ActionId = "fireworks";
        public string Id => ActionId;

        public string Label => "放烟花";

        public void Play(OverlayInteractFx fx, Vector2 from, Vector2 to)
        {
            if (fx != null)
            {
                fx.PlayFireworks(from);
            }
        }
    }
}
