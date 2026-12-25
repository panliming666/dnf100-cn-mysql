using FreshRoot;

// Static character/*.chr base-number regression only. No role, equipment,
// battle, GM, state, wire message or database. These are not total damage.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
int[] branchCounts=[6,5,6,6,5,5,5,5,6,1,1,6,5,5,5,5];
ulong[] expected=[
    0x77c4f6d4c1077da8UL,
    0x5bb7b7db63a30558UL,
    0x41234e7532bc7c81UL,
    0xa4548b058b8857fbUL,
    0xe7616ba6c1cca96cUL,
    0xe1517da7bf97f54UL,
    0xc9f65967a9e12043UL,
    0xa58ba74ba7c18fabUL,
    0xd50b258ef47600beUL,
    0xcef25a7737da49c6UL,
    0xd4d8b170b8da267bUL,
    0x3b53915d16bd73fdUL,
    0xa2b96b155317709dUL,
    0xc76d2a1e60ba429bUL,
    0x6bce95ae100d6c6fUL,
    0x954538f5da202d23UL
];
// Source-derived expected fingerprints: CharacterStats.Pvf.cs d7c77aef
// 16 careers, 77 branches, original levels 1/50/100. For each branch/level,
// little-endian int32 [branch,level,19 original native base values].
int[] Fields(CharacterStats.BaseStats s)=>
    [(int)s.HpMax,(int)s.MpMax,s.Strength,s.Vitality,s.Intelligence,s.Spirit,s.Fire,s.Water,s.Dark,s.Light,
     (int)s.InventoryLimit,s.HpRegen,s.MpRegen,(int)s.MoveSpeed,s.AttackSpeed,s.CastSpeed,s.HitRecovery,s.JumpPower,(int)s.Weight];
Check(branchCounts.Sum()==77&&branchCounts.Length==16,"original static 16 careers and 77 native branches");
for(int job=0;job<16;job++)
{
    Check(Enumerable.Range(0,16).Where(branch=>CharacterStats.HasBranch(job,branch))
        .SequenceEqual(Enumerable.Range(0,branchCounts[job])),"original available branch metadata "+job);
    ulong hash=14695981039346656037UL;
    bool sameStage=true;
    for(int branch=0;branch<branchCounts[job];branch++)
    foreach(int level in new[]{1,50,100})
    {
        int[] fields=Fields(CharacterStats.ComputeBase(job,level,branch));
        sameStage&=fields.SequenceEqual(Fields(CharacterStats.ComputeBase(job,level,branch|0x10)))&&
            fields.SequenceEqual(Fields(CharacterStats.ComputeBase(job,level,branch|0x20)))&&
            fields.SequenceEqual(Fields(CharacterStats.ComputeBase(job,level,branch|0x30)));
        foreach(int field in new[]{branch,level}.Concat(fields))
        for(int shift=0;shift<32;shift+=8)
            hash=unchecked((hash^(byte)((uint)field>>shift))*1099511628211UL);
    }
    Check(hash==expected[job],"full original HP/MP, four attributes, resistances and other base-number fingerprint "+job);
    Check(sameStage,"upper growth-stage nibble does not replace original branch growth data "+job);
}
(int Job,int Branch,int Level,int[] Fields)[] samples=[
    (0,1,100,[61100,31700,5025,5025,4005,4005,0,0,200,-200,777000,0,2975,8500,8500,7000,7980,4300,500000]),
    (1,4,100,[66250,26550,5025,6015,3510,3510,0,0,-200,200,697300,0,3470,9100,9500,10000,8970,4700,500000]),
    (3,2,50,[26925,30875,1907,1858,2672,2623,0,0,0,0,462500,0,3250,8200,10000,10000,5490,3500,500000]),
    (6,3,100,[46150,46650,4530,3520,5510,4500,50,0,0,0,697300,0,5450,9600,10000,10000,6990,4650,500000]),
    (9,0,100,[56150,36650,4827,4827,4203,4203,0,0,200,-200,777000,0,2975,8500,10000,10000,7485,4300,500000]),
    (10,0,100,[45650,47150,4005,4005,5025,5025,0,0,0,0,587500,0,4760,8200,10000,10000,5990,3500,500000]),
    (11,5,100,[61000,31800,5020,5020,4010,4010,0,0,200,-200,747000,0,2975,9000,9000,8000,7980,4400,500000]),
    (12,3,100,[60800,31800,5020,5515,2030,5495,50,50,50,50,747000,0,2975,9000,9000,8000,7980,4300,500000])
];
foreach(var sample in samples)
    Check(Fields(CharacterStats.ComputeBase(sample.Job,sample.Level,sample.Branch)).SequenceEqual(sample.Fields),
        "explicit source-derived base attributes, signed resistance and scale "+sample.Job+"/"+sample.Branch+"/"+sample.Level);
Check(!CharacterStats.HasBranch(9,1)&&!CharacterStats.HasBranch(10,1)&&
    Fields(CharacterStats.ComputeBase(9,0,0)).SequenceEqual(Fields(CharacterStats.ComputeBase(9,1,0)))&&
    Fields(CharacterStats.ComputeBase(10,101,0)).SequenceEqual(Fields(CharacterStats.ComputeBase(10,100,0))),
    "original independent-class branch counts and pure numeric level clamp");
Console.WriteLine($"Native base stats read: {checks} assertions passed, covering 231 original branch/level base-number vectors; no equipment or damage claim.");
