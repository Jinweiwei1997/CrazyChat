using UnityEngine;

namespace CrazyChat.Overlay.Interact
{
    public sealed class GhostInteractAction : IOverlayInteractAction
    {
        internal const string ActionId = "ghost";
        public string Id => ActionId;
        public string Label => "骷髅幽灵";

        public void Play(OverlayInteractFx fx, Vector2 from, Vector2 to)
        {
            if (fx != null) fx.PlayGhost();
        }
    }
}
