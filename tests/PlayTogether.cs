using System.Linq;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using RetubedCoop;

static partial class Program
{
    static void PlayTogether()
    {
        BoltSteps();
        StrikeReports();
        Knocks();
        SoundCues();
        SharedWounds();
        HostPick();
        BodyReach();
    }

    static void BoltSteps()
    {
        var session = Guid.NewGuid().ToByteArray();
        var bytes = new byte[PosePacket.Maximum];
        var plain = Frame(3,4);
        HeldGun Gun(uint token, int bolt) => new HeldGun(42,plain.Head,plain.Head,token,(byte)bolt);
        PoseFrame Armed(HeldGun left, HeldGun right) => new PoseFrame(3,4,plain.Head,plain.LeftHand,plain.RightHand,left,right);
        foreach (var (left,right) in new[] { (0u,0u), (1024u,0u), (0u,1024u) })
            for (int bolt = 0; bolt <= 15; bolt++)
            {
                // Different steps on the two hands show they do not mix.
                var frame = Armed(Gun(left,bolt),Gun(right,15-bolt));
                var packet = new PosePacket(7,frame);
                Check(packet.Encode(bytes,session,45) && PosePacket.TryDecode(bytes,packet.Length,session,45,out var back) &&
                    back.Frame.LeftGun.Bolt == bolt && back.Frame.RightGun.Bolt == 15-bolt &&
                    back.Frame.LeftGun.Token == left && back.Frame.RightGun.Token == right,"bolt round trip");
            }
        var loose = new HeldGun(0,default,default,0,1);
        foreach (var bad in new[] { Armed(Gun(0,16),default), Armed(default,Gun(1024,16)), Armed(loose,default), Armed(default,loose) })
            Check(!bad.IsValid && !new PosePacket(7,bad).Encode(bytes,session,45),"invalid bolt");
        // The step also has to be refused when it arrives over the wire.
        foreach (int offset in new[] { 328, 330 })
        {
            Check(new PosePacket(7,plain).Encode(bytes,session,45),"empty hands");
            bytes[offset] |= 0x10;
            Check(!PosePacket.TryDecode(bytes,PosePacket.Size,session,45,out _),"bolt without an item on the wire");
        }
        Console.WriteLine("PASS slide and bolt steps on both hands");
    }

    static void StrikeReports()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,1,bind);
        using var guest = new PoseSession(key,1,bind,host.LocalEndpoint);
        var got = new List<(ulong Player, Strike Strike)>();
        host.StrikeReceived += (player,strike) => got.Add((player,strike));
        guest.Publish(Frame(1,10));
        Thread.Sleep(20);
        host.Pump(20);
        var sent = new Strike
        {
            Target = 0x1122334455667788, Link = 3, Style = 7, Kind = StrikeKind.Shove, Weapon = 0x89abcdef,
            X = 1, Y = -2, Z = 3, Nx = .25f, Ny = -.5f, Nz = 1, Vx = 4, Vy = -5, Vz = 6, Amount = 7.5f, Push = 8
        };
        long accepted = host.Accepted;
        Check(guest.ReportStrike(sent),"report");
        for (int now = 100; now <= 250; now += 50)
        {
            guest.Pump(now);
            Thread.Sleep(10);
            host.Pump(now);
        }
        Check(host.Accepted-accepted == 3,$"sent three times ({host.Accepted-accepted})");
        Check(got.Count == 1 && got[0].Player == guest.LocalId && got[0].Strike.Equals(sent),"arrives once with every field");

        var bad = new List<Strike>();
        void Bad(Func<Strike,Strike> change) => bad.Add(change(sent));
        foreach (float value in new[] { float.NaN, float.PositiveInfinity, 100000f })
        {
            Bad(s => { s.X = value; return s; });
            Bad(s => { s.Y = value; return s; });
            Bad(s => { s.Z = value; return s; });
            Bad(s => { s.Nx = value; return s; });
            Bad(s => { s.Ny = value; return s; });
            Bad(s => { s.Nz = value; return s; });
            Bad(s => { s.Vx = value; return s; });
            Bad(s => { s.Vy = value; return s; });
            Bad(s => { s.Vz = value; return s; });
            Bad(s => { s.Amount = value; return s; });
            Bad(s => { s.Push = value; return s; });
        }
        Bad(s => { s.Amount = -1; return s; });
        Bad(s => { s.Push = -1; return s; });
        Bad(s => { s.Link = EnemySnapshot.LinkCount; return s; });
        Bad(s => { s.Target = 0; return s; });
        Bad(s => { s.Kind = StrikeKind.Slit+1; return s; });
        Bad(s => { s.Style = 8; return s; });

        var raw = new byte[Strike.Size];
        using var other = new UdpClient(bind);
        void Forge(Strike strike, uint sequence)
        {
            PosePacket.WriteHeader(raw,key.ToByteArray(),1,75,guest.LocalId);
            strike.Write(raw,sequence);
            other.Send(raw,raw.Length,host.LocalEndpoint);
        }
        long rejected = host.Rejected;
        Forge(sent,50);
        Thread.Sleep(20);
        host.Pump(300);
        Check(got.Count == 1 && host.Rejected == rejected+1,"another address cannot strike for a guest");

        foreach (var strike in bad)
        {
            Check(!strike.Valid && !guest.ReportStrike(strike),"invalid strike is not sent");
            // Sent past the guest's own check, from the guest's address.
            var socket = (Socket)typeof(PoseSession).GetField("socket",
                System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(guest);
            PosePacket.WriteHeader(raw,key.ToByteArray(),1,75,guest.LocalId);
            strike.Write(raw,100);
            rejected = host.Rejected;
            socket.SendTo(raw,host.LocalEndpoint);
            Thread.Sleep(2);
            host.Pump(310);
            Check(got.Count == 1 && host.Rejected == rejected+1,"host refuses an invalid strike");
        }
        Check(!host.ReportStrike(sent),"the host does not report to itself");

        var window = new EventWindow();
        foreach (uint number in new uint[] { 5,3,4,1,2,70,69,7 })
            Check(window.Admit(number) && !window.Admit(number),$"admitted once, out of order ({number})");
        Check(!window.Admit(6),"64 behind is too old to repeat");
        for (uint number = 71; number <= 600; number++) Check(window.Admit(number),"in order");
        // A restart is only recognised once the old count is 512 or more ahead.
        Check(window.Admit(1) && !window.Admit(1) && window.Admit(2) && window.Admit(3),"restart from one");
        Console.WriteLine("PASS guest strikes once each, every field, bad values, source and event window");
    }

    static void Knocks()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,1,bind);
        using var a = new PoseSession(key,1,bind,host.LocalEndpoint);
        using var b = new PoseSession(key,1,bind,host.LocalEndpoint);
        var all = new[] {host,a,b};
        foreach (var one in all) one.Bundling = true;
        var got = new List<(int Who, ulong From, Knock Knock)>();
        for (int i = 0; i < 3; i++) { int who = i; all[i].Knocked += (from,knock) => got.Add((who,from,knock)); }
        long now = 0;
        void Run()
        {
            for (int i = 0; i < 6; i++)
            {
                now += 40;
                foreach (var one in all) { one.Publish(Frame((uint)now,(uint)now)); one.Pump(now); one.Flush(); }
                Thread.Sleep(5);
            }
        }
        Run();
        var hit = new Knock { Victim = b.LocalId, Kind = KnockKind.Player, Sound = 3, X = 1, Y = -2, Z = .5f, Ix = 30, Iy = -4, Iz = 5, Strength = 6, Damage = 7 };
        Check(a.PublishKnock(hit),"knock");
        Run();
        Check(got.Count == 1 && got[0].Who == 2 && got[0].From == a.LocalId && got[0].Knock.Equals(hit),"only the struck guest gets it, once, by way of the host");
        got.Clear();
        hit.Victim = host.LocalId;
        Check(a.PublishKnock(hit),"knock on the host");
        Run();
        Check(got.Count == 1 && got[0].Who == 0,"the host gets its own");
        got.Clear();
        hit.Victim = a.LocalId;
        hit.Kind = KnockKind.Enemy;
        Check(host.PublishKnock(hit),"an enemy's blow");
        Run();
        Check(got.Count == 1 && got[0].Who == 1,"the host tells the guest");
        got.Clear();
        hit.Victim = b.LocalId;
        a.PublishKnock(hit);
        Run();
        Check(got.Count == 0,"a guest cannot speak for an enemy");
        hit.Kind = KnockKind.Player;
        foreach (float value in new[] { float.NaN, float.PositiveInfinity, 100000f })
        {
            var bad = hit; bad.Ix = value; Check(!a.PublishKnock(bad),"bad push");
            bad = hit; bad.Damage = value; Check(!a.PublishKnock(bad),"bad damage");
            bad = hit; bad.X = value; Check(!a.PublishKnock(bad),"bad place");
        }
        hit.Damage = -1;
        Check(!a.PublishKnock(hit),"negative damage");
        hit.Damage = 0;
        hit.Kind = KnockKind.Shove;
        Check(a.PublishKnock(hit),"a shove");
        Run();
        Check(got.Count == 1 && got[0].Who == 2 && got[0].Knock.Equals(hit),"only who is shoved hears of it");
        got.Clear();
        hit.Damage = 9;
        hit.Kind = KnockKind.Wake;
        Check(a.PublishKnock(hit),"a waking blow");
        Run();
        Check(got.Count == 2 && got[0].Who == 0 && got[1].Who == 2 && got.All(g => g.From == a.LocalId && g.Knock.Equals(hit)),"the host counts it and the downed guest hears it");
        got.Clear();
        hit.Victim = host.LocalId;
        a.PublishKnock(hit);
        Run();
        Check(got.Count == 1 && got[0].Who == 0,"a waking blow on the host counts once");
        got.Clear();
        var learned = new List<(int Who, ulong From, uint[] Items)>();
        for (int i = 0; i < 3; i++) { int who = i; all[i].BlueprintsReceived += (from,ids) => learned.Add((who,from,ids)); }
        Check(!a.PublishBlueprints(new uint[0]) && a.PublishBlueprints(new uint[] { 5, 6, 7 }),"blueprints");
        Run();
        Check(learned.Count == 2 && learned.Select(l => l.Who).OrderBy(w => w).SequenceEqual(new[] { 0, 2 }) &&
            learned.All(l => l.From == a.LocalId && l.Items.SequenceEqual(new uint[] { 5, 6, 7 })),"everybody else learns a guest's blueprints once");
        learned.Clear();
        var many = Enumerable.Range(1,600).Select(i => (uint)i).ToArray();
        Check(host.PublishBlueprints(many),"many blueprints");
        Run();
        foreach (int who in new[] { 1, 2 })
            Check(learned.Count(l => l.Who == who) == 3 && learned.Where(l => l.Who == who).SelectMany(l => l.Items).OrderBy(i => i).SequenceEqual(many),"a long list arrives whole");
        Console.WriteLine("PASS blueprints and waking blows reach everybody once");
        var guideSeen = new List<(int Who, GuideState State)>();
        var guideAsked = new List<(int Who, ulong From, byte Choice)>();
        for (int i = 0; i < 3; i++) { int who = i; all[i].GuideShown += state => guideSeen.Add((who,state)); all[i].GuideAsked += (from,choice) => guideAsked.Add((who,from,choice)); }
        var lesson = new GuideState { Line = 3, Count = 200, Down = true, Progress = 2500, Shirt = 1, For = ulong.MaxValue - 5, Flight = GuideFlight.Jump, GoalX = -9.1f, GoalZ = 14.8f };
        host.PublishGuide(lesson);
        a.PublishGuide(lesson);
        Check(a.AskGuide(2) && !a.AskGuide(PoseSession.GuideChoices) && !host.AskGuide(1),"only guests ask, and only what exists");
        Run();
        Check(guideSeen.Count == 2 && guideSeen.Select(g => g.Who).OrderBy(w => w).SequenceEqual(new[] { 1, 2 }) && guideSeen.All(g => g.State.Equals(lesson)),"both guests see the host's guide once");
        Check(guideAsked.Count == 1 && guideAsked[0] == (0,a.LocalId,(byte)2),"the host hears a guest's choice once");
        Console.WriteLine("PASS the guide does the same for everybody");
        var gashes = new List<(int Who, Gash Gash)>();
        for (int i = 0; i < 3; i++) { int who = i; all[i].Gashed += gash => gashes.Add((who,gash)); }
        var mark = new Gash { Target = 39, Kind = GashKind.Mark, Link = 2, EndLink = 1, Line = true, X = .1f, Y = -.2f, Z = .15f, EndX = 1, EndY = .5f, EndZ = -1, Radius = .06f, EndRadius = .05f, Damage = .7f, Deform = .6f, Char = .1f };
        var bleed = new Gash { Target = 39, Kind = GashKind.Bleed, Link = 1, Spray = true, EndZ = 1, Damage = 3 };
        Check(host.PublishGash(mark) && host.PublishGash(bleed),"the host sends wounds");
        var broken = mark; broken.X = float.NaN;
        var worse = mark; worse.Link = EnemySnapshot.LinkCount;
        Check(!a.PublishGash(mark) && !host.PublishGash(broken) && !host.PublishGash(worse),"guests and broken wounds are refused");
        Run();
        Check(gashes.Count == 4 && new[] { 1, 2 }.All(w => gashes.Where(g => g.Who == w).Select(g => g.Gash).SequenceEqual(new[] { mark, bleed })),"both guests get every wound once");
        gashes.Clear();
        var before = mark; before.Old = true;
        Check(host.PublishGash(before,a.LocalId) && !host.PublishGash(before,12345),"a newcomer gets the wounds from before");
        Run();
        Check(gashes.Count == 1 && gashes[0].Who == 1 && gashes[0].Gash.Equals(before),"and nobody else gets them again");
        Console.WriteLine("PASS wounds reach everybody once");
        var dressed = new List<(int Who, ulong From, byte[] Picture)>();
        for (int i = 0; i < 3; i++) { int who = i; all[i].ShirtChanged += (from,data) => dressed.Add((who,from,data)); }
        var picture = new byte[45678];
        new Random(5).NextBytes(picture);
        a.SetShirt(picture);
        for (int i = 0; i < 60 && dressed.Count < 2; i++) { Run(); System.Threading.Thread.Sleep(50); }
        Check(dressed.Count == 2 && dressed.Select(d => d.Who).OrderBy(w => w).SequenceEqual(new[] { 0, 2 }) &&
            dressed.All(d => d.From == a.LocalId && d.Picture.SequenceEqual(picture)),"a guest's clothes reach the host and the other guest whole");
        dressed.Clear();
        a.SetShirt(null);
        for (int i = 0; i < 60 && dressed.Count < 2; i++) { Run(); System.Threading.Thread.Sleep(50); }
        Check(dressed.Count == 2 && dressed.All(d => d.Picture == null),"clothes come off again");
        Console.WriteLine("PASS clothes travel to everybody");
        Check(PlayerName.Clean("  <b>Big  Al</b>!\u00e9 ") == "bBig Alb" && PlayerName.Clean(new string('x',40)).Length == PlayerName.Max &&
            PlayerName.Clean(null) == "" && PlayerName.Clean("a b c d e f g h i") == "a b c d e f g h","names keep plain characters only");
        Check(host.NameOf(a.LocalId) == null,"no name yet");
        a.SetName("Big Al");
        host.SetName("Jo");
        for (int i = 0; i < 60 && (host.NameOf(a.LocalId) == null || b.NameOf(a.LocalId) == null || b.NameOf(host.LocalId) == null); i++) { Run(); System.Threading.Thread.Sleep(50); }
        Check(host.NameOf(a.LocalId) == "Big Al" && b.NameOf(a.LocalId) == "Big Al" && b.NameOf(host.LocalId) == "Jo" && a.NameOf(host.LocalId) == "Jo" &&
            b.NameOf(b.LocalId) == null && a.NameOf(b.LocalId) == null,"names reach everybody");
        a.SetName("Al");
        for (int i = 0; i < 60 && b.NameOf(a.LocalId) != "Al"; i++) { Run(); System.Threading.Thread.Sleep(50); }
        Check(b.NameOf(a.LocalId) == "Al" && host.NameOf(a.LocalId) == "Al","a new name replaces the old one");
        b.SetName("A1");
        for (int i = 0; i < 60 && (host.NameOf(b.LocalId) == null || a.NameOf(b.LocalId) == null); i++) { Run(); System.Threading.Thread.Sleep(50); }
        foreach (var each in all)
            Check(each.NameOf(a.LocalId) == (a.LocalId < b.LocalId ? "Al" : "Al (2)") && each.NameOf(b.LocalId) == (a.LocalId < b.LocalId ? "A1 (2)" : "A1"),"matching names are numbered alike for everybody");
        a.SetName("");
        for (int i = 0; i < 60 && b.NameOf(a.LocalId) != null; i++) { Run(); System.Threading.Thread.Sleep(50); }
        Check(b.NameOf(a.LocalId) == null && host.NameOf(a.LocalId) == null,"a name comes off again");
        Console.WriteLine("PASS names travel to everybody");
        var levels = new Dictionary<uint,int> { [7] = 3, [9] = 0 };
        int changes = 0;
        a.UpgradesChanged += () => changes++;
        Check(!a.PublishUpgrades(levels),"a guest has no say in upgrades");
        Check(host.PublishUpgrades(levels) && host.PublishUpgrades(levels),"host upgrades");
        Run();
        Check(a.Upgrades[7] == 3 && a.Upgrades[9] == 0 && b.Upgrades.Count == 2 && changes == 1 && host.Upgrades == null,"guests get the room's upgrades");
        int heard = 0;
        b.LevelsChanged += () => heard++;
        Check(a.SetLevels(new Dictionary<uint,int> { [7] = 1, [9] = 5 }) && !a.SetLevels(new Dictionary<uint,int> { [0] = 1 }) && host.SetLevels(levels),"own levels");
        for (int i = 0; i < 60 && (b.LevelsOf(a.LocalId) == null || b.LevelsOf(host.LocalId) == null || host.LevelsOf(a.LocalId) == null); i++) { Run(); System.Threading.Thread.Sleep(50); }
        Check(b.LevelsOf(a.LocalId)[9] == 5 && b.LevelsOf(host.LocalId)[7] == 3 && a.LevelsOf(a.LocalId) == null && heard == 2,"everybody hears everybody's own levels");
        Check(host.BestLevel(9) == 5 && host.BestLevel(7) == 1 && b.BestLevel(7) == 3 && b.BestLevel(8) == 0,"the best level counts");
        host.SetCard(new StationCard { Meat = 5, Stash = 6 });
        a.SetCard(new StationCard { Money = 70000, Pages = 3, Open = 2, Revision = 9, Choices = 0x2A6, Stash = 5, Items = 1, Upgrades = 4, Spawner = 2, InHub = true });
        b.SetCard(new StationCard { Metal = 1 });
        for (int i = 0; i < 100 && (b.CardOf(a.LocalId) == null || a.CardOf(b.LocalId) == null || b.CardOf(host.LocalId) == null || a.Station < 0 || b.Station < 0 ||
            b.StationOf(a.LocalId) < 0 || a.StationOf(host.LocalId) < 0); i++) { Run(); System.Threading.Thread.Sleep(50); }
        Check(host.Station == 0 && a.Station + b.Station == 3 && a.Station != b.Station && b.StationOf(a.LocalId) == a.Station && a.StationOf(host.LocalId) == 0 && host.StationOf(b.LocalId) == b.Station,"everybody agrees who stands where");
        var card = b.CardOf(a.LocalId).Value;
        Check(card.Money == 70000 && card.Pages == 3 && card.Open == 2 && card.Revision == 9 && card.Choices == 0x2A6 && card.InHub && card.Allows(0,0) && !card.Allows(0,1) && card.Allows(0,2) && card.Allows(1,0) &&
            card.Allows(2,2) && card.Allows(3,1) && !card.Allows(3,0) && !card.Allows(0,-1),"a station's card arrives whole");
        int answered = 0; byte[] big = new byte[150000], reply = null; bool refused = false;
        new Random(6).NextBytes(big);
        a.Answering = (who,said) => { answered++; return who == b.LocalId && said.Length == big.Length ? said.Reverse().ToArray() : null; };
        Check(b.Call(a.LocalId,big,data => reply = data,Environment.TickCount64) && !b.Call(b.LocalId,big,null,0) && !b.Call(a.LocalId,new byte[0],null,0),"a question is asked");
        for (int i = 0; i < 200 && reply == null; i++) { Run(); System.Threading.Thread.Sleep(20); }
        for (int i = 0; i < 20; i++) { Run(); System.Threading.Thread.Sleep(20); }
        Check(reply != null && reply.Reverse().SequenceEqual(big) && answered == 1 && b.OpenCalls == 0,"a long question and its answer arrive whole, once, through the host");
        host.Call(a.LocalId,new byte[] { 1 },data => refused = data != null && data.Length == 1 && data[0] == 0,Environment.TickCount64);
        for (int i = 0; i < 100 && !refused; i++) { Run(); System.Threading.Thread.Sleep(20); }
        Check(refused && answered == 2,"no is an answer too");
        foreach (var one in all) Console.WriteLine($"  {one.Sent.Sum(kind => kind.Packets)} messages in {one.WirePackets} packets, accepted {one.Accepted}, refused {one.Rejected}");
        Check(all.All(one => one.WirePackets > 0 && one.WirePackets < one.Sent.Sum(kind => kind.Packets)),"messages of one frame travel together");
        Console.WriteLine("PASS stations and their questions");
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(),"coop-proof-"+Guid.NewGuid().ToString("N"));
        using (var mine = FriendIdentity.Open(System.IO.Path.Combine(folder,"a")))
        using (var hosts = FriendIdentity.Open(System.IO.Path.Combine(folder,"h")))
        {
            Check(b.CodeOf(a.LocalId) == null,"no code without a key");
            a.Identity = mine;
            host.Identity = hosts;
            for (int i = 0; i < 600 && (host.CodeOf(a.LocalId) == null || a.CodeOf(host.LocalId) == null); i++) { Run(); System.Threading.Thread.Sleep(20); }
            Check(host.CodeOf(a.LocalId) == mine.Code && a.CodeOf(host.LocalId) == hosts.Code && a.HostId == host.LocalId,"host and guest prove their friend codes");
            Check(a.CodeOf(b.LocalId) == null && host.CodeOf(b.LocalId) == null && b.CodeOf(a.LocalId) == null,"a player without a key proves nothing");
            using var third = FriendIdentity.Open(System.IO.Path.Combine(folder,"b"));
            b.Identity = third;
            for (int i = 0; i < 1000 && (b.CodeOf(a.LocalId) == null || a.CodeOf(b.LocalId) == null); i++) { Run(); System.Threading.Thread.Sleep(20); }
            Check(b.CodeOf(a.LocalId) == mine.Code && a.CodeOf(b.LocalId) == third.Code,"guests prove their friend codes to each other through the host");
        }
        System.IO.Directory.Delete(folder,true);
        Console.WriteLine("PASS knocks reach the struck player once, through the host, and bad ones do not");
    }

    static void SoundCues()
    {
        var cue = new SoundCue
        {
            A = 1, B = -2, C = 3, D = int.MinValue, X = 4, Y = -5, Z = 6, Enemy = 0x99aabbccddeeff00,
            Kind = CueKind.Gunshot, Part = 3, Occlusion = 2, First = 7, Second = -8, Third = 9,
            Speech = "Hold on, I am coming \u00e9",
            Parameters = new[] { ("volume",.5f), ("pitch",-2f), ("distance",300f), (new string('p',32),100000f) }
        };
        var bytes = new byte[SoundCue.MaxSize+1];
        int length = cue.Write(bytes,9);
        var back = SoundCue.Read(bytes,length);
        Check(back != null && back.A == cue.A && back.B == cue.B && back.C == cue.C && back.D == cue.D &&
            back.X == cue.X && back.Y == cue.Y && back.Z == cue.Z && back.Enemy == cue.Enemy && back.Kind == cue.Kind &&
            back.Part == cue.Part && back.Occlusion == cue.Occlusion && back.First == cue.First &&
            back.Second == cue.Second && back.Third == cue.Third && back.Speech == cue.Speech &&
            back.Parameters.Length == 4,"cue round trip");
        for (int i = 0; i < 4; i++) Check(back.Parameters[i] == cue.Parameters[i],"cue parameter");
        for (int count = 0; count < length; count++) Check(SoundCue.Read(bytes,count) == null,$"truncated cue ({count})");
        Check(SoundCue.Read(bytes,length+1) == null && SoundCue.Read(bytes,SoundCue.MaxSize+1) == null,"overlong cue");

        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,1,bind);
        using var a = new PoseSession(key,1,bind,host.LocalEndpoint);
        using var b = new PoseSession(key,1,bind,host.LocalEndpoint);
        var all = new[] {host,a,b};
        var heard = new int[3];
        var from = new ulong[3];
        for (int i = 0; i < 3; i++)
        {
            int slot = i;
            all[i].SoundReceived += (player,got) =>
            {
                Check(got.Speech == cue.Speech && got.Parameters.Length == 4,"relayed cue content");
                heard[slot]++;
                from[slot] = player;
            };
        }
        long now = 0;
        void Pump()
        {
            now += 40;
            Thread.Sleep(10);
            host.Pump(now);
            Thread.Sleep(10);
            a.Pump(now); b.Pump(now);
        }
        for (uint i = 1; i <= 4; i++)
        {
            foreach (var session in all) session.Publish(Frame(i,i*40));
            Pump();
        }
        // A gunshot is repeated. Everything else is sent once.
        foreach (var kind in new[] { CueKind.Gunshot, CueKind.Plain })
        {
            cue.Kind = kind;
            Array.Clear(heard);
            Check(a.PublishSound(cue,kind == CueKind.Gunshot),"guest publishes");
            for (int i = 0; i < 6; i++) Pump();
            Check(heard[0] == 1 && heard[1] == 0 && heard[2] == 1 && from[0] == a.LocalId && from[2] == a.LocalId,
                $"guest cue relayed, not echoed ({heard[0]},{heard[1]},{heard[2]})");
            Array.Clear(heard);
            Check(host.PublishSound(cue,true),"host publishes");
            for (int i = 0; i < 6; i++) Pump();
            Check(heard[0] == 0 && heard[1] == 1 && heard[2] == 1 && from[1] == host.LocalId && from[2] == host.LocalId,
                $"host cue reaches guests once ({heard[0]},{heard[1]},{heard[2]})");
        }
        Console.WriteLine("PASS sound cues, packet lengths and relay");
    }

    static void SharedWounds()
    {
        var key = Guid.NewGuid();
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        using var host = new PoseSession(key,1,bind);
        using var hurt = new PoseSession(key,1,bind,host.LocalEndpoint);
        using var friend = new PoseSession(key,1,bind,host.LocalEndpoint);
        var all = new[] {host,hurt,friend};
        var seen = new int[3];
        var healed = new int[3];
        for (int i = 0; i < 3; i++)
        {
            int slot = i;
            all[i].Wounded += (player,x,y,z,amount) =>
            {
                if (amount < 0) { Check(player == hurt.LocalId && x == 0 && amount == -.25f,"healing content"); healed[slot]++; return; }
                Check(player == hurt.LocalId && x == .5f && y == -1 && z == 4 && amount == 25,"wound content");
                seen[slot]++;
            };
        }
        long now = 0;
        void Pump()
        {
            now += 40;
            Thread.Sleep(10);
            host.Pump(now);
            Thread.Sleep(10);
            hurt.Pump(now); friend.Pump(now);
        }
        hurt.Publish(Frame(1,10));
        friend.Publish(Frame(1,10));
        Pump();
        ulong id = hurt.LocalId;
        hurt.PublishWound(id,.5f,-1,4,25);
        friend.PublishWound(id,.5f,-1,4,25);
        foreach (float value in new[] { float.NaN, float.PositiveInfinity, 4.5f, -4.5f })
        {
            host.PublishWound(id,value,0,0,1);
            host.PublishWound(id,0,value,0,1);
            host.PublishWound(id,0,0,value,1);
        }
        foreach (float amount in new[] { float.NaN, float.PositiveInfinity, 0, -1.01f, 100001 })
            host.PublishWound(id,0,0,0,amount);
        host.PublishWound(id,.5f,0,0,-.5f);
        for (int i = 0; i < 4; i++) Pump();
        Check(seen[0] == 0 && seen[1] == 0 && seen[2] == 0,"guests cannot publish and bad wounds are dropped");
        host.PublishWound(id,.5f,-1,4,25);
        for (int i = 0; i < 6; i++) Pump();
        Check(seen[0] == 1 && seen[1] == 1 && seen[2] == 1,$"wound reaches all once ({seen[0]},{seen[1]},{seen[2]})");
        host.PublishWound(id,0,0,0,-.25f);
        for (int i = 0; i < 6; i++) Pump();
        Check(healed.All(h => h == 1) && seen[0] == 1,"healing reaches all once");
        Console.WriteLine("PASS wounds from the host, once each, hurt guest included");
    }

    static void HostPick()
    {
        var bind = new IPEndPoint(IPAddress.Loopback,0);
        var room = Guid.NewGuid();
        using var host = new PoseSession(room,1,bind) { CampaignEnabled = true };
        using var guest = new PoseSession(room,1,bind,host.LocalEndpoint) { CampaignEnabled = true };
        uint picked = 0, sequence = 0;
        long now = 0;
        host.PickedLoadout = () => picked;
        void Step()
        {
            now += 50;
            guest.Publish(Frame(++sequence,(uint)now));
            guest.Pump(now);
            Thread.Sleep(2);
            host.Publish(Frame(sequence,(uint)now));
            host.Pump(now);
            Thread.Sleep(2);
            guest.Pump(now);
        }
        bool Ask()
        {
            for (int i = 0; i < 40; i++)
            {
                if (guest.AskHostLoadout(now)) return true;
                Step();
            }
            return false;
        }
        Step(); Step();
        host.StartCampaign(501,now);
        for (int i = 0; i < 100 && !guest.CampaignSeed.HasValue; i++) Step();
        Check(guest.CampaignSeed == 501 && !Ask() && guest.HostLoadout == 0,"nothing picked yet");
        picked = 0x80000009;
        Check(Ask() && guest.HostLoadout == picked,"guest learns the pick");
        uint first = picked;
        picked = 12;
        for (int i = 0; i < 6; i++) Step();
        Check(guest.AskHostLoadout(now) && guest.HostLoadout == first,"the answer is kept for the run");
        // One session never changes its seed through the public calls, so set it here.
        var seed = typeof(PoseSession).GetProperty("CampaignSeed");
        seed.SetValue(host,502);
        seed.SetValue(guest,502);
        now += 200;
        Check(!guest.AskHostLoadout(now) && guest.HostLoadout == 0,"a new seed asks again");
        Check(Ask() && guest.HostLoadout == 12,"new pick for the new seed");
        Console.WriteLine("PASS guest learns the host's loadout pick");
    }

    static void BodyReach()
    {
        var body = new TrackedPose[4];
        for (int i = 0; i < 4; i++) body[i] = new TrackedPose(.4f*i,.15f,1,0,0,0,1);
        TrackedPose At(float x, float y, float z) => new TrackedPose(x,y,z,0,0,0,1);
        void Near(float got, float want) => Check(Math.Abs(got-want) < .001f,$"reach {got}, expected {want}");
        Near(Squad.Reach(At(.6f,.15f,1.5f),body),.5f);
        Near(Squad.Reach(At(.6f,.15f,1.8f),body),.8f);
        // Past the last joint the distance is to that joint, not the line carried on.
        Near(Squad.Reach(At(1.7f,.15f,1),body),.5f);

        bool Holds(TrackedPose head, TrackedPose hand)
        {
            var squad = new Squad();
            squad.Join(1,10).Damage(10);
            squad.Join(2,10);
            squad.Track(2,new PoseFrame(1,10,head,hand,hand).GrabBody(1,Side.Right),0);
            return squad.CanHold(2,hand,body,null);
        }
        var above = At(.6f,1.2f,1.5f);
        Check(Holds(above,At(.6f,.15f,1.5f)),"0.5 m beside the body and between joints holds");
        Check(!Holds(above,At(.6f,.15f,1.8f)),"0.8 m is too far");
        Check(!Holds(At(.6f,1.8f,1.5f),At(.6f,.15f,1.5f)),"hand over 1.5 m from the head");
        Console.WriteLine("PASS holding reach along a fallen body");
    }
}
