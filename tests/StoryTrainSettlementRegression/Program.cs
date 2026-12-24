int checks=0;
void Check(bool ok,string name)
{
    if(!ok)throw new InvalidOperationException("FAIL "+name);
    checks++;
    Console.WriteLine("PASS "+name);
}
StoryTrainContracts.Run(Check);
if(args is ["--mysql"])
    StoryTrainMySql.Run(Check);
else if(args.Length!=0)
    throw new InvalidOperationException("Expected no arguments for pure tests or explicit --mysql for isolated integration.");
Console.WriteLine($"Story train ending: {checks} assertions passed (production route, actual C45/N29; C39/C46 MySQL only if --mysql selected; no real client).");
