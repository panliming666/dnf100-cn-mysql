using System.Text;

internal sealed class ClientFeaturesWindow:Form
{
    private readonly string file;
    private readonly Dictionary<string,CheckBox> switches=[];
    private readonly NumericUpDown key=new(){Minimum=48,Maximum=90,Width=80};
    private static readonly (string Key,string Label,bool Default)[] Choices=
    [("Ime","输入法候选框跟随光标",true),("Duel","决斗同步间隔优化",true),
     ("Shortcuts","快捷助手",true),("Hud","快捷操作提示",true),("Rapid","按住指定按键连发",false)];
    internal ClientFeaturesWindow(string client)
    {
        file=Path.Combine(client,"100Plugins","client-features.ini");Text="客户端功能";ClientSize=new(420,340);
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;
        Font=new("Microsoft YaHei UI",10);int y=18;
        var values=Read(file);
        foreach(var c in Choices){var box=new CheckBox{Text=c.Label,Checked=values.GetValueOrDefault(c.Key,c.Default?1:0)==1,AutoSize=true,Location=new(20,y)};switches[c.Key]=box;Controls.Add(box);y+=34;}
        Controls.Add(new Label{Text="连发键码（A–Z：65–90，0–9：48–57）",AutoSize=true,Location=new(20,195)});
        key.Location=new(20,221);key.Value=Math.Clamp(values.GetValueOrDefault("RapidKey",88),48,90);Controls.Add(key);
        Controls.Add(new Label{Text="聊天、切换窗口和设置页面会暂停连发。\n输入法和决斗优化通过版本校验后启用。",AutoSize=true,Location=new(20,254)});
        var save=new Button{Text="保存",Location=new(308,296),Size=new(90,30)};Controls.Add(save);
        save.Click+=(_,_)=>{
            try{
                int vk=(int)key.Value;if(vk is >57 and <65)throw new InvalidDataException("请选择字母或数字键码。");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                if(File.Exists(file)&&(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("配置文件路径异常。");
                string text="[Features]\r\n"+string.Join("\r\n",Choices.Select(c=>c.Key+"="+(switches[c.Key].Checked?1:0)))+"\r\nRapidKey="+vk+"\r\n";
                string temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{File.WriteAllText(temporary,text,new UTF8Encoding(false));File.Move(temporary,file,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}
                DialogResult=DialogResult.OK;Close();
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){MessageBox.Show(this,e.Message,"保存设置");}
        };
    }
    internal static Dictionary<string,int> Read(string file)
    {
        var values=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        if(!File.Exists(file))return values;
        var info=new FileInfo(file);if(info.Length>4096)throw new InvalidDataException("功能配置过长。");
        foreach(string line in File.ReadAllLines(file)){
            var pair=line.Split('=',2);if(pair.Length==2&&int.TryParse(pair[1],out int value))values[pair[0].Trim()]=value;
        }
        return values;
    }
}
