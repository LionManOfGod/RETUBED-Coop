using System.Collections;
using System.Linq;
using Footlong;
using Footlong.AI;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Both put things in the other's holster and backpack. Then they go through a level, the next one, the Hub and a raid
        // with a knife in the hand, are ground each time, and cannot hurt each other meanwhile.
        private const string GrindKnife = "M3TrenchKnife", GrindGun = "M1911A1", GrindBelt = "Belt_Tac_Rookie", GrindPack = "SosigBackpack_HEDCSling", GrindMagazine = "M1911A1_7rd_Magazine";
        private string GrindHeld => player.RightInteractionHand.HoldingInteractable ? player.RightInteractionHand.HoldingInteractable.name : "nothing";

        private static void GrindHands(Player __instance) => AvatarSource.PrepareDesktopHands(__instance);

        private IEnumerator GrindHeals()
        {
            while (true)
            {
                if (!guest && session != null && session.Playing && local != null && !hostOut)
                {
                    local.Heal(local.Maximum);
                    foreach (var target in targets.Values) target.Member.Heal(target.Member.Maximum);
                }
                yield return Rest(.3f);
            }
        }

        // What this player has in a pocket or the pack, by name.
        private bool GrindHas(string name) => player.GetAllStorables().Any(s => s && s.name.StartsWith(name) && s.IsInStorage) ||
            player.wearableSlots.backpack.Worn && SharedItems.Packed(player.wearableSlots.backpack.Worn.GetComponent<Interactable>()).Any(i => i && i.name.StartsWith(name));

        private IEnumerator GrindPut(string name, bool pack, ulong other)
        {
            var track = session.Tracks[other];
            var item = LoanItem(name, player.RightInteractionHand.transform.position);
            yield return Rest(.5f);
            player.RightInteractionHand.ForceGrab(item.Root);
            yield return Rest(1);
            Vector3 at = Vector3.zero;
            System.Func<Vector3> follow = null;
            if (pack)
            {
                yield return Until(() => viewsByPlayer[other].PackDistance(At(track.Latest.Head)) < 2, "sees no backpack on the other one");
                for (int i = 0; i < 4000; i++)
                {
                    at = At(track.Latest.Head) + new Vector3(Random.Range(-.6f, .6f), Random.Range(-.9f, .1f), Random.Range(-.6f, .6f));
                    if (viewsByPlayer[other].PackDistance(at) < .02f) break;
                }
                var from = at - At(track.Latest.Head);
                follow = () => At(track.Latest.Head) + from;
            }
            else
            {
                var stored = item.throwable.Storable;
                int size = 1 + (int)stored.GetPocketSize();
                var places = new[] { track.Latest.LeftSlot, track.Latest.RightSlot }.Concat(track.Latest.Pockets ?? new Holster[0]).Where(p => p.Capacity != 0 && p.Capacity != Holster.Occupied && p.Capacity >= size).ToArray();
                RaidNeed(places.Length != 0, $"the other one has no room for {name}: allowed={stored.GetAllowPocket()} size={size} left={track.Latest.LeftSlot.Capacity} right={track.Latest.RightSlot.Capacity} rest={string.Join(",", (track.Latest.Pockets ?? new Holster[0]).Select(p => p.Capacity))}");
                bool Fits(Holster p) => p.Capacity != 0 && p.Capacity != Holster.Occupied && p.Capacity >= size;
                follow = () => At(new[] { track.Latest.LeftSlot, track.Latest.RightSlot }.Concat(track.Latest.Pockets ?? new Holster[0]).First(Fits).Anchor);
            }
            // The hand goes there, as it would.
            var stood = player.transform.position;
            float held = 0;
            for (float until = Time.realtimeSinceStartup + 8; held < .5f;)
            {
                RaidNeed(Time.realtimeSinceStartup < until, "the hand never came to the pocket");
                // They move a little, and the hand goes along.
                if (follow != null) at = follow();
                var miss = at - player.RightInteractionHand.transform.position;
                player.CharacterController.DisableAllPhysics.Set(.3f);
                player.CharacterController.SetPosition(player.transform.position + miss, false);
                held = miss.magnitude < .05f ? held + Time.deltaTime : 0;
                yield return null;
            }
            Debug.Log("[Trio] before: " + handovers.TrialNear(item, player.RightInteractionHand.transform.position));
            LetGoRight();
            Debug.Log("[Trio] after: " + handovers.TrialNear(item, player.RightInteractionHand.transform.position));
            Debug.Log($"[Trio] let go of {name} at {at:F2}, hand {player.RightInteractionHand.transform.position:F2}, item {item.transform.position:F2}");
            yield return null;
            yield return null;
            player.CharacterController.SetPosition(stood + Vector3.up * .05f, false);
        }

        private IEnumerator GrindRide(string where, float least, float most, ulong other)
        {
            yield return Until(() => grind.On || campaign != null && campaign.PanelSeconds > 0, "was not ground on the way to " + where, 90);
            float from = Time.realtimeSinceStartup, health = player.CurrentHealth, sunk = 0;
            int wounded = Wounded, taken = Taken;
            yield return Rest(.4f);
            RaidNeed(BeingGround(session.LocalId) && BeingGround(other), "can be hurt while ground");
            if (session.Tracks.ContainsKey(other)) Punch(other, KnockKind.Player, 12);
            while (grind.On ? !grind.Done : campaign != null && campaign.PanelSeconds > 0) { sunk = Mathf.Max(sunk, grind.Sunk); yield return null; }
            float took = Time.realtimeSinceStartup - from;
            RaidNeed(took > least && took < most, $"it took {took:F1} s");
            RaidNeed(Wounded == wounded && Taken == taken, "the other one's blow landed");
            RaidNeed(player == null || player.CurrentHealth >= health - 1, "was hurt");
            RaidPass($"was ground on the way to {where} in {took:F1} s, {sunk:F2} m down, unhurt");
        }

        private IEnumerator GrindArrive(string where, System.Func<bool> there)
        {
            yield return Until(() => session != null && there() && player && player.Head, "never came to " + where, 200);
            yield return Rest(4);
            RaidNeed(GrindHeld.StartsWith(GrindKnife), $"holds {GrindHeld} in {where}");
            RaidNeed(player.wearableSlots.belt.Occupied && player.wearableSlots.backpack.Occupied, "lost what it wore on the way to " + where);
            foreach (var name in guest ? new[] { GrindMagazine } : new[] { GrindGun, GrindKnife }) RaidNeed(GrindHas(name), $"lost the {name} on the way to {where}");
            RaidPass("kept everything on the way to " + where);
        }

        private IEnumerator GrindAll2()
        {
            string they = guest ? "host" : "guest";
            foreach (var use in sharing) use.Value = Sharing.Who.Anyone;
            Tell("here", session.LocalId.ToString());
            yield return Await(they, "here", 150);
            AvatarSource.PrepareDesktopHands(player);
            StartCoroutine(GrindHeals());
            // Hands without a headset are not ready when the next level gives them their things back.
            new HarmonyLib.Harmony("coop.trial.hands").Patch(HarmonyLib.AccessTools.Method(typeof(Player), "RestoreState"),
                new HarmonyLib.HarmonyMethod(typeof(PresencePlugin), nameof(GrindHands)));
            ulong other = session.Tracks.Keys.Single();
            yield return Rest(3);
            HubLanding.Place(0, false, out var front, out var facing);
            player.Teleport(front + facing * Vector3.forward * 1.6f + facing * Vector3.right * (guest ? .55f : -.55f), facing * Vector3.back);
            foreach (var (slot, name) in new[] { (player.wearableSlots.belt, GrindBelt), (player.wearableSlots.backpack, GrindPack) })
            {
                if (slot.Occupied) { var old = slot.GetMainStored(); slot.Remove(old); Destroy(old.gameObject); yield return null; }
                slot.Store(Items.SpawnItem(GunTrial.Named(name), player.transform.position + Vector3.up, Quaternion.identity).GetComponent<Storable>(), false);
            }
            yield return Rest(4);
            Tell("dressed");
            yield return Await(they, "dressed");
            if (guest)
            {
                yield return GrindPut(GrindKnife, true, other);
                yield return Await(they, "has the knife");
                yield return GrindPut(GrindGun, false, other);
                yield return Await(they, "has the gun");
                yield return Until(() => GrindHas(GrindMagazine), "never got the magazine", 60);
                RaidPass("got a magazine from the host in a pocket");
                Tell("has the magazine");
            }
            else
            {
                yield return Until(() => GrindHas(GrindKnife), "never got the knife", 60);
                RaidPass("got a knife from the guest in the backpack");
                Tell("has the knife");
                yield return Until(() => GrindHas(GrindGun), "never got the gun", 60);
                RaidPass("got a gun from the guest in a pocket");
                Tell("has the gun");
                yield return GrindPut(GrindMagazine, false, other);
                yield return Await(they, "has the magazine");
            }
            var knife = LoanItem(GrindKnife, player.RightInteractionHand.transform.position);
            yield return Rest(.5f);
            player.RightInteractionHand.ForceGrab(knife.Root);
            yield return Rest(1);
            RaidNeed(GrindHeld.StartsWith(GrindKnife), "could not hold the knife");
            Tell("ready");
            yield return Await(they, "ready");

            float at = Time.realtimeSinceStartup;
            if (!guest) campaign.StartOwnTrial();
            yield return Until(() => session.LevelIn(Clock) > 0, "nobody counts", 60);
            at = Time.realtimeSinceStartup;
            yield return Until(() => session.LevelIn(Clock) <= 0, "still counts", 15);
            RaidNeed(Time.realtimeSinceStartup - at > 8.5f && !grind.On, $"was ground {Time.realtimeSinceStartup - at:F1} s after the lever, grind={grind.On}");
            yield return GrindRide("level 1", .8f, 4.5f, other);
            yield return GrindArrive("level 1", () => session.Playing && session.StageNumber == 0);
            Tell("level 1");
            yield return Await(they, "level 1");
            if (guest) { StandAt(campaign.TrialNext); yield return Rest(2); campaign.TrialNext.GrindPlayer(); }
            yield return GrindRide("level 2", .8f, 4.5f, other);
            yield return GrindArrive("level 2", () => session.Playing && session.StageNumber == 1);
            Tell("level 2");
            yield return Await(they, "level 2");
            if (!guest) { StandAt(campaign.TrialHome); yield return Rest(2); campaign.TrialHome.GrindPlayer(); }
            yield return GrindRide("the Hub", .8f, 4.5f, other);
            yield return GrindArrive("the Hub", () => HomeReady && session.HasPage && (guest || session.PartyReady));
            Tell("hub");
            yield return Await(they, "hub");
            yield return Rest(8);
            other = session.Tracks.Keys.Single();
            if (!guest) RaidNeed(campaign.LaunchRaid(PoseSession.RaidSquads.Together, 5), "the raid did not start");
            yield return GrindRide("the raid", .8f, 4.5f, other);
            yield return GrindArrive("the raid", () => session.Playing && session.Raid);
            Tell("raid");
            yield return Await(they, "raid");
            if (guest) yield return Await(they, "out", 120);
            var exit = campaign.Raid.TrialExit(false);
            StandAt(exit);
            yield return Rest(3);
            exit.GrindPlayer();
            RaidNeed(raidExit != 0 && grind.On, "the raid's machine did not start: " + campaign.ExitState(exit, player.Head.position));
            float start = Time.realtimeSinceStartup;
            yield return Rest(5);
            RaidNeed(grind.On && !grind.Done && raidNote && raidNote.enabled && raidNote.text.StartsWith("Leaving in"), "nothing says how long");
            RaidNeed(GrindHeld.StartsWith(GrindKnife), "lost the knife in the machine");
            if (!guest)
            {
                yield return Until(() => hostOut, "never got out", 12);
                RaidNeed(Time.realtimeSinceStartup - start > 9.5f && Time.realtimeSinceStartup - start < 12.5f, $"it took {Time.realtimeSinceStartup - start:F1} s");
                yield return Rest(4);
                RaidNeed(GrindHeld.StartsWith(GrindKnife) && !grind.On, $"holds {GrindHeld} after the exit");
                RaidPass($"left the raid after {10} s and still holds the knife");
                Tell("out");
            }
            else RaidPass("left the raid last");
            yield return GrindArrive("the Hub after the raid", () => HomeReady && !session.CampaignSeed.HasValue);
            Tell("done");
            yield return Await(they, "done");
            yield return Rest(guest ? 1 : 4);
            FinishAloneTrial();
        }
    }
}
