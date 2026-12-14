namespace CrazyChat.Overlay.Interact
{
    /// <summary>
    /// 通道 2 只同步一次敲击。键码留在本机，接收方自己选择图标。
    /// </summary>
    public static class OverlayTapSync
    {
        const string Prefix = "tap|";
        public const string Payload = Prefix + "i";

        public static bool IsTap(string actionId)
        {
            if (actionId == Payload) return true;

            // 兼容旧版 tap|i|vk 和 tap|effect|vk，忽略附带的键码。
            if (actionId == null || !actionId.StartsWith(Prefix, System.StringComparison.Ordinal)) return false;
            var separator = actionId.IndexOf('|', Prefix.Length);
            return separator > Prefix.Length && separator < actionId.Length - 1;
        }
    }
}
