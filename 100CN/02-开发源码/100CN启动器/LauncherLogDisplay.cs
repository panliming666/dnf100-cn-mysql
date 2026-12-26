// Pure display clipping after the caller has processed the text.
internal static class LauncherLogDisplay
{
    private const int Limit=1800;

    internal static string Clip(string text)
    {
        if(text.Length<=Limit)return text;
        int end=Limit;
        if(char.IsHighSurrogate(text[end-1])&&char.IsLowSurrogate(text[end]))end--;
        return text[..end]+"…";
    }
}
