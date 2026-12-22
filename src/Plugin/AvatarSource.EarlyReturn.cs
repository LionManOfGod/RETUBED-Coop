using System;
using System.Linq;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class AvatarSource
    {
        private sealed class EarlyLoadout
        {
            internal Interactable Pistol;
            internal Magazine Magazine;
            internal MountedParts Parts;
            internal Pocket Holster;
            internal int Hands;
            internal bool Tethered;
            internal float Health;
            internal uint Token;
            internal ExtractedItem Snapshot;
        }

        private EarlyLoadout beforeOutage;

        private EarlyLoadout SampleEarlyReturn()
        {
            // After travel the native holster was restored on a new avatar.
            // Require its published assembly without minting a new token.
            var holstered = rightHolster ? rightHolster.GetMainStored() : null;
            var pistol = trialWeapon ? trialWeapon : holstered ? SharedItems.Primary(holstered.interactable) : null;
            if (!pistol || !weaponTokens.TryGetValue(pistol,out var token) || !assemblies.ContainsKey(token) ||
                !weaponOriginals.TryGetValue(token,out var original) || !ReferenceEquals(original,pistol))
                throw new InvalidOperationException("Missing published guest pistol.");
            var snapshot = PrivateExtraction.Capture(pistol.gameObject,catalog);
            if (snapshot?.Gun == null || snapshot.Gun.Chamber == 0 || snapshot.Gun.Fired ||
                snapshot.Gun.Magazine == 0 || snapshot.Gun.Mounts.Length != 1 ||
                snapshot.Rounds?.Length != 3 || snapshot.Rounds.Any(r => r.Fired || r.Content != snapshot.Gun.Chamber))
                throw new InvalidOperationException("Expected a chambered guest pistol, three live rounds and a suppressor.");
            var magazine = pistol.GetComponent<SelfLoadingFirearm>().GetMagazineWell(0).CurrentMagazine;
            var parts = ReadMountedParts(pistol,magazine,null);
            int hands = (PersonalHand(player.LeftInteractionHand) == pistol ? 1 : 0) |
                (PersonalHand(player.RightInteractionHand) == pistol ? 2 : 0);
            var stored = pistol.Root.GetComponent<Storable>();
            if (!stored || !magazine || parts.Members.Length != 1 ||
                (hands == 0 ? !holstered || SharedItems.Primary(holstered.interactable) != pistol ||
                    !stored.IsInStorage : stored.IsInStorage) ||
                (stored.IsHarnessed && (!rightHolster || rightHolster.GetHarnessed() != stored)))
                throw new InvalidOperationException("Guest pistol lost its native holder or parts.");
            return new EarlyLoadout {
                Pistol=pistol, Magazine=magazine, Parts=parts, Snapshot=snapshot, Token=token,
                Hands=hands, Holster=rightHolster, Tethered=stored.IsHarnessed, Health=player.CurrentHealth
            };
        }

        internal void CaptureEarlyReturn()
        {
            if (beforeOutage != null) throw new InvalidOperationException("Guest outage already sampled.");
            var a = beforeOutage = SampleEarlyReturn();
            Debug.Log($"[EarlyReturn] before token={a.Token} seed={a.Snapshot.Seed} hands={a.Hands} health={a.Health:R}");
        }

        internal void VerifyEarlyReturn()
        {
            var a = beforeOutage ?? throw new InvalidOperationException("Missing pre-outage guest sample.");
            var b = SampleEarlyReturn();
            var first = new byte[ExtractedItem.Maximum];
            var second = new byte[ExtractedItem.Maximum];
            if (a.Token != b.Token || !ReferenceEquals(a.Pistol,b.Pistol) || !ReferenceEquals(a.Magazine,b.Magazine) ||
                !a.Parts.SameAs(b.Parts) || a.Hands != b.Hands || !ReferenceEquals(a.Holster,b.Holster) ||
                a.Tethered != b.Tethered || a.Health != b.Health ||
                a.Snapshot.Write(first) != b.Snapshot.Write(second) || !first.SequenceEqual(second))
                throw new InvalidOperationException("Guest pistol, holder, ammunition, fittings or health changed during outage.");
            Debug.Log($"[EarlyReturn] PASS retained token={b.Token} seed={b.Snapshot.Seed} hands={b.Hands} health={b.Health:R} rounds=3 mounts=1");
            beforeOutage = null;
        }
    }
}
