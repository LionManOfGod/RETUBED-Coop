using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        // The local identities are meaningful only in this running level. A
        // receipt outside the observed intervals keeps normal magazine handling.
        private readonly Dictionary<uint,List<CartridgeWitness>> cartridges = new();
        private const int CartridgeLimit = 32;
        private bool warnedCartridgeChange;

        private readonly struct Cartridge
        {
            internal readonly RoundData Data;
            private readonly ItemDef definition;
            private readonly bool fired;
            internal Cartridge(RoundData data)
            {
                Data = data;
                definition = data.def;
                fired = data.fired;
            }
            internal bool MatchesLive(RoundData other) => !fired && Matches(other);
            internal bool Matches(RoundData other) => ReferenceEquals(Data,other) &&
                definition && ReferenceEquals(definition,other.def) && fired == other.fired;
        }

        private sealed class CartridgeWitness
        {
            internal uint First, Last;
            internal Magazine Original;
            internal Cartridge[] Saved;
            internal bool Used, Removed, Interrupted;
            internal uint? AppliedAt;

            internal bool Covers(uint seq) => !Used && unchecked(seq-First) <= unchecked(Last-First);

            internal bool MissingTop(Magazine original)
            {
                if (Used || !original || !ReferenceEquals(original,Original) ||
                    original.RoundCount() != Saved.Length-1) return false;
                for (int i=1; i<Saved.Length; i++)
                    if (!Saved[i].Matches(original.RoundHolder.GetRound(i-1))) return false;
                return true;
            }

            internal bool MatchesMove(Magazine original,Magazine replacement)
            {
                if (!replacement || original == replacement || !MissingTop(original) ||
                    replacement.RoundCount() < 1 || replacement.RoundCount() > CartridgeLimit ||
                    !Saved[0].MatchesLive(replacement.RoundHolder.GetRound(0)))
                    return false;
                for (int i=1; i<replacement.RoundCount(); i++)
                {
                    var round = replacement.RoundHolder.GetRound(i);
                    if (round == null || !round.def) return false;
                    foreach (var entry in Saved)
                        if (ReferenceEquals(round,entry.Data)) return false;
                    for (int j=1; j<i; j++)
                        if (ReferenceEquals(round,replacement.RoundHolder.GetRound(j))) return false;
                }
                return true;
            }
        }

        private static bool SameCartridges(Magazine magazine,Cartridge[] expected,int offset)
        {
            if (!magazine || magazine.RoundCount() != expected.Length+offset) return false;
            for (int i=0; i<expected.Length; i++)
                if (!expected[i].Matches(magazine.RoundHolder.GetRound(i+offset))) return false;
            return true;
        }

        private static Cartridge[] ReadCartridges(Magazine magazine,int offset)
        {
            var result = new Cartridge[magazine.RoundCount()-offset];
            for (int i=0; i<result.Length; i++)
                result[i] = new Cartridge(magazine.RoundHolder.GetRound(i+offset));
            return result;
        }

        // Capture only a live top and freeze the primer bits separately from
        // mutable RoundData references. Never infer a missing publication.
        private void RememberCartridges(uint token,uint seq,Interactable gun,Magazine magazine,ExtractedItem snapshot)
        {
            cartridges.TryGetValue(token,out var list);
            var last = list != null && list.Count != 0 ? list[list.Count-1] : null;
            bool eligible = magazine && snapshot.Rounds != null && snapshot.Rounds.Length >= 1 &&
                snapshot.Rounds.Length <= CartridgeLimit && !snapshot.Rounds[0].Fired &&
                magazine.RoundCount() == snapshot.Rounds.Length && !LevelRecycler.IsActivePreview(gun) &&
                magazine.TryGetComponent<Interactable>(out var body) && !LevelRecycler.IsActivePreview(body);
            bool unchanged = eligible && last != null && ReferenceEquals(last.Original,magazine) &&
                SameCartridges(magazine,last.Saved,0);
            if (last != null && last.Last == seq)
            {
                if (!unchanged) last.Used = true;
                return;
            }
            if (!eligible) return;
            if (unchanged && !last.Used && unchecked(last.Last+1u) == seq)
            {
                last.Last = seq;
                return;
            }
            for (int i=0; i<magazine.RoundCount(); i++)
            {
                var data = magazine.RoundHolder.GetRound(i);
                if (data == null || !data.def || data.fired != snapshot.Rounds[i].Fired ||
                    !catalog.TryGetId(data.def,out uint id) || id != snapshot.Rounds[i].Content) return;
                for (int j=0; j<i; j++)
                    if (ReferenceEquals(data,magazine.RoundHolder.GetRound(j))) return;
            }
            if (list == null) cartridges.Add(token,list = new());
            if (list.Count >= 8) list.RemoveAt(0);
            list.Add(new CartridgeWitness { First=seq, Last=seq, Original=magazine, Saved=ReadCartridges(magazine,0) });
        }

        private bool PrivateMagazine(Magazine magazine,SharedItems shared,bool detached)
        {
            if (!magazine || !magazine.gameObject.activeInHierarchy ||
                !magazine.TryGetComponent<Interactable>(out var body) || shared.RegisteredItem(body) ||
                LevelRecycler.IsActivePreview(body) || (body.throwable && body.throwable.parentMultiGrab)) return false;
            return !detached || (!magazine.currentMagazineWell && body.Root == body);
        }

        // A contents observer may have moved, stored or registered the
        // magazine. Reposition only its own independent, unheld rigidbody.
        private bool LooseReplacement(Magazine magazine,SharedItems shared,out Storable loose)
        {
            loose = null;
            if (!PrivateMagazine(magazine,shared,true) ||
                !magazine.TryGetComponent<Storable>(out loose) || !loose ||
                loose.IsInStorage || loose.IsHarnessed) return false;
            var body = loose.interactable;
            return body && body == magazine.GetComponent<Interactable>() && !body.IsCompoundBody &&
                (!body.virtualRigidbody || !body.virtualRigidbody.parent) && !body.IsBeingHeld;
        }

        internal Func<uint,uint,uint,bool?> TransferredTogether;

        private bool? ReplacementTransferred(uint token,uint seq,Magazine magazine)
        {
            var body = magazine.GetComponent<Interactable>();
            if (!body) return null;
            if (!weaponTokens.TryGetValue(body,out uint other)) return false;
            if (!weaponOriginals.TryGetValue(other,out var mapped) || !ReferenceEquals(body,mapped)) return null;
            return TransferredTogether?.Invoke(token,seq,other);
        }

        private CartridgeWitness MovedTop(uint token,uint seq,SelfLoadingFirearm gun,
            Magazine original,Magazine replacement,SharedItems shared,bool detached)
        {
            if (!gun || !cartridges.TryGetValue(token,out var list) ||
                !weaponOriginals.TryGetValue(token,out var item) || !item ||
                item.GetComponent<SelfLoadingFirearm>() != gun || shared.RegisteredItem(item) ||
                LevelRecycler.IsActivePreview(item) ||
                !PrivateMagazine(original,shared,true) || !PrivateMagazine(replacement,shared,detached)) return null;
            var well = gun.GetMagazineWell(0);
            if (!well || (detached ? well.CurrentMagazine != null :
                (!well.HasLockedMagazine || well.CurrentMagazine != replacement ||
                    replacement.currentMagazineWell != well))) return null;
            if (detached && !LooseReplacement(replacement,shared,out _)) return null;
            var chamber = gun.GetBarrel(0).chamber;
            foreach (var saved in list)
                if (saved.Covers(seq) && saved.MatchesMove(original,replacement) &&
                    (!chamber.Loaded() || !ReferenceEquals(chamber.LoadedRound(),saved.Saved[0].Data)))
                {
                    // If the spare itself transferred, its own removal already
                    // accounts for its entire contents, regardless of slot order.
                    bool transferred = ReplacementTransferred(token,seq,replacement) ??
                        throw new NativeGearPendingException("Cannot verify the replacement magazine receipt.");
                    return transferred ? null : saved;
                }
            return null;
        }

        private static void ConsumeMovedTop(CartridgeWitness saved,Magazine replacement,Cartridge[] rest)
        {
            // Native callbacks can run after RemoveAt. Never retry another
            // element or manufacture a round if a callback throws.
            if (saved.Used || !SameCartridges(replacement,rest,1) ||
                !saved.Saved[0].MatchesLive(replacement.RoundHolder.GetRound(0))) return;
            saved.Used = true;
            RoundData removed;
            saved.Interrupted = true;
            try
            {
                removed = replacement.RemoveRound(0);
                saved.Interrupted = false;
            }
            finally
            {
                // Preserve the observed result if ContentsChanged throws after
                // mutation. The exception still propagates to session cleanup.
                saved.Removed = SameCartridges(replacement,rest,0);
            }
            if (!ReferenceEquals(removed,saved.Saved[0].Data) || !saved.Removed)
                throw new InvalidOperationException("Unexpected native magazine contents after cartridge transfer.");
        }
    }
}
