int checks=0;
void Check(bool ok,string name)
{
    if(!ok)throw new InvalidOperationException("FAIL "+name);
    checks++;
    Console.WriteLine("PASS "+name);
}
StoryElevatorRegressionData.Run(Check);
StoryElevatorRegressionDeaths.Run(Check);
Console.WriteLine($"Story elevator contract: {checks} assertions passed (native N29 and C39/N254/N38, synthetic in-memory session; no DB, no real client or three-wave capture).");
