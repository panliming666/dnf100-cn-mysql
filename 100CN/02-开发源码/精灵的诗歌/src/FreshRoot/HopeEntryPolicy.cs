using System;

namespace FreshRoot;

// The count policy has no database or session dependency; the caller must
// still validate the character, unique run ticket and outstanding card.
internal static class HopeEntryPolicy
{
    internal const int DailyLimit=6,WeeklyLimit=30;

    internal static bool TryEnter(int daily,int weekly,int fatigue,int requiredFatigue,
        bool unlimited,out (int Daily,int Weekly) next)
    {
        next=(daily,weekly);
        if(fatigue<requiredFatigue ||
            !unlimited && (daily>=DailyLimit || weekly>=WeeklyLimit))return false;
        if(!unlimited)next=(daily+1,weekly+1);
        return true;
    }

    internal static (byte Daily,byte Weekly) Remaining(int daily,int weekly,bool unlimited) =>
        ((byte)Math.Clamp(DailyLimit-(unlimited?0:daily),0,DailyLimit),
         (byte)Math.Clamp(WeeklyLimit-(unlimited?0:weekly),0,WeeklyLimit));
}
