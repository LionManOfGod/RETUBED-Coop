using System;
using RetubedCoop;

static partial class Program
{
    private static void HelpInTime()
    {
        var squad = new Squad();
        squad.Join(1, 100);
        var down = squad.Join(2, 100);
        down.Damage(200);
        squad.Tick(1);
        long now = 60000 - 500;
        squad.Tick(now);
        for (int i = 0; i < 12; i++)
        {
            Check(down.Phase == Life.Down && !squad.Wake(2, 1, 3), "died while somebody helped");
            squad.Tick(now += 100);
            squad.Tick(now += 600000);
        }
        Check(squad.Wake(2, 1, 5) && down.Phase == Life.Standing, "the last blow wakes");
        down.Damage(200);
        squad.Tick(++now);
        Check(!squad.Wake(2, 1, 3), "one more blow");
        squad.Tick(++now);
        squad.Tick(now + 60000);
        Check(down.Phase == Life.Down && down.State.Progress == 300, "partial progress remains");
        Console.WriteLine("PASS revive after two hours with long gaps between blows");
    }
}
