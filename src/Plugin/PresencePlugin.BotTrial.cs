using System;
using System.Linq;
using Footlong;
using Footlong.PortCompat;
using UnityEngine;
using UnityEngine.AI;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The Timmies walk about and go through a door while nobody is near. Then the host
        // comes close and fights them, and two of them fall. The guest looks on.
        private float botClosest = float.MaxValue;
        private long botMoved;
        private int botShots, botScares, botPictures;
        // A short tone for every line of every bot, in a zip as the recorder page makes it.
        internal static void VoicesInTrial()
        {
            using var zip = new System.IO.Compression.ZipArchive(System.IO.File.Create(System.IO.Path.Combine(VoiceBank.Folder, "trial (1).zip")), System.IO.Compression.ZipArchiveMode.Create);
            for (int kind = 0; kind < RaidBots.Kinds; kind++)
                for (int number = 1; number <= RaidBots.StyleOf(kind).Most; number++)
                    // Who has real recordings in the plugin keeps them.
                    if (!typeof(VoiceBank).Assembly.GetManifestResourceNames().Any(n => n.EndsWith("/" + BotVoice.Character(kind, number) + ".zip", StringComparison.Ordinal))) foreach (string line in BotVoice.Moments.Keys)
                    {
                        // One that falls back to another moment.
                        if (line == "cut") continue;
                        using var to = new System.IO.BinaryWriter(zip.CreateEntry("voices/" + BotVoice.Character(kind, number) + "/" + line + "-2.wav").Open());
                        int count = 12000;
                        to.Write(0x46464952); to.Write(36 + count * 2); to.Write(0x45564157);
                        to.Write(0x20746d66); to.Write(16); to.Write((short)1); to.Write((short)1); to.Write(24000); to.Write(48000); to.Write((short)2); to.Write((short)16);
                        to.Write(0x61746164); to.Write(count * 2);
                        for (int i = 0; i < count; i++) to.Write((short)(8000 * Mathf.Sin(i * .1f)));
                    }
        }

        private void VoicesHeard(int least)
        {
            RaidNeed(BotVoice.Heard.Count >= least, $"only {BotVoice.Heard.Count} recordings were played");
            RaidPass($"heard {BotVoice.Said} recorded lines, {BotVoice.Heard.Count} different: {string.Join(" ", BotVoice.Heard)}");
        }

        private void UpdateBotTrial(long now, RaidMode raid)
        {
            if (guest) { BotGuest(now); return; }
            var bots = raid.Bots.FirstOrDefault();
            if (raidStep == 1)
            {
                if (bots == null) { RaidNeed(now < raidAt + 20000, "no bots came"); return; }
                RaidNeed(raid.Bots.Count == 1 && raid.Bots[0].Squad != raid.Bots.ElementAtOrDefault(1)?.Squad || raid.Bots.Count == 2, "wrong number of squads");
                Debug.Log("[Bots] Squads: " + string.Join(", ", raid.Bots.Select(b => $"{b.Members.Count} {b.Squad}")));
                RaidNeed(bots.Members.All(b => b.Figure != null && b.Figure.Meshes > 0 && b.Figure.Hands == 2), "a bot has no gun or hands");
                var spot = bots.Members[0].Body.transform.position;
                float apart = Mathf.Min((spot - player.Head.position).magnitude, targets.Values.Min(t => (t.HeadPosition - spot).magnitude));
                RaidPass($"has {bots.Members.Count} {bots.Squad} with guns in their hands, {apart:F0} m away");
                raidStep = bots.Squad == RaidBots.Kind.Stalker ? 10 : 2;
                raidAt = now;
            }
            else if (raidStep >= 10) StalkerTrial(now, bots);
            else if (raidStep == 2)
            {
                if (bots.Breached == 0) { RaidNeed(now < raidAt + 110000, "no door was breached: " + bots.State); return; }
                RaidPass($"saw them breach a door after {(now - raidAt) / 1000} s");
                raidStep = 3;
                raidAt = now;
                botShots = 0;
            }
            else if (raidStep == 3 || raidStep == 4 && botShots == 0 && now > botMoved + 4000)
            {
                botMoved = now;
                // Ends up where they can see the host.
                var one = bots.Members.First(b => b.Alive).Body;
                var chest = one.body.links[2].transform.position;
                string Mind(Sosig a) => $"{a.name} threat={a.brain.HasMainThreat} seen={a.brain.MainThreatSeeDuration:F1} armed={a.brain.Armed} fear={a.brain.IsDemoralized} neutral={a.brain.neutralSecurity} team={a.team} {a.brain.CurrentBehavior?.GetType().Name} {(a.body.HeadLink.transform.position - player.Head.position).magnitude:F1} m clear={!Physics.Linecast(a.body.HeadLink.transform.position, player.Head.position, out var hit, ~0, QueryTriggerInteraction.Ignore)} {(hit.collider ? hit.collider.name : "")}";
                foreach (var a in Singleton<AIManager>.I.sosigs.Where(s => s && s.isActiveAndEnabled && s.brain).OrderBy(s => (s.transform.position - player.Head.position).sqrMagnitude).Take(5)) Debug.Log("[Bots] mind " + Mind(a));
                for (int i = 0; i < 24; i++)
                {
                    var at = one.transform.position + Quaternion.Euler(0, i * 15, 0) * one.transform.forward * (i < 12 ? 6 : 3.5f);
                    if (!NavMesh.SamplePosition(at, out var floor, 1, NavMesh.AllAreas) || NavMesh.Raycast(one.transform.position, floor.position, out _, NavMesh.AllAreas)) continue;
                    player.Teleport(floor.position + Vector3.up * .05f, Vector3.ProjectOnPlane(chest - floor.position, Vector3.up));
                    break;
                }
                if (raidStep == 4) return;
                PortGameEvents.Shot += CountBotShot;
                raidStep = 4;
                raidAt = now;
            }
            else if (raidStep == 4)
            {
                if (local.Health < local.Maximum * .6f) local.Health = local.Maximum;
                if (now < raidAt + 25000 && botShots < 40) return;
                RaidNeed(botShots > 5, "they did not shoot: " + bots.State);
                RaidPass($"was shot at {botShots} times in {(now - raidAt) / 1000} s");
                botScares = bots.Members.Sum(b => b.Mind.Scares);
                var hurt = bots.Members.Last(b => b.Alive).Body.body;
                foreach (int part in new[] { 2, 1 }) ShootInTrial(hurt.links[part], -hurt.links[part].transform.forward);
                Debug.Log($"[Wounds] Host passed on {WoundRelay.Sent}.");
                bots.Members.First(b => b.Alive).Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                raidStep = 5;
                raidAt = now;
            }
            else if (raidStep == 5)
            {
                if (now < raidAt + 3000) return;
                bool nervous = bots.Squad == RaidBots.Kind.Timmy || bots.Squad == RaidBots.Kind.Magpie;
                RaidNeed(nervous == (bots.Members.Sum(b => b.Mind.Scares) > botScares || bots.Members.Any(b => b.Mind.Scared)), "fear is wrong for " + bots.Squad);
                RaidNeed(bots.Drops > 0, "no gun was dropped");
                var dropped = bots.Members.First(b => !b.Alive && b.Dropped).Dropped;
                var gun = dropped.GetComponentInChildren<FirearmBase>();
                var mag = gun.GetMagazineWell(0).CurrentMagazine;
                RaidNeed(mag, "the dropped gun has no magazine");
                RaidNeed(shared.RegisteredItem(SharedItems.Primary(gun.GetComponent<Interactable>())), "the dropped gun is not shared");
                RaidPass($"found a real {gun.itemDef.name} with {mag.RoundCount()} rounds, and the others {(nervous ? "ran" : "stayed")}");
                PortGameEvents.Shot -= CountBotShot;
                raidStep = 6;
                raidAt = now + 12000;
            }
            else if (raidStep == 6 && now >= raidAt) { raidStep = 7; Debug.Log("[Bots] " + bots.State); VoicesHeard(5); FinishAloneTrial(); }
        }

        // The host turns his back until he is shot at, and then looks at the Stalker.
        private float stalkerNearest = float.MaxValue;
        private NavMeshPath stalkerWay;
        private Door hushDoor;
        private int hushMotors, hushButtons;
        private void StalkerTrial(long now, RaidBots bots)
        {
            stalkerWay ??= new NavMeshPath();
            var one = bots.Members[0];
            var way = Vector3.ProjectOnPlane(one.Body.body.HeadLink.transform.position - player.Head.position, Vector3.up);
            stalkerNearest = Mathf.Min(stalkerNearest, way.magnitude);
            void Turn(Vector3 to) => player.Teleport(player.transform.position, to);
            if (local.Health < local.Maximum * .6f) local.Health = local.Maximum;
            if (raidStep == 10)
            {
                PortGameEvents.Shot += CountBotShot;
                // He follows whoever is nearest. That should be the host, around some corner.
                for (int i = 0; i < 200; i++)
                {
                    var spot = one.Body.transform.position + Quaternion.Euler(0, i * 37, 0) * Vector3.forward * (18 + i % 12);
                    if (!NavMesh.SamplePosition(spot, out var floor, 1, NavMesh.AllAreas) || NavMesh.CalculatePath(one.Body.transform.position, floor.position, NavMesh.AllAreas, stalkerWay) == false ||
                        stalkerWay.status != NavMeshPathStatus.PathComplete || !Physics.Linecast(floor.position + Vector3.up * 1.6f, one.Body.body.HeadLink.transform.position)) continue;
                    player.Teleport(floor.position + Vector3.up * .05f, -way);
                    break;
                }
                raidStep = 11;
            }
            if (raidStep == 11)
            {
                if (now > botMoved + 2000) { botMoved = now; Turn(-way); }
                if (botShots < 3) { RaidNeed(now < raidAt + 150000, $"the Stalker did not strike, nearest {stalkerNearest:F0} m: " + bots.State); return; }
                RaidPass($"was ambushed from behind after {(now - raidAt) / 1000} s, {way.magnitude:F0} m away");
                botPictures = bots.Flights;
                raidStep = 12;
                raidAt = now;
            }
            else if (raidStep == 12)
            {
                if (now > botMoved + 300) { botMoved = now; Turn(way); }
                if (bots.Hunting != RaidBots.Hunt.Flee) { RaidNeed(now < raidAt + 12000, "the Stalker did not flee: " + bots.State); return; }
                RaidPass($"saw the Stalker flee {(bots.Flights > botPictures ? "when looked at" : "after his shots")}");
                stalkerNearest = way.magnitude;
                foreach (int part in new[] { 2, 1 }) ShootInTrial(one.Body.body.links[part], -one.Body.body.links[part].transform.forward);
                raidStep = 13;
                raidAt = now;
            }
            else if (raidStep == 13 && now > raidAt + 7000)
            {
                Debug.Log($"[Bots] The Stalker ran from {stalkerNearest:F0} m to {way.magnitude:F0} m.");
                one.Body.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
                raidStep = 14;
                raidAt = now;
            }
            else if (raidStep == 14 && now > raidAt + 3000)
            {
                RaidNeed(one.Dropped, "no gun was dropped");
                PortGameEvents.Shot -= CountBotShot;
                raidStep = 15;
                Debug.Log($"[Hush] On his own: {Hush.Motors} motors, {Hush.Buttons} buttons.");
                hushDoor = bots.TrialDoor(player.Head.position);
                RaidNeed(hushDoor, "no closed door to try");
                hushMotors = Hush.Motors;
                hushButtons = Hush.Buttons;
                Hush.Open(hushDoor, true);
                raidAt = now;
            }
            else if (raidStep == 15 && now > raidAt + 3000)
            {
                RaidNeed(!hushDoor.IsNotOpen && Hush.Is(hushDoor) && Hush.Motors > hushMotors && Hush.Buttons > hushButtons,
                    $"his door is not quiet: open={!hushDoor.IsNotOpen} quiet={Hush.Is(hushDoor)} motors={Hush.Motors} buttons={Hush.Buttons}");
                // Somebody else uses it.
                hushDoor.AgentOpen();
                RaidNeed(!Hush.Is(hushDoor), "a door stays quiet for others");
                RaidPass("opened a door without a sound, and it sounds again for others");
                raidStep = 16;
                Debug.Log("[Bots] " + bots.State);
                VoicesHeard(3);
                FinishAloneTrial();
            }
        }

        private void CountBotShot(Vector3 at, UnityEngine.Object source)
        {
            if (source is SosigGun gun && gun.Holdable && gun.Holdable.heldBy != null && RaidBots.Of(gun.Holdable.heldBy.hands.sosig) != null) botShots++;
        }

        private void BotGuest(long now)
        {
            var seen = enemies.Bots.ToArray();
            if (raidStep == 1)
            {
                if (seen.Length < 1 || now < raidAt + 6000 || seen.Any(b => b.Figure == null)) return;
                RaidNeed(seen.All(b => b.OwnShirt && b.Figure.Hands == 2), "a bot looks wrong here");
                OwnBodyInTrial("raid");
                RaidPass($"sees {seen.Length} bots in their shirts with hands on their guns");
                raidStep = 2;
                raidAt = now + 4000;
            }
            else if (raidStep == 2)
            {
                if (now >= raidAt && botPictures < 8)
                {
                    var one = seen.OrderBy(b => b.BotKind).ThenBy(b => b.BotNumber).ElementAtOrDefault(botPictures % Mathf.Max(1, seen.Length));
                    if (one != null)
                    {
                        var chest = one.Limb(2);
                        StashPanel.Capture(chest.position + chest.forward * 1.7f + chest.right * (botPictures % 2 == 0 ? .3f : -.8f) + Vector3.up * .15f, chest, $"bot-{botPictures}.png");
                    }
                    botPictures++;
                    raidAt = now + 6000;
                }
                if (!seen.Any(b => b.FiredWithWeapon)) return;
                RaidPass("sees them shoot");
                raidStep = 3;
                raidAt = now + 45000;
            }
            else if (raidStep == 3 && now > raidAt) {
                raidStep = 4;
                RaidNeed(woundMarks > 0, $"no wounds are shown, heard of {EnemyReplication.Gashes}");
                RaidPass($"sees wounds: {EnemyReplication.Gashes} heard, {WoundPainter.Painted} painted, {WoundPainter.Bleeding} bleeding, {woundMarks:F0} on one body");
                if (seen.Any(b => b.BotKind == (int)RaidBots.Kind.Stalker) || Hush.Steps > 0)
                {
                    RaidNeed(Hush.Steps > 0 && Hush.Motors > 0, $"the Stalker is heard: silent steps={Hush.Steps} doors={Hush.Motors}");
                    RaidPass($"did not hear {Hush.Steps} steps and {Hush.Motors} doors of the Stalker");
                }
                VoicesHeard(3); FinishAloneTrial(); }
        }
    }
}
