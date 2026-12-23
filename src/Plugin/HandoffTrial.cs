using System;
using System.Linq;
using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class HandoffTrial
    {
        private readonly bool pinTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PIN") is "1" or "M84" or "No69" or "Buttons" or "RightButtons";
        private readonly bool capTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PIN") is "No69" or "Buttons" or "RightButtons";
        private readonly bool buttonTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PIN") is "Buttons" or "RightButtons";
        private readonly bool rightButtons = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PIN") == "RightButtons";
        private bool sawThread, sawPause, sawReverse;
        private byte partialTurn;
        private long capRemovedAt;
        private readonly bool twoPins = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PIN") == "M84";
        private bool safetyOut;
        private PoseSession pinSession;
        private bool ringOut, leverOut, blastSeen;
        private InternalMagazineTrial.Handoff tube;
        private readonly bool pistol;
        private readonly bool reload;
        private Magazine magazine, spare;
        private bool sawCartridges, sawChamber, sawSpare;
        private long spareHeld, chamberedAt;
        private TrackedPose spareStart;
        private bool swapped, startedEmpty, pulled, nearbySpare, alignedSpare;
        internal OrderCreditTrial ShotTrial;
        public bool TestBelt => pistol && !reload;
        private long stowed, drawn, rigStored, rigDrawn;
        private const Side RiflePocket = Side.FirstPocket + 8;
        private bool rigAligned;
        private bool aligned, restoredGrip, nativeGrip, leftGrip;
        private Quaternion heldRotation;
        private bool slideFingers, releasedSlide, supportLeft, supportRight, supportReleased;
        private GrabPoint supportPoint;
        private TrackedPose transferLeft, transferRight;
        private bool switchedLeft, switchedBack;
        private GrabPoint[] slidePoints;
        private bool rightFingers, leftFingers, triggerFingers, freedFingers;

        private bool Matches(GrabPoint point, Appearance look, int side, bool pressing)
        {
            if (!point || !point.mainPose || !look.Seen[side+1]) return false;
            var which = side == 0 ? Footlong.Input.XRHand.Left : Footlong.Input.XRHand.Right;
            var source = point.mainPose.GetHandPose(which);
            var sample = source;
            if (pressing)
            {
                var press = point.alternatePoses.FirstOrDefault(a => a.poseAsset &&
                    a.poseAsset.name == "M1911A1_MainGrab_TriggerPress");
                if (!press.poseAsset) return false;
                sample = press.poseAsset.GetHandPose(which);
            }
            bool changed = false;
            for (int i=pressing ? 6 : 2; i<(pressing ? 11 : HandPose.boneCount); i++)
            {
                var actual = look.Hands[side][i+1];
                var rotation = new Quaternion(actual.Qx,actual.Qy,actual.Qz,actual.Qw);
                if (Quaternion.Angle(rotation,sample.boneRotations[i]) > 1) return false;
                if (Quaternion.Angle(rotation,source.boneRotations[i]) > 3) changed = true;
            }
            return !pressing || changed;
        }

        private void CheckHands(PoseSession session, ItemState s, PlayerView avatar)
        {
            if (!session.Looks.TryGetValue(s.Owner,out var look)) return;
            var gun = item.GetComponent<SelfLoadingFirearm>().mainGrip;
            if (s.Hand == Side.Right)
            {
                if (!rightFingers && Matches(gun,look,1,false) && avatar.TrialFingers(1,look))
                {
                    rightFingers = true;
                    Debug.Log("[CoopTrial] Matched right glove fingers");
                }
                if (!triggerFingers && Matches(gun,look,1,true) && avatar.TrialFingers(1,look))
                {
                    triggerFingers = true;
                    if (TestBelt) avatar.CaptureGrip(item.transform);
                    Debug.Log("[CoopTrial] Matched pressed trigger fingers");
                }
            }
            if (TestBelt && (s.Hand == Side.Right || s.Hand == Side.Left))
            {
                if (!supportPoint) supportPoint = SharedItems.SupportPoint(item.gameObject, gun);
                int off = s.Hand == Side.Right ? 0 : 1;
                if (avatar.TrialFingers(off,look))
                {
                    bool braced = Matches(supportPoint,look,off,false);
                    if (off == 0 && braced && s.Shots == 1 && !supportLeft && avatar.TrialWrist(off,supportPoint))
                    {
                        supportLeft = true;
                        avatar.CaptureGrip(item.transform, "support.png");
                        Debug.Log("[CoopTrial] Matched left support after firing");
                    }
                    if (off == 0 && !braced && supportLeft) supportReleased = true;
                    if (rigDrawn != 0 && off == 1 && braced && !supportRight && avatar.TrialWrist(off,supportPoint))
                    {
                        supportRight = true;
                        Debug.Log("[CoopTrial] Matched right support on draw");
                    }
                }
            }
            if (rightFingers && s.Hand == Side.RightHip && !Matches(gun,look,1,false) && !Matches(gun,look,1,true))
                freedFingers = true;
            if (reload && !slideFingers && s.Bolt >= 230 && s.Shots == 0 && avatar.TrialFingers(0,look))
            {
                slidePoints ??= SharedSlide.Handles(item.GetComponent<SelfLoadingFirearm>());
                if (slidePoints.Any(point => Matches(point,look,0,false)))
                {
                    slideFingers = true;
                    avatar.CaptureGrip(item.transform, "slide.png");
                    Debug.Log("[CoopTrial] PASS slide glove grip");
                }
            }
            if (slideFingers && !releasedSlide && s.Shots == 0 && s.Bolt == 0 &&
                s.Chamber == ChamberState.Live && avatar.TrialFingers(0,look) &&
                !slidePoints.Any(point => Matches(point,look,0,false)))
            {
                releasedSlide = true;
                Debug.Log("[CoopTrial] PASS slide glove release");
            }
            if (leftFingers || !avatar.TrialFingers(0,look)) return;
            if (TestBelt && rigDrawn != 0 && s.Hand == Side.Left) leftFingers = Matches(gun,look,0,false);
            if (reload && spare && !spare.IsInserted && spare.GrabPoints.Length > 0)
                leftFingers = Matches(spare.GrabPoints[0].grabPoint,look,0,false);
            if (leftFingers) Debug.Log("[CoopTrial] Matched left glove fingers");
        }

        private ItemState GunState(SharedItems shared) => reload || rifle ?
            shared.States().FirstOrDefault(s => s.Chamber != ChamberState.None) : shared.Last;
        private Attachment suppressor;
        private long droppedAt;
        private bool sawMounted;
        private bool fed;
        public HandoffTrial(bool pistol, bool reload) { this.pistol = pistol; this.reload = reload; }
        private bool sawLive, sawShot;
        private Interactable item;
        private long started, granted, recovered, floorWait;
        private bool waitingForFloor;
        private TrackedPose initial;
        private uint id, epoch;
        private bool moved, released, offered;
        private Vector3 resting;
        private Quaternion orientation;

        internal static bool TravelTrial => Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_NEXT") == "1";

        internal static GameObject TravelPistol(CombatItems catalog, Vector3 location)
        {
            var obj = Items.SpawnItem(catalog.TrialItem("extref://footlong.base/M1911A1"), location, Quaternion.identity);
            var gun = obj.GetComponent<SelfLoadingFirearm>();
            var mag = Items.SpawnItem(catalog.TrialItem("extref://footlong.base/M1911A1_7rd_Magazine"),
                location, Quaternion.identity).GetComponent<Magazine>();
            var ammo = catalog.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911");
            gun.GetBarrel(0).chamber.LoadRound(new RoundData(ammo), true);
            if (!mag.LoadWithRound(ammo,3) || !gun.GetMagazineWell(0).TryInsertMagazine(mag,1f,true))
                throw new InvalidOperationException("Unable to prepare carry magazine.");
            MountTrialSuppressor(gun);
            return obj;
        }

        internal static bool Equipped(ItemState s) => s.Chamber == ChamberState.Live &&
            s.Magazine != 0 && s.Rounds == 3 && s.PartCount == 1;

        internal static Attachment MountTrialSuppressor(FirearmBase gun)
        {
            var mount = gun.GetComponentInChildren<AttachmentMount>();
            var accessory = new CombatItems().TrialItem("extref://footlong.base/Suppressor_Magma45");
            var part = Items.SpawnItem(accessory, gun.transform.position, gun.transform.rotation).GetComponent<Attachment>();
            // Native threaded turns measure how far the fitting has been unscrewed.
            if (!mount || !part || !part.DirectAttach(mount,0,0,0,false,0))
                throw new InvalidOperationException("Magma45 attachment failed.");
            return part;
        }

        private Interactable Spawn(Vector3 eye)
        {
            var point = eye + new Vector3(-.65f, 1, -1.1f);
            if (!Physics.Raycast(point, Vector3.down, out var floor, 3f,
                Singleton<AIManager>.I.environmentLayerMask & ~(1 << 11), QueryTriggerInteraction.Ignore))
            {
                waitingForFloor = true;
                return null;
            }
            waitingForFloor = false;
            if (tube != null) return tube.Spawn(floor.point + Vector3.up*.3f);
            if (rifle)
                return Items.SpawnItem(new CombatItems().TrialItem("extref://footlong.base/M4A1"),
                    floor.point + Vector3.up * .3f, Quaternion.identity).GetComponent<Interactable>();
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
            if (pinTrial)
            {
                var name = capTrial ? "Grenade_No69" : twoPins ? "Grenade_M84Stun" : "Grenade_M67";
                var def = ContentLoadManager.GetAssetsOfType<ItemDef>().First(x => x.name == name);
                return Items.SpawnItem(def,floor.point+Vector3.up*.25f,Quaternion.identity).GetComponent<Interactable>();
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

        private static PoseFrame Brace(SharedItems shared, PoseFrame frame, ItemState state, TrackedPose head,
            TrackedPose primary, bool right, byte trigger, Holster[] pockets = null)
        {
            var root = state.Pose;
            var q = new Quaternion(root.Qx,root.Qy,root.Qz,root.Qw);
            var point = new Vector3(root.X,root.Y,root.Z) + q * new Vector3(0,-.05f,-.06f);
            var off = new TrackedPose(point.x,point.y,point.z,0,0,0,1);
            var pose = new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,
                right ? off : primary, right ? primary : off, pockets:pockets);
            var request = shared.Request(pose,true,true,0,trigger);
            if (request.LeftSqueeze || request.RightSqueeze ||
                (right ? request.LeftGrip : request.RightGrip).Id != 0)
                throw new InvalidOperationException("Support grabbed slide or loose item.");
            return request;
        }

        private PoseFrame ServiceMuzzle(SharedItems shared, PoseFrame frame, ItemState state,
            TrackedPose head, TrackedPose hand, long elapsed)
        {
            var off = new TrackedPose(hand.X-.32f, hand.Y, hand.Z,0,0,0,1);
            byte trigger = 0;
            if (state.PartCount == 1 && !detached)
            {
                savedMount = state.Parts[0].Pose;
                off = shared.MuzzleContact(state.Id);
                if (elapsed >= 1500) trigger = 255;
            }
            else if (state.PartCount == 0)
            {
                detached = true;
                var loose = shared.States().FirstOrDefault(s => s.Content == muzzleContent);
                if (loose.Id != 0 && loose.Owner == state.Owner && loose.Hand == Side.Left)
                {
                    partId = loose.Id;
                    if (elapsed >= 2850) off = shared.TrialInstall(partId,state.Pose,savedMount);
                    if (elapsed >= 3500) trigger = 255;
                }
            }
            if (elapsed > 4550 && (partId == 0 || state.PartCount != 1 || state.Parts[0].LooseId != partId))
                throw new InvalidOperationException($"Muzzle service failed parts={state.PartCount} loose={partId}");
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,off,hand),
                elapsed < 4300, elapsed < 4700, trigger, 0);
        }

        private uint muzzleContent;

        public PoseFrame Reach(SharedItems shared, PoseFrame frame, long now)
        {
            var state = GunState(shared);
            if (state.Id == 0 || released || (pinTrial && shared.Count == 0)) return frame;
            var p = granted == 0 ? state.Pose : initial;
            float lift = granted == 0 ? 0 : Mathf.Clamp01((now - granted) / 600f) * .52f;
            var head = new TrackedPose(p.X, p.Y + .85f, p.Z + .4f, 0, 0, 0, 1);
            var hand = new TrackedPose(p.X, p.Y + lift, p.Z, 0, 0, 0, 1);
            var offHand = frame.LeftHand;
            long elapsed = now - granted;
            if (pinTrial)
            {
                if (capTrial)
                {
                    bool twist = granted != 0 && state.Grenade == 8 &&
                        ((elapsed > 850 && elapsed < 1700) || elapsed > 2100);
                    if (twist)
                    {
                        var pin = shared.TrialPin(state);
                        float degrees = elapsed < 1700 ? .4f*(elapsed-850) :
                            elapsed < 2450 ? -.4f*(elapsed-2100) : -140+.4f*(elapsed-2450);
                        var q = buttonTrial ? Quaternion.identity : Quaternion.AngleAxis(degrees,shared.TrialCapAxis(state.Id));
                        offHand = new TrackedPose(pin.x,pin.y,pin.z,q.x,q.y,q.z,q.w);
                    }
                    if (capRemovedAt != 0 && now > capRemovedAt+450)
                    {
                        float time = (now-capRemovedAt-450)*.001f;
                        var q = Quaternion.AngleAxis(time*680,Vector3.right);
                        hand = new TrackedPose(hand.X,hand.Y+time*4,hand.Z-time*5,q.x,q.y,q.z,q.w);
                        released = time > .15f;
                    }
                    byte button = !buttonTrial || !twist ? (byte)0 : elapsed >= 2100 && elapsed < 2500 ? (byte)1 : (byte)2;
                    if (rightButtons)
                        return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,hand,offHand),
                            !released,twist,scriptedCap:button == 0 ? (byte)0 : (byte)(3-button));
                    return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,offHand,hand),twist,!released,scriptedCap:button);
                }
                bool second = twoPins && elapsed >= 1800;
                if (second) elapsed -= 950;
                bool pull = granted != 0 && elapsed > 850 && elapsed < 1650 && state.Grenade == (second ? 1 : 0);
                if (pull)
                {
                    var pin = shared.TrialPin(state) + Vector3.left*.24f*Mathf.Clamp01((elapsed-1100)/400f);
                    offHand = new TrackedPose(pin.x,pin.y,pin.z,0,0,0,1);
                }
                if (granted != 0 && elapsed > 2100)
                    hand = new TrackedPose(hand.X,hand.Y,hand.Z-.55f*Mathf.Clamp01((elapsed-2100)/200f),0,0,0,1);
                released = granted != 0 && elapsed > 2300;
                return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,offHand,hand),pull,!released);
            }
            if (rifle && granted != 0)
                return ReachRifle(shared,frame,state,head,hand,elapsed);
            if (TestBelt && granted != 0 && elapsed >= 650)
            {
                if (elapsed < 1050)
                {
                    var brace = Brace(shared,frame,state,head,hand,true,0);
                    transferLeft = brace.LeftHand;
                    return brace;
                }
                if (elapsed < 1550)
                    return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,transferLeft,hand),
                        true,false,255,0);
                if (elapsed < 1900)
                {
                    var brace = Brace(shared,frame,state,head,transferLeft,false,0);
                    transferRight = brace.RightHand;
                    return brace;
                }
                if (elapsed < 2250)
                    return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,transferLeft,transferRight),
                        false,true,0,255);
                if (elapsed < 2500)
                    return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,offHand,hand),
                        false,true);
                elapsed -= 1850;
            }
            if (reload && granted != 0)
            {
                if (elapsed >= 800 && elapsed < 1750)
                {
                    var root = state.Pose;
                    var q = new Quaternion(root.Qx,root.Qy,root.Qz,root.Qw);
                    var point = new Vector3(root.X,root.Y,root.Z) + q * new Vector3(0,.035f,-.10f*Mathf.Clamp01((elapsed-1050)/400f));
                    var support = new TrackedPose(point.x,point.y,point.z,0,0,0,1);
                    return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,support,hand), true,true);
                }
                elapsed -= 1700;
            }
            byte trigger = pistol && granted != 0 && elapsed >= 750 && elapsed < 1100 ? (byte)255 : (byte)0;
            if (reload && granted != 0 && elapsed >= 1500 && elapsed < 1800) trigger = 255;
            bool pick = false;
            byte seat = 0;
            if (reload && state.Shots == 2 && chamberedAt == 0)
            {
                var loose = shared.States().FirstOrDefault(s => s.Id != state.Id);
                if (loose.Id != 0 && loose.Pose.IsValid)
                {
                    pick = true;
                    offHand = loose.Pose;
                    if (loose.Owner == state.Owner && loose.Hand == Side.Left && spareHeld == 0)
                    {
                        spareHeld = now;
                        spareStart = loose.Pose;
                    }
                    if (spareHeld != 0)
                    {
                        if (now-spareHeld >= 800 && !alignedSpare)
                        {
                            alignedSpare = shared.GripMatchesHost(loose.Id);
                            if (alignedSpare) Debug.Log("[CoopTrial] Matched loose magazine grip Left");
                        }
                        float t = Mathf.Clamp01((now-spareHeld)/650f);
                        var from = spareStart;
                        var to = state.MagazinePose;
                        offHand = new TrackedPose(Mathf.Lerp(from.X,to.X-.085f,t),Mathf.Lerp(from.Y,to.Y,t),
                            Mathf.Lerp(from.Z,to.Z,t),0,0,0,1);
                        if (now-spareHeld > 1250) seat = 255;
                    }
                }
            }
            long after = now-chamberedAt;
            if (reload && chamberedAt != 0 && after >= 1100)
                return ServiceMuzzle(shared,frame,state,head,hand,after);
            if (chamberedAt != 0 && after >= 400 && after < 750) trigger = 255;
            if (TestBelt && granted != 0 && elapsed >= 675 && elapsed < 1150)
                return Brace(shared,frame,state,head,hand,true,trigger);
            if (TestBelt && granted != 0 && elapsed >= 1450)
            {
                if (drawn != 0 && now-drawn >= 600)
                {
                    var socket = frame.Slot(RiflePocket);
                    if (socket.Capacity == 0 || socket.Capacity == Holster.Occupied)
                        throw new InvalidOperationException("Missing chest rig pocket.");
                    var mount = socket.Anchor;
                    var chest = new TrackedPose(hand.X, hand.Y+.25f, hand.Z, mount.Qx, mount.Qy, mount.Qz, mount.Qw);
                    var extra = new Holster[Holster.Count];
                    extra[8] = new Holster(socket.Capacity, chest);
                    float lower = rigDrawn == 0 ? 0 : Mathf.Min(.25f,(now-rigDrawn)*.0006f);
                    var reach = new TrackedPose(chest.X,chest.Y-lower,chest.Z,0,.5f,0,.8660254f);
                    bool drawLeft = rigStored != 0 && now-rigStored >= 850;
                    if (rigDrawn != 0 && now-rigDrawn >= 575 && now-rigDrawn < 1000)
                        return Brace(shared,frame,state,head,reach,false,0,extra);
                    var wearing = new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head,
                        drawLeft ? reach : offHand, drawLeft ? head : chest, pockets: extra);
                    return shared.Request(wearing, drawLeft && (rigDrawn == 0 || now-rigDrawn < 1100), false);
                }
                // Translate the equipped belt into the scripted hand's space.
                var slot = frame.RightSlot;
                if (slot.Capacity == 0 || slot.Capacity == Holster.Occupied)
                    throw new InvalidOperationException("Missing free native right holster.");
                var a = slot.Anchor;
                var anchor = new TrackedPose(hand.X, hand.Y, hand.Z, a.Qx, a.Qy, a.Qz, a.Qw);
                if (drawn != 0)
                    hand = new TrackedPose(hand.X, hand.Y + Mathf.Min(.25f, (now-drawn)*.0006f),hand.Z,0,0,0,1);
                var mounted = new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, offHand, hand,
                    rightSlot: new Holster(slot.Capacity, anchor));
                return shared.Request(mounted, false, stowed != 0 && now-stowed >= 850 && (drawn == 0 || now-drawn < 700));
            }
            var pose = new PoseFrame(frame.Sequence, frame.TimeMilliseconds, head, offHand, hand);
            return shared.Request(pose, pick, granted == 0 || (reload ? chamberedAt == 0 || after < 1350 : elapsed < 1600), seat, trigger);
        }

        public bool Done(SharedItems shared, Player player, PoseSession session, bool guest, long now,
            System.Collections.Generic.Dictionary<ulong, PlayerView> avatars)
        {
            if (started == 0)
            {
                started = now;
                if (Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_TUBE_HANDOFF") == "1")
                {
                    if (pistol || reload || rifle || pinTrial || session.CampaignEnabled || session.Sandbox)
                        throw new InvalidOperationException("Run the Model37 trial with standalone Hub -Pair -Handoff.");
                    tube = new InternalMagazineTrial.Handoff();
                }
                if (pinTrial)
                {
                    if (guest) { pinSession = session; session.BlastReceived += SawBlast; }
                    else Footlong.PortCompat.PortGameEvents.Explosion += NativeBlast;
                }
                if (!guest) { floorWait = now; waitingForFloor = true; }
            }
            if (!guest && waitingForFloor)
            {
                // The guest may connect before the Hub colliders are active.
                // Never spawn in midair or register the trial callbacks twice.
                item = Spawn(player.Head.position);
                if (waitingForFloor)
                {
                    if (now - floorWait < 3000) return false;
                    throw new InvalidOperationException($"No handoff surface after 3 s at eye={player.Head.position} mask={Singleton<AIManager>.I.environmentLayerMask}.");
                }
                started = now;
            }
            if (now - started > (rifle ? 20000 : 15000))
                throw new TimeoutException($"Handoff failed. Count={shared.Count}, grenade={shared.Last.Grenade}, cap={shared.Last.CapProgress}, blast={blastSeen}, granted={granted}, moved={moved}, released={released}");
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
                if (rifle) PrepareRifle();
                if (pistol)
                {
                    var gun = item.GetComponent<SelfLoadingFirearm>();
                    var chamber = gun.GetBarrel(0).chamber;
                    var ammo = new CombatItems().TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911");
                    if (!reload && !chamber.Loaded()) chamber.LoadRound(new RoundData(ammo), true);
                    {
                        // The belt trial starts chambered and feeds one more round for
                        // the host. The reload trial racks both rounds from the magazine.
                        int rounds = reload ? 2 : 1;
                        var well = gun.GetMagazineWell(0);
                        var def = ContentLoadManager.GetAssetsOfType<ItemDef>()
                            .Where(d => d.TryGetProperty<ItemRoundContainerDef>(out var container) &&
                                well.CompatibleType(container.Type))
                            .OrderBy(d => d.name, StringComparer.Ordinal).First();
                        magazine = Items.SpawnItem(def, item.transform.position, item.transform.rotation)
                            .GetComponent<Magazine>();
                        if (!magazine.LoadWithRound(ammo, rounds) || magazine.RoundCount() != rounds ||
                            !well.TryInsertMagazine(magazine, 1f, true))
                            throw new InvalidOperationException("Trial magazine not seated.");
                        if (reload) suppressor = MountTrialSuppressor(gun);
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
            var s = GunState(shared);
            if (pinTrial)
            {
                if (s.Owner != 0 && (s.Owner == session.LocalId) == guest)
                {
                    if (granted == 0) { granted = now; initial = s.Pose; Debug.Log("[Pins] Guest acquired grenade"); }
                    if (capTrial)
                    {
                        if (!sawThread && s.Grenade == 8 && s.CapProgress > 15 && (!guest || shared.TrialCapVisible(s.Id)))
                        {
                            sawThread = true;
                            Debug.Log($"[Pins] Cap turning {s.CapProgress}.");
                        }
                        if (!sawPause && now-granted > 1780 && now-granted < 2050 && s.CapProgress > 40 && s.CapProgress < 170)
                        {
                            partialTurn = s.CapProgress;
                            sawPause = true;
                            Debug.Log($"[Pins] Partial cap turn retained {s.CapProgress}.");
                        }
                        if (!sawReverse && sawPause && s.Grenade == 8 && s.CapProgress+15 < partialTurn)
                        {
                            sawReverse = true;
                            Debug.Log($"[Pins] Reverse turn reduced cap progress to {s.CapProgress}.");
                        }
                        if (s.Grenade == 9 && capRemovedAt == 0)
                        {
                            capRemovedAt = now;
                            Debug.Log("[Pins] Cap removed.");
                        }
                        return false;
                    }
                    if (twoPins && s.Grenade == 1 && !safetyOut)
                    {
                        safetyOut = true;
                        Debug.Log("[Pins] First safety removed.");
                    }
                    if (s.Grenade == (twoPins ? 3 : 2) && !ringOut && now-granted >= (twoPins ? 2750 : 1800))
                    {
                        if (!guest && HarmonyLib.Traverse.Create(item.GetComponent<HandGrenade>()).Field<bool>("fuzeEngaged").Value)
                            throw new InvalidOperationException("Early grenade ignition");
                        ringOut = true;
                        Debug.Log("[Pins] Ring pulled, lever held.");
                    }
                }
                else if (capTrial)
                {
                    if (capRemovedAt != 0 && !leverOut && s.Grenade == 11)
                    {
                        leverOut = true;
                        Debug.Log("[Pins] Ribbon released in flight.");
                    }
                    if (!sawPause || !sawReverse || !sawThread || !leverOut || !blastSeen || shared.Count != 0) return false;
                    if (buttonTrial) Debug.Log("[Pins] PASS stationary wrist button turns.");
                    Debug.Log("[Pins] PASS shared item handoff, cap, ribbon, impact and retirement");
                    return true;
                }
                else if (ringOut && s.Owner == 0 && s.Grenade == (twoPins ? 7 : 6) && !leverOut)
                {
                    leverOut = true;
                    Debug.Log("[Pins] Lever detached after release.");
                }
                if ((twoPins && !safetyOut) || !leverOut || !blastSeen || shared.Count != 0) return false;
                Debug.Log("[Pins] PASS shared item handoff, grenade pull, release, explosion and retirement");
                return true;
            }
            if (s.Id == 0) return false;
            if (id == 0) id = s.Id;
            if (id != s.Id || (!reload && !rifle && shared.Count != 1)) throw new InvalidOperationException($"Shared identity changed id={s.Id}, count={shared.Count}.");
            if (s.Owner != 0 && (s.Owner == session.LocalId) == guest)
            {
                if (!guest && pistol && avatars.TryGetValue(s.Owner,out var avatar)) CheckHands(session,s,avatar);
                if (granted == 0)
                {
                    granted = now;
                    initial = s.Pose;
                    epoch = s.Epoch;
                    Debug.Log($"[CoopTrial] Guest acquired item {id}");
                }
                if (rifle) CheckRifle(shared,s,guest,now-granted,session,avatars);
                if (TestBelt && stowed == 0 && !switchedBack)
                {
                    if (s.Epoch != epoch || s.Shots != 0 || s.Chamber != ChamberState.Live)
                        throw new InvalidOperationException("Loaded transfer changed epoch or fired early.");
                    var frame = guest ? default : session.Tracks[s.Owner].Latest;
                    if (s.Hand == Side.Left && (guest ? shared.GripMatchesHost(id) : frame.LeftGrip.Trigger == 255))
                        switchedLeft = true;
                    if (switchedLeft && s.Hand == Side.Right && (guest ? shared.GripMatchesHost(id) : frame.RightGrip.Trigger == 255))
                    {
                        switchedBack = true;
                        Debug.Log("[CoopTrial] PASS loaded pistol hand transfers");
                    }
                }
                if (!guest && (item.Root.grabAllowed || !item.Rigidbody.isKinematic))
                    throw new InvalidOperationException($"Guest ownership inconsistent after {now-granted} ms. Host grab={item.grabAllowed} root={item.Root.name} rootGrab={item.Root.grabAllowed} kinematic={item.Rigidbody.isKinematic}");
                bool checkLeft = TestBelt && !leftGrip && rigDrawn != 0 && now-rigDrawn >= 650 && s.Hand == Side.Left;
                bool checkRight = pistol && !nativeGrip && now-granted >= 700 && s.Hand == Side.Right;
                if (guest && (checkLeft || checkRight) && shared.GripMatchesHost(id))
                {
                    if (checkLeft) leftGrip = true; else nativeGrip = true;
                    Debug.Log($"[CoopTrial] Matched local grip {s.Hand}");
                }
                if (!guest && (checkLeft || checkRight))
                {
                    var pose = session.Tracks[s.Owner].Latest;
                    var grip = item.GetComponent<SelfLoadingFirearm>().mainGrip;
                    var reference = checkLeft ? pose.LeftReference : pose.RightReference;
                    var hand = checkLeft ? pose.LeftHand : pose.RightHand;
                    var side = checkLeft ? Footlong.Input.XRHand.Left : Footlong.Input.XRHand.Right;
                    var q = new Quaternion(hand.Qx,hand.Qy,hand.Qz,hand.Qw);
                    var goal = new Vector3(hand.X, hand.Y, hand.Z) + q*new Vector3(reference.X,reference.Y,reference.Z);
                    var facing = q * new Quaternion(reference.Qx,reference.Qy,reference.Qz,reference.Qw);
                    var local = grip.poseMatching == GrabPoint.PoseMatchingMode.Wrist ?
                        grip.GetPalmHoldPose(side) : grip.GetControllerHoldPose(side);
                    float error = Vector3.Distance(grip.transform.TransformPoint(local.position),goal);
                    float angle = Quaternion.Angle(grip.transform.rotation*local.rotation,facing);
                    bool match = reference.IsValid && error < .015f && angle < 2;
                    if (checkLeft) leftGrip = match; else nativeGrip = match;
                    if (match || now-granted < 750)
                        Debug.Log($"[CoopTrial] Native grip={match} side={s.Hand} mode={grip.poseMatching} reference={reference.IsValid} error={error} angle={angle}");
                }
                if (TestBelt && !guest && s.Hand == Side.Right)
                {
                    if (stowed == 0) heldRotation = item.transform.rotation;
                    else if (drawn != 0 && now-drawn >= 250)
                        restoredGrip |= Quaternion.Angle(heldRotation, item.transform.rotation) < 2;
                }
                if (TestBelt && (s.Hand == Side.RightHip || s.Hand == RiflePocket))
                {
                    bool rig = s.Hand == RiflePocket;
                    if (rig && rigStored == 0) rigStored = now;
                    if (!rig && stowed == 0) stowed = now;
                    if (!guest && !(rig ? rigAligned : aligned) && now-(rig ? rigStored : stowed) >= 300)
                    {
                        var a = session.Tracks[s.Owner].Latest.Slot(s.Hand).Anchor;
                        var storable = item.GetComponent<Storable>();
                        var origin = storable.PocketOrigin;
                        bool matched = !item.Rigidbody.detectCollisions &&
                            Vector3.Distance(origin.WorldPosition(storable.transform), new Vector3(a.X,a.Y,a.Z)) < .015f &&
                            Quaternion.Angle(origin.WorldRotation(storable.transform), new Quaternion(a.Qx,a.Qy,a.Qz,a.Qw)) < 2;
                        if (rig) rigAligned = matched; else aligned = matched;
                    }
                }
                if (TestBelt && stowed != 0 && drawn == 0 && s.Hand == Side.Right) drawn = now;
                if (TestBelt && rigStored != 0 && rigDrawn == 0 && s.Hand == Side.Left) rigDrawn = now;
                if (s.Pose.Y - initial.Y > .35f) moved = true;
                if (moved) tube?.Check(shared,s,guest,false);
                if (reload && s.PartCount == 1 && (!guest || shared.HasAttachmentView(id)))
                {
                    sawMounted = true;
                    muzzleContent = s.Parts[0].Item;
                    if (s.Parts[0].LooseId != 0 && !shared.States().Any(v => v.Id == s.Parts[0].LooseId))
                        installed = true;
                }
            }
            if (pistol)
            {
                if (reload && guest)
                {
                    sawCartridges |= shared.HasCartridge(s.Id, false);
                    sawChamber |= shared.HasCartridge(s.Id, true);
                    sawSpare |= shared.States().Any(v => v.Id != s.Id && shared.HasCartridge(v.Id, false));
                }
                if (reload && s.Shots == 0 && s.Owner != 0 && (s.Owner == session.LocalId) == guest)
                {
                    if (s.Chamber == ChamberState.Empty && s.Rounds == 2 && s.Bolt == 0) startedEmpty = true;
                    if (startedEmpty && s.Bolt >= 230 && !pulled)
                    {
                        pulled = !guest || shared.SawSlide(s.Id);
                        if (shared.States().Any(v => v.Id != s.Id && v.Owner == 0 &&
                            ItemLease.DistanceSquared(v.Pose,s.Pose) < .22f*.22f)) nearbySpare = true;
                        Debug.Log($"[CoopTrial] Slide pulled={pulled} bolt={s.Bolt}");
                    }
                }
                if (s.Chamber == ChamberState.Live && s.Shots == 0 &&
                    (!reload || (s.Magazine != 0 && s.Rounds == 1))) sawLive = true;
                if (s.Shots == 1 && s.Chamber == ChamberState.Live && s.Magazine != 0 && s.Rounds == 0)
                    fed = true;
                if (reload && s.Shots == 0 && granted != 0 && !guest && !spare)
                {
                    var catalog = new CombatItems();
                    spare = Items.SpawnItem(catalog.TrialItem("extref://footlong.base/M1911A1_7rd_Magazine"),
                        item.transform.position + Vector3.left*.42f, Quaternion.identity).GetComponent<Magazine>();
                    var grip = spare.GetComponent<Interactable>();
                    if (!spare.LoadWithRound(catalog.TrialItem("extref://footlong.base/Round_45ACP_FMJ_M1911"),1))
                        throw new InvalidOperationException("Failed to fill spare.");
                    grip.virtualRigidbody.IsKinematic = true;
                    shared.Register(grip);
                    Debug.Log($"[CoopTrial] Spare offered count={shared.Count} bolt={item.GetComponent<SelfLoadingFirearm>().GetCyclicBolt(0).PosNrm}");
                }
                if (!guest && reload && spare && !spare.IsInserted && spare.GetComponent<Interactable>().Rigidbody.isKinematic &&
                    !shared.States().Any(v => v.Id != s.Id && v.Owner != 0))
                {
                    var loose = spare.GetComponent<Interactable>();
                    if (s.Shots < 2)
                        loose.Rigidbody.position = item.transform.TransformPoint(.18f,.035f,0);
                    else
                    {
                        loose.Rigidbody.position = item.transform.position + Vector3.left*.42f;
                        loose.virtualRigidbody.IsKinematic = false;
                    }
                }
                if (reload && s.Shots == 2 && s.Chamber == ChamberState.Live && s.Rounds == 0 && chamberedAt == 0)
                {
                    chamberedAt = now;
                    swapped = s.InsertedId != 0 && !shared.States().Any(v => v.Id == s.InsertedId) &&
                        (guest ? spareHeld != 0 : spare && spare.IsInserted && !magazine.IsInserted);
                    Debug.Log($"[CoopTrial] Guest reload chambered={swapped}");
                }
                if (reload ? s.Shots == 3 && s.Chamber != ChamberState.Live : fed) sawShot = true;
            }
            if (moved && s.Owner == 0 && s.Epoch != epoch)
            {
                released = true;
                // Let the other client observe the unowned state before taking the pistol back.
                if (droppedAt == 0) droppedAt = now;
                if (!guest && now - droppedAt >= 350 && recovered == 0)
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
            if (!guest && (!item.Root.IsBeingHeld || now - recovered < 1200)) return false;
            tube?.Check(shared,s,guest,true);
            if (rifle)
            {
                if (!heldPart || !droppedPart || !recoveredPart)
                    throw new InvalidOperationException($"Detached grip held={heldPart} dropped={droppedPart} recovered={recoveredPart} count={shared.Count}");
                Debug.Log("[CoopTrial] PASS guest removed and dropped foregrip");
                if (!usedAgain || !installed || shared.Count != 1 || s.PartCount != 1 || s.Parts[0].LooseId != partId)
                    throw new InvalidOperationException($"Reinstall failed installed={installed} aimed={usedAgain} count={shared.Count} parts={s.PartCount}");
                Debug.Log("[CoopTrial] PASS guest reinstalled foregrip");
                if (!verticalAim || !verticalReleased || (guest && !shared.HasAttachmentView(s.Id)))
                    throw new InvalidOperationException($"Mounted foregrip aim={verticalAim} release={verticalReleased} parts={s.PartCount}");
                if (!alternateAim || !alternateReleased)
                    throw new InvalidOperationException($"Rifle magwell aim={alternateAim} release={alternateReleased}");
                if (!steered || !returnedAim || s.Shots != 1 || (guest ? shared.Flashes != 1 : shared.CreditedShots != 1))
                    throw new InvalidOperationException($"Rifle turned={steered} returned={returnedAim} shots={s.Shots} flashes={shared.Flashes} credited={shared.CreditedShots}");
                Debug.Log("[CoopTrial] PASS rifle aim and release");
            }
            if (pistol)
            {
                if (!guest)
                {
                    if (TestBelt && !(supportLeft && supportReleased && supportRight))
                        throw new InvalidOperationException($"Support left={supportLeft} released={supportReleased} right={supportRight} point={supportPoint}");
                    if (TestBelt) Debug.Log("[CoopTrial] PASS two-handed pistol support");
                    if (reload && !releasedSlide) throw new InvalidOperationException($"Missing rendered slide grip or release. Grip={slideFingers}");
                    if (!rightFingers || !leftFingers || !triggerFingers || (TestBelt && !freedFingers))
                        throw new InvalidOperationException($"Glove pose right={rightFingers} left={leftFingers} press={triggerFingers} released={freedFingers}");
                    Debug.Log("[CoopTrial] PASS shared glove fingers and trigger");
                }
                if (!nativeGrip || (TestBelt && !leftGrip))
                    throw new InvalidOperationException($"Missing grip alignment right={nativeGrip} left={leftGrip}.");
                Debug.Log("[CoopTrial] PASS native grip alignment");
                uint expected = reload ? 3u : 1u;
                if (!sawLive || !sawShot || s.Shots != expected || (s.Chamber == ChamberState.Live) == reload ||
                    !fed || s.Magazine == 0 || s.Rounds != 0 ||
                    (!guest && shared.CreditedShots != expected))
                    throw new InvalidOperationException($"Pistol handoff live={sawLive}, shot={sawShot}, count={s.Shots}, chamber={s.Chamber}, credits={shared.CreditedShots}");
                if (guest && (shared.Flashes != expected || (reload && !shared.HasMagazineView(id))))
                    throw new InvalidOperationException($"Shared weapon rendering incomplete, flashes={shared.Flashes}");
                if (reload)
                {
                    if (guest)
                    {
                        if (!sawCartridges || !sawChamber || !sawSpare ||
                            shared.HasCartridge(id, true) || shared.HasCartridge(id, false))
                            throw new InvalidOperationException($"Cartridge views inserted={sawCartridges} chamber={sawChamber} spare={sawSpare}");
                        Debug.Log("[CoopTrial] PASS loose and inserted cartridges, chamber feed and depletion");
                    }
                    if (guest && !alignedSpare) throw new InvalidOperationException("Spare magazine failed local grip alignment.");
                    if (!startedEmpty || !pulled || !nearbySpare)
                        throw new InvalidOperationException($"Manual cycle empty={startedEmpty}, pulled={pulled}, nearby={nearbySpare}");
                    Debug.Log("[CoopTrial] PASS guest pulled slide and chambered from closed bolt");
                    if (!swapped || shared.Count != 2 || !shared.States().Any(v => v.Id != id && v.Owner == 0))
                        throw new InvalidOperationException($"Reload state swapped={swapped}, objects={shared.Count}");
                    Debug.Log("[CoopTrial] PASS guest magazine swap, loose empty and third shot");
                    if (!sawMounted || s.PartCount != 1 || (guest && !shared.HasAttachmentView(id)))
                        throw new InvalidOperationException($"Shared attachment missing, acquired={sawMounted}, parts={s.PartCount}");
                    if (!installed || (!guest && !suppressor.Attached))
                        throw new InvalidOperationException("Missing reinstalled suppressor.");
                    Debug.Log("[CoopTrial] PASS guest removed and reinstalled threaded Magma45.");
                    Debug.Log("[CoopTrial] PASS shared Magma45 through pickup and return");
                    Debug.Log("[CoopTrial] PASS shared magazine fed second shot");
                }
                else
                {
                    ShotTrial?.VerifyShot(item.GetComponent<SelfLoadingFirearm>());
                    if (!switchedBack) throw new InvalidOperationException("Missing pistol hand transfers.");
                    if (drawn == 0 || rigDrawn == 0 || (!guest && (!aligned || !rigAligned || !restoredGrip)))
                        throw new InvalidOperationException($"Guest belt failed draw={drawn} aligned={aligned} rig={rigStored}/{rigDrawn}/{rigAligned} restored={restoredGrip}");
                    Debug.Log("[CoopTrial] PASS guest chest rig storage and draw");
                    Debug.Log("[CoopTrial] PASS shared pistol stowed and drawn from native belt");
                    Debug.Log($"[CoopTrial] PASS guest fired shared pistol once, chamber={s.Chamber}");
                }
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

        private void SawBlast(BlastKind kind, uint prefab, float x, float y, float z) => blastSeen = true;
        private void NativeBlast(Vector3 position, UnityEngine.Object source) => blastSeen = true;

        public void Cleanup()
        {
            ShotTrial?.Dispose();
            ShotTrial = null;
            if (pinSession != null) pinSession.BlastReceived -= SawBlast;
            pinSession = null;
            Footlong.PortCompat.PortGameEvents.Explosion -= NativeBlast;
            if (!item) return;
            if (item.Root.IsBeingHeld) Drop();
            if (verticalPart)
            {
                if (verticalPart.Attached) verticalPart.Detach(false);
                UnityEngine.Object.Destroy(verticalPart.gameObject);
            }
            if (suppressor)
            {
                if (suppressor.Attached) suppressor.Detach(false);
                UnityEngine.Object.Destroy(suppressor.gameObject);
            }
            if (magazine)
            {
                var well = item.GetComponent<SelfLoadingFirearm>().GetMagazineWell(0);
                if (well.HasMagazine) well.RemoveMagazine(false, false, false);
                UnityEngine.Object.Destroy(magazine.gameObject);
                if (spare) UnityEngine.Object.Destroy(spare.gameObject);
            }
            UnityEngine.Object.Destroy(item.gameObject);
        }
    }
}
