const int own = 10;
GameState ready = new("ready", own, false, 0);
GameState pending = new("pending", own, false, 0);
GameState stopping = new("stopping", own, false, 0);
GameState grace = new("ready", own, false, 3);
GameState unknown = new("unknown", 0, false, 0);
GameState offline = new("offline", 0, false, 0);
GameState playing = new("ready", own, true, 0);
GameState foreign = new("ready", 20, false, 0);
GameState legacy = new("legacy", own, false, 0);

var passed = 0;
async Task Case(string name, GameState[] states, string[] expected,
    Func<int,bool>? owns = null, Func<int,Task<bool>>? saved = null,
    Func<int,Task>? stop = null, bool close = true, int timeout = 5000,
    Type? error = null)
{
    List<string> calls = [];
    Queue<GameState> queue = new(states);
    Exception? actual = null;
    try
    {
        await SessionExit.Run(
            () => { calls.Add("close"); return Task.FromResult(close); },
            () => { calls.Add("read"); return queue.Dequeue(); },
            id => { calls.Add($"owns:{id}"); return owns?.Invoke(id) ?? id == own; },
            id => { calls.Add($"saved:{id}"); return saved?.Invoke(id) ?? Task.FromResult(true); },
            id => { calls.Add($"stop:{id}"); return stop?.Invoke(id) ?? Task.CompletedTask; },
            _ => calls.Add("report"), timeout, interval: 0);
    }
    catch(Exception e) { actual = e; }
    if(actual?.GetType() != error || !calls.SequenceEqual(expected) || queue.Count != 0)
        throw new InvalidOperationException(
            $"FAIL {name}: error={actual?.GetType().Name ?? "none"}, remaining={queue.Count}, calls={string.Join(",", calls)}; expected={string.Join(",", expected)}", actual);
    passed++;
    Console.WriteLine($"PASS {name}");
}

await Case("owned pending after save is retried before one stop",
    [ready, pending, ready, ready],
    ["close","read","owns:10","saved:10","read","owns:10","read","owns:10","saved:10","read","owns:10","report","stop:10"]);
await Case("owned stopping after save waits until process exits",
    [ready, stopping, offline],
    ["close","read","owns:10","saved:10","read","owns:10","read"]);
await Case("grace after save is retried with new save confirmation",
    [ready, grace, ready, ready],
    ["close","read","owns:10","saved:10","read","owns:10","read","owns:10","saved:10","read","owns:10","report","stop:10"]);
await Case("unknown PID after save waits until offline",
    [ready, unknown, offline],
    ["close","read","owns:10","saved:10","read","read"]);
await Case("active game after save is protected",
    [ready, playing], ["close","read","owns:10","saved:10","read"]);
await Case("another PID after save not stopped even if mock reports ownership",
    [ready, foreign], ["close","read","owns:10","saved:10","read"], owns: _ => true);
int ownChecks = 0;
await Case("ownership lost for same PID after save",
    [ready, ready], ["close","read","owns:10","saved:10","read","owns:10"], owns: _ => ++ownChecks == 1);
await Case("foreign service at entry is protected",
    [foreign], ["close","read","owns:20"]);
await Case("legacy service at entry is protected", [legacy], ["close","read"]);
await Case("client refuses close or cancels", [], ["close"], close: false, error: typeof(IOException));
await Case("transient after successful save times out without stopping",
    [ready, pending], ["close","read","owns:10","saved:10","read","owns:10"],
    timeout: 0, error: typeof(IOException));
await Case("unsaved roles at deadline retain service",
    [ready], ["close","read","owns:10","saved:10"], saved: _ => Task.FromResult(false), timeout: 0, error: typeof(IOException));
await Case("save exception is propagated without stopping", [ready],
    ["close","read","owns:10","saved:10"], saved: _ => Task.FromException<bool>(new IOException("synthetic read failure")), error: typeof(IOException));
await Case("save cancellation is propagated without stopping", [ready],
    ["close","read","owns:10","saved:10"],
    saved: _ => Task.FromCanceled<bool>(new CancellationToken(true)), error: typeof(TaskCanceledException));
await Case("stop failure is propagated, no duplicate stop", [ready, ready],
    ["close","read","owns:10","saved:10","read","owns:10","report","stop:10"],
    stop: _ => Task.FromException(new IOException("synthetic stop failure")), error: typeof(IOException));

Console.WriteLine($"PASS {passed} cases using production SessionExit and GameState (no processes, DB or GUI)");
