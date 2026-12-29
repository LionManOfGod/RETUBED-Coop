using System.Collections;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    // The host gets out of a raid first. The guest has to go on with the raid on the own PC, at the same place, as hurt as
    // before and with everything carried. Then the guest gets out too, and both meet in the Hub that the host leads.
    public sealed partial class PresencePlugin
    {
        private static bool MeetingTrial => raidTrial == "takeover";

        private void UpdateMeetingTrial()
        {
            if (trioStarted || !session.PartyReady && !guest || !session.HasPage || session.Tracks.Count != 1) return;
            trioStarted = homeLeft = true;
            StartCoroutine(Guarded(Nested(ownTrial == "host" ? LeavesFirst() : TakesOver())));
            StartCoroutine(HomeFault());
        }

        private int TrialGear() => shared.States().Count(s => s.Owner == session.LocalId);

        private IEnumerator LeavesFirst()
        {
            yield return Rest(12);
            RaidNeed(campaign.LaunchRaid(PoseSession.RaidSquads.Alone, 4835085), "the raid did not start");
            yield return Until(() => session?.Playing == true && session.Tracks.Count == 1 && player && player.Head && campaign.Raid != null, "the raid never came", 150);
            yield return Rest(8);
            RaidPass($"is in the raid, headset {player.Head.position.y - player.transform.position.y:F2} m up");
            local.Damage(0);
            var other = targets.Values.First();
            other.Member.Damage(other.Member.Maximum * .4f);
            yield return Await("guest", "ready", 120);
            var exit = campaign.Raid.TrialExit(false);
            StandAt(exit);
            yield return Rest(3);
            Pull(exit);
            yield return Until(() => hostOut, "did not get out", 30);
            float from = Time.realtimeSinceStartup;
            yield return Until(() => handing, "waits for the guest forever", 40);
            RaidPass($"waited {Time.realtimeSinceStartup - from:F0} s for the other one and went");
            yield return Until(() => rest != null && rest.Final, "saw no last scoreboard", 90);
            yield return Until(() => session != null && hop == null && InHub && gathered, "has no Hub", 180);
            RaidNeed(!guest && leads && !ActingHost, "does not lead the Hub");
            RaidPass("opened the Hub for the others and leads it");
            yield return Until(() => session?.Tracks.Count == 1 && session.PartyReady, "the guest never came", 400);
            RaidPass("meets the guest in the Hub");
            Tell("met");
            yield return Await("guest", "met", 60);
            StartCoroutine(QuitAfterCleanup());
        }

        // It has to be there, and only once.
        private int pistolSeed;
        private int Pistols() => Object.FindObjectsByType<SerializableObjectRoot>(FindObjectsInactive.Include, FindObjectsSortMode.None).Count(r => r && r.InstanceSeed == pistolSeed);

        // Without a headset the game cannot give a hand back what it held, so the pistol goes into a holster.
        private IEnumerator TakePistol()
        {
            GameObject Made(string name) => Items.SpawnItem(GunTrial.Named(name), player.Head.position + Vector3.up * .3f, Quaternion.identity);
            var belt = player.wearableSlots.belt;
            if (!belt.Occupied) { var own = Made("Belt_Tac_Rookie").GetComponent<Storable>(); yield return Rest(.3f); belt.Store(own, false); yield return Rest(.5f); }
            var pistol = Made("M1911A1").GetComponent<Storable>();
            yield return Rest(.3f);
            var pocket = belt.GetComponentsInChildren<Pocket>(true).FirstOrDefault(p => p.name.Contains("Holster") && p.CanStore(pistol));
            RaidNeed(pocket, "has no free holster");
            pistolSeed = pistol.GetComponent<SerializableObjectRoot>().InstanceSeed;
            pocket.Store(pistol, false);
            yield return Rest(1);
            RaidNeed(pistol.IsInStorage && Pistols() == 1, "could not holster the pistol");
        }

        private IEnumerator TakesOver()
        {
            // Something in the hand has to come along, into the raid and to the next host.
            yield return Until(() => player && player.Head, "has no player", 30);
            yield return TakePistol();
            Debug.Log("[Raid] Has a pistol in the holster.");
            yield return Until(() => session?.Playing == true && session.Tracks.Count == 1 && player && player.Head && campaign?.Raid != null, "the raid never came", 170);
            yield return Until(() => plan != null && player.CurrentHealth < player.MaxHealth * .7f, "knows no plan or is not hurt", 60);
            player.invincible = true;
            // Away from the start, so that coming back there does not count.
            StandAt(campaign.Raid.TrialExit(true));
            yield return Rest(3);
            Debug.Log($"[Raid] In the raid with {Pistols()} pistol.");
            RaidNeed(Pistols() == 1, "came without the pistol");
            int squadBefore = session.OwnSquad, seed = Facility.Run.seed, gear = TrialGear(), starts = session.RaidStarts;
            float health = player.CurrentHealth;
            var at = player.transform.position;
            Tell("ready");
            yield return Until(() => takeover != null, "heard nothing of the host leaving", 90);
            float from = Time.realtimeSinceStartup;
            yield return Until(() => session?.Playing == true && takeover == null && player && player.Head && campaign?.Raid != null, "the raid does not go on", 240);
            float took = Time.realtimeSinceStartup - from;
            yield return Rest(3);
            float moved = Vector3.ProjectOnPlane(player.transform.position - at, Vector3.up).magnitude;
            Debug.Log($"[Raid] Took over: host {!guest}, squad {squadBefore} and {session.OwnSquad}, seed {seed} and {Facility.Run.seed}, starts {starts} and {session.RaidStarts}, moved {moved:F1} m from {at:F1} to {player.transform.position:F1}, health {health:F0} and {player.CurrentHealth:F0}, gear {gear} and {TrialGear()}.");
            RaidNeed(!guest && session.Raid && session.OwnSquad == squadBefore && Facility.Run.seed == seed && session.RaidStarts == starts, "it is not the same raid");
            RaidNeed(moved < 4 && Mathf.Abs(player.CurrentHealth - health) < player.MaxHealth * .12f, "is at another place or got well");
            RaidNeed(Pistols() == 1, $"has the pistol {Pistols()} times now");
            int enemies = Singleton<AIManager>.I.sosigs.Count(s => s && s.isActiveAndEnabled);
            RaidNeed(enemies > 0, "there are no enemies");
            RaidPass($"runs the raid after {took:F0} s, {moved:F1} m from the old place, {enemies} enemies, still with the pistol, headset {player.Head.position.y - player.transform.position.y:F2} m up");
            player.invincible = true;
            var exit = campaign.Raid.TrialExit(false);
            StandAt(exit);
            yield return Rest(3);
            Pull(exit);
            yield return Until(() => rest != null && rest.Final, "saw no last scoreboard", 90);
            yield return Until(() => session != null && hop == null && InHub && gathered && session.Tracks.Count == 1 && session.HasPage, "did not find the host's Hub", 240);
            RaidNeed(guest && !leads, "took the lead");
            RaidPass("is in the Hub with the host again");
            Tell("met");
            yield return Await("host", "met", 60);
            StartCoroutine(QuitAfterCleanup());
        }
    }
}
