using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.FirearmModules;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Revolvers, bolt-actions and breech-loaders read their owner's buttons and
    // hands directly. The host works the real action for a guest who holds one.
    internal sealed class ManualGun
    {
        internal const float Reach = .16f, LoadReach = .22f;
        private const float OpenAngle = .95f;

        private static readonly Action<BoltAction,float> setPull = Setter<BoltAction>("boltPullNrm");
        private static readonly Action<BoltAction,float> setUnlock = Setter<BoltAction>("boltUnlockNrm");
        private static readonly Action<FallingBlock,float> setFalling = Setter<FallingBlock>("PositionNrm");
        private static readonly Action<RollingBlock,float> setRolling = Setter<RollingBlock>("PositionNrm");
        private static readonly AccessTools.FieldRef<BoltAction,float> boltTravel = AccessTools.FieldRefAccess<BoltAction,float>("boltMovementTotal");
        private static readonly AccessTools.FieldRef<BoltAction,GrabPoint> boltGrab = AccessTools.FieldRefAccess<BoltAction,GrabPoint>("boltGrabPoint");
        private static readonly AccessTools.FieldRef<BreakActionHingePhysical,float> hingeLimit = AccessTools.FieldRefAccess<BreakActionHingePhysical,float>("_maxAngle");
        private static readonly AccessTools.FieldRef<FallingBlock,bool> fallingOpen = AccessTools.FieldRefAccess<FallingBlock,bool>("open");
        private static readonly AccessTools.FieldRef<RollingBlock,bool> rollingOpen = AccessTools.FieldRefAccess<RollingBlock,bool>("open");
        private static readonly AccessTools.FieldRef<Trapdoor,bool> trapdoorOpen = AccessTools.FieldRefAccess<Trapdoor,bool>("trapdoorOpen");
        private static readonly AccessTools.FieldRef<Trapdoor,VerletIntegrator> trapdoorSwing = AccessTools.FieldRefAccess<Trapdoor,VerletIntegrator>("trapdoorIntegrator");

        private static readonly AccessTools.FieldRef<DerringerLinearBarrel,float> sliderTravel = AccessTools.FieldRefAccess<DerringerLinearBarrel,float>("barrelMovement");
        private static readonly AccessTools.FieldRef<DerringerLinearBarrel,Transform> sliderPart = AccessTools.FieldRefAccess<DerringerLinearBarrel,Transform>("barrel");
        private static readonly AccessTools.FieldRef<DerringerLinearBarrel,VirtualRigidbody> sliderBody = AccessTools.FieldRefAccess<DerringerLinearBarrel,VirtualRigidbody>("barrelPhysicsBody");
        private static readonly AccessTools.FieldRef<DerringerLinearBarrel,Vector3> sliderRest = AccessTools.FieldRefAccess<DerringerLinearBarrel,Vector3>("barrelRestPosition");
        private static readonly Action<Revolver.RevolverCylinder,int> settle = (Action<Revolver.RevolverCylinder,int>)
            AccessTools.Method(typeof(Revolver.RevolverCylinder),"ResetZPosVel").CreateDelegate(typeof(Action<Revolver.RevolverCylinder,int>));

        private static Action<T,float> Setter<T>(string name) =>
            (Action<T,float>)AccessTools.PropertySetter(typeof(T),name).CreateDelegate(typeof(Action<T,float>));

        // An airgun breaks open like a shotgun.
        private static bool Breaks(BreachLoadingFirearm gun) => gun.breachLoadingType <= BreachLoadingFirearm.BreachLoadingTypes.Derringer ||
            gun.breachLoadingType == BreachLoadingFirearm.BreachLoadingTypes.Airgun;

        internal readonly FirearmBase Gun;
        private readonly Revolver revolver;
        private readonly BoltActionFirearm bolt;
        private readonly BreachLoadingFirearm breech;
        private readonly Chamber[] chambers;
        private bool open, armed, ready, pulling, wasPressed;
        private float grabbed, start, target, tilt;

        internal Trigger Trigger => bolt ? bolt.trigger : breech ? breech.trigger : null;
        internal float Pressure { get; private set; }
        internal bool Open => open;
        // Gate-loaded and top-break revolvers have no native open position.
        private bool Tips => breech && (Breaks(breech) ||
            breech.breachLoadingType == BreachLoadingFirearm.BreachLoadingTypes.DerringerLinearBarrel);
        internal float Shown => Tips ? tilt : revolver && !revolver.Cylinder.HasCrane ? (open ? 1 : 0) : Progress(Gun);

        private ManualGun(FirearmBase gun)
        {
            Gun = gun;
            revolver = gun as Revolver;
            bolt = gun as BoltActionFirearm;
            breech = gun as BreachLoadingFirearm;
            chambers = Chambers(gun);
        }

        internal static bool Supports(FirearmBase gun)
        {
            if (!(gun is Revolver || gun is BoltActionFirearm || gun is BreachLoadingFirearm)) return false;
            var barrels = gun.GetBarrels();
            return barrels.Length > 0 && barrels[0]?.MuzzleTransform && Chambers(gun).All(c => c != null && c.transform);
        }

        internal static ManualGun For(FirearmBase gun) => Supports(gun) ? new ManualGun(gun) : null;

        internal static Chamber[] Chambers(FirearmBase gun) => gun is Revolver r ? r.Cylinder.chambers :
            gun.GetBarrels().Select(b => b?.chamber).ToArray();

        internal static VirtualRigidbody BarrelBody(FirearmBase gun)
        {
            if (!(gun is BreachLoadingFirearm b)) return null;
            if (Breaks(b) && b.breakActionHinge?.Joint)
                return b.breakActionHinge.Joint.virtualRigidbody;
            return b.breachLoadingType == BreachLoadingFirearm.BreachLoadingTypes.DerringerLinearBarrel ?
                sliderBody(b.derringerLinearBarrel) : null;
        }

        internal static IEnumerable<RoundData> Rounds(FirearmBase gun)
        {
            if (gun is SelfLoadingFirearm self) return self.GetLoadedRounds();
            var rounds = Chambers(gun).Where(c => c.Loaded()).Select(c => c.LoadedRound());
            foreach (var module in gun.GetInternalMagazines())
                if (module?.Magazine) rounds = rounds.Concat(module.Magazine.GetLoadedRounds());
            var well = gun.GetMagazineWell(0);
            if (well && well.CurrentMagazine) rounds = rounds.Concat(well.CurrentMagazine.GetLoadedRounds());
            return rounds;
        }

        // A cartridge riding on an open bolt is in neither the chamber nor the magazine.
        internal static bool InTransit(FirearmBase gun) =>
            gun is BoltActionFirearm b && b.boltAction.breeches.Any(x => x != null && x.HasRound);

        internal static float Progress(FirearmBase gun)
        {
            if (gun is BoltActionFirearm b) return Mathf.Clamp01(b.boltAction.boltPullNrm);
            if (gun is Revolver r) return Mathf.Clamp01(r.Cylinder.cranePosNrm);
            if (gun is BreachLoadingFirearm g)
            {
                if (Breaks(g) && g.breakActionHinge != null)
                    return g.breakActionHinge.Locked ? 0 : Mathf.Clamp01(g.breakActionHinge.HingePosNrm);
                return g.IsActionOpen() ? 1 : 0;
            }
            return 0;
        }

        // Where the other hand works the action, in the gun's own space.
        internal static Vector3 Anchor(FirearmBase gun)
        {
            Transform point = null;
            if (gun is Revolver r) point = r.Cylinder.Transform;
            if (gun is BoltActionFirearm b)
            {
                var grab = boltGrab(b.boltAction);
                point = grab ? grab.transform : b.boltAction.BoltTransformTranslating;
            }
            if (!point) point = Chambers(gun)[0].transform;
            return gun.transform.InverseTransformPoint(point.position);
        }

        // The part a remote copy moves: a sliding bolt or a hinged barrel or cylinder.
        internal static bool Moving(FirearmBase gun, out Transform part, out Vector3 axis, out float amount)
        {
            part = null;
            axis = default;
            amount = 0;
            if (gun is BoltActionFirearm b)
            {
                part = b.boltAction.BoltTransformTranslating;
                amount = boltTravel(b.boltAction);
            }
            else if (gun is Revolver r && r.Cylinder.HasCrane && r.Cylinder.CraneTransform)
            {
                part = r.Cylinder.CraneTransform;
                axis = r.Cylinder.CraneAxis;
                amount = r.Cylinder.CraneRotation;
            }
            else if (gun is BreachLoadingFirearm g && g.breakActionHinge?.Joint &&
                Breaks(g))
            {
                part = g.breakActionHinge.Joint.transform;
                var hinge = part.GetComponent<HingeJoint>();
                axis = hinge ? hinge.axis : g.breakActionHinge.Joint.cachedJoint.axis;
                amount = hingeLimit(g.breakActionHinge);
            }
            else if (gun is BreachLoadingFirearm d && d.breachLoadingType == BreachLoadingFirearm.BreachLoadingTypes.DerringerLinearBarrel)
            {
                part = sliderPart(d.derringerLinearBarrel);
                amount = sliderTravel(d.derringerLinearBarrel);
            }
            return part && amount != 0;
        }

        internal void Begin()
        {
            open = Gun.IsActionOpen() && !(revolver && !revolver.Cylinder.HasCrane);
            target = Progress(Gun);
            tilt = Tips && open ? 1 : 0;
            armed = ready = pulling = wasPressed = false;
            Pressure = 0;
            Gun.SetSafetyEngaged(false);
        }

        internal void End()
        {
            Pressure = 0;
            pulling = false;
            if (!Gun || !breech || tilt == 0) return;
            open = false;
            Hold(1);
        }

        // Gives the action back to the player who holds the gun. A barrel that was only
        // shown open stays latched, and then nobody can close it.
        internal void Release()
        {
            Pressure = 0;
            pulling = false;
            if (!Gun || !Tips) return;
            float shown = tilt;
            tilt = 0;
            if (Breaks(breech))
            {
                var hinge = breech.breakActionHinge;
                if (open) hinge.Unlock();
                hinge.SetHingeAngle(open ? hingeLimit(hinge) * OpenAngle * shown : 0);
                return;
            }
            var slider = breech.derringerLinearBarrel;
            sliderPart(slider).localPosition = sliderRest(slider);
            if (open) slider.Unlock();
        }

        // Returns true while the other hand is on the action, which blocks the trigger.
        internal bool Work(bool squeeze, bool valid, Vector3 hand, float dt)
        {
            bool working = false;
            if (!valid || !squeeze)
            {
                if (pulling && target < .15f) target = 0;
                pulling = false;
                ready = valid && !squeeze;
            }
            else if (pulling || ready)
            {
                if (!pulling && (hand-Anchor(Gun)).sqrMagnitude <= Reach*Reach)
                {
                    pulling = true;
                    grabbed = hand.z;
                    start = bolt ? target : 0;
                    if (!bolt) Set(!open);
                }
                ready = false;
                working = pulling;
                if (pulling && bolt)
                {
                    float travel = boltTravel(bolt.boltAction);
                    if (Mathf.Abs(travel) > .001f) target = Mathf.Clamp01(start+(hand.z-grabbed)/travel);
                }
            }
            Hold(dt);
            return working;
        }

        // A desktop trial or a full squeeze can also ask for one complete state.
        internal void Set(bool value)
        {
            if (bolt) { target = value ? 1 : 0; return; }
            if (open == value) return;
            open = value;
            if (value) foreach (var chamber in chambers)
            {
                if (!chamber.Loaded() || !chamber.LoadedRound().fired) continue;
                var spent = chamber.Eject();
                if (spent) spent.DisableCollision(.2f);
            }
        }

        private void Hold(float dt)
        {
            if (bolt)
            {
                var action = bolt.boltAction;
                float pull = action.boltPullNrm, unlock = action.boltUnlockNrm;
                bool closing = !pulling && target <= 0;
                if (closing && pull > .001f || !closing && unlock > .985f)
                    setPull(action,Mathf.MoveTowards(pull,closing ? 0 : target,dt*8));
                if (closing) { if (pull <= .001f) setUnlock(action,Mathf.MoveTowards(unlock,0,dt*12)); }
                else setUnlock(action,Mathf.MoveTowards(unlock,1,dt*12));
                open = !action.Locked;
                return;
            }
            float place = open ? 1 : 0;
            if (revolver)
            {
                if (!revolver.Cylinder.HasCrane) return;
                revolver.Cylinder.cranePosNrm = place;
                revolver.Cylinder.craneVelNrm = 0;
                // Recoil can leave the muzzle up. Live rounds would slide out of the
                // open cylinder as loose copies that the guest cannot see.
                if (open) for (int i=0; i<chambers.Length; i++) settle(revolver.Cylinder,i);
                return;
            }
            switch (breech.breachLoadingType)
            {
                case BreachLoadingFirearm.BreachLoadingTypes.BreakAction:
                case BreachLoadingFirearm.BreachLoadingTypes.Derringer:
                case BreachLoadingFirearm.BreachLoadingTypes.Airgun:
                    // An unlatched barrel is a second physics body that swings shut on
                    // a held gun. Keep the latch and only show the barrel tipped.
                    var hinge = breech.breakActionHinge;
                    if (!hinge.Locked) hinge.Lock();
                    tilt = Mathf.MoveTowards(tilt,place,dt*8);
                    hinge.SetHingeAngle(hingeLimit(hinge)*OpenAngle*tilt);
                    break;
                case BreachLoadingFirearm.BreachLoadingTypes.DerringerLinearBarrel:
                    var slider = breech.derringerLinearBarrel;
                    if (!slider.Locked) slider.Lock();
                    tilt = Mathf.MoveTowards(tilt,place,dt*8);
                    sliderPart(slider).localPosition = sliderRest(slider)+Vector3.forward*(sliderTravel(slider)*tilt);
                    break;
                case BreachLoadingFirearm.BreachLoadingTypes.FallingBlock:
                    fallingOpen(breech.fallingBlock) = open;
                    setFalling(breech.fallingBlock,place);
                    break;
                case BreachLoadingFirearm.BreachLoadingTypes.RollingBlock:
                    rollingOpen(breech.rollingBlock) = open;
                    setRolling(breech.rollingBlock,place);
                    break;
                case BreachLoadingFirearm.BreachLoadingTypes.TrapdoorRifle:
                    trapdoorOpen(breech.trapdoor) = open;
                    trapdoorSwing(breech.trapdoor).position = place;
                    trapdoorSwing(breech.trapdoor).velocity = 0;
                    break;
            }
        }

        // The trigger of a bolt-action or breech-loader runs its own hammer.
        // A revolver has no separate trigger object, so its strike happens here.
        internal void Pull(float pressure)
        {
            if (open || pressure <= .04f) { armed = !open; Pressure = 0; wasPressed = false; return; }
            if (armed && breech && !breech.IsCocked()) breech.SetHammerCocked(true);
            if (armed && revolver && !wasPressed && pressure >= .7f)
            {
                wasPressed = true;
                Strike();
            }
            if (!revolver) armed = false;
            Pressure = pressure;
        }

        private void Strike()
        {
            var cylinder = revolver.Cylinder;
            if (!cylinder.IsLocked()) return;
            // A cocked hammer has already turned the next chamber into line.
            if (!revolver.IsCocked()) revolver.SetCylinderPos(Mathf.Floor(cylinder.cylinderPosNrm+.001f)+1);
            revolver.SetHammerCocked(false);
            revolver.Fire(cylinder.chambers[cylinder.ChamberIndex],revolver.GetBarrel(0));
        }

        internal bool CanLoad => bolt ? bolt.boltAction.FullyOpen : open;

        internal bool Load(RoundData round)
        {
            if (!CanLoad || round == null || round.fired) return false;
            if (bolt)
            {
                foreach (var tube in bolt.InternalMagazines)
                    if (Load(tube?.Magazine,round)) return true;
                return bolt.TryLoad(round,null,null);
            }
            foreach (var chamber in chambers)
            {
                if (!chamber.CanLoadRound(round)) continue;
                chamber.LoadRound(round);
                return chamber.Loaded();
            }
            return false;
        }

        // Fill the holder directly. The native insertion animation admits one
        // cartridge at a time and would refuse the rest of a stripper clip.
        internal static bool Load(Magazine tube, RoundData round)
        {
            if (!tube || round?.def == null || round.fired ||
                !tube.TryGetCompatibleRoundContainer(round.roundDef.ParentType,out int index)) return false;
            var held = tube.GetLoadedRounds();
            if (held.Any(r => !tube.TryGetCompatibleRoundContainer(r.roundDef.ParentType,out int other) || other != index)) return false;
            var spec = tube.RoundContainers[index];
            if (spec.UseLengthBasedCapacity ? held.Sum(r => r.GetLength())+round.GetLength() > spec.CapacityLength :
                held.Length+1 > spec.Capacity) return false;
            tube.RoundHolder.LoadRound(round,0);
            return true;
        }

        internal ChamberState State()
        {
            var state = ChamberState.Empty;
            foreach (var chamber in chambers)
            {
                if (!chamber.Loaded()) continue;
                if (!chamber.LoadedRound().fired) return ChamberState.Live;
                state = ChamberState.Spent;
            }
            return state;
        }
    }
}
