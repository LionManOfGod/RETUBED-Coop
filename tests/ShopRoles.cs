using System;
using RetubedCoop;

static partial class Program
{
    static void ShopRoles()
    {
        var link = new HubShopRole();
        var first = new object();
        var second = new object();
        Check(link.Neutral && !link.Matches(false) && !link.Matches(true) && !link.Closing &&
            !link.Claim(null,true) && !link.Close(null) && !link.Finish(true,true,false),
            "An idle shop observer had authority.");
        Check(link.Claim(first,true) && link.Matches(true) && link.IsHost && !link.Matches(false) &&
            !link.Claim(first,true) && !link.Claim(second,false) && !link.Close(second) &&
            !link.Finish(true,true,false) && !link.Closing,
            "An active host was replaced or retired.");
        Check(link.Close(first) && link.Closing && !link.Close(first) && !link.Close(null),
            "Expected one close for the exact owner.");
        for (int i = 0; i < 8; ++i)
        {
            if (i == 3) continue;
            Check(!link.Finish((i & 1) != 0,(i & 2) != 0,(i & 4) != 0) &&
                !link.Claim(second,false) && link.Matches(true) && link.Closing,
                "Pending native retirement, generation or fault allowed a new role.");
        }
        Check(link.Finish(true,true,false) && link.Neutral && !link.Closing &&
            link.Claim(second,false) && !link.IsHost && link.Matches(false) &&
            !link.Close(first) && !link.Closing && !link.Claim(first,true),
            "Guest took a stale host closure or failed to claim the cleaned Hub.");
        Check(link.Close(second) && !link.Finish(false,true,false) && !link.Claim(first,true) &&
            link.Finish(true,true,false) && link.Claim(first,true),
            "Guest cleanup allowed overlapping host startup.");
        Console.WriteLine("PASS neutral shop role, delayed retirement, stale close and role reversal");
    }
}
