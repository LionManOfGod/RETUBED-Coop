using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace RetubedCoop
{
    // Who should run the game for everybody. In the Hub the host measures the line to each guest, straight between
    // the two PCs, and hears how fast each PC is. When another PC is clearly better, the room moves there.
    // The player who opened the room stays its leader wherever it runs.
    public sealed partial class PoseSession
    {
        private const byte GaugePacket = 106, RoomCardPacket = 107;
        private const int GaugeSize = 64, LoadSize = 1100, RoomCardSize = 32 + 4 * 9 + CardTitle, CardTitle = 16;
        private enum GaugeKind : uint { About = 1, Ping, Pong, Order, Load, Result }
        // Thousands of bits a second, a fifth of a second each.
        private static readonly int[] LoadSteps = { 1000, 2000, 4000, 8000, 16000, 24000 };
        internal const int StepMs = 200;
        private const int QuietMs = 500, PingCount = 20, GaugeTries = 3, PhaseMs = 5000;
        // What one more player costs the host, with room to spare. Twelve players took 289 KB/s for movement alone.
        internal const int NeedPerPlayer = 2500;
        // Another PC has to be this much better. Otherwise the room would jump back and forth.
        internal const float Margin = 1.3f;

        // The room itself: how to find it again, and who leads it.
        internal readonly struct RoomCard
        {
            internal readonly ulong Token;
            internal readonly uint Lookup, Selector, Kind;
            internal readonly string Title;
            internal RoomCard(ulong token, uint lookup, uint selector, uint kind, string title) { Token = token; Lookup = lookup; Selector = selector; Kind = kind; Title = title ?? ""; }
        }

        // This PC, told to the host. Pace: millionths of a second for a fixed piece of work, so less is better.
        internal uint OwnPace, OwnFrame = 10;
        internal bool OwnCalm;
        // Everybody here is this player's friend. This PC does not run other players' rooms.
        internal bool OwnKnowsAll { get; set; }
        internal bool OwnStays { get; set; }
        internal ulong OwnLead { get; set; }

        // Host: measure now. Only while everybody is in the Hub.
        internal bool Gauging { get; set; }
        // Host: a room that somebody else leads. Guest: as the host said.
        internal RoomCard? Led { get; set; }
        // Host: everybody goes to this player's room. Guest: as the host said.
        internal ulong MovingTo { get => movingTo; set { if (movingTo == value) return; movingTo = value; nextRoomCard = 0; } }
        private ulong movingTo;
        // The player who leads this room, or 0 when it is the host or nobody here.
        internal ulong LeaderId { get; private set; }
        internal bool LeaderHere => LeaderId != 0 && LeaderId != (host == null ? LocalId : HostId) && (LeaderId == LocalId || tracks.ContainsKey(LeaderId));
        // Guest: the levers work here too, by way of the host.
        internal bool MayPull => host != null && (Server || LeaderHere && LeaderId == LocalId);

        internal sealed class Gauge
        {
            // Thousands of bits a second. 0: not known.
            internal int Up, Down;
            internal readonly List<long> Times = new List<long>();
            internal int Asked, Tries, Phase; // 0 pings, 1 their upload, 2 ours, 3 done
            internal uint Round;
            internal long Next, Until, AboutAt = long.MinValue / 2, Since = -1;
            internal uint Pace, Frame, Flags;
            internal ulong Lead;
            internal bool Done => Phase == 3;
            internal bool Failed => Tries >= GaugeTries && Phase != 3;
            internal float Loss => Asked == 0 ? 1 : 1 - Math.Min(1f, Times.Count / (float)Asked);
            internal float Ping => Times.Count == 0 ? 999 : Times.OrderBy(t => t).ElementAt(Times.Count / 2);
        }
        private readonly Dictionary<ulong, Gauge> gauges = new Dictionary<ulong, Gauge>();
        internal Gauge GaugeOf(ulong id) => gauges.TryGetValue(id, out var gauge) ? gauge : null;

        // One run of loads that goes out, and one that comes in.
        private sealed class Burst { internal IPEndPoint To; internal uint Round; internal int Step, Top; internal long Began; internal double Sent; }
        private Burst burst;
        private sealed class Intake { internal ulong From; internal uint Round; internal long Last; internal readonly long[] Bytes = new long[LoadSteps.Length], First = new long[LoadSteps.Length], End = new long[LoadSteps.Length]; }
        private Intake intake;
        private uint lastRound, gaugeRound = (uint)Environment.TickCount;
        private int resultLeft;
        private uint resultRound, resultRate;
        private long nextResult, nextAbout, nextRoomCard;
        private uint roomCardSequence = (uint)Environment.TickCount;
        private byte[] loadBuffer;

        internal int NeedKbps => Math.Max(1, tracks.Count) * NeedPerPlayer;

        // How well a PC would do as host. At most 1. ping: the average to the others.
        internal static float HostScore(int kbps, int need, float loss, float ping, uint pace, uint bestPace, uint frame)
        {
            float line = Math.Min(1f, kbps / (float)Math.Max(1, need));
            float sure = Math.Max(.1f, 1 - 4 * loss);
            float near = 150f / (150 + Math.Max(0, ping));
            float fast = pace == 0 || bestPace == 0 ? .4f : .4f + .6f * Math.Min(1f, bestPace / (float)pace);
            float smooth = Math.Min(1f, 17f / Math.Max(1, frame));
            return line * sure * near * fast * smooth;
        }

        // Host: who should run the game, or 0 to leave it. Every guest has to be measured and free to move.
        // Host: how well this player's PC would run the room, as measured in the Hub. 0: not known.
        internal float HeirScore(ulong id)
        {
            if (!(GaugeOf(id) is { Done: true } gauge)) return 0;
            uint best = gauges.Values.Select(g => g.Pace).Where(p => p != 0).DefaultIfEmpty(0u).Min();
            return (float)Math.Round(HostScore(gauge.Up, NeedKbps, gauge.Loss, gauge.Ping, gauge.Pace, best, gauge.Frame), 1);
        }

        internal ulong BestHost(long now, Func<ulong, Gauge, bool> may, out string why)
        {
            why = "";
            if (host != null || tracks.Count == 0) return 0;
            var all = tracks.Keys.Select(id => (Id: id, Gauge: GaugeOf(id))).ToArray();
            if (all.Any(a => a.Gauge == null || !a.Gauge.Done && !a.Gauge.Failed || now - a.Gauge.AboutAt > 5000 || (a.Gauge.Flags & 1) == 0)) return 0;
            // The host's own line is only known from somebody who could be measured.
            if (!all.Any(a => a.Gauge.Done)) return 0;
            int need = NeedKbps;
            uint best = all.Select(a => a.Gauge.Pace).Append(OwnPace).Where(p => p != 0).DefaultIfEmpty(0u).Min();
            float own = HostScore(all.Max(a => a.Gauge.Down), need, all.Min(a => a.Gauge.Loss), all.Average(a => a.Gauge.Ping), OwnPace, best, OwnFrame);
            why = $"this PC {own:F2}";
            ulong chosen = 0;
            float top = own * Margin;
            foreach (var (id, gauge) in all)
            {
                if (!gauge.Done) continue;
                // Two guests never spoke with each other. Through the host is the longest way they can have.
                float ping = (gauge.Ping + all.Where(a => a.Id != id).Sum(a => gauge.Ping + a.Gauge.Ping)) / all.Length;
                float score = HostScore(gauge.Up, need, gauge.Loss, ping, gauge.Pace, best, gauge.Frame);
                bool free = may(id, gauge);
                why += $", {NameOf(id) ?? "a player"} {score:F2} ({gauge.Up / 1000f:F0} up, {gauge.Ping:F0} ms, {gauge.Loss * 100:F0}% lost{(free ? "" : ", not possible")})";
                if (!free || score <= top) continue;
                top = score;
                chosen = id;
            }
            return chosen;
        }

        private void SendGauge(IPEndPoint to, GaugeKind kind, uint round, uint a = 0, uint b = 0, uint c = 0, uint d = 0, uint e = 0)
        {
            var data = new byte[GaugeSize];
            PosePacket.WriteHeader(data, session, room, GaugePacket, LocalId);
            PosePacket.Write(data, 32, (uint)kind);
            PosePacket.Write(data, 36, round);
            PosePacket.Write(data, 40, a);
            PosePacket.Write(data, 44, b);
            PosePacket.Write(data, 48, c);
            PosePacket.Write(data, 52, d);
            PosePacket.Write(data, 56, e);
            Send(data, to, data.Length);
        }

        private void UpdateBestHost(long now)
        {
            if (LocalId == 0) return;
            TellCard(now);
            if (tracks.Count == 0) return;
            if (host != null && OwnPace != 0 && now >= nextAbout)
            {
                nextAbout = now + (CampaignSeed.HasValue ? 2000 : 700);
                SendGauge(host, GaugeKind.About, 0, OwnPace, OwnFrame, (OwnCalm ? 1u : 0u) | (OwnKnowsAll ? 2u : 0u) | (OwnStays ? 4u : 0u), (uint)OwnLead, (uint)(OwnLead >> 32));
            }
            if (CampaignSeed.HasValue) { burst = null; intake = null; return; }
            SendLoads(now);
            FinishIntake(now);
            if (host != null)
            {
                if (resultLeft == 0 || now < nextResult) return;
                resultLeft--;
                nextResult = now + 150;
                SendGauge(host, GaugeKind.Result, resultRound, resultRate);
                return;
            }
            Measure(now);
        }

        // Host: one guest after the other, so that they do not share the line.
        private void Measure(long now)
        {
            foreach (ulong gone in gauges.Keys.Where(k => !tracks.ContainsKey(k)).ToArray()) gauges.Remove(gone);
            foreach (ulong id in tracks.Keys) if (!gauges.ContainsKey(id)) gauges[id] = new Gauge();
            if (!Gauging) { if (burst != null && host == null) burst = null; return; }
            bool settling = false;
            foreach (var pair in gauges)
            {
                var gauge = pair.Value;
                if (gauge.Phase != 0 || !routes.TryGetValue(pair.Key, out var to)) continue;
                if (gauge.Since < 0) gauge.Since = now;
                if (gauge.Asked == PingCount && now >= gauge.Next) continue;
                settling = true;
                // The connection and the Hub settle first.
                if (now - gauge.Since < 2000 || now < gauge.Next || gauge.Asked == PingCount) continue;
                gauge.Asked++;
                gauge.Next = now + (gauge.Asked == PingCount ? 1000 : 100);
                SendGauge(to, GaugeKind.Ping, (uint)gauge.Asked, (uint)now);
            }
            // A full line would spoil the times.
            if (settling) return;
            foreach (var pair in gauges.OrderBy(g => g.Key))
            {
                var gauge = pair.Value;
                if (gauge.Done || gauge.Tries >= GaugeTries || !routes.TryGetValue(pair.Key, out var to)) continue;
                if (gauge.Phase == 0) Begin(gauge, 1, now);
                if (gauge.Phase == 1)
                {
                    if (now >= gauge.Until) { gauge.Tries++; if (gauge.Tries < GaugeTries) Begin(gauge, 1, now); return; }
                    if (now >= gauge.Next && (intake == null || intake.Round != gauge.Round)) { gauge.Next = now + 300; SendGauge(to, GaugeKind.Order, gauge.Round, (uint)Top()); }
                    return;
                }
                if (now >= gauge.Until) { gauge.Tries++; if (gauge.Tries < GaugeTries) Begin(gauge, 2, now); return; }
                if (burst == null && gauge.Next == 0) { gauge.Next = 1; burst = new Burst { To = to, Round = gauge.Round, Top = Top(), Began = now }; }
                return;
            }
        }

        private int Top() => Math.Min(LoadSteps[LoadSteps.Length - 1], NeedKbps * 2);

        private void Begin(Gauge gauge, int phase, long now)
        {
            gauge.Phase = phase;
            gauge.Round = ++gaugeRound;
            gauge.Until = now + PhaseMs;
            gauge.Next = 0;
        }

        private void SendLoads(long now)
        {
            if (burst == null) return;
            long at = now - burst.Began;
            int step = (int)(at / StepMs), last = Array.FindIndex(LoadSteps, s => s >= burst.Top);
            if (last < 0) last = LoadSteps.Length - 1;
            if (step > last) { burst = null; return; }
            if (step != burst.Step) { burst.Step = step; burst.Sent = 0; }
            // Random, so that nothing on the way can shrink it.
            loadBuffer ??= RoomExchange.Random(LoadSize);
            double due = LoadSteps[step] / 8.0 * Math.Min(StepMs, at - step * StepMs + 14);
            PosePacket.WriteHeader(loadBuffer, session, room, GaugePacket, LocalId);
            PosePacket.Write(loadBuffer, 32, (uint)GaugeKind.Load);
            PosePacket.Write(loadBuffer, 36, burst.Round);
            PosePacket.Write(loadBuffer, 40, (uint)step);
            for (int i = 0; i < 60 && burst.Sent < due; i++) { Send(loadBuffer, burst.To, LoadSize); burst.Sent += LoadSize; }
        }

        private void FinishIntake(long now)
        {
            if (intake == null || now - intake.Last < QuietMs) return;
            var got = intake;
            intake = null;
            int rate = 0;
            for (int i = 0; i < LoadSteps.Length; i++)
            {
                if (got.Bytes[i] == 0) continue;
                int kbps = (int)(got.Bytes[i] * 8 / Math.Max(StepMs, got.End[i] - got.First[i]));
                // A step that came through nearly whole counts in full: the picture rate cuts the edges off.
                if (kbps >= LoadSteps[i] * .85f) kbps = LoadSteps[i];
                rate = Math.Max(rate, kbps);
            }
            if (host != null) { resultRound = got.Round; resultRate = (uint)rate; resultLeft = 6; nextResult = 0; return; }
            var gauge = GaugeOf(got.From);
            if (gauge == null || gauge.Phase != 1 || gauge.Round != got.Round) return;
            gauge.Up = rate;
            Begin(gauge, 2, now);
        }

        private bool ReceiveGauge(IPEndPoint source, int length, long now)
        {
            if (length != GaugeSize && length != LoadSize || !PosePacket.ReadHeader(incoming, length, session, room, GaugePacket, length, out ulong player) || !ShirtSender(source, player)) return false;
            var kind = (GaugeKind)PosePacket.Read(incoming, 32);
            uint round = PosePacket.Read(incoming, 36), a = PosePacket.Read(incoming, 40);
            if ((kind == GaugeKind.Load) != (length == LoadSize)) return false;
            if (kind == GaugeKind.Load)
            {
                if (a >= LoadSteps.Length || CampaignSeed.HasValue) return false;
                if (host == null && (GaugeOf(player) is not { Phase: 1 } waits || waits.Round != round)) return true;
                if (host != null && round == resultRound) return true;
                if (intake == null || intake.Round != round || intake.From != player) intake = new Intake { From = player, Round = round };
                if (intake.Bytes[a] == 0) intake.First[a] = now;
                intake.Bytes[a] += length;
                intake.End[a] = intake.Last = now;
                return true;
            }
            if (host != null)
            {
                if (kind == GaugeKind.Ping) { SendGauge(host, GaugeKind.Pong, round, a); return true; }
                if (kind != GaugeKind.Order || CampaignSeed.HasValue) return false;
                if (round == lastRound || burst != null) return true;
                lastRound = round;
                burst = new Burst { To = host, Round = round, Top = (int)Math.Min(a, (uint)LoadSteps[LoadSteps.Length - 1]), Began = now };
                return true;
            }
            if (!gauges.TryGetValue(player, out var gauge)) gauges[player] = gauge = new Gauge();
            switch (kind)
            {
                case GaugeKind.About:
                    gauge.Pace = a;
                    gauge.Frame = PosePacket.Read(incoming, 44);
                    gauge.Flags = PosePacket.Read(incoming, 48);
                    gauge.Lead = PosePacket.Read(incoming, 52) | (ulong)PosePacket.Read(incoming, 56) << 32;
                    gauge.AboutAt = now;
                    return true;
                case GaugeKind.Pong:
                    if (gauge.Phase == 0 && gauge.Times.Count < gauge.Asked) gauge.Times.Add(unchecked((uint)now - a));
                    return true;
                case GaugeKind.Result:
                    if (gauge.Phase != 2 || gauge.Round != round) return true;
                    gauge.Down = (int)Math.Min(a, 1000000);
                    gauge.Phase = 3;
                    return true;
                default: return false;
            }
        }

        // Host: who leads, and how the room is found again when it moves or this PC goes away.
        private void TellCard(long now)
        {
            if (host != null) return;
            LeaderId = Led is { Token: not 0 } own ? gauges.Where(g => tracks.ContainsKey(g.Key) && g.Value.Lead == own.Token).Select(g => g.Key).FirstOrDefault() : 0;
            if (!(Led is { } card) || card.Token == 0 || tracks.Count == 0 || now < nextRoomCard) return;
            nextRoomCard = now + (MovingTo != 0 ? 150 : 1000);
            var data = new byte[RoomCardSize];
            PosePacket.WriteHeader(data, session, room, RoomCardPacket, LocalId);
            PosePacket.Write(data, 32, ++roomCardSequence);
            PosePacket.Write(data, 36, (uint)MovingTo);
            PosePacket.Write(data, 40, (uint)(MovingTo >> 32));
            PosePacket.Write(data, 44, (uint)LeaderId);
            PosePacket.Write(data, 48, (uint)(LeaderId >> 32));
            // Everybody in the room may know it: it only tells the leader's own PC that it is the leader.
            PosePacket.Write(data, 52, (uint)card.Token);
            PosePacket.Write(data, 56, (uint)(card.Token >> 32));
            PosePacket.Write(data, 60, card.Lookup);
            PosePacket.Write(data, 64, card.Selector | card.Kind << 24);
            for (int i = 0; i < Math.Min(card.Title.Length, CardTitle); i++) data[68 + i] = (byte)card.Title[i];
            Tell(data, data.Length, 0, false);
        }

        private bool ReceiveRoomCard(IPEndPoint source, int length)
        {
            if (host == null || !PosePacket.ReadHeader(incoming, length, session, room, RoomCardPacket, RoomCardSize, out ulong player) || !ShirtSender(source, player) || player != HostId) return false;
            if (!Fresh(player, RoomCardPacket, PosePacket.Read(incoming, 32))) return true;
            ulong Id(int at) => PosePacket.Read(incoming, at) | (ulong)PosePacket.Read(incoming, at + 4) << 32;
            uint last = PosePacket.Read(incoming, 64);
            var title = new System.Text.StringBuilder();
            for (int i = 0; i < CardTitle && incoming[68 + i] != 0; i++) title.Append((char)incoming[68 + i]);
            var card = new RoomCard(Id(52), PosePacket.Read(incoming, 60), last & 0xFFFFFF, last >> 24, title.ToString());
            if (card.Token == 0) return false;
            Led = card;
            LeaderId = Id(44);
            if (!CampaignSeed.HasValue) MovingTo = Id(36);
            return true;
        }
    }
}
