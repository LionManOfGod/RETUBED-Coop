using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Math = System.Math;
using Footlong.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The guest takes one gun of each action type, fires it, opens it, loads a
    // loose cartridge, closes it and fires again. The host counts every round.
    internal sealed partial class GunTrial
    {
        private static readonly string[] models = { "PythonRevolver","M24A1","Mosin9130","CoachGun12g","Contender",
            "Trapdoor1884","MartiniHenry","RollingBlock","Derringer" };
        private enum Step { Take, Fire, Rest, Open, Free, Pick, Load, Drop, Close, Again, Done }

        private readonly PoseSession session;
        private readonly SharedItems shared;
        private readonly CombatItems items;
        private readonly Player player;
        private readonly bool guest;
        private readonly List<string> cases = new List<string>();
        private int index;
        private uint gunId, roundId, last;
        private Step step;
        private long since, started;
        private TrackedPose hand, shell;
        private uint shots;
        private Interactable gun;
        private GameObject round;
        private int live;
        private bool stalled, broken;
        private readonly bool packs = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_GUNS") is "packs" or "handover";
        private readonly List<string> failed = new List<string>();

        internal GunTrial(PoseSession session, SharedItems shared, bool guest, Player player)
        {
            this.session = session;
            this.shared = shared;
            this.guest = guest;
            this.player = player;
            items = shared.Catalog;
            if (things || together || gripping || geared || knocks || talks || walks) return;
            Census();
            if (packs) cases.Clear();
            else if (cases.Count < 4) throw new InvalidOperationException("Too few manual guns to test.");
        }

        // Both computers read the same prefabs, so they build the same list.
        private void Census()
        {
            var kinds = new HashSet<string>();
            foreach (var def in ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d && d.HasProperty<ItemFirearmDef>())
                .OrderBy(d => Array.IndexOf(models,d.name) is var n && n >= 0 ? n : models.Length).ThenBy(d => d.name,StringComparer.Ordinal))
            {
                var handle = def.Prefab.GetHandle();
                try
                {
                    if (!handle.Object || !handle.Object.TryGetComponent<FirearmBase>(out var arm) || arm is SelfLoadingFirearm) continue;
                    string kind = arm is BreachLoadingFirearm b ? b.breachLoadingType.ToString() :
                        arm is Revolver r ? "Revolver crane=" + r.Cylinder.HasCrane : arm.GetType().Name;
                    bool ok = false;
                    try { ok = ManualGun.Supports(arm) && arm.mainGrip; } catch (Exception error) { kind += " " + error.Message; }
                    bool fresh = ok && kinds.Add(kind);
                    if (fresh || ok && Array.IndexOf(models,def.name) >= 0) cases.Add(def.name);
                    if (!guest) Debug.Log($"[Guns] {def.name} kind={kind} supported={ok}");
                }
                finally { handle.Release(); }
            }
        }

        private void Go(Step next, long now) { step = next; since = now; }

        internal PoseFrame Reach(PoseFrame frame, long now)
        {
            if (walks) return Stroll(frame,now);
            if (things || together || gripping || geared || knocks || talks) return frame;
            if (index >= cases.Count) return packs ? ReachPack(frame,now) : shared.Request(frame,false,false);
            if (gunId == 0)
            {
                foreach (var s in shared.States())
                {
                    if (s.Id <= last || s.Owner != 0) continue;
                    if (shared.Catalog[s.Content].name == cases[index]) { gunId = s.Id; hand = s.Pose; }
                    else if (shared.Catalog[s.Content].HasProperty<ItemRoundDef>()) { roundId = s.Id; shell = s.Pose; }
                }
                if (gunId == 0 || roundId == 0) { gunId = roundId = 0; return shared.Request(frame,false,false); }
                Go(Step.Take,now);
            }
            if (shared.Retired(gunId))
            {
                last = Math.Max(gunId,roundId);
                gunId = roundId = 0;
                stalled = false;
                index++;
                return shared.Request(frame,false,false);
            }
            var gun = shared.States().FirstOrDefault(s => s.Id == gunId);
            var spare = shared.States().FirstOrDefault(s => s.Id == roundId);
            if (gun.Id == 0) return shared.Request(frame,false,false);
            var prefab = items[gun.Content].Prefab.GetHandle();
            Vector3 anchor, breech;
            float travel = 0;
            try
            {
                var arm = prefab.Object.GetComponent<FirearmBase>();
                anchor = ManualGun.Anchor(arm);
                breech = arm.transform.InverseTransformPoint(ManualGun.Chambers(arm)[0].transform.position);
                if (arm is BoltActionFirearm && ManualGun.Moving(arm,out _,out _,out float amount)) travel = amount;
            }
            finally { prefab.Release(); }

            var turn = new Quaternion(gun.Pose.Qx,gun.Pose.Qy,gun.Pose.Qz,gun.Pose.Qw);
            TrackedPose At(Vector3 local)
            {
                var p = new Vector3(gun.Pose.X,gun.Pose.Y,gun.Pose.Z)+turn*local;
                return new TrackedPose(p.x,p.y,p.z,0,0,0,1);
            }
            var away = new TrackedPose(hand.X-.45f,hand.Y-.1f,hand.Z+.05f,0,0,0,1);
            var left = away;
            bool squeeze = false;
            byte leftTrigger = 0, trigger = 0;
            long t = now-since;
            bool mine = gun.Owner == session.LocalId;
            switch (step)
            {
                case Step.Take:
                    if (mine && t > 700) { shots = gun.Shots; Go(Step.Fire,now); }
                    break;
                case Step.Fire:
                    trigger = 255;
                    if (gun.Shots > shots && t > 200) { shots = gun.Shots; Go(Step.Rest,now); }
                    break;
                case Step.Rest:
                    left = At(anchor);
                    if (t > 500) Go(Step.Open,now);
                    break;
                case Step.Open:
                    squeeze = true;
                    left = At(anchor+Vector3.forward*(travel*1.1f*Mathf.Clamp01((t-250)/250f)));
                    if (t > 900 && gun.Bolt > 200) Go(Step.Free,now);
                    break;
                case Step.Free:
                    left = shell;
                    if (t > 300) Go(Step.Pick,now);
                    break;
                case Step.Pick:
                    left = shell;
                    squeeze = true;
                    if (spare.Owner == session.LocalId && t > 400) Go(Step.Load,now);
                    break;
                case Step.Load:
                    left = At(breech+Vector3.up*.05f);
                    squeeze = true;
                    leftTrigger = (byte)(t > 400 ? 255 : 0);
                    if (shared.Retired(roundId)) Go(Step.Drop,now);
                    break;
                case Step.Drop:
                    left = At(anchor+Vector3.forward*travel);
                    if (t > 400) Go(Step.Close,now);
                    break;
                case Step.Close:
                    squeeze = true;
                    left = At(anchor+Vector3.forward*(travel*(1-1.1f*Mathf.Clamp01((t-250)/250f))));
                    if (t > 900 && gun.Bolt < 20) Go(Step.Again,now);
                    break;
                case Step.Again:
                    trigger = (byte)(t > 500 ? 255 : 0);
                    if (gun.Shots > shots) Go(Step.Done,now);
                    break;
            }
            if (t > 6000 && !stalled)
            {
                stalled = true;
                Debug.Log($"[Guns] Guest stalled on {cases[index]} step={step} owner={gun.Owner} shots={gun.Shots} bolt={gun.Bolt} chamber={gun.Chamber} rounds={gun.Rounds} spare={spare.Owner} contact={shared.TrialContact}");
            }
            // Across the gun from the host. Players push each other apart.
            var head = new TrackedPose(hand.X+.3f,hand.Y+.35f,hand.Z+.1f,0,0,0,1);
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,left,hand),
                squeeze,step != Step.Done,leftTrigger,trigger);
        }

        private Vector3 spawnedAt, stoodAt;
        private int Live() => ManualGun.Rounds(gun.GetComponent<FirearmBase>()).Count(r => r != null && !r.fired);

        private void Spawn()
        {
            var point = player.Head.position+Vector3.up*.3f+Vector3.right*.35f;
            var def = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d && d.name == cases[index] && d.HasProperty<ItemFirearmDef>());
            spawnedAt = point;
            stoodAt = player.Head.position;
            var obj = Items.SpawnItem(def,point,Quaternion.identity);
            gun = obj.GetComponent<Interactable>();
            var arm = obj.GetComponent<FirearmBase>();
            var chambers = ManualGun.Chambers(arm);
            var ammo = ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d && d.HasProperty<ItemRoundDef>())
                .OrderBy(d => d.name,StringComparer.Ordinal).First(d => !d.name.Contains("Blank") && chambers[0].CanLoadRound(new RoundData(d)));
            foreach (var chamber in chambers) if (!chamber.Loaded()) chamber.LoadRound(new RoundData(ammo),true);
            foreach (var module in arm.GetInternalMagazines())
                if (module?.Magazine) for (int i=0; i<2; i++) ManualGun.Load(module.Magazine,new RoundData(ammo));
            arm.SetHammerCocked(true);
            round = Items.SpawnItem(ammo,point+new Vector3(-.4f,.05f,.1f),Quaternion.identity);
            foreach (var item in new[] { gun,round.GetComponent<Interactable>() })
            {
                item.Rigidbody.useGravity = false;
                shared.Register(item);
            }
            gunId = shared.LooseId(gun);
            roundId = shared.LooseId(round.GetComponent<Interactable>());
            if (gunId == 0 || roundId == 0) throw new InvalidOperationException($"{cases[index]} not shared gun={gunId} round={roundId}");
            live = Live();
            Debug.Log($"[Guns] Testing {cases[index]} with {ammo.name} live={live} chambers={chambers.Length}");
        }

        // Travel, disconnects and extraction all move the gun through this copy.
        private void Copy()
        {
            var state = PrivateExtraction.Capture(gun.gameObject,items);
            if (state?.Gun == null) throw new InvalidOperationException($"{cases[index]} could not be saved.");
            var bytes = new byte[ExtractedItem.Maximum];
            var read = ExtractedItem.Read(bytes,state.Write(bytes));
            var spawned = new List<GameObject>();
            try
            {
                var copy = Items.SpawnItem(gun.GetComponent<SerializableObjectRoot>().ItemDef.GetAsset(),
                    gun.transform.position+Vector3.up*2,Quaternion.identity);
                spawned.Add(copy);
                if (read == null || !PrivateExtraction.RestoreWeapon(copy,read,spawned,items))
                    throw new InvalidOperationException($"{cases[index]} could not be restored.");
                copy.GetComponent<SerializableObjectRoot>().InstanceSeed = read.Seed;
                var again = PrivateExtraction.Capture(copy,items);
                var a = state.Gun;
                var b = again?.Gun;
                if (b == null || again.Seed != state.Seed || a.Chamber != b.Chamber || a.Fired != b.Fired || a.Cocked != b.Cocked ||
                    !a.More.SequenceEqual(b.More) || !a.Inside.SequenceEqual(b.Inside))
                    throw new InvalidOperationException($"{cases[index]} changed when restored.");
                Debug.Log($"[Guns] Restored {cases[index]} chambers={a.More.Length+1} inside={a.Inside.Length} spent={a.Fired || a.More.Any(m => m.Fired)}");
            }
            finally { foreach (var obj in spawned) if (obj) { obj.SetActive(false); Object.Destroy(obj); } }
        }

        // Last, break one shared can and look for its pieces on the other side.
        private bool Break(long now)
        {
            if (guest)
            {
                if (now-started > 30000) throw new TimeoutException("Guest saw no broken can.");
                if (shared.ShardsSeen == 0) return false;
                Debug.Log($"[Guns] PASS broken can showed {shared.ShardsSeen} pieces");
                return true;
            }
            if (gunId != uint.MaxValue)
            {
                var def = ContentLoadManager.GetAssetsOfType<ItemDef>().First(d => d && d.name.Contains("JerryCan"));
                round = Items.SpawnItem(def,player.Head.position+Vector3.up*40,Quaternion.identity);
                round.GetComponent<Rigidbody>().useGravity = false;
                if (!shared.Deploy(round.GetComponent<Interactable>())) throw new InvalidOperationException("Can was not shared.");
                gunId = uint.MaxValue;
                started = now;
            }
            if (now-started > 1500 && !broken)
            {
                broken = true;
                round.GetComponentInChildren<SimpleDestructible>(true).Destruct(Vector3.up,1);
            }
            return broken && !round;
        }

        internal bool Check(long now, RemoteTarget remote)
        {
            if (things) return CheckThings(now);
            if (together) return CheckTogether(now);
            if (gripping) return CheckGrip(now);
            if (geared) return CheckGear(now);
            if (knocks) return CheckKnocks(now);
            if (talks) return CheckVoice(now);
            if (walks) return CheckWalk(now);
            if (index >= cases.Count)
            {
                if (failed.Count > 0) throw new InvalidOperationException("Manual guns failed: " + string.Join("; ",failed));
                if (packs) return CheckPack(now);
                if (!Break(now)) return false;
                Debug.Log($"[Guns] PASS guest worked {cases.Count} manual guns {string.Join(",",cases)}");
                return true;
            }
            if (guest)
            {
                if (gunId != 0 || started == 0) started = now;
                if (now-started > 30000) throw new TimeoutException($"Host sent no gun after {index}.");
                return false;
            }
            if (!gun)
            {
                if (now-started < 500) return false;
                Spawn();
                started = now;
                return false;
            }
            var s = shared.States().FirstOrDefault(x => x.Id == gunId);
            bool late = now-started > 14000;
            if (!late && (s.Shots < 2 || s.Owner != 0)) return false;
            try
            {
                if (late || s.Shots != 2 || Live() != live-1 || round)
                    throw new InvalidOperationException($"{cases[index]} late={late} shots={s.Shots} live={Live()}/{live} bolt={s.Bolt} chamber={s.Chamber} owner={s.Owner} loose={(bool)round} gunMoved={(gun.transform.position-spawnedAt).magnitude:F2} hostMoved={(player.Head.position-stoodAt).magnitude:F2} speed={gun.Rigidbody.linearVelocity.magnitude:F2}");
                Copy();
                Debug.Log($"[Guns] PASS {cases[index]} fired, reloaded and fired by the guest");
            }
            catch (Exception error)
            {
                Debug.Log("[Guns] FAIL " + error.Message);
                failed.Add(cases[index]);
                if (round) shared.ConsumeAssembly(round.GetComponent<Interactable>());
            }
            shared.ConsumeAssembly(gun);
            gun = null;
            started = now;
            index++;
            return false;
        }
    }
}
