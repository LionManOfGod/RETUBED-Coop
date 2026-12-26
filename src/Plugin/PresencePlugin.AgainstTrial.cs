using System;
using System.Collections;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The host alone against both guests. Each side has its own resources and upgrades at the machines. One guest is brought
        // down and only the partner can wake them. Then the host dies, the host's game has to go on for the two, and what the
        // host's squad had in the machines is in the packs of living enemies.
        private static readonly string[] againstRoles = { "host", "guest", "third-guest" };

        private void UpdateAgainstRaidTrial(long now)
        {
            if (soundFault != null) throw new InvalidOperationException("Trio trial: " + soundFault);
            if (trioStarted) return;
            if (!session.CampaignSeed.HasValue)
            {
                if (ownTrial == "third-guest" && FlagManager.GetFlagValue(Efficiency) < 2) FlagManager.SetFlagValue(Efficiency, 2);
                if (guest || !session.PartyReady || !session.HasPage || session.Tracks.Count != 2) { trioAt = 0; return; }
                if (trioAt == 0) { trioAt = now + 14000; Config.SaveOnConfigSet = false; friendlyFire.Value = false; raidBots.Value = false; }
                if (now < trioAt) return;
                trioAt = now + 120000;
                RaidNeed(campaign.LaunchRaid(PoseSession.RaidSquads.Against, 5), "it did not start");
                return;
            }
            if (!session.Playing || session.Tracks.Count != 2) return;
            trioStarted = true;
            StartCoroutine(Guarded(Nested(AgainstRaid())));
        }

        private float FromMe(ulong id) => (At(session.Tracks[id].Latest.Head) - player.Head.position).magnitude;

        private IEnumerator AgainstRaid()
        {
            Tell("here", session.LocalId.ToString());
            foreach (string role in againstRoles) yield return Await(role, "here", 200);
            yield return Rest(8);
            var others = session.Tracks.Keys.ToArray();
            var mates = others.Where(session.Teammate).ToArray();
            foreach (ulong id in others) Debug.Log($"[Trio] {againstRoles.First(r => Other(r) == id)} squad={session.SquadOf(id)} away={FromMe(id):F0} m");
            RaidNeed(session.Raid && mates.Length == (guest ? 1 : 0), $"{mates.Length} friends");
            RaidNeed(mates.All(m => FromMe(m) < 15) && others.Except(mates).All(o => FromMe(o) > 25), "somebody starts in the wrong place");
            RaidNeed(others.All(o => TagColor(o).Equals(NameTag.Squad) == mates.Contains(o)), "a tag has the wrong color");
            RaidPass($"entered the raid with {mates.Length} friends");
            Tell("ready");
            foreach (string role in againstRoles) yield return Await(role, "ready");
            if (!guest) yield return AgainstHost(Other("guest"), Other("third-guest"));
            else yield return AgainstPair(mates[0], ownTrial == "guest" ? "third-guest" : "guest", ownTrial == "guest");
            yield return Until(() => InHub && session.Tracks.Count == 2, "not all three are in the Hub again", 200);
            RaidPass("meets both others in the Hub again");
            Tell("home");
            foreach (string role in againstRoles) yield return Await(role, "home", 150);
            yield return Rest(guest ? 1 : 5);
            FinishAloneTrial();
        }

        private static FacilityFlagDef Efficiency => ContentLoadManager.GetAssetsOfType<BaseUpgradeDef>().First(u => u && u.Flag && u.Flag.name == "RecyclerEfficiency").Flag;
        private static bool Has(Currencies c, int meat, int metal) => c.Meat == meat && c.Metal == metal;

        private IEnumerator AgainstHost(ulong first, ulong second)
        {
            var stock = recycler.Stock;
            var machine = recycler.AnyTerminal;
            machine.AddCurrency(new Currencies { Meat = 1250 });
            stock.As(first, () => machine.AddCurrency(new Currencies { Meat = 700, Metal = 1700 }));
            RaidNeed(Has(machine.GetCurrency(), 1250, 0) && Has(stock.Of(second), 700, 1700), "the squads share their resources");
            int own = RoomUpgrades.OfSquad(Efficiency), theirs = -1;
            stock.As(first, () => theirs = RoomUpgrades.OfSquad(Efficiency));
            RaidNeed(own == FlagManager.GetFlagValue(Efficiency) && theirs > own, $"recycler levels: own {own}, theirs {theirs}");
            RaidPass($"has its own resources and recycler level {own}, the guests have level {theirs}");
            Tell("stocked", theirs.ToString());
            yield return Await("guest", "bought");
            yield return Until(() => Has(stock.Of(first), 700, 1400) && Has(machine.GetCurrency(), 1250, 0), "the purchase was not charged to the guests");
            yield return Await("guest", "paid out", 60);
            yield return Until(() => !machine.Vendo.Pooper.IsPooping, "the machine never stops", 30);
            yield return Rest(1);
            RaidNeed(Has(stock.Of(first), 700, 1200) && Has(machine.GetCurrency(), 1250, 0), $"after the payout: theirs {stock.Of(first)}, own {machine.GetCurrency()}");
            // Something to recycle for the guest, who works the machine.
            var volumes = (Transform[])AccessTools.Field(typeof(VendoObjectSensor), "_senseVolumes").GetValue(machine.Vendo.RecycleChuteSensor);
            yield return Until(() => machine.Vendo.RecycleChuteOpened, "the chute stays closed", 30);
            var junk = Items.SpawnItem(ContentLoadManager.GetAssetsOfType<ItemDef>().First(i => i && i.name == "Hammer"), volumes[0].position, Quaternion.identity).GetComponent<Interactable>();
            junk.Rigidbody.isKinematic = true;
            Tell("junk");
            yield return Await("guest", "recycled", 60);
            var now = stock.Of(first);
            RaidNeed(now.Meat + now.Metal + now.Mustard > 1900 && Has(machine.GetCurrency(), 1250, 0), $"after recycling: theirs {now}, own {machine.GetCurrency()}");
            RaidPass("keeps its own resources while the guests buy, take out and recycle");

            float full = targets[first].Health;
            targets[first].RecordHit(targets[second].Id, 5);
            RaidNeed(targets[first].Health == full, "one of the two guests hurt the other");
            targets[first].RecordHit(player.AIEntity, targets[first].Member.Maximum * 2);
            yield return Await("guest", "down");
            for (int i = 0; i < 30; i++) squad.Wake(first, session.LocalId, 100);
            RaidNeed(targets[first].Member.Phase == Life.Down, "an enemy could wake them");
            RaidPass("lets no enemy wake a guest");
            Tell("wake");
            yield return Await("guest", "awake", 120);

            local.Damage(local.Maximum * 3);
            yield return Until(() => hostOut, "the host is not dead", 30);
            Tell("dead");
            yield return Until(() => stock.Packed > 0, "nobody got the dead squad's resources", 15);
            RaidNeed(stock.Packed == 2 && machine.InternalCurrency.Meat == 0 && stock.Of(first).Metal >= 1200, $"{stock.Packed} packs, {machine.InternalCurrency.Meat} meat left");
            var carrier = stock.Carriers[0];
            var pack = carrier.body.wearing.Select(w => w.GetComponent<Bag>()).First(b => b);
            int inside = SharedItems.Packed(pack.Interactable).Length;
            RaidNeed(inside > 0, "the backpack is empty");
            carrier.body.Die(new Footlong.Damage.DamageSummary { source = player.GetDamageSource() });
            yield return Until(() => pack && shared.LooseId(pack.Interactable) != 0, "the dead enemy's backpack is not there for everybody", 20);
            RaidNeed(SharedItems.Packed(pack.Interactable).Length == inside, "the backpack lost its contents");
            RaidPass($"left {stock.Packed} resource packs to {stock.Carriers.Count} living enemies, and one fell with its backpack");

            int awake = 0;
            for (float until = Time.realtimeSinceStartup + 40; Time.realtimeSinceStartup < until;)
            {
                RaidNeed(session.Playing && !session.Returning && session.Tracks.ContainsKey(first) && session.Tracks.ContainsKey(second), "the raid does not go on");
                awake = System.Math.Max(awake, Singleton<AIManager>.I.sosigs.Count(s => s && s.isActiveAndEnabled));
                yield return Rest(1);
            }
            RaidNeed(awake > 0, "no enemy is awake for the two");
            RaidPass($"is dead and keeps the raid going for the two guests, {awake} enemies awake");
            Tell("go");
        }

        private IEnumerator AgainstMachine(bool first)
        {
            yield return Await("host", "stocked", 60);
            yield return Until(() => session.Pool.Meat == 700 && session.Pool.Metal == 1700, $"sees the wrong resources");
            RaidNeed(RoomUpgrades.OfSquad(Efficiency) == int.Parse(Said("host", "stocked")), $"sees recycler level {RoomUpgrades.OfSquad(Efficiency)}");
            Tell("sees stock");
            yield return Await(first ? "third-guest" : "guest", "sees stock");
            var machine = recycler.AnyTerminal;
            if (!first)
            {
                yield return Until(() => session.Pool.Metal == 1400, "does not see what the partner spent", 30);
                RaidPass("shares the machines' resources with the partner only");
                yield break;
            }
            yield return Until(() => machine.InternalCurrency.Metal == 1700, "the machine shows something else");
            RaidNeed(machine.TrySubtractCurrency(new Currencies { Metal = 300 }), "cannot buy");
            RaidNeed(machine.InternalCurrency.Metal == 1400, "the machine did not take the price");
            yield return Until(() => session.Pool.Metal == 1400, "the host did not take the price");
            yield return Rest(1);
            RaidNeed(machine.InternalCurrency.Metal == 1400, $"the price was taken {machine.InternalCurrency.Metal}");
            Tell("bought");
            var home = player.Head.position;
            RaidNeed(UnityEngine.AI.NavMesh.SamplePosition(home, out var ground, 2, UnityEngine.AI.NavMesh.AllAreas), "no floor at the start");
            home = ground.position;
            var outlet = machine.Vendo.SpawnPosition.position;
            RaidNeed(UnityEngine.AI.NavMesh.SamplePosition(outlet + machine.Vendo.SpawnPosition.forward, out var floor, 3, UnityEngine.AI.NavMesh.AllAreas), "no floor at the machine");
            Stand(floor.position, Vector3.ProjectOnPlane(outlet - floor.position, Vector3.up).normalized);
            yield return Rest(2);
            uint id = recycler.AnyId;
            for (int i = 0; i < 20 && session.Pool.Metal == 1400; i++)
            {
                session.RequestResources(id, ResourceAction.Dispense, new Resources3(0, 200, 0), clock.ElapsedMilliseconds);
                yield return Rest(1.5f);
            }
            RaidNeed(session.Pool.Metal == 1200, $"took out metal, {session.Pool.Metal} left");
            Tell("paid out");
            var sum = session.Pool.Meat + session.Pool.Metal + session.Pool.Mustard;
            for (float until = Time.realtimeSinceStartup + 50; session.Pool.Meat + session.Pool.Metal + session.Pool.Mustard == sum;)
            {
                RaidNeed(Time.realtimeSinceStartup < until, "could not recycle");
                if (session.Waiting == ResourceAction.None) session.RequestResources(id, Told("host", "junk") && Time.frameCount % 3 == 0 ? ResourceAction.Recycle : ResourceAction.Open, default, clock.ElapsedMilliseconds);
                yield return Rest(.3f);
            }
            RaidPass($"bought, took out and recycled for the own squad, +{session.Pool.Meat + session.Pool.Metal + session.Pool.Mustard - sum}");
            Stand(home, Vector3.forward);
            yield return Rest(1);
            Tell("recycled");
        }

        private IEnumerator AgainstPair(ulong mate, string mateRole, bool first)
        {
            yield return AgainstMachine(first);
            if (first)
            {
                yield return Until(() => session.LocalHealth?.Phase == Life.Down, "did not go down", 90);
                Tell("down");
                yield return Until(() => session.LocalHealth?.Phase == Life.Standing, "the partner did not wake this one", 100);
                RaidPass("was woken by the partner");
                Tell("awake");
            }
            else
            {
                yield return Await(mateRole, "down", 240);
                yield return Until(() => session.HealthStates.TryGetValue(mate, out var state) && state.Phase == Life.Down && BodyFor(mate) != null, "does not see the partner down");
                yield return Await("host", "wake");
                for (int i = 0; i < 50 && session.HealthStates[mate].Phase == Life.Down; i++)
                {
                    var body = BodyFor(mate);
                    if (body != null) { Stand(At(body[3]) - Vector3.forward * .8f + Vector3.down * .1f, Vector3.forward); yield return Rest(.2f); if (BodyFor(mate) != null) Punch(mate, KnockKind.Wake, 20); }
                    yield return Rest(.6f);
                }
                yield return Await(mateRole, "awake");
                RaidPass("woke the partner");
            }
            yield return Await("host", "dead", 120);
            // Everything still arrives: the partner moves.
            var spot = player.Head.position - Vector3.up * .3f;
            float moved = 0;
            var start = At(session.Tracks[mate].Latest.Head);
            for (int i = 0; i < 24; i++)
            {
                if (UnityEngine.AI.NavMesh.SamplePosition(spot + Quaternion.Euler(0, i * 40, 0) * Vector3.forward * 1.2f, out var floor, 2, UnityEngine.AI.NavMesh.AllAreas)) Stand(floor.position, Vector3.forward);
                yield return Rest(1);
                RaidNeed(session.Playing && session.Raid && session.Tracks.ContainsKey(mate), "the raid ended with the host's death");
                moved = Mathf.Max(moved, (At(session.Tracks[mate].Latest.Head) - start).magnitude);
            }
            RaidNeed(moved > .5f && moved < 6, $"the partner stands still after the host's death ({moved:F1} m)");
            RaidPass($"plays on after the host died and sees the partner move {moved:F1} m");
            yield return Await("host", "go", 120);
            if (!first) yield return Until(() => (session.MarkOf(mate) & PoseSession.RaidMark.Extracted) != 0, "the partner never got out", 120);
            if (!first) yield return Rest(25);
            StandAt(campaign.Raid.TrialExit(false));
            yield return Rest(6);
            Pull(campaign.Raid.TrialExit(false));
            yield return Until(() => session != null && !session.CampaignSeed.HasValue, "it is not back in the Hub", 150);
            RaidPass("got out");
        }
    }
}
