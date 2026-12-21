using System.Collections.Generic;

namespace CrazyChat.Overlay.Interact
{
    /// <summary>
    /// 互动动作注册表。以后加玩法：实现 IOverlayInteractAction，并在此登记一行。
    /// </summary>
    public static class OverlayInteractCatalog
    {
        // 按住「交互」时从上到下排列，接收端用同一份目录按 ID 查找。
        static readonly IOverlayInteractAction[] Actions =
        {
            new FireworksInteractAction(),
            new TomatoInteractAction(),
            new SnowballInteractAction(),
            new HeartInteractAction(),
            new GhostInteractAction()
        };

        public static IReadOnlyList<IOverlayInteractAction> All => Actions;

        // 独立的本机测试按钮不占用选择器的动作行。
        public static readonly TestMessageInteractAction TestMessage = new TestMessageInteractAction();

        public static bool TryGet(string id, out IOverlayInteractAction action)
        {
            for (var i = 0; i < Actions.Length; i++)
            {
                if (Actions[i].Id == id)
                {
                    action = Actions[i];
                    return true;
                }
            }

            action = null;
            return false;
        }
    }
}
