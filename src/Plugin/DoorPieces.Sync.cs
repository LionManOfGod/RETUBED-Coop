using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Footlong;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The host tells everybody which pieces are gone. Who slides a door tells everybody where it is.
    // Older versions do not know these words and only see whole doors, open or broken down.
    internal sealed partial class DoorPieces
    {
        internal const byte Word = 31;
        private const byte State = 1, Lost = 2, Sliding = 3, Free = 4, Button = 5, Alarm = 6, Struck = 7, Rammed = 8, Bashed = 9, FramePose = 10, Shoved = 11, Damage = 12;
        private const byte Later = 2;
        // For trials.
        internal static int Told, Heard, Rang;
        internal static bool Deaf;
        internal void TrialAgain() => players.Clear();

        private PoseSession session;
        private readonly Dictionary<ulong, (bool Knows, bool Asking, long Next, int Tries)> players = new Dictionary<ulong, (bool, bool, long, int)>();
        private readonly List<GameObject> sirens = new List<GameObject>();
        private long time;
        private uint stamp, slides = (uint)Environment.TickCount;

        // A word from the level before must not break a door in this one.
        private uint Stamp()
        {
            if (stamp != 0) return stamp;
            stamp = 2166136261;
            foreach (var door in All)
            {
                var at = door.Door ? door.Door.transform.position : Vector3.zero;
                foreach (int n in new[] { Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.y), Mathf.RoundToInt(at.z) }) stamp = unchecked((stamp ^ (uint)n) * 16777619);
            }
            return stamp = stamp == 0 ? 1 : stamp;
        }

        private byte[] Say(byte kind, Action<BinaryWriter> write)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(Word); writer.Write(kind); writer.Write(Stamp());
            write(writer);
            writer.Flush();
            return stream.ToArray();
        }

        private static void Write(BinaryWriter to, Vector3 v) { to.Write(v.x); to.Write(v.y); to.Write(v.z); }
        private static Vector3 Vector(BinaryReader from)
        {
            var v = new Vector3(from.ReadSingle(), from.ReadSingle(), from.ReadSingle());
            if (float.IsNaN(v.sqrMagnitude) || float.IsInfinity(v.sqrMagnitude)) throw new InvalidDataException();
            return v;
        }

        private readonly List<Wing> frames = new();
        private long frameTime;
        private uint sequence;

        private void SyncFrames()
        {
            if (session == null || time < frameTime || frames.Count == 0 || session.Tracks.Count == 0) return;
            frameTime = time + 150;
            foreach (var door in frames)
            {
                var b = door.FallenFrame;
                if (!b) continue;
                bool rest = b.IsSleeping();
                if (guest)
                {
                    // A guest pushing a previously resting door can wake it on the host.
                    if (door.SentRest && !rest && b.linearVelocity.sqrMagnitude > .02f)
                    {
                        session.Call(session.HostId, Say(Shoved, to => { to.Write((ushort)door.Index); to.Write((byte)door.Number); Write(to, b.linearVelocity); }), answer => { }, time);
                        door.SentRest = false;
                    }
                    continue;
                }
                if (rest && door.SentRest) continue;
                door.SentRest = rest;
                Tell(Say(FramePose, to =>
                {
                    to.Write((ushort)door.Index);
                    to.Write((byte)door.Number);
                    to.Write(++sequence);
                    to.Write(rest);
                    Write(to, b.position);
                    Write(to, b.rotation.eulerAngles);
                    Write(to, b.linearVelocity);
                    Write(to, b.angularVelocity);
                }));
            }
        }

        // Host: whoever has not got the whole picture yet gets it, and the news from then on.
        private void Talk(long now)
        {
            time = now;
            if (guest) return;
            foreach (ulong gone in players.Keys.Where(p => !session.Tracks.ContainsKey(p)).ToArray()) players.Remove(gone);
            foreach (ulong id in session.Tracks.Keys)
            {
                players.TryGetValue(id, out var so);
                if (so.Knows || so.Asking || now < so.Next || so.Tries > 40) continue;
                players[id] = (false, true, 0, so.Tries + 1);
                // What breaks while it is on the way is told as well. Hearing it twice does no harm.
                if (!session.Call(id, Whole(), answer =>
                {
                    if (!players.TryGetValue(id, out var then)) return;
                    bool knows = answer != null && answer.Length > 0 && answer[0] == StationDesk.Ok;
                    players[id] = (knows, false, time + 1500, then.Tries);
                    if (knows) foreach (var door in frames) door.SentRest = false;
                }, now)) players[id] = (false, false, now + 500, so.Tries);
            }
        }

        private byte[] Whole() => Say(State, to =>
        {
            to.Write(On);
            var some = On ? All.Where(d => d.Door && (d.Manual || d.Passable || d.NoButton || d.Wings.Any(w => w && (w.Fallen || w.FrameHurt > 0 || w.Lost > 0)))).ToArray() : Array.Empty<Leaves>();
            to.Write((ushort)some.Length);
            foreach (var door in some)
            {
                to.Write((ushort)door.Index);
                to.Write((byte)((door.NoButton ? 1 : 0) | (door.Manual ? 2 : 0)));
                to.Write((byte)door.Wings.Length);
                foreach (var wing in door.Wings)
                {
                    to.Write((byte)wing.Number);
                    to.Write(wing.Goal);
                    to.Write(wing.FrameHurt);
                    to.Write(wing.Fallen);
                    var gone = Enumerable.Range(0, wing.Gone.Length).Where(i => wing.Gone[i]).ToArray();
                    to.Write((byte)gone.Length);
                    foreach (int i in gone) to.Write((byte)i);
                }
            }
        });

        // Host to all who can follow, or whoever slides to everybody.
        private void Tell(byte[] word, ulong except = 0)
        {
            if (session == null) return;
            foreach (ulong id in session.Tracks.Keys.ToArray())
            {
                if (id == except || !guest && (!players.TryGetValue(id, out var so) || !so.Knows && !so.Asking)) continue;
                session.Call(id, word, answer => { }, time);
                Told++;
            }
        }

        private void TellLost(Wing wing, ICollection<int> pieces, Vector3 way, float power) => Tell(Say(Lost, to =>
        {
            to.Write((ushort)wing.Index); to.Write((byte)wing.Number); Write(to, way.normalized); to.Write(power);
            to.Write((byte)pieces.Count);
            foreach (int i in pieces) to.Write((byte)i);
        }));

        private void TellSlide(Leaves door, Wing wing, bool holding, float strain) => Tell(Say(Sliding, to =>
        {
            to.Write((ushort)door.Index); to.Write((byte)wing.Number); to.Write(wing.Goal); to.Write(holding); to.Write(strain); to.Write(door.Manual); to.Write(++slides);
        }));

        private void TellFree(Leaves door, bool open) => Tell(Say(Free, to => { to.Write((ushort)door.Index); to.Write(open); }));
        private void TellButton(Leaves door, Vector3 way) => Tell(Say(Button, to => { to.Write((ushort)door.Index); Write(to, way); }));

        private void TellAlarm(Leaves door)
        {
            Siren(door);
            Tell(Say(Alarm, to => to.Write((ushort)door.Index)));
        }

        private void TellHit(Wing wing, Vector3 at, float energy, Vector3 way)
        {
            if (session == null) return;
            session.Call(session.HostId, Say(Struck, to => { to.Write((ushort)wing.Index); to.Write((byte)wing.Number); Write(to, at); to.Write(energy); Write(to, way); }), answer => { }, time);
        }

        private void TellCrash(Leaves door, Vector3 at, Vector3 pace)
        {
            if (session == null) return;
            session.Call(session.HostId, Say(Rammed, to => { to.Write((ushort)door.Index); Write(to, at); Write(to, pace); }), answer => { }, time);
        }

        internal static byte[] Hear(PoseSession from, ulong who, byte[] data)
        {
            if (data.Length < 6 || data[0] != Word) return null;
            var doors = Active;
            if (doors == null || doors.session != from) return new[] { Later };
            try { return !doors.Hear(who, data) ? new[] { Later } : new[] { StationDesk.Ok }; }
            catch (Exception error) when (error is EndOfStreamException or InvalidDataException or IndexOutOfRangeException) { return new[] { StationDesk.No }; }
        }

        private bool Hear(ulong who, byte[] data)
        {
            using var from = new BinaryReader(new MemoryStream(data));
            from.ReadByte();
            byte kind = from.ReadByte();
            if (from.ReadUInt32() != Stamp()) return false;
            bool leader = guest && who == session.HostId;
            if (Deaf) return true;
            Heard++;
            Leaves Door() { var door = All[from.ReadUInt16()]; Prepare(door); return door; }
            Wing At(Leaves door) { int number = from.ReadByte(); return door.Wings.FirstOrDefault(w => w && w.Number == number) ?? throw new InvalidDataException(); }
            switch (kind)
            {
                case State when leader:
                    Turn(from.ReadBoolean());
                    for (int n = from.ReadUInt16(); n > 0; n--)
                    {
                        var door = Door();
                        byte flags = from.ReadByte();
                        for (int w = from.ReadByte(); w > 0; w--)
                        {
                            int number = from.ReadByte();
                            float goal = from.ReadSingle();
                            float hurt = from.ReadSingle();
                            bool fallen = from.ReadBoolean();
                            var gone = from.ReadBytes(from.ReadByte()).Select(b => (int)b).ToArray();
                            var wing = door.Wings.FirstOrDefault(x => x && x.Number == number);
                            if (!wing) continue;
                            wing.FrameHurt = Mathf.Max(wing.FrameHurt, hurt);
                            if (fallen) Detach(door, wing, Vector3.zero, false);
                            if (!wing.Fallen && (flags & 2) != 0) { ByHand(door); Place(wing, wing.Goal = Mathf.Clamp01(goal)); }
                            Fell(door, wing, gone, Vector3.zero, 0, false);
                        }
                        if ((flags & 1) != 0 && !door.NoButton && door.Button) DropButton(door, Vector3.up, false);
                    }
                    return true;
                case Lost when leader:
                {
                    var door = Door();
                    var wing = At(door);
                    var way = Vector(from);
                    float power = from.ReadSingle();
                    Fell(door, wing, from.ReadBytes(from.ReadByte()).Select(b => (int)b).ToArray(), way, power, true);
                    return true;
                }
                case Sliding:
                {
                    var door = Door();
                    var wing = At(door);
                    float goal = from.ReadSingle();
                    bool holding = from.ReadBoolean();
                    float strain = from.ReadSingle();
                    bool manual = from.ReadBoolean();
                    // A word that was lost is said again, and may come after a newer one. Older versions do not count theirs.
                    if (from.BaseStream.Position + 4 <= from.BaseStream.Length)
                    {
                        uint count = from.ReadUInt32();
                        if (wing.Slid.TryGetValue(who, out uint newest) && unchecked((int)(count - newest)) <= 0) return true;
                        wing.Slid[who] = count;
                    }
                    if (wing.Fallen) return true;
                    wing.HeldTill = holding ? Time.time + 1 : 0;
                    if (!On || !(goal >= 0 && goal <= 1) || !door.Door || DoorSmash.Is(door.Door)) return true;
                    if (door.Door.IsLocked && !door.Passable) goal = Mathf.Min(goal, Gives);
                    else if (manual && !Moves(door) && (door.Manual || Mathf.Abs(goal - wing.At) > .004f)) ByHand(door);
                    if (door.Manual && !held.Values.Any(h => h.Wing == wing)) wing.Goal = goal;
                    Pull(door, who, wing.Number, holding ? strain : 0);
                    return true;
                }
                case Free when leader:
                {
                    var door = Door();
                    bool open = from.ReadBoolean();
                    if (!door.Manual) return true;
                    foreach (var pair in held.ToArray()) if (pair.Value.Wing.Door == door.Door) pair.Key.ForceDrop();
                    bool there = door.Wings.All(w => w.Fallen || Mathf.Abs(w.At - (open ? 1 : 0)) < .05f);
                    if (!there) { Keep(door, () => door.Door.SetOpenInstantly(!open)); door.Manual = false; if (open) door.Door.Open(); else door.Door.Close(); }
                    else { door.Door.SetOpenInstantly(open); door.Manual = false; }
                    foreach (var wing in door.Wings) wing.At = wing.Goal = open ? 1 : 0;
                    return true;
                }
                case Damage when leader:
                {
                    var wing = At(Door());
                    wing.FrameHurt = Mathf.Max(wing.FrameHurt, from.ReadSingle());
                    return true;
                }
                case FramePose when leader:
                {
                    var door = Door();
                    var wing = At(door);
                    uint order = from.ReadUInt32();
                    bool rest = from.ReadBoolean();
                    var position = Vector(from);
                    var turn = Quaternion.Euler(Vector(from));
                    var velocity = Vector(from);
                    var spin = Vector(from);
                    if (order <= wing.LastPose) return true;
                    Detach(door, wing, velocity, false);
                    var body = wing.FallenFrame;
                    if (!body) return true;
                    wing.LastPose = order;
                    body.position = position;
                    body.rotation = turn;
                    body.linearVelocity = velocity;
                    body.angularVelocity = spin;
                    if (rest) body.Sleep();
                    wing.SentRest = rest;
                    return true;
                }
                case Shoved when !guest:
                {
                    var wing = At(Door());
                    var body = wing.FallenFrame;
                    var push = Vector(from);
                    if (body && Time.time >= wing.LastPush && Near(who, body.worldCenterOfMass, 3))
                    {
                        body.AddForce(Vector3.ClampMagnitude(push, 2), ForceMode.VelocityChange);
                        wing.LastPush = Time.time + .4f;
                    }
                    if (body) wing.SentRest = false;
                    return true;
                }
                case Bashed when leader: Crack(Door().Door.transform.position + Vector3.up, false, 3); return true;
                case Button when leader:
                {
                    var door = Door();
                    if (!door.NoButton && door.Button) DropButton(door, Vector(from), true);
                    return true;
                }
                case Alarm when leader: Siren(Door()); return true;
                case Struck when !guest:
                {
                    var door = Door();
                    var wing = At(door);
                    var at = Vector(from);
                    float energy = from.ReadSingle();
                    var way = Vector(from);
                    if (Near(who, at, 4)) Hit(wing, at, Mathf.Min(energy, 4000), way, physical: true);
                    return true;
                }
                case Rammed when !guest:
                {
                    var door = Door();
                    var at = Vector(from);
                    var pace = Vector(from);
                    if (On && Whole(door) && !door.Passable && Near(who, at, 5)) Ram(door, at, Vector3.ClampMagnitude(pace, 40), false);
                    return true;
                }
            }
            return true;
        }

        private bool Near(ulong who, Vector3 at, float reach) => session.Tracks.TryGetValue(who, out var track) && track.Latest.Head.IsValid &&
            (new Vector3(track.Latest.Head.X, track.Latest.Head.Y, track.Latest.Head.Z) - at).sqrMagnitude < reach * reach;

        // ---- The alarm of a forced door

        private const float SirenLasts = 20;
        private void Siren(Leaves door)
        {
            if (!door.Door) return;
            Rang++;
            siren ??= Wail();
            var place = new GameObject("Co-op break-in alarm");
            place.transform.position = door.Door.transform.position + Vector3.up * 2.6f;
            sirens.Add(place);
            Object.Destroy(place, SirenLasts + 1);
            GameSound.Play(siren, Rate, 1, place.transform, 2.2f);
            Debug.Log($"[Alarm] The siren at {door.Door.name} goes off.");
        }

        private void Silence()
        {
            foreach (var place in sirens) if (place) Object.Destroy(place);
            sirens.Clear();
        }

        // Two rough horns that take turns, unlike the game's own alarm.
        private static byte[] Wail()
        {
            var samples = new float[(int)(Rate * SirenLasts)];
            double phase = 0, second = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                double t = (double)i / Rate, beat = t % 1.1;
                double pitch = beat < .55 ? 622 : 415;
                phase += pitch / Rate;
                second += pitch * 1.012 / Rate;
                double saw = 2 * (phase % 1) - 1, other = 2 * (second % 1) - 1;
                double edge = System.Math.Min(1, System.Math.Min(beat % .55, .55 - beat % .55) * 60);
                samples[i] = (float)(System.Math.Tanh(1.4 * (saw + other)) * .42 * edge * System.Math.Min(1, (SirenLasts - t) * .7));
            }
            return GameSound.Pcm(samples);
        }
    }
}
