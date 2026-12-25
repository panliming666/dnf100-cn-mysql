using FreshRoot;

// Original Wisdom pillar static map descriptors only. No entry, actor
// interaction, phase advance, combat, random draw or reward action.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
// Exact native actor template, phase and enemy membership from the
// embedded extended-quest-rooms.json, unlike inferred client animation.
(uint Map,ushort Marker,(ushort Actor,uint Code,ushort Phase,bool Enemy)[] Actors)[] expected=[
    (100000222,428,[
        (402,109010636,0,true),
        (403,109010636,0,true),
        (404,109010636,0,true),
        (405,109010636,0,true),
        (406,109010636,0,true),
        (407,109010637,0,true),
        (408,109010636,0,true),
        (409,109010636,0,true),
        (410,109010636,0,true),
        (411,109010636,0,true),
        (412,109010637,0,true),
        (413,109010637,0,true),
        (414,109010637,0,true),
        (415,109010637,0,true),
        (416,109010637,0,true),
        (417,109010637,0,true),
        (418,109010637,0,true),
        (419,109010637,0,true),
        (420,109010637,0,true),
        (421,109010637,0,true),
        (422,109010636,1,true),
        (423,109010636,1,true),
        (424,109010636,1,true),
        (425,109010636,1,true),
        (426,109010634,2,true),
        (427,109010632,3,true),
        (428,109010702,8,false)
    ]),
    (100000491,427,[
        (402,109010636,0,true),
        (403,109010636,0,true),
        (404,109010636,0,true),
        (405,109010636,0,true),
        (406,109010636,0,true),
        (407,109010637,0,true),
        (408,109010636,0,true),
        (409,109010636,0,true),
        (410,109010636,0,true),
        (411,109010636,0,true),
        (412,109010637,0,true),
        (413,109010637,0,true),
        (414,109010637,0,true),
        (415,109010637,0,true),
        (416,109010637,0,true),
        (417,109010637,0,true),
        (418,109010637,0,true),
        (419,109010637,0,true),
        (420,109010637,0,true),
        (421,109010636,1,true),
        (422,109010636,1,true),
        (423,109010636,1,true),
        (424,109010636,1,true),
        (425,109010634,2,true),
        (426,109010632,3,true),
        (427,109010702,8,false)
    ]),
    (100000492,428,[
        (402,109010636,0,true),
        (403,109010636,0,true),
        (404,109010636,0,true),
        (405,109010636,0,true),
        (406,109010636,0,true),
        (407,109010637,0,true),
        (408,109010636,0,true),
        (409,109010636,0,true),
        (410,109010636,0,true),
        (411,109010636,0,true),
        (412,109010637,0,true),
        (413,109010637,0,true),
        (414,109010637,0,true),
        (415,109010637,0,true),
        (416,109010637,0,true),
        (417,109010637,0,true),
        (418,109010637,0,true),
        (419,109010637,0,true),
        (420,109010637,0,true),
        (421,109010637,0,true),
        (422,109010636,1,true),
        (423,109010636,1,true),
        (424,109010636,1,true),
        (425,109010636,1,true),
        (426,109010634,2,true),
        (427,109010632,3,true),
        (428,109010702,8,false)
    ]),
    (100000493,428,[
        (402,109010636,0,true),
        (403,109010636,0,true),
        (404,109010636,0,true),
        (405,109010636,0,true),
        (406,109010636,0,true),
        (407,109010636,0,true),
        (408,109010636,0,true),
        (409,109010636,0,true),
        (410,109010636,0,true),
        (411,109010637,0,true),
        (412,109010636,0,true),
        (413,109010636,0,true),
        (414,109010636,0,true),
        (415,109010636,0,true),
        (416,109010637,0,true),
        (417,109010637,0,true),
        (418,109010637,0,true),
        (419,109010637,0,true),
        (420,109010637,0,true),
        (421,109010637,0,true),
        (422,109010636,1,true),
        (423,109010636,1,true),
        (424,109010636,1,true),
        (425,109010636,1,true),
        (426,109010634,2,true),
        (427,109010632,3,true),
        (428,109010702,8,false)
    ])
];
foreach(var e in expected)
{
    Check(Packets.IsWisdomBossMap(e.Map)&&Packets.IsExtendedQuestMap(e.Map)&&
        Packets.RoomMonsterCount(e.Map)==e.Actors.Count(m=>m.Enemy)&&
        Packets.WisdomRewardActor(e.Map)==e.Marker,
        "original Wisdom boss-room enemy count and phase-eight marker "+e.Map);
    Check(e.Actors.Count(m=>m.Phase==1)==4&&e.Actors.Count(m=>m.Phase==2)==1&&
        e.Actors.Count(m=>m.Phase==3)==1&&e.Actors.Count(m=>m.Phase==8)==1,
        "original three combat-stage descriptors and one independent marker "+e.Map);
    foreach(var a in e.Actors)
    {
        Check(Packets.TryGetRoomMonster(e.Map,a.Actor,out uint code,out byte level,out _)&&
            code==a.Code&&level==135&&Packets.WisdomPhase(e.Map,a.Actor)==a.Phase&&
            Packets.IsExtendedFriend(e.Map,a.Actor)==!a.Enemy,
            "actual readonly original actor template/phase/enemy metadata "+e.Map+"/"+a.Actor);
    }
    ushort absent=(ushort)(e.Marker+1);
    Check(!Packets.TryGetRoomMonster(e.Map,absent,out _,out _,out _)&&
        Packets.WisdomPhase(e.Map,absent)==0&&!Packets.IsExtendedFriend(e.Map,absent),
        "unregistered actor does not acquire stage/marker metadata "+e.Map);
}
Check(!Packets.IsWisdomBossMap(100000221)&&Packets.IsExtendedQuestMap(100000221)&&
    Packets.RoomMonsterCount(100000221)==0&&Packets.WisdomRewardActor(100000221)==0,
    "native empty entrance does not acquire boss phase or marker");
Console.WriteLine($"Native Wisdom pillar layout read: {checks} assertions passed; static original stage descriptors only.");
