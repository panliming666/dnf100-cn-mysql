using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if(args.Length==0)
{
    NativeNameOracle.Smoke();
    return;
}
if(args is not ["--exhaustive"] && args is not ["--exhaustive","--emit-chunks"])
    throw new InvalidOperationException("Use no arguments, or --exhaustive [--emit-chunks].");
new NativeNameOracle().Generate(args.Length==2);

internal sealed class NativeNameOracle
{
    private const int ScalarLimit=0x110000,ScalarCount=1112064,SingleCount=256,DoubleCount=23940,
        PointerCount=1587600,DoubleBase=SingleCount,FourBase=SingleCount+DoubleCount,
        HeaderLength=80,FlagBytes=8192,MaxBytes=1024*1024,MaxRanges=8192,MaxPairs=65536;
    private const string BaseCommit="45c99a6c07475fcc36c9157c133e14369557c77c";
    private readonly Encoding encoding;
    private readonly Stopwatch timer=Stopwatch.StartNew();
    private readonly int[] singles=new int[SingleCount],doubles=new int[DoubleCount],
        fours=new int[PointerCount],forward=new int[ScalarLimit];
    private readonly byte[] white=new byte[FlagBytes],control=new byte[FlagBytes];
    private readonly List<(int Scalar,int Rep)> pairs=new();
    private readonly List<(int Pointer,int Length,int Scalar)> ranges=new();
    private readonly Dictionary<string,int> representatives=new(ScalarCount,StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int,List<int>> groups=new();
    private readonly Dictionary<int,int> sparse=new();
    private readonly char[] original=new char[2],decoded=new char[16];
    private readonly byte[] encoded=new byte[32],raw=new byte[4],reencoded=new byte[64],composition=new byte[64];
    private int scanned=0,success=0,probeSingle=0,probeDouble=0,probeFour=0,probeCanonical=0,probeMulti=0,
        probeRejected=0,casePairChecks=0,contextChecks=0;
    private string reverseDigest="";
    private static void Require(bool condition,string message)
    {
        if(!condition)throw new InvalidDataException(message);
    }
    private static string Hash(ReadOnlySpan<byte> data)=>Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    private static bool Scalar(int cp)=>cp>=0&&cp<ScalarLimit&&cp is not (>=0xD800 and <=0xDFFF);
    private static int Width(int cp)=>cp<0x10000?1:2;
    private static string ScalarString(int cp)=>new Rune(cp).ToString();
    private static Encoding CodePage()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var enc=Encoding.GetEncoding(54936);
        Require(enc.CodePage==54936,"Actual .NET CP54936 encoding is required");
        return enc;
    }
    internal NativeNameOracle()
    {
        encoding=CodePage();
        Array.Fill(singles,-1);Array.Fill(doubles,-1);Array.Fill(fours,-1);Array.Fill(forward,-1);
    }
    private void TimeCheck(int n)
    {
        if((n&16383)==0&&timer.Elapsed>TimeSpan.FromMinutes(3))
            throw new TimeoutException("Bounded synthetic exhaustive oracle exceeded three minutes");
    }
    // NNC1 grammar indexes. Only canonical byte tokens are recorded. A
    // negative token here is not a guess about decoder fallback.
    private static int Token(ReadOnlySpan<byte> b)
    {
        if(b.Length==1)return b[0];
        if(b.Length==2&&b[0] is >=0x81 and <=0xFE)
        {
            int t=b[1] switch {>=0x40 and <=0x7E=>b[1]-0x40,>=0x80 and <=0xFE=>b[1]-0x80+63,_=>-1};
            if(t>=0)return DoubleBase+(b[0]-0x81)*190+t;
        }
        if(b.Length==4&&b[0] is >=0x81 and <=0xFE&&b[1] is >=0x30 and <=0x39&&
            b[2] is >=0x81 and <=0xFE&&b[3] is >=0x30 and <=0x39)
            return FourBase+(((b[0]-0x81)*10+b[1]-0x30)*126+(b[2]-0x81))*10+b[3]-0x30;
        return -1;
    }
    private static int PutToken(int token,Span<byte> b)
    {
        Require(token>=0&&token<FourBase+PointerCount,"Invalid canonical token index");
        if(token<DoubleBase){b[0]=(byte)token;return 1;}
        if(token<FourBase)
        {
            int n=token-DoubleBase,t=n%190;b[0]=(byte)(0x81+n/190);
            b[1]=(byte)(t<63?0x40+t:0x80+t-63);return 2;
        }
        int p=token-FourBase;
        b[3]=(byte)(0x30+p%10);p/=10;
        b[2]=(byte)(0x81+p%126);p/=126;
        b[1]=(byte)(0x30+p%10);p/=10;
        b[0]=(byte)(0x81+p);return 4;
    }
    private int Reverse(int token)=> token<DoubleBase?singles[token]:
        token<FourBase?doubles[token-DoubleBase]:fours[token-FourBase];
    private void SetReverse(int token,int cp)
    {
        Require(Reverse(token)==-1,"Duplicate canonical byte token");
        if(token<DoubleBase)singles[token]=cp;
        else if(token<FourBase)doubles[token-DoubleBase]=cp;
        else fours[token-FourBase]=cp;
    }
    private static uint[] CrcTable()
    {
        var table=new uint[256];
        for(uint i=0;i<256;i++)
        {
            uint value=i;
            for(int bit=0;bit<8;bit++)value=(value>>1)^((value&1)!=0?0xEDB88320u:0u);
            table[i]=value;
        }
        return table;
    }
    private static uint CRC(ReadOnlySpan<byte> b)
    {
        var table=CrcTable();uint crc=uint.MaxValue;
        foreach(byte item in b)crc=(crc>>8)^table[(int)((crc^item)&255)];
        return ~crc;
    }
    internal static void Smoke()
    {
        var enc=CodePage();
        Require(CRC("123456789"u8)==0xCBF43926,"IEEE CRC32 smoke");
        Span<byte> bytes=stackalloc byte[4];
        foreach(int token in new[]{0,255,DoubleBase,DoubleBase+DoubleCount-1,FourBase,FourBase+PointerCount-1})
        {
            int n=PutToken(token,bytes);
            Require(Token(bytes[..n])==token,"NNC1 pointer edge smoke");
        }
        foreach(string value in new[]{"A","角色","\U00020000"})
        {
            byte[] b=enc.GetBytes(value);
            Require(enc.GetString(b)==value,"Codepage roundtrip smoke");
        }
        Require(string.Equals("A","a",StringComparison.OrdinalIgnoreCase)&&
            !string.Equals("A","Ａ",StringComparison.OrdinalIgnoreCase),"Original ordinal comparison smoke");
        Console.WriteLine("PASS NNC1 exhaustive oracle smoke (no output files, no accounts)");
    }
    private void Forward()
    {
        for(int cp=0;cp<ScalarLimit;cp++)
        {
            TimeCheck(cp);
            if(!Scalar(cp))continue;
            scanned++;
            var rune=new Rune(cp);
            int n=rune.EncodeToUtf16(original);
            int width=encoding.GetBytes(original.AsSpan(0,n),encoded);
            int count=encoding.GetChars(encoded.AsSpan(0,width),decoded);
            // The name parser accepts only exact decoding followed by exact
            // re-encoding. Forward canonical single-scalars must be bijective.
            if(n==count&&original.AsSpan(0,n).SequenceEqual(decoded.AsSpan(0,count)))
            {
                int key=Token(encoded.AsSpan(0,width));
                Require(key>=0&&key<FourBase+PointerCount,"Forward exact scalar has unsupported canonical token grammar U+"+cp.ToString("X"));
                SetReverse(key,cp);forward[cp]=key;success++;
            }
            string value=new string(original,0,n);
            if(representatives.TryGetValue(value,out int rep))
            {
                Require(rep<cp&&Width(rep)==n&&StringComparer.OrdinalIgnoreCase.Equals(ScalarString(rep),value),
                    "Invalid ordinal representative width / real comparer result");
                Require(sparse.TryAdd(cp,rep),"Duplicate sparse ordinal key");
                pairs.Add((cp,rep));
                if(!groups.TryGetValue(rep,out var group))groups[rep]=group=new(){rep};
                group.Add(cp);
            }
            else representatives.Add(value,cp);
        }
        Require(scanned==ScalarCount&&success>0&&representatives.Count==scanned-pairs.Count&&pairs.Count<=MaxPairs,
            "Scalar scan, canonical forward count, or ordinal mapping exceeds approved profile");
    }
    private void Probe(int width,int key,IncrementalHash digest)
    {
        int count=encoding.GetChars(raw.AsSpan(0,width),decoded);
        int length=encoding.GetBytes(decoded.AsSpan(0,count),reencoded);
        bool exact=length==width&&raw.AsSpan(0,width).SequenceEqual(reencoded.AsSpan(0,length));
        byte outcome=0;
        if(exact)
        {
            Require(count>0,"Exact token decoded to empty string");
            var status=Rune.DecodeFromUtf16(decoded.AsSpan(0,count),out var rune,out int used);
            Require(status==OperationStatus.Done,"Exact decoded byte sequence is not scalar UTF16");
            if(used==count)
            {
                Require(key>=0&&Reverse(key)==rune.Value&&forward[rune.Value]==key,
                    "Reverse single-scalar oracle disagrees with canonical encoding");
                probeCanonical++;outcome=1;
            }
            else
            {
                // A non-token 2B sequence (such as ASCII+ASCII) may be a
                // valid string. Verify composition, never store it as a token.
                Require(key<0,"A syntactically valid token decoded to multiple canonical scalars");
                int at=0,bytes=0;
                while(at<count)
                {
                    var next=Rune.DecodeFromUtf16(decoded.AsSpan(at,count-at),out var item,out int consumed);
                    Require(next==OperationStatus.Done&&forward[item.Value]>=0,"Noncanonical scalar in exact multi-token sequence");
                    bytes+=PutToken(forward[item.Value],composition.AsSpan(bytes));at+=consumed;
                }
                Require(bytes==width&&composition.AsSpan(0,bytes).SequenceEqual(raw.AsSpan(0,width)),
                    "Reverse multi-token composition mismatch");
                probeMulti++;outcome=2;
            }
        }
        else
        {
            if(key>=0)Require(Reverse(key)==-1,"Noncanonical reverse candidate unexpectedly in canonical map");
            probeRejected++;
        }
        // Stable digest documents actual reverse evaluation order and output.
        // Record width/raw, decoded UTF16LE count+units, reencoded count/bytes,
        // outcome (0:fail roundtrip, 1:canonical token, 2:composed string).
        // This digest is not .NET's randomized hash or a name ordering key.
        Span<byte> record=stackalloc byte[128];int i=0;
        record[i++]=(byte)width;raw.AsSpan(0,width).CopyTo(record[i..]);i+=width;
        record[i++]=(byte)count;
        for(int j=0;j<count;j++){BinaryPrimitives.WriteUInt16LittleEndian(record[i..],decoded[j]);i+=2;}
        record[i++]=(byte)length;reencoded.AsSpan(0,length).CopyTo(record[i..]);i+=length;record[i++]=outcome;
        digest.AppendData(record[..i]);
    }
    private void ReverseAll()
    {
        using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for(int i=0;i<SingleCount;i++)
        {raw[0]=(byte)i;Probe(1,i,digest);probeSingle++;}
        // All two-byte inputs, including invalid grammar and concatenated
        // single-byte names. Only single-scalar grammar tokens enter NNC1.
        for(int i=0;i<65536;i++)
        {
            TimeCheck(i);raw[0]=(byte)(i>>8);raw[1]=(byte)i;
            Probe(2,Token(raw.AsSpan(0,2)),digest);probeDouble++;
        }
        for(int p=0;p<PointerCount;p++)
        {
            TimeCheck(p);int key=FourBase+p;
            Require(PutToken(key,raw)==4,"Four-byte pointer length");
            Probe(4,key,digest);probeFour++;
        }
        reverseDigest=Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant();
        Require(probeSingle==256&&probeDouble==65536&&probeFour==PointerCount&&probeCanonical==success&&
            probeCanonical+probeMulti+probeRejected==probeSingle+probeDouble+probeFour,
            "Reverse smokes/counts disagree with complete scalar map");
        for(int p=0;p<PointerCount;p++)
        {
            int cp=fours[p];if(cp<0)continue;
            if(ranges.Count>0)
            {
                var old=ranges[^1];
                if(old.Pointer+old.Length==p&&old.Scalar+old.Length==cp)
                {ranges[^1]=(old.Pointer,old.Length+1,old.Scalar);continue;}
            }
            ranges.Add((p,1,cp));
        }
        Require(ranges.Count>0&&ranges.Count<=MaxRanges,"Four-byte maximal ranges out of bounds");
        for(int i=0;i<ranges.Count;i++)
        {
            var r=ranges[i];int end=checked(r.Scalar+r.Length);
            Require(r.Length>0&&r.Pointer>=0&&r.Pointer+r.Length<=PointerCount&&Scalar(r.Scalar)&&Scalar(end-1)&&
                !(r.Scalar<0xD800&&end>0xD800),"Four-byte range out of bounds or crossing surrogate gap");
            if(i>0)
            {
                var prior=ranges[i-1];
                Require(prior.Pointer+prior.Length<=r.Pointer&&
                    !(prior.Pointer+prior.Length==r.Pointer&&prior.Scalar+prior.Length==r.Scalar),
                    "Four-byte ranges not sorted, nonoverlapping and maximal");
            }
        }
    }
    private string OrdinalKey(string text)
    {
        var mapped=new StringBuilder();
        foreach(var rune in text.EnumerateRunes())
            mapped.Append(ScalarString(sparse.GetValueOrDefault(rune.Value,rune.Value)));
        return mapped.ToString();
    }
    private void CaseAndFlags()
    {
        for(int u=0;u<=char.MaxValue;u++)
        {
            char c=(char)u;byte bit=(byte)(1<<(u&7));
            if(char.IsWhiteSpace(c))white[u>>3]|=bit;
            if(char.IsControl(c))control[u>>3]|=bit;
        }
        Require(pairs.SequenceEqual(pairs.OrderBy(p=>p.Scalar))&&pairs.All(p=>p.Rep<p.Scalar&&
            Scalar(p.Scalar)&&Scalar(p.Rep)&&Width(p.Scalar)==Width(p.Rep)&&!sparse.ContainsKey(p.Rep)),
            "Invalid sparse case representative");
        // Reinsert every representative under the actual comparer, using the
        // already allocated strings. No platform-independent or randomized
        // comparer hash is stored. Validate equivalence contract and all pairs
        // in every nontrivial class, not a million-squared comparison.
        var seen=new HashSet<string>(representatives.Count,StringComparer.OrdinalIgnoreCase);
        int index=0;
        foreach(var item in representatives)
        {
            TimeCheck(index++);
            Require(seen.Add(item.Key)&&!sparse.ContainsKey(item.Value),"Nonunique ordinal representative");
        }
        Require(seen.Count==scanned-pairs.Count,"Ordinal class count mismatch");
        foreach(var (rep,items) in groups)
        {
            Require(items[0]==rep&&items.All(cp=>cp>=rep),"Ordinal class representative is not minimum scalar");
            foreach(int a in items)foreach(int b in items)
            {
                string left=ScalarString(a),right=ScalarString(b);
                Require(StringComparer.OrdinalIgnoreCase.Equals(left,right)&&
                    StringComparer.OrdinalIgnoreCase.GetHashCode(left)==StringComparer.OrdinalIgnoreCase.GetHashCode(right)&&
                    Width(a)==Width(b),"Actual ordinal class pair disagrees");
                casePairChecks++;
                foreach((string pre,string suffix) in new[]{("A",""),("甲","x"),("","\U00020000"),(" A","乙\U00010400")})
                {
                    string x=pre+left+suffix,y=pre+right+suffix;
                    Require(string.Equals(x,y,StringComparison.OrdinalIgnoreCase)&&OrdinalKey(x)==OrdinalKey(y),
                        "Actual multi-character context disagrees with scalar equivalence key");
                    contextChecks++;
                }
            }
        }
        foreach(var (left,right) in new[]{("Ab甲","aB甲"),("甲","乙"),("A ","A"),("Ａ","A"),("é","e\u0301"),("ß","SS"),
            ("\U00010400甲","\U00010428甲"),("甲\U00020000","甲\U00020001"),("Σ","ς"),("i","İ")})
        {
            Require(string.Equals(left,right,StringComparison.OrdinalIgnoreCase)==(OrdinalKey(left)==OrdinalKey(right)),
                "Actual finite adversarial multi-scalar ordinal comparison disagrees");
            contextChecks++;
        }
        Require((white[0x20>>3]&(1<<(0x20&7)))!=0&&(control[0] & 1)!=0,
            "Actual UTF16 flag sanity");
    }
    private static object Fingerprint(Assembly assembly)
    {
        string path=assembly.Location;
        Require(!string.IsNullOrEmpty(path)&&File.Exists(path),"Actual runtime assembly file unavailable");
        var info=new FileInfo(path);Require(info.Length is >0 and <=64*1024*1024,"Runtime assembly size outside bounded profile");
        using var stream=info.OpenRead();
        return new{name=assembly.GetName().Name,version=assembly.GetName().Version?.ToString(),
            mvid=assembly.ManifestModule.ModuleVersionId.ToString("D"),bytes=info.Length,
            sha256=Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant()};
    }
    private static (string Version,object[] Libraries) LoadedIcu()
    {
        // This is the synthetic CI process's own mapped libraries, not
        // installed package guesses or a scan of the user's computer.
        var paths=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(string line in File.ReadLines("/proc/self/maps"))
        {
            int at=line.IndexOf('/');if(at<0)continue;
            string path=line[at..].Trim();string name=Path.GetFileName(path);
            if(name.StartsWith("libicuuc.so.",StringComparison.Ordinal)||
               name.StartsWith("libicui18n.so.",StringComparison.Ordinal)||
               name.StartsWith("libicudata.so.",StringComparison.Ordinal)||
               name=="libSystem.Globalization.Native.so")
            {
                Require(!path.EndsWith(" (deleted)",StringComparison.Ordinal)&&File.Exists(path),"Actual loaded globalization library missing");
                if(paths.TryGetValue(name,out var prior))Require(prior==path,"Ambiguous loaded globalization module name");
                else paths.Add(name,path);
            }
        }
        string[] prefixes=["libicuuc.so.","libicui18n.so.","libicudata.so."];
        var versions=new List<string>();
        foreach(string prefix in prefixes)
        {
            var matches=paths.Keys.Where(n=>n.StartsWith(prefix,StringComparison.Ordinal)).ToArray();
            Require(matches.Length==1,"Actual loaded ICU library is absent or ambiguous: "+prefix);
            string version=matches[0][prefix.Length..];
            Require(version.Length>0&&version.Split('.').All(part=>part.Length>0&&part.All(char.IsAsciiDigit)),
                "Actual ICU library version suffix is not numeric");
            versions.Add(version);
        }
        Require(versions.Distinct(StringComparer.Ordinal).Count()==1,
            "Actual loaded ICU uc/i18n/data libraries have different versions");
        var result=new List<object>();
        foreach(var (name,path) in paths)
        {
            var info=new FileInfo(path);Require(info.Length is >0 and <=64*1024*1024,"ICU module exceeds bounded profile");
            using var stream=info.OpenRead();
            result.Add(new{name,bytes=info.Length,sha256=Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant()});
        }
        return (versions[0],result.ToArray());
    }
    private byte[] Profile()
    {
        Require(RuntimeInformation.IsOSPlatform(OSPlatform.Linux)&&RuntimeInformation.ProcessArchitecture==Architecture.X64&&
            RuntimeInformation.FrameworkDescription==".NET 10.0.16"&&Environment.Version.Major==10&&
            Environment.Version.Minor==0&&Environment.Version.Build==16,
            "Only the actual Linux X64 .NET 10.0.16 oracle profile is supported");
        var mode=typeof(CultureInfo).Assembly.GetType("System.Globalization.GlobalizationMode");
        const BindingFlags flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        bool invariant=mode?.GetProperty("Invariant",flags)?.GetValue(null) is bool value
            ? value : throw new InvalidDataException("Actual globalization mode is unavailable: Invariant");
        Require(!invariant,"The exhaustive artifact requires actual non-invariant mode");
        // Pinned official dotnet/runtime v10.0.16 GlobalizationMode.Unix.cs
        // e35168cbd5f75ffff71dd4c20c9034e4e41bd0f2 L56 has a constant UseNls
        // false on Unix. The tested binary did not expose that property.
        // The exact reflection result is recorded; it is not inferred as an
        // observed false value or a particular compiler/trimming cause.
        var nlsProperty=mode?.GetProperty("UseNls",flags);
        var nlsGetter=mode?.GetMethod("get_UseNls",flags,null,Type.EmptyTypes,null);
        bool? nlsObserved=null;
        if(nlsProperty!=null)
            nlsObserved=nlsProperty.GetValue(null) is bool propertyValue ? propertyValue :
                throw new InvalidDataException("Actual UseNls property is not Boolean");
        else if(nlsGetter!=null)
            nlsObserved=nlsGetter.Invoke(null,null) is bool getterValue ? getterValue :
                throw new InvalidDataException("Actual UseNls getter is not Boolean");
        Require(nlsObserved!=true,"The exhaustive artifact cannot use Windows NLS");
        // Actual non-ASCII comparison and sort version exercise CompareInfo.
        // The Linux source's non-invariant path loads ICU (or fails); Ordinal.cs
        // b9ed56a9fb06a4dab8c2f58b286baa38999c4d00 L68–78 then selects
        // OrdinalCasing. Check real casing outputs from our previous verified
        // .NET 10.0.16 Linux finite oracle, independent of guessed fold rules.
        var compare=CultureInfo.GetCultureInfo("en-US").CompareInfo;
        var sort=compare.Version;
        Require(compare.Compare("é","É",CompareOptions.IgnoreCase)==0&&sort.FullVersion>0&&sort.SortId!=Guid.Empty,
            "Actual ICU sort version or non-ASCII culture comparison not verified");
        Require(StringComparer.OrdinalIgnoreCase.Equals("Σ","ς")&&
            StringComparer.OrdinalIgnoreCase.Equals("\U00010400","\U00010428")&&
            !StringComparer.OrdinalIgnoreCase.Equals("K","\u212A")&&
            !StringComparer.OrdinalIgnoreCase.Equals("S","\u017F"),
            "Actual ordinal casing probes differ from verified Linux ICU profile");
        // Require the versioned ICU implementation actually loaded in this
        // process, not an installed library or a mere globalization default.
        var (icuVersion,libs)=LoadedIcu();
        var profile=new{schema="NNC1-profile-v1",runtime=RuntimeInformation.FrameworkDescription,
            runtimeVersion=Environment.Version.ToString(),os=RuntimeInformation.OSDescription,
            architecture=RuntimeInformation.ProcessArchitecture.ToString(),
            globalizationMode=new{invariant,useNlsObserved=nlsObserved,useNlsPropertyPresent=nlsProperty!=null,
                useNlsGetterPresent=nlsGetter!=null,
                useNlsEvidence=nlsObserved.HasValue?"reflected runtime value; verified Unix source":"reflection absent in this Linux binary; verified Unix source constant false",
                unixModeSource="dotnet/runtime v10.0.16 GlobalizationMode.Unix.cs:e35168cbd5f75ffff71dd4c20c9034e4e41bd0f2",
                ordinalPathSource="dotnet/runtime v10.0.16 Ordinal.cs:b9ed56a9fb06a4dab8c2f58b286baa38999c4d00",
                backend="ICU",icuVersion,actualCultureProbe=true,actualOrdinalProbes=true},
            sortVersion=new{fullVersion=sort.FullVersion,sortId=sort.SortId.ToString("D")},
            corelib=Fingerprint(typeof(string).Assembly),codePages=Fingerprint(typeof(CodePagesEncodingProvider).Assembly),
            encoding=new{encoding.CodePage,encoding.WebName,encoding.EncodingName,
                encoderFallback=encoding.EncoderFallback.GetType().FullName,decoderFallback=encoding.DecoderFallback.GetType().FullName},
            loadedIcu=libs};
        return JsonSerializer.SerializeToUtf8Bytes(profile);
    }
    private byte[] Build(byte[] profile,out uint crc)
    {
        using var payload=new MemoryStream();
        using(var w=new BinaryWriter(payload,Encoding.UTF8,true))
        {
            foreach(int cp in singles)w.Write(unchecked((uint)cp));
            foreach(int cp in doubles)w.Write(unchecked((uint)cp));
            foreach(var r in ranges){w.Write((uint)r.Pointer);w.Write((uint)r.Length);w.Write((uint)r.Scalar);}
            w.Write(white);w.Write(control);
            foreach(var pair in pairs){w.Write((uint)pair.Scalar);w.Write((uint)pair.Rep);}
        }
        byte[] body=payload.ToArray();int total=checked(HeaderLength+body.Length);
        Require(total<=MaxBytes&&profile.Length is >0 and <=32768,"NNC1 table or profile exceeded approved artifact bound");
        crc=CRC(body);
        using var output=new MemoryStream();
        using(var w=new BinaryWriter(output,Encoding.UTF8,true))
        {
            w.Write("NNC1"u8);w.Write((ushort)1);w.Write((ushort)HeaderLength);
            w.Write((uint)total);w.Write(crc);
            w.Write((uint)SingleCount);w.Write((uint)DoubleCount);w.Write((uint)ranges.Count);w.Write((uint)pairs.Count);
            w.Write((uint)(FlagBytes*2));w.Write((uint)success);w.Write((uint)scanned);
            w.Write(SHA256.HashData(profile));w.Write(0u);
            Require(output.Position==HeaderLength,"NNC1 header width is not 80 bytes");
            w.Write(body);
        }
        var bytes=output.ToArray();
        Require(bytes.Length==total,"NNC1 total differs from approved size");
        return bytes;
    }
    private void Verify(byte[] bytes,byte[] profile,uint crc)
    {
        Require(bytes.Length>=HeaderLength&&bytes.Length<=MaxBytes,"Artifact size verification");
        using var reader=new BinaryReader(new MemoryStream(bytes),Encoding.UTF8,false);
        Require(reader.ReadBytes(4).AsSpan().SequenceEqual("NNC1"u8)&&reader.ReadUInt16()==1&&reader.ReadUInt16()==HeaderLength&&
            reader.ReadUInt32()==bytes.Length&&reader.ReadUInt32()==crc&&CRC(bytes.AsSpan(HeaderLength))==crc&&
            reader.ReadUInt32()==SingleCount&&reader.ReadUInt32()==DoubleCount&&reader.ReadUInt32()==ranges.Count&&
            reader.ReadUInt32()==pairs.Count&&reader.ReadUInt32()==2*FlagBytes&&reader.ReadUInt32()==success&&reader.ReadUInt32()==scanned&&
            reader.ReadBytes(32).AsSpan().SequenceEqual(SHA256.HashData(profile))&&reader.ReadUInt32()==0,
            "NNC1 header/count/CRC/profile hash verification failed");
        foreach(int cp in singles)Require(reader.ReadUInt32()==unchecked((uint)cp),"Single-byte artifact decode mismatch");
        foreach(int cp in doubles)Require(reader.ReadUInt32()==unchecked((uint)cp),"Double-byte artifact decode mismatch");
        foreach(var r in ranges)Require(reader.ReadUInt32()==r.Pointer&&reader.ReadUInt32()==r.Length&&reader.ReadUInt32()==r.Scalar,
            "Four-byte artifact range mismatch");
        Require(reader.ReadBytes(FlagBytes).AsSpan().SequenceEqual(white)&&reader.ReadBytes(FlagBytes).AsSpan().SequenceEqual(control),
            "UTF16 artifact flags mismatch");
        foreach(var p in pairs)Require(reader.ReadUInt32()==p.Scalar&&reader.ReadUInt32()==p.Rep,"Ordinal artifact row mismatch");
        Require(reader.BaseStream.Position==bytes.Length,"Trailing NNC1 artifact bytes");
    }
    private static string GeneratorHash()
    {
        using var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("NNC1.generator.cs")
            ?? throw new InvalidDataException("Missing exact embedded generator source fingerprint");
        return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
    }
    private static void SaveExact(string folder,string name,byte[] data)
    {
        string path=Path.Combine(folder,name);
        File.WriteAllBytes(path,data);
        Require(File.ReadAllBytes(path).AsSpan().SequenceEqual(data),"Generated artifact did not read back exactly");
    }
    private static void Chunks(string name,byte[] data)
    {
        const int RawChunk=3072;
        string sha=Hash(data);int chunks=(data.Length+RawChunk-1)/RawChunk;
        for(int i=0;i<chunks;i++)
        {
            string payload=Convert.ToBase64String(data.AsSpan(i*RawChunk,Math.Min(RawChunk,data.Length-i*RawChunk)));
            Require(payload.Length<=4096,"Encoded marker chunk exceeds 4KiB");
            Console.WriteLine($"CN100_NNC1_CHUNK file={name} index={i+1} count={chunks} sha256={sha} b64={payload}");
        }
    }
    internal void Generate(bool emitChunks)
    {
        byte[] profile=Profile();
        Forward();ReverseAll();CaseAndFlags();
        var bin=Build(profile,out uint crc);Verify(bin,profile,crc);
        string? ci=Environment.GetEnvironmentVariable("GITHUB_SHA");
        if(ci==null||ci.Length!=40||!ci.All(Uri.IsHexDigit))ci=null;
        var manifestObject=new{schema=1,magic="NNC1",sourceBaseCommit=BaseCommit,ciCommit=ci,
            generatorSourceSha256=GeneratorHash(),bytes=bin.Length,headerBytes=HeaderLength,
            payloadCrc32=crc.ToString("x8"),binarySha256=Hash(bin),profileSha256=Hash(profile),
            headerCounts=new{singleEntries=SingleCount,doubleEntries=DoubleCount,fourRanges=ranges.Count,ordinalPairs=pairs.Count,
                utf16FlagBytes=2*FlagBytes,canonicalScalars=success,scalarScan=scanned},
            reverseVerification=new{single=probeSingle,@double=probeDouble,four=probeFour,canonical=probeCanonical,
                multiTokenExact=probeMulti,noncanonical=probeRejected,sha256=reverseDigest},
            ordinalVerification=new{representatives=representatives.Count,nontrivialClasses=groups.Count,
                pairChecks=casePairChecks,contextChecks},
            boundBytes=MaxBytes,verified=true};
        byte[] manifest=JsonSerializer.SerializeToUtf8Bytes(manifestObject);
        Require(manifest.Length<=16384,"Manifest exceeds bounded artifact size");
        TimeCheck(0);
        string folder=Path.GetFullPath(Path.Combine("artifacts","native-name-exhaustive"));
        Directory.CreateDirectory(folder);
        SaveExact(folder,"NNC1.bin",bin);SaveExact(folder,"profile.json",profile);SaveExact(folder,"manifest.json",manifest);
        Console.WriteLine("CN100_NNC1_MANIFEST "+Encoding.UTF8.GetString(manifest));
        if(emitChunks){Chunks("NNC1.bin",bin);Chunks("profile.json",profile);Chunks("manifest.json",manifest);}
        Console.WriteLine("PASS Bounded exhaustive synthetic Linux ICU NNC1 oracle, all scalar and reverse grammar scans verified; no accounts or client.");
    }
}
