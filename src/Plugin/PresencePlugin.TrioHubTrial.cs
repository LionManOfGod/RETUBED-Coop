using System;
using System.Collections;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // The Hub with three games: the guests use each other's stash, and both want the same thing from the host at once.
        private void UpdateTrioHubTrial()
        {
            if (soundFault != null) throw new InvalidOperationException("Trio trial: " + soundFault);
            if (stationsBroken) throw new InvalidOperationException("The stations broke.");
            if (trioStarted || !session.PartyReady && !guest || !session.HasPage || session.Tracks.Count != 2) return;
            trioStarted = true;
            StartCoroutine(Guarded(Nested(TrioHub())));
        }

        private IEnumerator TrioHub()
        {
            Config.SaveOnConfigSet = false;
            Tell("here", session.LocalId.ToString());
            foreach (string role in new[] { "host", "guest", "third-guest" }) yield return Await(role, "here", 150);
            ApproachInventory();
            foreach (var use in sharing) use.Value = Sharing.Who.Anyone;
            EconomyManager.AddCurrency(new Currencies { Meat = 5000, Metal = 5000, Mustard = 5000, Money = 5000 });
            foreach (string name in new[] { "M3TrenchKnife", "M1911A1_7rd_Magazine" })
            {
                var item = LoanItem(name, player.transform.position + Vector3.up);
                OwnSaves.Store(Guid.NewGuid(), ObjectSerialization.SaveObjectState(item.gameObject));
                item.gameObject.SetActive(false);
                Destroy(item.gameObject);
            }
            yield return Rest(6);
            Tell("stocked", StoredItems().ToString());
            foreach (string role in new[] { "host", "guest", "third-guest" }) yield return Await(role, "stocked");
            yield return ownTrial == "host" ? HubOwner() : HubGuest(ownTrial == "guest");
        }

        private IEnumerator HubOwner()
        {
            int before = StoredItems();
            yield return Await("guest", "got", 200);
            yield return Await("third-guest", "got");
            yield return Rest(2);
            RaidNeed(Said("guest", "got") != Said("third-guest", "got"), $"the guests got {Said("guest", "got")} and {Said("third-guest", "got")}");
            RaidNeed(StoredItems() == before - 1 && TakenItems.Own.Entries.Count == 1, $"{before} items became {StoredItems()}, {TakenItems.Own.Entries.Count} are lent");
            RaidPass("gave one item to one of two guests who took it at once");
            yield return Await("guest", "bought");
            yield return Await("third-guest", "bought");
            var answers = new[] { Said("guest", "bought"), Said("third-guest", "bought") }.OrderBy(a => a).ToArray();
            RaidNeed(answers[0] == StationDesk.Ok.ToString() && answers[1] == StationDesk.Gone.ToString(), $"the answers were {answers[0]} and {answers[1]}");
            RaidNeed(desk.Changes == 2, $"{desk.Changes} changes instead of 2");
            RaidPass("sold one upgrade to two guests who bought it at once");
            Tell("done");
            yield return Until(() => session.Tracks.Count == 0, "the guests never left", 60);
            FinishAloneTrial();
        }

        private IEnumerator HubGuest(bool first)
        {
            string friend = first ? "third-guest" : "guest";
            ulong other = Other(friend), host = Other("host");
            yield return Until(() => stations?.StashOf(other) != null && stations.StashOf(host) != null, "a station is missing");
            RaidNeed(new[] { session.Station, session.StationOf(other), session.StationOf(host) }.Distinct().Count() == 3, "two players have the same station");
            stations.TrialOpen = true;
            FriendStash theirs = stations.StashOf(other), hosts = stations.StashOf(host);
            bool Usable(FriendStash stash) => stash.Ready && stash.Grid.StoredCount >= 2 && stash.Grid.canPlayerRemoveItems;
            yield return Until(() => Usable(theirs) && Usable(hosts), $"a stash never opened: {theirs.Note} {hosts.Note}", 40);
            RaidPass("sees the other guest's stash and the host's");

            // One takes something out of the other guest's stash and puts it back, then the other way round.
            if (!first) yield return Await("guest", "put back");
            else yield return Rest(1);
            int mine = StoredItems(), full = theirs.Grid.StoredCount;
            var item = theirs.Grid.GetStored().First();
            theirs.Grid.Remove(item);
            theirs.Grid.onPlayerStoreOrRemove();
            yield return Rest(1);
            yield return Until(() => theirs.Ready, "the other guest never answered");
            RaidNeed(item && !item.IsInStorage && !item.GetComponent<DoNotAutoStore>() && theirs.Grid.StoredCount == full - 1, "the item was not given: " + theirs.Note);
            Tell("took");
            yield return Rest(2);
            RaidNeed(theirs.Grid.DumpStore(item, true), "it does not fit any more");
            yield return Rest(1);
            yield return Until(() => theirs.Ready && theirs.Grid.StoredCount == full, "it never went back: " + theirs.Note);
            RaidPass("took an item out of the other guest's stash and put it back");
            Tell("put back");
            if (first) yield return Await("third-guest", "put back");
            yield return Rest(2);
            RaidNeed(StoredItems() == mine && desk.Changes == 2, $"own stash: {mine} became {StoredItems()} after {desk.Changes} changes");
            RaidPass("has its own things back");

            // Both take the same thing from the host at once.
            yield return Until(() => Usable(hosts), "the host's stash is not ready: " + hosts.Note);
            full = hosts.Grid.StoredCount;
            item = hosts.Grid.GetStored().OrderBy(i => i.GetComponent<SerializableObjectRoot>().InstanceSeed).First();
            yield return Together(first, "ready to take");
            hosts.Grid.Remove(item);
            hosts.Grid.onPlayerStoreOrRemove();
            yield return Rest(3);
            yield return Until(() => hosts.Ready && hosts.Grid.StoredCount == full - 1, $"the host's stash shows {hosts.Grid.StoredCount} of {full}: {hosts.Note}");
            RaidPass(item ? "got what both wanted" : "lost what the other guest was given");
            Tell("got", item ? "yes" : "no");

            var def = StationDesk.Upgrades(stations.Machine).First(u => u.Levels.Count != 0 && u.Levels[0].BlockingFlags.Count == 0);
            uint id = RoomUpgrades.Id(def.Flag);
            int level = session.LevelsOf(host)[id];
            var question = new byte[6];
            question[0] = StationDesk.Buy;
            Protocol(question, id, (byte)level);
            byte[] said = null;
            yield return Together(first, "ready to buy");
            RaidNeed(session.Call(host, question, a => said = a ?? new byte[] { 99 }, Clock), "could not ask");
            yield return Until(() => said != null, "no answer");
            yield return Until(() => session.LevelsOf(host)[id] == level + 1, "the upgrade never came");
            Tell("bought", said[0].ToString());
            RaidPass($"sees {def.name} at level {level + 1} once, answer {said[0]}");
            yield return Await("host", "done");
            FinishAloneTrial();
        }

        private static void Protocol(byte[] question, uint id, byte level) { PosePacket.Write(question, 1, id); question[5] = level; }

        // Both go on at the same moment.
        private IEnumerator Together(bool first, string what)
        {
            Tell(what, Num(Utc + 1500));
            string friend = first ? "third-guest" : "guest";
            yield return Await(friend, what);
            double at = System.Math.Max(double.Parse(Said("guest", what), System.Globalization.CultureInfo.InvariantCulture), double.Parse(Said("third-guest", what), System.Globalization.CultureInfo.InvariantCulture));
            while (Utc < at) yield return null;
        }
    }
}
