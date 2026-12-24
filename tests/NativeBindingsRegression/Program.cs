using System.Text;
using FreshRoot;

int checks=0;
void Check(bool condition,string label)
{
    if (!condition) throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
byte[] Frame(string text)=>NativeGameOptions.Counted(Encoding.ASCII.GetBytes(text));
const int id=11, other=12;
var none=new NativeGameOptions();
var first=Frame("ATTACK\t45\nJUMP\t46\n");
var saved=none.WithInput(198,id,first);
Check(!ReferenceEquals(saved,none) &&
    NativeCharacterOptions.CompleteBindingInput(first) &&
    saved.Character(id).Bindings!.AsSpan().SequenceEqual(first.AsSpan(4)), "valid native profile preserves exact bytes");
Check(ReferenceEquals(saved.WithInput(198,id,first),saved), "duplicate profile is a no-op");
var second=Frame("ATTACK\t11\n");
var both=saved.WithInput(198,other,second);
Check(both.Character(other).Bindings!.AsSpan().SequenceEqual(second.AsSpan(4)) &&
    both.Character(id).Bindings!.AsSpan().SequenceEqual(first.AsSpan(4)), "separate character profiles remain isolated");

foreach (string value in new[]{"x"," ","+","-","12x","0x20","1.5","1 2","12-3",""})
{
    var malformed=Frame("ATTACK\t"+value+"\n");
    Check(!NativeCharacterOptions.CompleteBindingInput(malformed) &&
          ReferenceEquals(both.WithInput(198,id,malformed),both) &&
          both.Character(id).Bindings!.AsSpan().SequenceEqual(first.AsSpan(4)),
          "non-decimal or absent key rejected without changing the saved profile: "+value);
}
foreach (string text in new[]{"ATTACK\t99","ATTACK\t99\nJUMP\t12","ATTACK\t\t45\n","\t45\n","ATTACK\t45\0\n"})
{
    var malformed=Frame(text);
    Check(!NativeCharacterOptions.CompleteBindingInput(malformed) &&
          ReferenceEquals(both.WithInput(198,id,malformed),both),
          "existing input framing, tab and terminator rejection retained: "+Convert.ToHexString(malformed));
}
var mismatch=Frame("ATTACK\t45\n");mismatch[0]++;
Check(!NativeCharacterOptions.CompleteBindingInput(mismatch) &&
      ReferenceEquals(both.WithInput(198,id,mismatch),both),"incorrect counted frame rejected");
foreach (string value in new[]{"0","-1","+45","00045"," 45 ","2147483648","99999999999999999999","45\r"})
{
    var body=Frame("ATTACK\t"+value+"\n");
    var changed=both.WithInput(198,id,body);
    Check(NativeCharacterOptions.CompleteBindingInput(body) && !ReferenceEquals(changed,both) &&
          changed.Character(id).Bindings!.AsSpan().SequenceEqual(body.AsSpan(4)) &&
          changed.Character(other).Bindings!.AsSpan().SequenceEqual(second.AsSpan(4)),
          "decimal syntax preserved without imposing guessed range: "+Convert.ToHexString(body));
    var ordinary=changed.Character(id).BindingMessage(0);
    var creator=changed.Character(id).BindingMessage(10);
    Check(ordinary[0]==0 && creator[0]==1 && ordinary.AsSpan(1).SequenceEqual(body) &&
          creator.AsSpan(1).SequenceEqual(body),"N440 uses existing profession map and exact counted value");
}
Check(ReferenceEquals(both.WithInput(198,null,first),both),"no character selection cannot change character bindings");
Check(both.Main==null && both.FirstPage==null && both.SecondPage==null && both.Flags==0,
    "pure binding plans do not modify unrelated account settings");
Console.WriteLine($"Native C198 binding text regression: {checks} assertions passed (actual parser and storage plan, no database/client).");
