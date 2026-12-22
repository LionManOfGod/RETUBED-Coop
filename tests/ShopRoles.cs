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
        object firstStamp = link.Stamp;
        Check(firstStamp != null && link.Owns(first,true) && !link.Owns(first,false) &&
            !link.Owns(second,true) && !link.Owns(null,true),"Host authority must identify the exact session.");
        Check(link.Close(first) && link.Closing && !link.Close(first) && !link.Close(null) &&
            !link.Owns(first,true) && link.Stamp == null,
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
        Check(link.Owns(second,false) && !link.Owns(first,false) && !link.Owns(second,true) &&
            link.Stamp != null && !ReferenceEquals(link.Stamp,firstStamp),"New guest inherited old host authority.");
        Check(link.Close(second) && !link.Finish(false,true,false) && !link.Claim(first,true) &&
            link.Finish(true,true,false) && link.Claim(first,true),
            "Guest cleanup allowed overlapping host startup.");
        object current = first;
        foreach (bool host in new[] { true, false, false, true })
        {
            var oldStamp = link.Stamp;
            var next = new object();
            Check(link.Close(current) && link.Finish(true,true,false) && link.Claim(next,host) &&
                !link.Close(current) && !link.Owns(current,host) && link.Owns(next,host) &&
                !link.Owns(next,!host) && link.Stamp != null && !ReferenceEquals(oldStamp,link.Stamp),
                "A stale shop session survived role change or same-role rejoin.");
            current = next;
        }
        Console.WriteLine("PASS neutral shop role, delayed retirement, stale close and role reversal");
    }
}
