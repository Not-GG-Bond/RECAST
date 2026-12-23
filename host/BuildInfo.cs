namespace PSAICanvas {
public static class BuildInfo {
    public const string Version="1.2.12";
    public static string DisplayVersion { get { return Version; } }
    public static string Display(string version){ return version; }
}
}
