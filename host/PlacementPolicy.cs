namespace PSAICanvas {
public enum FillForeground { Other, Photoshop, Taskbar, Dialog }
public static class PlacementPolicy {
    public const int PollMilliseconds=150;
    public const uint StrokeGap=650;
    public static bool CrossCanvas(uint idle, bool sameInput, bool sameForeground, bool held){
        return idle>=2500 && sameInput && sameForeground && !held;
    }
    public static bool CanPlace(FillForeground foreground,bool inputHeld,uint idleMilliseconds) {
        // Other applications also require a stable window and input stamp at dispatch.
        return !inputHeld && ((foreground==FillForeground.Other && idleMilliseconds>=2500) || foreground==FillForeground.Taskbar ||
            (foreground==FillForeground.Photoshop && idleMilliseconds>=StrokeGap));
    }
}
}
