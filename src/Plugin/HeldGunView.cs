using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class HeldGunView : IDisposable
    {
        private uint id;
        private ObjectHandle<GameObject> handle;
        private Transform root, slide;
        private float stroke;
        private Vector3 swing;
        private float kick, shown;
        private bool cycles;
        internal Transform Root => root;
        // Another player's gun has a body here. This player's own reflection has none.
        internal ulong Owner;
        internal Side Side;
        private HeldSolid solid;
        private readonly HeldRounds rounds = new HeldRounds();
        internal static int Actions, Shots;
        public Transform RootFor(uint item) => id == item ? root : null;

        public static FirearmBase Held(InteractionHand hand) =>
            hand.IsHoldingSomething && hand.HoldingInteractable
                ? hand.HoldingInteractable.GetComponentInChildren<FirearmBase>() : null;

        public static HeldGun Capture(CombatItems items, FirearmBase gun, TrackedPose head, uint token = 0)
        {
            if (!gun || !gun.itemDef || !items.TryGetId(gun.itemDef, out uint item)) return default;
            var barrels = gun.GetBarrels();
            if (barrels.Length == 0 || !barrels[0].MuzzleTransform) return default;
            var state = new HeldGun(item, PresencePlugin.Capture(gun.transform),
                PresencePlugin.Capture(barrels[0].MuzzleTransform), token, Action(gun));
            return state.ValidFor(head) ? state : default;
        }

        private static byte Action(FirearmBase gun)
        {
            float back = gun is SelfLoadingFirearm auto ? auto.GetCyclicBolt(0)?.PosNrm ?? 0 : ManualGun.Supports(gun) ? ManualGun.Progress(gun) : 0;
            return (byte)Mathf.RoundToInt(Mathf.Clamp01(back) * HeldGun.BoltSteps);
        }

        private void BindAction(FirearmBase gun, Dictionary<Renderer, Renderer> copies)
        {
            Transform part = null;
            Vector3 axis = default;
            if (gun is SelfLoadingFirearm auto)
            {
                var bolt = auto.GetCyclicBolt(0);
                part = bolt?.AnimTransform.Transform;
                stroke = -(bolt?.CycleLengthMeters ?? 0);
            }
            else if (!ManualGun.Supports(gun) || !ManualGun.Moving(gun, out part, out axis, out stroke)) return;
            if (!part) return;
            slide = new GameObject("Action").transform;
            slide.SetParent(root, false);
            swing = axis == default ? default : gun.transform.InverseTransformDirection(part.TransformDirection(axis)).normalized;
            if (swing != default) slide.localPosition = gun.transform.InverseTransformPoint(part.position);
            foreach (var pair in copies)
                if (pair.Key.transform.IsChildOf(part)) pair.Value.transform.SetParent(slide, true);
        }

        // A shot is over before the next pose arrives, so the slide is thrown back here.
        internal bool Fire()
        {
            if (!root) return false;
            if (cycles) kick = 1;
            Shots++;
            return true;
        }

        // The game's own effect, as the shooter's gun made it.
        private Transform muzzle;
        internal static int Flashes;
        internal void Flash(SoundCue cue)
        {
            if (!root || !Singleton<MuzzleFlashManager>.I || cue.Parameters.Length != 4) return;
            var profile = Resources.FindObjectsOfTypeAll<MuzzleVFXProfile>().FirstOrDefault(p => p.name == cue.Speech);
            if (!profile) return;
            if (!muzzle)
            {
                muzzle = new GameObject("Muzzle").transform;
                muzzle.SetParent(root, false);
            }
            var turn = cue.Parameters;
            muzzle.localPosition = Vector3.ClampMagnitude(new Vector3(cue.X, cue.Y, cue.Z), 3);
            muzzle.localRotation = new Quaternion(turn[0].Value, turn[1].Value, turn[2].Value, turn[3].Value).normalized;
            Singleton<MuzzleFlashManager>.I.CreateMuzzleFlash(profile, muzzle, Mathf.Clamp01(cue.First), Mathf.Clamp01(cue.Second));
            Flashes++;
            if (Handovers.Scripted) Debug.Log($"[Hand] Muzzle effect {profile.name} smoke={cue.First:F2} flash={cue.Second:F2}.");
        }

        private void Animate(byte bolt)
        {
            kick = Mathf.MoveTowards(kick, 0, Time.unscaledDeltaTime * 14);
            float back = Mathf.Max(kick, bolt / (float)HeldGun.BoltSteps);
            if (!slide || back == shown) return;
            shown = back;
            Actions++;
            if (swing != default) slide.localRotation = Quaternion.AngleAxis(stroke * back, swing);
            else slide.localPosition = Vector3.forward * (stroke * back);
        }

        public ArmedComp.FirearmAim Render(CombatItems items, HeldGun state, float blend)
        {
            if (id != state.Item)
            {
                Dispose();
                id = state.Item;
                if (id != 0 && items.TryGetValue(id, out var item) && item.HasProperty<ItemFirearmDef>())
                {
                    handle = item.Prefab.GetHandle();
                    var gun = handle.Object.GetComponentInChildren<FirearmBase>(true);
                    if (gun)
                    {
                        root = new GameObject("Remote " + item.name).transform;
                        var copies = new Dictionary<Renderer, Renderer>();
                        int count = EnemyView.AddRigidMeshes(gun.transform, root, copies: copies);
                        if (count == 0)
                        {
                            UnityEngine.Object.Destroy(root.gameObject);
                            root = null;
                        }
                        else
                        {
                            cycles = gun is SelfLoadingFirearm;
                            BindAction(gun, copies);
                            BindShape(gun.transform, copies);
                            PresencePlugin.Move(root, state.Root, 1);
                            if (Owner != 0) solid = HeldSolid.Add(root, gun.transform, Owner, Side);
                            Debug.Log($"[Coop] Remote firearm {item.name}, meshes={count} action={(bool)slide}");
                        }
                        blend = 1;
                    }
                }
            }
            if (!root) return default;
            PresencePlugin.Move(root, state.Root, blend);
            Animate(state.Bolt);
            Fold();
            rounds.Show(items, Owner, Side, id, root);
            var m = state.Muzzle;
            return new ArmedComp.FirearmAim
            {
                present = true,
                position = new Vector3(m.X, m.Y, m.Z),
                direction = new Quaternion(m.Qx, m.Qy, m.Qz, m.Qw).normalized * Vector3.forward
            };
        }

        public void Dispose()
        {
            HeldSolid.Drop(ref solid);
            rounds.Clear();
            if (root) UnityEngine.Object.Destroy(root.gameObject);
            root = slide = null;
            muzzle = null;
            plan = null;
            shape = null;
            pieces.Clear();
            kick = 0;
            shown = 0;
            handle?.Release();
            handle = null;
            id = 0;
        }
    }
}
