namespace PSAICanvas {
public enum FillForeground { Other, Photoshop, Taskbar, Dialog }
public static class PlacementPolicy {
    public static bool CanPlace(FillForeground foreground,bool inputHeld,uint idleMilliseconds) {
        // Wait between strokes on the canvas. Input in another application
        // does not reset this delay, but held gestures and PS dialogs still block.
        return foreground!=FillForeground.Dialog && !inputHeld &&
            (foreground!=FillForeground.Photoshop || idleMilliseconds>=650);
    }
}
}
