using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class FacilityDoors
    {
        internal SecLockGroup TrialExitReaders;
        private bool testCards;
        private int readerIndex, accepts;
        private long cardStarted, rejectedAt, acquired;
        private Vector3 target, pickup, discard;
        private ItemDef low, high;
        private uint lowId, highId, heldId;
        private Interactable wrong, right;

        private bool checkedCard, checkingCard;

        private void CheckDownedCard(ulong holder, SecCardSlot reader, Collider contact)
        {
            if (checkingCard) throw new InvalidOperationException("Downed player reached card insertion.");
            var member = targets[holder].Member;
            // Isolate the phase check while the tracked hand and its grip are still live.
            var before = member.Phase;
            if (VerifyReleaseGrip && (before != Life.Standing || releaseValidCardId == 0 ||
                releaseValidCardId != shared.LooseId(right) || !releaseDoor.IsLocked || WasReleased()))
                throw new InvalidOperationException("Unexpected release card before downed refusal.");
            checkingCard = true;
            try
            {
                member.Phase = Life.Down;
                if (shared.CurrentHolder(right,now) != holder || (VerifyReleaseGrip && session.CanInteract(holder)) ||
                    InsertCard(reader,contact) || reader.Unlocked || accepts != 0 || cardIds[readerIndex] != 0 ||
                    (VerifyReleaseGrip && (!releaseDoor.IsLocked || WasReleased() || shared.CurrentHolder(right,now) != holder)))
                    throw new InvalidOperationException("Downed card contact changed the reader.");
            }
            finally { member.Phase = before; checkingCard = false; }
            checkedCard = true;
            Debug.Log("[CardTrial] PASS downed guest blocked with valid held card");
        }

        private void PrepareCards()
        {
            readerIndex = Array.FindIndex(readers, r => TrialExitReaders
                ? TrialExitReaders.locks.Contains(r) && (!releasePending || r.isActiveAndEnabled)
                : (lockAsset.GetValue(r) as SecLockDef)?.name == "SecLock_L2");
            if (readerIndex < 0) throw new InvalidOperationException("Missing trial keycard reader.");
            var reader = readers[readerIndex];
            reader.onAcceptCard.AddListener(OnAccept);
            var min = (Transform)CardField("insertPosMin").GetValue(reader);
            var max = (Transform)socket.GetValue(reader);
            target = reader.GetComponentsInChildren<Collider>().First(c => c.isTrigger).bounds.center;
            var outward = (min.position - max.position).normalized;
            pickup = target + outward * .23f;
            discard = pickup + Vector3.up * .35f;
            var defs = ContentLoadManager.GetAssetsOfType<ItemDef>();
            low = defs.First(d => d.name == "SecCard_L0");
            high = releaseL0 ? low : releasePending ? defs.First(d => d.name == "SecCard_" + ReleaseLevel) : TrialExitReaders ? defs.First(d =>
            {
                if (!d.name.StartsWith("SecCard_", StringComparison.Ordinal)) return false;
                var handle = d.Prefab.GetHandle();
                try
                {
                    var card = handle.Object.GetComponent<SecCard>();
                    return card && reader.CanUnlockWith(card);
                }
                finally { handle.Release(); }
            }) : defs.First(d => d.name == "SecCard_L2");
            if (releaseL0) Debug.Log("[CardTrial] Trying SecCard_L0 on SecLock_L0");
            else Debug.Log($"[CardTrial] Trying {low.name} then {high.name} on {lockAsset.GetValue(reader)}");
            if (!shared.Catalog.TryGetId(low,out lowId) || !shared.Catalog.TryGetId(high,out highId))
                throw new InvalidOperationException("Missing keycard assets.");
            Debug.Log($"[CardTrial] reader={readerIndex} target={target} pickup={pickup} min={min.position} max={max.position}");
        }

        private void OnAccept() => accepts++;

        private Interactable SpawnCard(ItemDef def)
        {
            var item = Items.SpawnItem(def,pickup,Quaternion.identity).GetComponent<Interactable>();
            item.Rigidbody.useGravity = false;
            shared.Register(item);
            if (shared.LooseId(item) == 0) throw new InvalidOperationException("Keycard registration failed.");
            return item;
        }

        private void CheckCards()
        {
            if (!testCards) return;
            if (cardStarted == 0) cardStarted = now;
            if (now - cardStarted > 18000)
                throw new TimeoutException($"Keycard trial held={heldId} rejected={rejectedAt} accepts={accepts}.");
            var reader = readers[readerIndex];
            // L0 is already the lowest valid card. Exercise phase refusal on
            // that same live card, without inventing a lower security level.
            if (releaseL0)
            {
                if (wrong || rejectedAt != 0 || ((GameObject)rejectLight.GetValue(reader)).activeSelf)
                    throw new InvalidOperationException("L0 reader rejected the valid L0 card.");
                if (!guest && releaseValidCardId == 0)
                {
                    right = SpawnCard(high);
                    releaseValidCardId = shared.LooseId(right);
                }
            }
            else if (!guest && !wrong && rejectedAt == 0) wrong = SpawnCard(low);
            if (!releaseL0 && rejectedAt == 0 && ((GameObject)rejectLight.GetValue(reader)).activeSelf)
            {
                if (reader.Unlocked || accepts != 0 ||
                    !shared.States().Any(s => s.Content == lowId && s.Owner != 0 && (s.Owner == session.LocalId) == guest))
                    throw new InvalidOperationException("Rejected keycard left the guest hand.");
                rejectedAt = now;
                Debug.Log("[CardTrial] Rejected L0 and retained grip");
                if (HoardingRelease)
                {
                    uint refused = guest ? heldId : shared.LooseId(wrong);
                    if (refused == 0 || !releaseDoor.IsLocked || WasReleased() || ReleaseObserved ||
                        FlagManager.GetFlagValue(releaseFlag) != 1 ||
                        !shared.States().Any(s => s.Id == refused && s.Content == lowId && s.Owner != 0 &&
                            (s.Owner == session.LocalId) == guest))
                        throw new InvalidOperationException("Hoarding room changed during low-card refusal.");
                    Debug.Log($"[Release] Rejected door={releaseIndex} reader={readerIndex} card={refused} locked=True local=1");
                }
            }
            if (!guest && rejectedAt != 0 && now - rejectedAt > 1400 && releaseValidCardId == 0)
            {
                if (shared.CurrentHolder(wrong,now) != 0) return;
                shared.Consume(wrong);
                right = SpawnCard(high);
                // Native insertion can destroy the card before the next trial tick.
                releaseValidCardId = shared.LooseId(right);
                if (releaseValidCardId == 0) throw new InvalidOperationException("Untracked trial card.");
            }
            if (!reader.Unlocked) return;
            if ((!releaseL0 && rejectedAt == 0) || accepts != (guest ? 0 : 1) || !((GameObject)acceptLight.GetValue(reader)).activeSelf)
                throw new InvalidOperationException("Unexpected card unlock.");
            if (guest && (!visuals[readerIndex] || !visuals[readerIndex].GetComponentInChildren<MeshRenderer>() ||
                cards[readerIndex].LooseId != heldId || shared.States().Any(s => s.Id == heldId))) return;
            if (!guest && (releaseValidCardId == 0 || cardIds[readerIndex] != releaseValidCardId ||
                contents[readerIndex] != highId || (right && right.gameObject.activeSelf))) return;
            if (!guest && !checkedCard) throw new InvalidOperationException("Missing downed card check.");
            reader.onAcceptCard.RemoveListener(OnAccept);
            testCards = false;
            Debug.Log(releaseL0 ? "[CardTrial] PASS guest L0 keycard accepted once" :
                "[CardTrial] PASS guest keycard rejected then accepted once");
        }

        private PoseFrame CardPose(PoseFrame frame)
        {
            bool release = rejectedAt != 0 && now-rejectedAt < 1300;
            var p = pickup;
            if (release) p = Vector3.Lerp(target,discard,(now-rejectedAt)/550f);
            else
            {
                uint content = rejectedAt == 0 ? lowId : highId;
                foreach (var s in shared.States())
                    if (s.Content == content && s.Owner == session.LocalId && s.Id != heldId && (!releaseL0 || heldId == 0))
                    {
                        heldId = s.Id;
                        acquired = now;
                        Debug.Log("[CardTrial] Holding " + heldId);
                    }
                if (acquired > rejectedAt) p = Vector3.Lerp(pickup,target,(now-acquired)/600f);
            }
            var hand = new TrackedPose(p.x,p.y,p.z,0,0,0,1);
            var head = new TrackedPose(p.x,p.y+.05f,p.z,0,0,0,1);
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,hand,hand),
                false,!release || now-rejectedAt < 700);
        }
    }
}
