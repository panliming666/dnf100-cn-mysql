internal readonly record struct GameState(string Phase, int Pid, bool Playing, int Grace)
{
    public bool ReadyAndIdle => Phase=="ready" && !Playing && Grace == 0 && Pid>0;
    public bool CanStart => Phase == "offline" && !Playing && Grace == 0;
    public bool CanStop => ReadyAndIdle;
    public bool CanPlay => ReadyAndIdle;
    public bool CanPrepare => CanStart || ReadyAndIdle;
    public bool CanNpk => !Playing && Grace == 0;
    public bool CanPvf => CanNpk && Phase == "offline";
}
