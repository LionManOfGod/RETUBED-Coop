using System;
using System.Collections.Generic;
using Footlong;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        // The host may have missed several outfits before contact was lost.
        // Keep changes until that gun is retired. Equal seeds can describe
        // different items, so retain the actual local components.
        private readonly Dictionary<uint,List<(uint First, Magazine Magazine, MountedParts Parts)>> assemblies = new();

        private bool RememberAssembly(uint token,uint sequence,Interactable item,ExtractedItem snapshot)
        {
            if (snapshot.Gun == null) return true;
            if (!item || !item.TryGetComponent<SelfLoadingFirearm>(out var gun)) return false;
            var well = gun.GetMagazineWell(0);
            Magazine magazine = well ? well.CurrentMagazine : null;
            if (!TryReadMountedParts(item,magazine,null,out var parts) ||
                parts.Members.Length != snapshot.Gun.Mounts.Length ||
                (snapshot.Gun.Magazine != 0) != (magazine != null)) return false;
            if (!assemblies.TryGetValue(token,out var history))
                assemblies.Add(token,history = new());
            if (history.Count == 0 || !ReferenceEquals(history[history.Count-1].Magazine,magazine) ||
                !parts.SameAs(history[history.Count-1].Parts))
                history.Add((sequence,magazine,parts));
            return true;
        }

        // A loose magazine can have been inserted into another player's
        // confirmed gun or an entirely local gun while offline. Never follow
        // its compound root to remove a weapon that wasn't in the receipt.
        private static void DetachTransferredMagazine(Interactable item)
        {
            if (!item.TryGetComponent<Magazine>(out var magazine)) return;
            var well = magazine.currentMagazineWell;
            if (well && (well.CurrentMagazine != magazine || !well.RemoveMagazine(false,false,false) ||
                magazine.currentMagazineWell || well.CurrentMagazine == magazine))
                throw new InvalidOperationException("Cannot release transferred magazine.");
            if (item.Root != item)
                throw new InvalidOperationException("Transferred magazine is still part of another assembly.");
        }

        private void ReconcileMagazine(uint token,uint? sequence,Interactable item,SharedItems shared)
        {
            if (!sequence.HasValue || !assemblies.TryGetValue(token,out var history)) return;
            int index = history.Count-1;
            while (index >= 0 && unchecked((int)(sequence.Value-history[index].First)) < 0) index--;
            if (index < 0) throw new InvalidOperationException("No matching magazine history for transferred gun.");
            var original = history[index].Magazine;
            var well = item ? item.GetComponent<SelfLoadingFirearm>().GetMagazineWell(0) : null;
            var current = well ? well.CurrentMagazine : null;
            ReconcileAttachments(item,current,history[index].Parts,shared);
            if (current && current != original)
            {
                // The replacement stays local. Release it before consuming the
                // gun, which otherwise destroys every member still attached.
                if (!well.RemoveMagazine(false,false,false) || well.CurrentMagazine || current.currentMagazineWell)
                    throw new InvalidOperationException("Cannot release replacement magazine.");
                if (current.TryGetComponent<Storable>(out var loose) &&
                    !loose.IsInStorage && !loose.interactable.Root.IsBeingHeld)
                    ReleaseRemainder(loose,0);
            }
            if (original && original != current)
            {
                var body = original.GetComponent<Interactable>();
                if (!body || shared.RegisteredItem(body))
                    throw new InvalidOperationException("Missing private magazine for transferred gun.");
                if (body.throwable && body.throwable.parentMultiGrab) SplitTransferred(body.throwable);
                DetachTransferredMagazine(body);
                var stored = body.GetComponent<Storable>();
                if (stored && stored.IsHarnessed) stored.ClearHarnessed();
                if (stored && stored.IsInStorage) stored.inStorage.Remove(stored);
                if (PersonalHand(player.LeftInteractionHand) == body) DownedFireGate.Release(player.LeftInteractionHand);
                if (PersonalHand(player.RightInteractionHand) == body) DownedFireGate.Release(player.RightInteractionHand);
                shared.Consume(body);
                if (weaponTokens.TryGetValue(body,out var prior))
                {
                    weaponTokens.Remove(body);
                    weaponOriginals.Remove(prior);
                }
            }
            assemblies.Remove(token);
        }
    }
}
