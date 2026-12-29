using System;
using RetubedCoop;

static partial class Program
{
    // Somebody is woken in the last second. Every blow gives time for the next one, and without help it is over.
    private static void HelpInTime()
    {
        var squad = new Squad();
        squad.Join(1, 100);
        var down = squad.Join(2, 100);
        down.Damage(200);
        squad.Tick(1);
        long now = Squad.BleedMs - 500;
        squad.Tick(now);
        for (int i = 0; i < 12; i++)
        {
            Check(down.Phase == Life.Down && !squad.Wake(2, 1, 3), "died while somebody helped");
            squad.Tick(now += 100);
            squad.Tick(now += Squad.HelpMs - 500);
        }
        Check(squad.Wake(2, 1, 5) && down.Phase == Life.Standing, "the last blow wakes");
        down.Damage(200);
        squad.Tick(++now);
        Check(!squad.Wake(2, 1, 3), "one more blow");
        squad.Tick(++now);
        squad.Tick(now + Squad.BleedMs);
        Check(down.Phase == Life.Out, "without more help it is over");
        Console.WriteLine("PASS help in the last second counts");
    }
}
