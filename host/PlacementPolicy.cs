namespace PSAICanvas {
public enum FillForeground { Other, Photoshop, Taskbar, Dialog }
public static class PlacementPolicy {
    public static bool CrossCanvas(uint idle, bool sameInput, bool sameForeground, bool held){
        return idle>=2500 && sameInput && sameForeground && !held;
    }
    public static bool CanPlace(FillForeground foreground,bool inputHeld,uint idleMilliseconds) {
        // A background COM call can bring Photoshop in front of another app.
        return !inputHeld && (foreground==FillForeground.Taskbar ||
            (foreground==FillForeground.Photoshop && idleMilliseconds>=650));
    }
}
}
