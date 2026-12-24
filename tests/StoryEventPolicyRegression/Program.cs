using System.Text.Json;
using System.Text.RegularExpressions;
using FreshRoot;

int checks=0;
void Check(bool ok,string reason)
{
    if(!ok)throw new InvalidOperationException("FAIL "+reason);
    checks++;
    Console.WriteLine("PASS "+reason);
}
JsonDocument Read(string name) => JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,name)));
using var meta=Read("epic-quests-meta.json");
using var text=Read("past-quest-texts.json");
using var npcs=Read("npc-quests.json");
var parent=meta.RootElement.GetProperty("QuestClears").EnumerateArray().Single(e=>e.GetProperty("Quest").GetUInt32()==3729);
uint[] children=parent.GetProperty("Required").EnumerateArray().Select(e=>e.GetUInt32()).ToArray();
Check(parent.GetProperty("SubType").GetInt32()==2 && children.SequenceEqual(new uint[]{3762,3763}),"真实父任务为顺序型且步骤顺序保持");
string Tag(uint id,string key)
{
    string raw=text.RootElement.GetProperty(id.ToString()).GetString()!;
    var match=Regex.Match(raw,@"(?m)^\["+Regex.Escape(key)+@"\]\s*([^\r\n]+)");
    if(!match.Success)throw new InvalidOperationException("missing source tag "+key);
    return match.Groups[1].Value.Trim();
}
Check(Tag(3762,"complete npc index")=="79"&&!LevelStory.EventStep(3762),"3762仍向NPC79正常交付");
Check(Tag(3763,"complete npc index")=="-1"&&LevelStory.EventStep(3763),"3763无交付NPC且进入真实事件交付路径");
Check(Tag(3763,"main quest")=="3729"&&!LevelStory.EventStep(3729),"仅子任务事件结算，保留父任务正常交付");
var npc=npcs.RootElement.EnumerateArray().Single(e=>e.GetProperty("Id").GetUInt32()==3763);
Check(npc.GetProperty("Type").GetString()=="`[seek n meet npc]`"&&npc.GetProperty("Data").EnumerateArray().Select(e=>e.GetInt32()).SequenceEqual(new[]{3033,200,3034,200,3035,200,3036,200,79}),"原NPC对话与四色各200晶块规则未变");
Check(Tag(3763,"reward int data")=="0 0"&&Tag(3729,"reward int data")=="10164775 1","父子奖励边界保持");
Check(LevelStory.EventStep(3613)&&LevelStory.EventStep(3472)&&!LevelStory.EventStep(3614)&&!LevelStory.EventStep(3473),"已知原有自动与手动交付分类不变");
Console.WriteLine($"PASS {checks} 项真实源码/PVF契约");
