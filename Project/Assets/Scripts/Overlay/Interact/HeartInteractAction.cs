using UnityEngine;

namespace CrazyChat.Overlay.Interact
{
    public sealed class HeartInteractAction : IOverlayInteractAction
    {
        internal const string ActionId = "heart";
        public string Id => ActionId;
        public string Label => "发送爱心";

        public void Play(OverlayInteractFx fx, Vector2 from, Vector2 to)
        {
            if (fx != null) fx.PlayHeart(from);
        }
    }
}
