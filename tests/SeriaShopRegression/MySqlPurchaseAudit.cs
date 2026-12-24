using System.Reflection;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

internal static class MySqlPurchaseAudit
{
    internal static void Run()
    {
        // Same disposable-schema guard as FullFeatureRegression; never run
        // against a live server or ordinary personal game configuration.
        var conn=Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")
            ?? throw new InvalidOperationException("Set CN100_MYSQL_CONNECTION to a fresh local audit schema.");
        var db=new MySqlConnectionStringBuilder(conn);
        if(db.Server!="127.0.0.1" || db.Port!=33360 ||
            !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$"))
            throw new InvalidOperationException("Only disposable local audit schemas are permitted.");
        var cfg=new AppConfig();
        string output=Path.GetFullPath(Path.Combine("artifacts","full-audit","seria",db.Database));
        var log=new FileLog(output);
        CharStore.InitializeMySql(cfg);
        var store=new CharStore(cfg,log,output);
        string suffix=Guid.NewGuid().ToString("N")[..8], account="seria"+suffix;
        store.CreateAccount(account,"synthetic-seria-only");
        var row=store.CreateCharacter(account,"店"+suffix,0,0,0)!;
        row=store.SetGold(account,row.Id,200)!;
        row=store.AddInventoryItem(account,row.Id,3037,10).Row!;
        var buy=typeof(CharStore).GetMethod("BuySeriaShopItem",BindingFlags.NonPublic|BindingFlags.Instance)!;
        CharStore.NpcBuyResult? Buy(CharRow expected,uint item,uint qty) =>
            (CharStore.NpcBuyResult?)buy.Invoke(store,[expected,item,qty]);
        long Held(CharRow role,long id)=>CharStore.GetInventory(role).Where(i=>i.ItemId==id).Sum(i=>i.Count);
        int checks=0;
        void Check(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException("FAIL "+name);
            checks++;Console.WriteLine("PASS "+name);
        }

        var tasks=Enumerable.Range(0,2).Select(_=>Task.Run(()=>Buy(row,3033,1))).ToArray();
        Task.WaitAll(tasks);
        Check(tasks.Count(t=>t.Result!=null)==1,"one exact expected snapshot accepts one simultaneous exchange");
        var after=store.FindCharacter(row.Id)!;
        Check(Held(after,3033)==1 && Held(after,3037)==5,"one concurrent price and one item were committed");
        Check(Buy(row,3033,1)==null,"stale pre-purchase snapshot cannot replay");
        var afterGold=Buy(after,1107,1);
        Check(afterGold!=null && CharStore.GetGold(afterGold.Row)==0 && Held(afterGold.Row,1107)==1,
            "gold and potion commit together");
        var denied=Buy(afterGold!.Row,1107,1);
        Check(denied==null && store.FindCharacter(row.Id)!.StateJson==afterGold.Row.StateJson,
            "a second unaffordable request cannot partially change the durable row");
        var reopened=new CharStore(cfg,log,output).FindCharacter(row.Id)!;
        Check(reopened.StateJson==afterGold.Row.StateJson,"new store reader preserves exact durable purchase state");
        Console.WriteLine($"Seria MySQL contract: {checks} assertions passed.");
    }
}
