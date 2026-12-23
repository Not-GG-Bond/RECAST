namespace PSAICanvas {
public static class BuildInfo {
    public const string Version="1.3.5";
    public static string DisplayVersion { get { return Version; } }
    public static string Display(string version){ return version; }
}
}
