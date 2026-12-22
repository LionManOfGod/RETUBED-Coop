using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        // Only a fresh guest's original floor pickups qualify. Once touched, the
        // regular hand and storage paths own their state, even if dropped again.
        // The native events can both happen between two Publish calls.
        private sealed class PickupWatch
        {
            internal bool Touched;
            internal void Grabbed(InteractionHand hand) => Touched = true;
            internal void Stored(IStorage storage) => Touched = true;
        }

        private sealed class LoosePickup
        {
            internal readonly PickupWatch Watch = new();
            internal Interactable Body, Root;
            internal Storable Stored;
            internal SerializableObjectRoot Serial;
            internal RetainedGear Entry;
            internal byte[] Expected;
            internal int Length;
            internal Magazine Inserted;
            internal MountedParts Parts;
        }

        private readonly List<LoosePickup> loosePickups = new();
        private byte[] looseBuffer;

        private void RememberLoose(Interactable body, RetainedGear entry)
        {
            if (entry == null || entry.Carrier >= 0 || entry.Snapshot == null || !body || !body.Root ||
                !body.Root.TryGetComponent<Storable>(out var stored) ||
                !body.TryGetComponent<SerializableObjectRoot>(out var serial)) return;
            var pickup = new LoosePickup { Body=body, Root=body.Root, Stored=stored, Serial=serial, Entry=entry };
            if (entry.Snapshot.Gun != null)
            {
                if (!body.TryGetComponent<SelfLoadingFirearm>(out var gun)) return;
                var well = gun.GetMagazineWell(0);
                pickup.Inserted = well ? well.CurrentMagazine : null;
                if (!TryReadMountedParts(body,pickup.Inserted,null,out pickup.Parts)) return;
            }
            else if (body.Root != body) return;
            // Stateless loot only serializes its instance seed.
            if (entry.Snapshot.Gun != null || entry.Snapshot.Rounds != null)
            {
                looseBuffer ??= new byte[ExtractedItem.Maximum];
                pickup.Expected = new byte[ExtractedItem.Maximum];
                pickup.Length = entry.Snapshot.Write(pickup.Expected);
            }
            body.OnGrab += pickup.Watch.Grabbed;
            if (body != pickup.Root) pickup.Root.OnGrab += pickup.Watch.Grabbed;
            stored.OnAfterStore += pickup.Watch.Stored;
            loosePickups.Add(pickup);
        }

        private bool Untouched(LoosePickup pickup, SharedItems shared, LevelRecycler recycler, bool publishing)
        {
            var body = pickup.Body;
            var entry = pickup.Entry;
            if (pickup.Watch.Touched || !body || !body.gameObject.activeInHierarchy || !pickup.Root || body.Root != pickup.Root ||
                body.IsBeingHeld || pickup.Root.IsBeingHeld || (body.throwable && body.throwable.IsMultiGrabChild) ||
                !pickup.Stored || pickup.Stored.IsInStorage || pickup.Stored.IsHarnessed ||
                shared?.RegisteredItem(body) == true || shared?.RegisteredItem(pickup.Root) == true ||
                recycler?.IsPreview(body) == true || recycler?.IsPreview(pickup.Root) == true ||
                !weaponTokens.TryGetValue(body,out var token) || token != entry.Token ||
                !weaponOriginals.TryGetValue(token,out var original) || !ReferenceEquals(original,body) ||
                !pickup.Serial || pickup.Serial.InstanceSeed != entry.Snapshot.Seed ||
                !catalog.TryGetId(pickup.Serial.ItemDef.GetAsset(),out var content) || content != entry.Content)
                return false;
            if (!publishing || pickup.Expected == null) return true;
            if (entry.Snapshot.Gun != null)
            {
                if (!body.TryGetComponent<SelfLoadingFirearm>(out var gun)) return false;
                var well = gun.GetMagazineWell(0);
                Magazine inserted = well ? well.CurrentMagazine : null;
                if (!ReferenceEquals(inserted,pickup.Inserted) ||
                    !TryReadMountedParts(body,inserted,shared,out var parts) || !parts.SameAs(pickup.Parts)) return false;
            }
            else if (!body.TryGetComponent<Magazine>(out var magazine) || magazine.currentMagazineWell) return false;
            var current = PrivateExtraction.Capture(body.gameObject,catalog);
            if (current == null || current.Write(looseBuffer) != pickup.Length) return false;
            for (int i=0; i<pickup.Length; i++)
                if (looseBuffer[i] != pickup.Expected[i]) return false;
            return true;
        }

        private void RetireLoose(int index)
        {
            var pickup = loosePickups[index];
            if (pickup.Body) pickup.Body.OnGrab -= pickup.Watch.Grabbed;
            if (pickup.Root && pickup.Root != pickup.Body) pickup.Root.OnGrab -= pickup.Watch.Grabbed;
            if (pickup.Stored) pickup.Stored.OnAfterStore -= pickup.Watch.Stored;
            loosePickups.RemoveAt(index);
        }

        internal void ReleaseLoose()
        {
            while (loosePickups.Count > 0) RetireLoose(loosePickups.Count-1);
        }

        private void TrackLoose(SharedItems shared, LevelRecycler recycler, bool publishing)
        {
            for (int i=loosePickups.Count-1; i>=0; i--)
                if (!Untouched(loosePickups[i],shared,recycler,publishing)) RetireLoose(i);
        }

        internal void CheckLooseGrab(SharedItems shared, LevelRecycler recycler)
        {
            PrepareDesktopHands(player);
            var hand = player.RightInteractionHand;
            if (hand.IsHoldingSomething || loosePickups.Count != 4)
                throw new System.InvalidOperationException("Expected four loose coins and an empty hand.");
            var pickup = loosePickups[0];
            var body = pickup.Body;
            int frame = UnityEngine.Time.frameCount;
            body.disableHandlingAudio.Set(2);
            hand.ForceGrab(body);
            if (!body.IsBeingHeld || PersonalHand(hand) != body)
                throw new System.InvalidOperationException("Could not pick up restored coin.");
            DownedFireGate.Release(hand);
            if (!pickup.Watch.Touched || hand.IsHoldingSomething || !body || body.IsBeingHeld ||
                !body.gameObject.activeInHierarchy || pickup.Stored.IsInStorage ||
                pickup.Serial.InstanceSeed != pickup.Entry.Seed || weaponTokens[body] != pickup.Entry.Token ||
                frame != UnityEngine.Time.frameCount)
                throw new System.InvalidOperationException("Missed a same-frame coin pickup.");
            TrackLoose(shared,recycler,true);
            if (loosePickups.Count != 3 || loosePickups.Contains(pickup))
                throw new System.InvalidOperationException("Released pickup still eligible for restoration.");
            UnityEngine.Debug.Log("[Rejoin] PASS same-frame pickup retired one loose coin.");
        }

        private void AppendLoose()
        {
            int next = look.Count;
            uint scratch = 0;
            foreach (var pickup in loosePickups)
            {
                if (next >= Appearance.Capacity) break;
                AppendStoredItem(pickup.Body,ref next,ref scratch);
            }
            look.LooseCount = next-look.Count;
            look.Count = next;
        }
    }
}
