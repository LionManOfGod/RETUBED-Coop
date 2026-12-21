using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed class HandoffTrial
    {
        private readonly bool pistol;
        private readonly bool reload;
        private Magazine magazine;
        private bool fed;
        public HandoffTrial(bool pistol, bool reload) { this.pistol = pistol; this.reload = reload; }
        private bool sawLive, sawShot;
        private Interactable item;
        private long started, granted, recovered;
        private TrackedPose initial;
        private uint id, epoch;
        private bool moved, released, offered;
        private Vector3 resting;
        private Quaternion orientation;

        private Interactable Spawn(Vector3 eye)
        {
            var point = eye + new Vector3(-.65f, 1, -1.1f);
            if (!Physics.Raycast(point, Vector3.down, out var floor, 3f,
                Singleton<AIManager>.I.environmentLayerMask & ~(1 << 11), QueryTriggerInteraction.Ignore))
                throw new InvalidOperationException("No handoff surface.");
            if (pistol)
            {
                var catalog = new CombatItems();
                var gun = Items.SpawnItem(catalog.TrialItem("extref://footlong.base/M1911A1"),
                    floor.point + Vector3.up * .3f, Quaternion.identity).GetComponent<SelfLoadingFirearm>();
                if (!gun) throw new InvalidOperationException("Missing test firearm.");
                var grip = gun.GetComponent<Interactable>();
                Debug.Log($"[CoopTrial] Pistol grip={grip} compound={grip.IsCompoundBody} body={grip.Rigidbody} throwable={grip.throwable}");
                return grip;
            }
            var candidates = ContentLoadManager.GetAssetsOfType<ItemDef>()
                .Where(x => x.HasProperty<ItemMeleeWeaponDef>() && !x.HasProperty<ItemFirearmDef>())
                .OrderBy(x => x.name.ToLowerInvariant().Contains("hammer") ? 0 : 1)
                .ThenBy(x => x.name, StringComparer.Ordinal).ToArray();
            Debug.Log($"[CoopTrial] Melee candidates={candidates.Length}");
            foreach (var def in candidates)
            {
                var asset = def.Prefab.GetHandle();
                try
                {
                    var root = asset.Object;
                    if (!root || !root.GetComponent<Interactable>() || !root.GetComponent<Throwable>() ||
                        !root.GetComponent<VirtualRigidbody>() || root.GetComponentsInChildren<VirtualRigidbody>().Length != 1)
                        continue;
                    Debug.Log($"[CoopTrial] Spawning {def.name}");
                    return Items.SpawnItem(def, floor.point + Vector3.up * .3f, Quaternion.identity)
                        .GetComponent<Interactable>();
                }
                finally { asset.Release(); }
            }
            throw new InvalidOperationException("No standalone melee item.");
        }

        public PoseFrame Reach(SharedItems shared, PoseFrame frame, long now)
        {
            var state = shared.Last;
            if (state.Id == 0 || released) return frame;
            var p = granted == 0 ? state.Pose : initial;
            float lift = granted == 0 ? 0 : Mathf.Clamp01((now - granted) / 600f) * .52f;
            var head = new TrackedPose(p.X, p.Y + .85f, p.Z + .4f, 0, 0, 0, 1);
            var hand = new TrackedPose(p.X, p.Y + lift, p.Z, 0, 0, 0, 1);
            var pose = new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, frame.LeftHand, hand);
            long elapsed = now - granted;
            byte trigger = pistol && granted != 0 && elapsed >= 750 && elapsed < 1100 ? (byte)255 : (byte)0;
            if (reload && granted != 0 && elapsed >= 1500 && elapsed < 1800) trigger = 255;
            return shared.Request(pose, false, granted == 0 || elapsed < (reload ? 2400 : 1600), 0, trigger);
        }

        public bool Done(SharedItems shared, Player player, PoseSession session, bool guest, long now)
        {
            if (started == 0)
            {
                started = now;
                if (!guest) item = Spawn(player.Head.position);
            }
            if (now - started > 15000)
                throw new TimeoutException($"Handoff failed. Count={shared.Count}, granted={granted}, moved={moved}, released={released}");
            if (!guest && !offered)
            {
                if (now - started < 800) return false;
                if (shared.Count == 0)
                {
                    if (player.RightInteractionHand.IsHoldingSomething)
                        throw new InvalidOperationException("Desktop hand unavailable for initial pickup.");
                    resting = item.transform.position;
                    orientation = item.transform.rotation;
                    item.disableHandlingAudio.Set(20);
                    player.RightInteractionHand.ForceGrab(item);
                    player.RightInteractionHand.doNotDrop.Set(2);
                    return false;
                }
                if (now - started < 1350 || shared.Last.Owner != session.LocalId) return false;
                Drop();
                item.Rigidbody.position = resting;
                item.Rigidbody.rotation = orientation;
                item.Rigidbody.linearVelocity = Vector3.zero;
                item.Rigidbody.angularVelocity = Vector3.zero;
                if (pistol)
                {
                    var gun = item.GetComponent<SelfLoadingFirearm>();
                    var chamber = gun.GetBarrel(0).chamber;
                    var ammo = new CombatItems().TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911");
                    if (!chamber.Loaded()) chamber.LoadRound(new RoundData(ammo), true);
                    if (reload)
                    {
                        var well = gun.GetMagazineWell(0);
                        var def = ContentLoadManager.GetAssetsOfType<ItemDef>()
                            .Where(d => d.TryGetProperty<ItemRoundContainerDef>(out var container) &&
                                well.CompatibleType(container.Type))
                            .OrderBy(d => d.name, StringComparer.Ordinal).First();
                        magazine = Items.SpawnItem(def, item.transform.position, item.transform.rotation)
                            .GetComponent<Magazine>();
                        if (!magazine.LoadWithRound(ammo, 1) || magazine.RoundCount() != 1 ||
                            !well.TryInsertMagazine(magazine, 1f, true))
                            throw new InvalidOperationException("Trial magazine not seated.");
                        Debug.Log($"[CoopTrial] Inserted {def.name}, rounds={magazine.RoundCount()}, root={item.Root.name}");
                    }
                    gun.SetHammerCocked(true);
                    gun.SetSafetyEngaged(false);
                    Debug.Log($"[CoopTrial] Handoff live={chamber.Loaded()} safety={gun.IsSafetyEngaged()} cocked={gun.FireControlGroup.Cocked}");
                }
                offered = true;
                Debug.Log("[CoopTrial] Native host pickup and release");
                return false;
            }
            var s = shared.Last;
            if (s.Id == 0) return false;
            if (id == 0) id = s.Id;
            if (id != s.Id || shared.Count != 1) throw new InvalidOperationException($"Shared identity changed id={s.Id}, count={shared.Count}.");
            if (s.Owner != 0 && (s.Owner == session.LocalId) == guest)
            {
                if (granted == 0)
                {
                    granted = now;
                    initial = s.Pose;
                    epoch = s.Epoch;
                    Debug.Log($"[CoopTrial] Guest acquired item {id}");
                }
                if (!guest && (item.Root.grabAllowed || !item.Rigidbody.isKinematic))
                    throw new InvalidOperationException($"Guest ownership inconsistent after {now-granted} ms. Host grab={item.grabAllowed} kinematic={item.Rigidbody.isKinematic}");
                if (s.Pose.Y - initial.Y > .35f) moved = true;
            }
            if (pistol)
            {
                if (s.Chamber == ChamberState.Live && s.Shots == 0 &&
                    (!reload || (s.Magazine != 0 && s.Rounds == 1))) sawLive = true;
                if (reload && s.Shots == 1 && s.Chamber == ChamberState.Live && s.Magazine != 0 && s.Rounds == 0)
                    fed = true;
                if (s.Shots == (reload ? 2 : 1) && s.Chamber != ChamberState.Live) sawShot = true;
            }
            if (moved && s.Owner == 0 && s.Epoch != epoch)
            {
                released = true;
                if (!guest && recovered == 0)
                {
                    if (pistol)
                    {
                        var gun = item.GetComponent<SelfLoadingFirearm>();
                        Debug.Log($"[CoopTrial] Trigger peak={shared.PeakPressure} safety={gun.IsSafetyEngaged()} cocked={gun.FireControlGroup.Cocked} shots={s.Shots} credited={shared.CreditedShots}");
                    }
                    if (!item.grabAllowed || item.Rigidbody.isKinematic || player.RightInteractionHand.IsHoldingSomething)
                        throw new InvalidOperationException("Host did not regain free physics.");
                    // Desktop hands lack VR velocity samples used by native grip audio.
                    item.Root.disableHandlingAudio.Set(3);
                    player.RightInteractionHand.ForceGrab(item.Root);
                    player.RightInteractionHand.doNotDrop.Set(2);
                    recovered = now;
                }
            }
            if (!released || s.Owner == 0 || (s.Owner == session.LocalId) == guest) return false;
            if (!guest && (!item.Root.IsBeingHeld || now - recovered < 650)) return false;
            if (pistol)
            {
                uint expected = reload ? 2u : 1u;
                if (!sawLive || !sawShot || s.Shots != expected || s.Chamber == ChamberState.Live ||
                    (reload && (!fed || s.Magazine == 0 || s.Rounds != 0)) ||
                    (!guest && shared.CreditedShots != expected))
                    throw new InvalidOperationException($"Pistol handoff live={sawLive}, shot={sawShot}, count={s.Shots}, chamber={s.Chamber}, credits={shared.CreditedShots}");
                if (guest && (shared.Flashes != expected || (reload && !shared.HasMagazineView(id))))
                    throw new InvalidOperationException($"Shared weapon rendering incomplete, flashes={shared.Flashes}");
                if (reload) Debug.Log("[CoopTrial] PASS shared magazine fed second shot");
                else Debug.Log($"[CoopTrial] PASS guest fired shared pistol once, chamber={s.Chamber}");
            }
            Debug.Log($"[CoopTrial] PASS shared item handoff id={id} epoch={s.Epoch}");
            return true;
        }

        private void Drop()
        {
            // In desktop mode the glove has no live hand physics body to teleport after release.
            var hand = item.Root.MainHoldingHand;
            var collider = hand.collider;
            try
            {
                hand.collider = null;
                item.Root.ForceDrop();
            }
            finally { hand.collider = collider; }
        }

        public void Cleanup()
        {
            if (!item) return;
            if (item.Root.IsBeingHeld) Drop();
            if (magazine)
            {
                var well = item.GetComponent<SelfLoadingFirearm>().GetMagazineWell(0);
                if (well.HasMagazine) well.RemoveMagazine(false, false, false);
                UnityEngine.Object.Destroy(magazine.gameObject);
            }
            UnityEngine.Object.Destroy(item.gameObject);
        }
    }
}
