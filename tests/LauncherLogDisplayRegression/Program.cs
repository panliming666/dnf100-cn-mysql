int assertions=0;
void Check(bool condition,string label)
{
    if(!condition)throw new InvalidOperationException("FAIL "+label);
    assertions++;
    Console.WriteLine("PASS "+label);
}

string ordinary=new('a',1800);
Check(LauncherLogDisplay.Clip("")=="","empty text unchanged");
Check(LauncherLogDisplay.Clip("短文本")=="短文本","short text unchanged");
Check(LauncherLogDisplay.Clip(ordinary)==ordinary,"exact display limit unchanged");
Check(LauncherLogDisplay.Clip(ordinary+"b")==ordinary+"…","ordinary text clipped at original limit");
string chinese=new('中',1800);
Check(LauncherLogDisplay.Clip(chinese+"文")==chinese+"…","ordinary Chinese characters preserve original display boundary");

// This is the single old source expression at the pinned revision,
// not a copy of the new production function.
string crossing=new string('a',1799)+"\U0001F642"+"b";
string oldExpression=crossing[..1800]+"…";
Check(char.IsHighSurrogate(oldExpression[^2])&&!char.IsLowSurrogate(oldExpression[^1]),
    "old slice expression demonstrably splits a surrogate pair");
string actual=LauncherLogDisplay.Clip(crossing);
Check(actual==new string('a',1799)+"…"&&!char.IsSurrogate(actual[^2]),
    "production clip excludes both halves of a split character");

string fitting=new string('a',1798)+"\U0001F642";
Check(fitting.Length==1800&&LauncherLogDisplay.Clip(fitting)==fitting,
    "complete non-BMP character exactly at limit is unchanged");
Check(LauncherLogDisplay.Clip(fitting+"b")==fitting+"…"&&char.IsSurrogatePair(fitting[^2],fitting[^1]),
    "complete non-BMP character before cut is retained");
string after=ordinary+"\U0001F642"+"b";
Check(LauncherLogDisplay.Clip(after)==ordinary+"…",
    "complete non-BMP character after cut is omitted");

Console.WriteLine($"LAUNCHER_LOG_UNICODE_CLIP_REGRESSION_PASS {assertions} assertions");
