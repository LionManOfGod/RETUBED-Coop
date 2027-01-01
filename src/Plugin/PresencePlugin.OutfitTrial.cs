using System.Collections;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // The host makes an outfit and puts a shirt of it on the Hub's floor. The guest has to know it by the same ID, see the
    // same pictures on it, pick it up and wear it, and the host has to see that on the guest.
    public sealed partial class PresencePlugin
    {
        // The disposable profiles start before the first merchant has been rescued.
        private static void TrialStarterShop(Store __instance)
        {
            if (__instance.storeDef.RefId != "extref://footlong.base/Store/Store_Starter") return;
            var flag = Footlong.Content.ContentLoadManager.GetAssetsOfType<Footlong.Content.FacilityFlagDef>()
                .Single(f => f && f.RefId.RefId == CampaignTravel.TrialStarterFlagId);
            FlagManager.SetFlagValue(flag, 2);
            Debug.Log("[Outfit] Unlocked the starter shop for the disposable profile.");
        }

        private void UpdateOutfitTrial()
        {
            if (trioStarted || !InHub || !session.HasPage || session.Tracks.Count != 1 || !guest && !session.PartyReady || !player || !player.Head) return;
            trioStarted = homeLeft = true;
            StartCoroutine(Guarded(Nested(guest ? OutfitGuest() : OutfitHost())));
            StartCoroutine(HomeFault());
        }

        private static OutfitShirt[] OutfitsLying(string id) => FindObjectsByType<OutfitShirt>(FindObjectsSortMode.None)
            .Where(s => s && s.Id == id && (s.Seed.HasValue || s.TryGetComponent<Storable>(out var item) && !item.IsInStorage)).ToArray();
        private static string OutfitCloth(OutfitShirt shirt)
        {
            var cloth = shirt.GetComponentInChildren<MeshRenderer>(true).sharedMaterial;
            var blank = GuideShirt.FoldFor(null);
            var print = cloth ? cloth.GetTexture("_BaseMap") : null;
            bool own = cloth && cloth != GuideShirt.UsualFold && print && print != blank.GetTexture("_BaseMap");
            GuideShirt.Drop(blank);
            return own ? $"{cloth.name} {print.width}x{print.height}" : null;
        }

        private IEnumerator OutfitHost()
        {
            // Two people talk at the same time, one stops, and a third one starts.
            var one = VoiceLine.Start();
            var two = VoiceLine.Start();
            RaidNeed(one != null && two != null && one.Alive && two.Alive, $"only one voice at a time: {one != null} {two != null}");
            one.Dispose();
            yield return Rest(1);
            one = VoiceLine.Start();
            RaidNeed(one != null && one.Alive && two.Alive, "a voice stopped with another");
            one.Dispose();
            two.Dispose();
            RaidPass("plays several voices at once in the game's sound, in " + VoiceLine.Where);
            RaidNeed(!HubNpc.ShopProjection.TrialDead, "no seller was killed");
            RaidPass("opened the room although a seller was dead");
            Paint("front", Color.green, Color.magenta);
            yield return Until(() => Clothes.MineId != null, "made no outfit of the pictures", 30);
            RaidNeed(Clothes.Create(), "could not keep the outfit");
            string id = Clothes.MineId;
            yield return Rest(8);
            HubLanding.Place(0, false, out var front, out var facing);
            player.Teleport(front + facing * Vector3.forward * 1.6f, facing * Vector3.back);
            yield return Rest(2);
            var made = OutfitStash.PutOut(id, player.Head.position + facing * Vector3.back * .6f + Vector3.down * .3f, Quaternion.identity);
            // PutOut bypasses the hand that normally registers an item taken from the stash.
            RaidNeed(made && shared.Deploy(made.GetComponent<Interactable>()), "could not share the shirt");
            Tell("outfit", id);
            yield return Rest(3);
            RaidNeed(made, "the shirt is gone");
            RaidPass($"put outfit {OutfitList.Code(id)} on the floor, headset {player.Head.position.y - player.Playspace.position.y:F2} m up");
            yield return Await("guest", "wears", 120);
            ulong other = session.Tracks.Keys.Single();
            yield return Until(() => Clothes.IdOf(other) == id, "does not see the guest in the outfit", 40);
            yield return Until(() => OutfitsLying(id).Length == 0, $"still has {OutfitsLying(id).Length} shirts on the floor", 20);
            RaidNeed(Clothes.IsSaved(id), "lost the outfit from the stash");
            RaidPass("sees the guest in the same outfit, and no shirt is left on the floor");
            Tell("sees it");
            yield return Await("guest", "carries", 60);
            string big = Said("guest", "carries");
            yield return Until(() => FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Any(r => r.enabled && r.transform.parent && Above(r.transform, big)), "does not see " + big + " in the guest's hand", 20);
            RaidPass($"sees {big} in the guest's hand, which fits in no pocket");
            Tell("done");
            yield return Await("guest", "done", 60);
            StartCoroutine(QuitAfterCleanup());
        }
        private static bool Above(Transform part, string name) { for (; part; part = part.parent) if (part.name == name) return true; return false; }

        private IEnumerator OutfitGuest()
        {
            yield return Await("host", "outfit", 120);
            yield return Until(() => HubActors.Following > 0, "no Hub character follows the host's", 30);
            yield return Rest(3);
            var worn = HubActors.TrialWorn();
            RaidNeed(worn.Things > 0 && worn.Off < .05f, $"{worn.Things} worn things, {worn.What} is {worn.Off:F2} m off");
            RaidPass($"hats and glasses of {HubActors.Following} Hub characters sit right, {worn.Things} things, at most {worn.Off:F3} m off");
            // How unevenly their heads move from picture to picture, where they only stand around.
            var heads = HubActors.TrialHeads();
            var last = heads.Select(h => h.position).ToArray();
            var step = new Vector3[heads.Length];
            var uneven = new float[heads.Length];
            int pictures = 0;
            for (float until = Time.time + 4; Time.time < until; pictures++)
            {
                yield return null;
                for (int i = 0; i < heads.Length; i++)
                {
                    if (!heads[i]) continue;
                    var next = heads[i].position - last[i];
                    if (pictures > 0) uneven[i] += (next - step[i]).magnitude;
                    step[i] = next;
                    last[i] = heads[i].position;
                }
            }
            float worst = uneven.Max() / pictures * 1000;
            RaidNeed(worst < .5f, $"a Hub character twitches by {worst:F2} mm a picture");
            RaidPass($"Hub characters stand still without twitching, {worst:F3} mm a picture");
            string id = null;
            yield return Until(() => (id = session.Tracks.Keys.Select(Clothes.IdOf).FirstOrDefault(i => i != null)) != null, "the host's outfit does not come", 40);
            RaidNeed(id == Said("host", "outfit"), $"calls it {id} and the host {Said("host", "outfit")}");
            RaidPass($"knows the host's outfit by the same ID, {OutfitList.Code(id)}");
            yield return Until(() => OutfitsLying(id).Any(s => OutfitCloth(s) != null), $"sees no such shirt on the floor, only {FindObjectsByType<OutfitShirt>(FindObjectsSortMode.None).Length} others", 40);
            var shirts = OutfitsLying(id);
            RaidNeed(shirts.Length == 1, $"sees {shirts.Length} of them");
            StashPanel.Capture(shirts[0].transform.position + new Vector3(.5f, .8f, .5f), shirts[0].transform, "outfit-floor.png");
            RaidPass($"sees the shirt on the floor with its pictures, {OutfitCloth(shirts[0])}, headset {player.Head.position.y - player.Playspace.position.y:F2} m up");
            player.Teleport(shirts[0].transform.position + Vector3.back * 1.5f, Vector3.forward);
            yield return Rest(1);
            int reels = SharedItems.Reels, sent = handovers.Sent;
            var from = shirts[0].transform.position;
            float since = Time.time;
            player.RightInteractionHand.doNotDrop.Set(60);
            RaidNeed(FarGrab.TrialPull(player, GuideShirt.OwnItem.name), "cannot pull the shirt");
            yield return null;
            yield return null;
            float moved = shirts[0] ? (shirts[0].transform.position - from).magnitude : 9;
            RaidNeed(SharedItems.Reels == reels + 1 && moved > .001f, $"the shirt does not move at once, {moved:F3} m");
            yield return Until(() => handovers.Sent > sent, "the shirt never came", 10);
            RaidPass($"the shirt moved {moved:F3} m after two pictures, the real one came after {(Time.time - since) * 1000:F0} ms");
            yield return Rest(3);
            var held = player.RightInteractionHand.HoldingInteractable;
            RaidNeed(held && held.GetComponentInParent<OutfitShirt>() is { } mine && mine.Id == id, "could not pick it up, holds " + (held ? held.name : "nothing"));
            var shirt = held.GetComponentInParent<Storable>();
            LetGoRight();
            var slot = player.GetSlotForWearable(GuideShirt.OwnItem);
            if (slot.Occupied) Destroy(slot.RemoveFromSlot(null).gameObject);
            yield return null;
            slot.Store(shirt, false, true);
            yield return Until(() => Clothes.Wearing == id && Clothes.OwnId == id, "does not wear it", 15);
            RaidNeed(Clothes.IsSaved(id), "did not keep the outfit");
            RaidPass("picked it up, wears it, and it is in the own stash too");
            Tell("wears");
            yield return Await("host", "sees it", 90);
            // Something that fits in no pocket, like a fuel canister.
            var heavy = Footlong.Content.ContentLoadManager.GetAssetsOfType<Footlong.Content.ItemDef>().Where(d => d && !d.HasProperty<Footlong.Content.ItemStorableDef>())
                .OrderBy(d => d.name, System.StringComparer.Ordinal).FirstOrDefault(d => d.Prefab.GetHandle().Object is { } made && made && made.GetComponent<Interactable>() && made.GetComponent<Footlong.Serialization.SerializableObjectRoot>() &&
                    made.GetComponentInChildren<SimpleDestructible>(true) && made.GetComponentInChildren<MeshRenderer>());
            RaidNeed(heavy, "there is nothing without a pocket size");
            var big = Items.SpawnItem(heavy, player.RightInteractionHand.transform.position, Quaternion.identity);
            player.RightInteractionHand.doNotDrop.Set(60);
            player.RightInteractionHand.ForceGrab(big.GetComponent<Interactable>().Root);
            yield return Rest(2);
            RaidNeed(player.RightInteractionHand.HoldingInteractable, "does not hold it");
            Tell("carries", heavy.name);
            yield return Await("host", "done", 90);
            LetGoRight();
            yield return Rest(1);
            Tell("done");
            StartCoroutine(QuitAfterCleanup());
        }
    }
}
