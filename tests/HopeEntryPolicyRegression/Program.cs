using FreshRoot;

int assertions=0;
void Check(bool condition,string name)
{
    if(!condition)throw new InvalidOperationException("FAIL "+name);
    assertions++;
    Console.WriteLine("PASS "+name);
}

Check(HopeEntryPolicy.TryEnter(5,29,4,4,false,out var next) && next==(6,30),
    "ordinary entry charges one daily and weekly attempt");
Check(!HopeEntryPolicy.TryEnter(6,29,156,4,false,out next) && next==(6,29),
    "daily cap refuses the request without changing the counts");
Check(!HopeEntryPolicy.TryEnter(5,30,156,4,false,out next) && next==(5,30),
    "weekly cap refuses the request without changing the counts");
Check(HopeEntryPolicy.Remaining(6,30,false)==(0,0),
    "ordinary capped projection returns zero remaining");

Check(HopeEntryPolicy.TryEnter(6,30,4,4,true,out next) && next==(6,30),
    "unlimited admits at both caps but preserves the real usage");
Check(HopeEntryPolicy.Remaining(next.Daily,next.Weekly,true)==(6,30),
    "unlimited projection shows full remaining values");
Check(HopeEntryPolicy.Remaining(next.Daily,next.Weekly,false)==(0,0),
    "turning unlimited off restores real exhausted counts");
Check(!HopeEntryPolicy.TryEnter(next.Daily,next.Weekly,4,4,false,out var rejected) &&
    rejected==next,"turning unlimited off enforces the cap again");

Check(HopeEntryPolicy.TryEnter(5,29,156,4,true,out next) && next==(5,29),
    "unlimited does not consume non-exhausted attempts");
Check(HopeEntryPolicy.Remaining(next.Daily,next.Weekly,false)==(1,1),
    "normal remaining values are restored after unlimited admission");
Check(!HopeEntryPolicy.TryEnter(6,30,3,4,true,out next) && next==(6,30),
    "unlimited entries do not waive the fatigue gate");
Check(!HopeEntryPolicy.TryEnter(1,1,7,8,true,out next) && next==(1,1),
    "unlimited entries retain fatigue multiplier eligibility");
Check(HopeEntryPolicy.TryEnter(6,30,8,8,true,out next) && next==(6,30),
    "exact doubled fatigue payment requirement remains sufficient");
Check(HopeEntryPolicy.TryEnter(6,30,0,0,true,out next) && next==(6,30),
    "explicit zero-fatigue configuration remains distinct from unlimited entries");
Check(HopeEntryPolicy.Remaining(0,0,false)==(6,30) &&
    HopeEntryPolicy.Remaining(12,45,false)==(0,0),
    "count projection clamps to the original protocol range");

Console.WriteLine($"Operation Hope linked production policy: {assertions} assertions passed.");
