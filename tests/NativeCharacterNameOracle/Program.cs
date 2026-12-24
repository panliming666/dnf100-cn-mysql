using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using FreshRoot;

if(args.Length!=0)throw new InvalidOperationException("This is a pure synthetic name oracle: no account, database, or network arguments.");
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
var encoding=Encoding.GetEncoding(54936);
const BindingFlags privateStatic=BindingFlags.Static|BindingFlags.NonPublic;
var method=typeof(GameServer).GetMethod("TryDecodeClientName",privateStatic,null,
    [typeof(byte[]),typeof(int),typeof(int),typeof(int),typeof(string).MakeByRefType()],null)
    ?? throw new InvalidOperationException("Actual native name parser is unavailable");
var limit=(int)(typeof(GameServer).GetField("CharacterNameBytes",privateStatic)?.GetRawConstantValue()
    ?? throw new InvalidOperationException("Actual role name byte limit is unavailable"));
int checks=0;
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
Check(encoding.CodePage==54936&&method.IsStatic&&method.IsPrivate&&limit==12,
    "actual private native C5/C684 parser and .NET GB18030 twelve-byte limit");
string Hex(byte[] bytes)=>Convert.ToHexString(bytes);
string[] Scalars(string value)
{
    var result=new List<string>();
    foreach(var rune in value.EnumerateRunes())result.Add($"U+{rune.Value:X4}");
    return result.ToArray();
}
(bool Accepted,string Decoded) Parse(byte[] body,int offset,int size)
{
    object?[] parameters=[body,offset,size,limit,null];
    bool accepted=(bool)method.Invoke(null,parameters)!;
    return (accepted,(string)parameters[4]!);
}
var cases=new List<object>();
void Bytes(string label,byte[] body,int offset,int size,bool? expected=null,string? expectedText=null)
{
    var observed=Parse(body,offset,size);
    var reencoded=encoding.GetBytes(observed.Decoded);
    if(expected.HasValue)Check(observed.Accepted==expected.Value&&
        (!expected.Value||expectedText==null||observed.Decoded==expectedText),label);
    // Unknown or noncanonical encoded input remains a factual oracle row;
    // don't guess a WHATWG/GBK mapping or discard a failed decode's output.
    cases.Add(new{label,bodyHex=Hex(body),offset,size,accepted=observed.Accepted,
        decodedScalars=Scalars(observed.Decoded),reencodedHex=Hex(reencoded),
        validSegment=offset>=0&&size>=0&&offset<=body.Length&&size<=body.Length-offset,
        byteRoundtrip=offset>=0&&size>=0&&offset<=body.Length&&size<=body.Length-offset&&
            reencoded.AsSpan().SequenceEqual(body.AsSpan(offset,size))});
}
void Text(string label,string value,bool? expected=null,int? bytes=null)
{
    byte[] raw=encoding.GetBytes(value);
    if(bytes.HasValue)Check(raw.Length==bytes.Value,label+" original encoded byte length");
    Bytes(label,raw,0,raw.Length,expected,expected==true?value:null);
}
Bytes("empty",[],0,0,false);
Text("ascii-one","A",true,1);
Text("ascii-twelve","AbCd1234xyZ9",true,12);
Text("ascii-thirteen","AbCd1234xyZ90",false,13);
Text("six-gbk-han","角色名称测试",true,12);
Text("seven-gbk-han","角色名称测试甲",false,14);
const string rare="\U00020000";
Text("supplementary-cjk-one",rare,true,4);
Text("supplementary-cjk-three",rare+rare+rare,true,12);
Text("supplementary-cjk-four",rare+rare+rare+rare,false,16);
Text("mixed-han-twelve","甲"+rare+"乙"+rare,true,12);
Text("mixed-han-thirteen","甲"+rare+"乙"+rare+"A",false,13);
Text("leading-trailing-ascii-space"," A ",true,3);
Text("embedded-ascii-space","甲 A 乙",true,7);
Text("only-ascii-space","  ",false,2);
Text("only-ideographic-space","\u3000",false,2);
Text("embedded-ideographic-space","甲\u3000乙",true,6);
Text("nul-control","甲\0乙",false,5);
Text("tab-control","\tA",false,2);
Text("del-control","A\u007F",false,2);
Text("c1-control","甲\u0085乙",false);
Text("fullwidth-latin","\uFF21\uFF42",true);
Text("precomposed-latin","\u00E9",true);
Text("decomposed-latin","e\u0301",true);
Text("euro-scalar","\u20AC");
Text("format-bom","\uFEFF");
Text("zero-width-format","\u200B");
Text("replacement-scalar","\uFFFD");
Bytes("malformed-lone-lead",[0x81],0,1,false);
Bytes("malformed-truncated-four",[0x81,0x30,0x81],0,3,false);
Bytes("malformed-invalid-trail",[0x81,0x7F],0,2,false);
Bytes("malformed-invalid-third",[0x81,0x30,0x80,0x30],0,4,false);
Bytes("single-80-runtime",[0x80],0,1);
Bytes("single-ff-runtime",[0xFF],0,1);
Bytes("double-a140-runtime",[0xA1,0x40],0,2);
Bytes("four-81308130-runtime",[0x81,0x30,0x81,0x30],0,4);
var part=encoding.GetBytes("甲A");
byte[] padded=[0xFF,0x00,..part,0xFF];
Bytes("framed-segment-exact",padded,2,part.Length,true,"甲A");
Bytes("framed-segment-too-long",padded,2,padded.Length,false);
Bytes("negative-size",padded,2,-1,false);

var comparisons=new List<object>();
void Compare(string label,string left,string right,bool? expected=null)
{
    bool equal=string.Equals(left,right,StringComparison.OrdinalIgnoreCase);
    bool reverse=string.Equals(right,left,StringComparison.OrdinalIgnoreCase);
    if(expected.HasValue)Check(equal==expected.Value&&reverse==equal,label);
    else Check(reverse==equal,label+" symmetric runtime oracle");
    var l=encoding.GetBytes(left);var r=encoding.GetBytes(right);
    var lp=Parse(l,0,l.Length);var rp=Parse(r,0,r.Length);
    comparisons.Add(new{label,leftScalars=Scalars(left),rightScalars=Scalars(right),
        leftHex=Hex(l),rightHex=Hex(r),leftExactName=lp.Accepted&&lp.Decoded==left,
        rightExactName=rp.Accepted&&rp.Decoded==right,ordinalIgnoreCase=equal});
}
Compare("ascii-case","AbC","aBc",true);
Compare("han-identical","角色甲","角色甲",true);
Compare("han-distinct","角色甲","角色乙",false);
Compare("space-prefix-distinct"," A","A",false);
Compare("space-suffix-distinct","A ","A",false);
Compare("spacing-preserved"," A "," a ",true);
Compare("fullwidth-vs-ascii","\uFF21","A",false);
Compare("canonical-normalization-not-applied","\u00E9","e\u0301",false);
Compare("sharp-s-not-expanded","\u00DF","SS",false);
Compare("supplementary-cjk-identical",rare,rare,true);
Compare("supplementary-cjk-distinct",rare,"\U00020001",false);
Compare("fullwidth-case-runtime","\uFF21","\uFF41");
Compare("accent-case-runtime","\u00E9","\u00C9");
Compare("sharp-s-capital-runtime","\u00DF","\u1E9E");
Compare("latin-i-dotless-runtime","I","\u0131");
Compare("latin-i-dotted-runtime","i","\u0130");
Compare("greek-sigma-runtime","\u03A3","\u03C3");
Compare("greek-final-sigma-runtime","\u03C2","\u03C3");
Compare("kelvin-runtime","K","\u212A");
Compare("long-s-runtime","S","\u017F");
Compare("deseret-supplementary-case-runtime","\U00010400","\U00010428");

// All literals are purpose-built examples, not account names or records.
// Emit one versioned compact data line for the Rust agent to read back from
// actual .NET CI. This finite sample does not certify all GB18030 mappings.
var oracle=new{
    schema="cn100-character-name-oracle-v1",
    parserSource="GameServer.Adventure.cs:f4602c3235c095c9bfbf403729af6dbd4a286306",
    compareSource="CharStore.cs:a18d884c9a224753b3c6bc0590763603508033bf",
    runtime=RuntimeInformation.FrameworkDescription,
    platform=RuntimeInformation.OSDescription,
    architecture=RuntimeInformation.ProcessArchitecture.ToString(),
    encoding=new{encoding.CodePage,encoding.WebName,encoding.EncodingName,
        encoderFallback=encoding.EncoderFallback.GetType().Name,decoderFallback=encoding.DecoderFallback.GetType().Name},
    limitBytes=limit,cases,comparisons
};
Console.WriteLine("CN100_NAME_ORACLE_JSON "+JsonSerializer.Serialize(oracle));
Console.WriteLine($"Native character name oracle: {checks} pure assertions; {cases.Count} synthetic byte cases and {comparisons.Count} comparison pairs (finite sample, no accounts or client).");
