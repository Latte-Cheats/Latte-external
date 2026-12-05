internal static class LiveMovement
{
    internal static void Run(ulong expectedPlace)
    {
        LiveSpeed.Run(expectedPlace);
        LiveNoclip.Run(expectedPlace);
    }
}
