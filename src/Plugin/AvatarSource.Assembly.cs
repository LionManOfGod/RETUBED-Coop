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
            RememberCartridges(token,sequence,item,magazine,snapshot);
            return true;
        }

        // Probe every receipt before clearing hands or storage. A later
        // native refusal can be retried against the same assembly history.
        internal bool CanClearOriginal(uint token,uint sequence,SharedItems shared)
        {
            if (!weaponOriginals.TryGetValue(token,out var item)) return true;
            if (item && shared.RegisteredItem(item)) return false;
            if (!assemblies.ContainsKey(token))
            {
                if (!item) return true;
                if (item.TryGetComponent<Magazine>(out var magazine))
                    return CanReleaseMagazine(magazine,shared);
                // Ordinary loot may need splitting out of a native stack.
                return !item.GetComponent<SelfLoadingFirearm>() &&
                    (item.Root == item || (item.throwable && item.throwable.parentMultiGrab));
            }
            try
            {
                ReconcileMagazine(token,sequence,item,shared,preflight:true);
                return true;
            }
            catch (NativeGearPendingException) { return false; }
        }

        private static bool CanReleaseMagazine(Magazine magazine,SharedItems shared)
        {
            if (!magazine.TryGetComponent<Interactable>(out var body) || shared.RegisteredItem(body)) return false;
            var well = magazine.currentMagazineWell;
            if (!well) return body.Root == body || (body.throwable && body.throwable.parentMultiGrab);
            var group = body.virtualRigidbody ? body.virtualRigidbody.parent : null;
            if (well.CurrentMagazine != magazine || !group || !group.root ||
                !group.root.GetComponent<FirearmBase>()) return false;
            foreach (var member in group.childBodies)
                if (!member || !member.TryGetComponent<Interactable>(out var part) || shared.RegisteredItem(part))
                    return false;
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
                throw new NativeGearPendingException("Cannot release transferred magazine.");
            if (item.Root != item)
                throw new NativeGearPendingException("Transferred magazine is still part of another assembly.");
        }

        private void ReconcileMagazine(uint token,uint? sequence,Interactable item,SharedItems shared,bool preflight=false)
        {
            if (!sequence.HasValue || !assemblies.TryGetValue(token,out var history)) return;
            int index = history.Count-1;
            while (index >= 0 && unchecked((int)(sequence.Value-history[index].First)) < 0) index--;
            if (index < 0) throw new NativeGearPendingException("No matching magazine history for transferred gun.");
            var original = history[index].Magazine;
            var gun = item ? item.GetComponent<SelfLoadingFirearm>() : null;
            if (item && !gun) throw new NativeGearPendingException("Missing transferred firearm.");
            var well = gun ? gun.GetMagazineWell(0) : null;
            var current = well ? well.CurrentMagazine : null;
            // A previous indexed pop may have succeeded before a native callback
            // interrupted cleanup. The replacement is now loose, so MovedTop
            // cannot enforce the private-preview exclusion on the next offer.
            if (cartridges.TryGetValue(token,out var witnesses))
                foreach (var witness in witnesses)
                    if (witness.AppliedAt == sequence && (LevelRecycler.IsActivePreview(item) ||
                        (original && LevelRecycler.IsActivePreview(original.GetComponent<Interactable>()))))
                        throw new NativeGearPendingException("Release transferred gear from the private preview.");
            if ((current && !CanReleaseMagazine(current,shared)) ||
                (original && original != current && !CanReleaseMagazine(original,shared)))
                throw new NativeGearPendingException("Cannot isolate transferred magazine.");
            ReconcileAttachments(item,current,history[index].Parts,shared,preflight);
            if (preflight)
            {
                if (current && current != original && history[index].Parts.CanSeparate)
                    MovedTop(token,sequence.Value,gun,original,current,shared,false);
                return;
            }
            MountedParts? expected = null;
            void CheckCartridgeAssembly()
            {
                if (!expected.HasValue) return;
                if (!item || !gun || !well || gun.GetMagazineWell(0) != well || well.CurrentMagazine ||
                    item.GetComponent<SelfLoadingFirearm>() != gun || shared.RegisteredItem(item) ||
                    LevelRecycler.IsActivePreview(item) || !weaponOriginals.TryGetValue(token,out var mapped) ||
                    !ReferenceEquals(mapped,item) || !ReadMountedParts(item,null,shared).SameAs(expected.Value))
                    throw new NativeGearPendingException("Transferred weapon changed during cartridge removal.");
            }
            if (current && current != original)
            {
                var moved = history[index].Parts.CanSeparate
                    ? MovedTop(token,sequence.Value,gun,original,current,shared,false) : null;
                // Snapshot after attachment reconciliation, before removing the
                // replacement. The original receipt may include a retired leaf.
                if (moved != null) expected = ReadMountedParts(item,current,shared);
                var rest = moved == null ? null : ReadCartridges(current,1);
                // The replacement stays local. Release it before consuming the
                // gun, which otherwise destroys every member still attached.
                if (!well.RemoveMagazine(false,false,false) || well.CurrentMagazine || current.currentMagazineWell)
                    throw new NativeGearPendingException("Cannot release replacement magazine.");
                try
                {
                    if (moved != null)
                    {
                        if (ReferenceEquals(moved,MovedTop(token,sequence.Value,gun,original,current,shared,true)))
                        {
                            try { ConsumeMovedTop(moved,current,rest); }
                            catch (Exception error)
                            {
                                // Evaluate after the helper's finally has observed the suffix.
                                // A catch filter would run before that finally.
                                if (!moved.Used || !moved.Interrupted || !moved.Removed ||
                                    !(error is InvalidOperationException || error is ArgumentException ||
                                      error is NullReferenceException || error is UnityEngine.MissingReferenceException) ||
                                    !item || shared.RegisteredItem(item) || LevelRecycler.IsActivePreview(item) ||
                                    !PrivateMagazine(original,shared,true) || !LooseReplacement(current,shared,out _) ||
                                    ReplacementTransferred(token,sequence.Value,current) != false ||
                                    !SameCartridges(current,rest,0)) throw;
                                // RemoveAt completed before a native contents observer failed.
                                // The next offer can retire the originals without another pop.
                                moved.AppliedAt = sequence.Value;
                                UnityEngine.Debug.LogWarning("[Gear] Retrying after cartridge callback " + error.GetType().Name);
                                throw new NativeGearPendingException("Retrying transferred gear after magazine release.");
                            }
                        }
                        if (moved.Removed) moved.AppliedAt = sequence.Value;
                        else if (!warnedCartridgeChange)
                        {
                            warnedCartridgeChange = true;
                            UnityEngine.Debug.LogWarning("[Gear] Magazine changed during release. Kept uncertain cartridge.");
                        }
                    }
                }
                finally
                {
                    if (LooseReplacement(current,shared,out var loose)) ReleaseRemainder(loose,0);
                }
                // ContentsChanged may return normally after moving a part or
                // registering the gun. Leave the originals mapped for retry.
                CheckCartridgeAssembly();
                if (moved != null && original && !PrivateMagazine(original,shared,true))
                    throw new NativeGearPendingException("Transferred magazine changed during cartridge removal.");
            }
            if (original && original != current)
            {
                // The replacement is already separate. Only an authenticated
                // commit may retire a standalone live top from this exact gun.
                if (!expected.HasValue && history[index].Parts.CanSeparate &&
                    FindLooseTop(token,sequence.Value,gun,original,current,shared,out var movedLoose,out var wrapper))
                {
                    expected = ReadMountedParts(item,null,shared);
                    ConsumeLooseTop(movedLoose,sequence.Value,wrapper,shared);
                    CheckCartridgeAssembly();
                    if (!PrivateMagazine(original,shared,true))
                        throw new NativeGearPendingException("Transferred magazine changed during loose round removal.");
                }
                var body = original.GetComponent<Interactable>();
                if (!body || shared.RegisteredItem(body))
                    throw new NativeGearPendingException("Missing private magazine for transferred gun.");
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
            // Releasing a held original and disabling it can invoke more native
            // callbacks. Check the group again before ConsumeAssembly enumerates it.
            CheckCartridgeAssembly();
            cartridges.Remove(token);
            assemblies.Remove(token);
        }
    }
}
