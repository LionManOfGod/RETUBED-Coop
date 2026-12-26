using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using FMODUnity;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Each game plays the sounds of what it simulates. Enemies live in the host's game
    // and a player's own hands and weapons in that player's, so those are passed on.
    internal sealed class SoundRelay : IDisposable
    {
        private const float Earshot = 70;
        private static SoundRelay active;
        private static bool replaying;
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.sounds");
        private readonly PoseSession session;
        private readonly Player player;
        private readonly SharedItems shared;
        private readonly EnemyReplication enemies;
        private readonly bool guest;
        private readonly Func<ulong, int, Transform> part;
        private readonly Func<ulong, int, bool> fire;
        // Whether an event is short and has a place, and whether this game has it at all.
        private readonly Dictionary<FMOD.GUID, bool> usable = new Dictionary<FMOD.GUID, bool>();
        private readonly List<(FMOD.GUID Id, Vector3 At, float Time)> recent = new List<(FMOD.GUID, Vector3, float)>();
        private float budget = 40, refilled, started;
        internal static int Sent, Played, Skipped, Shots;

        internal SoundRelay(PoseSession session, Player player, SharedItems shared, EnemyReplication enemies, bool guest,
            Func<ulong, int, Transform> part, Func<ulong, int, bool> fire, Action<ulong, int, SoundCue> flash)
        {
            this.session = session;
            this.flash = flash;
            this.player = player;
            this.shared = shared;
            this.enemies = enemies;
            this.guest = guest;
            this.part = part;
            this.fire = fire;
            started = refilled = Time.unscaledTime;
            active = this;
            patch.Patch(AccessTools.Method(typeof(global::Audio), nameof(global::Audio.PlaySound), new[] { typeof(EventReference), typeof(SoundParams) }),
                postfix: new HarmonyMethod(typeof(SoundRelay), nameof(AfterSound)));
            patch.Patch(AccessTools.Method(typeof(MuzzleFlashManager), nameof(MuzzleFlashManager.CreateMuzzleFlash), new[] { typeof(MuzzleVFXProfile), typeof(Transform), typeof(float), typeof(float) }),
                postfix: new HarmonyMethod(typeof(SoundRelay), nameof(Flashed)));
            if (!guest) NearAnyone.Open(patch, session);
            session.SoundReceived += Receive;
        }

        public void Dispose()
        {
            session.SoundReceived -= Receive;
            patch.UnpatchSelf();
            if (!guest) NearAnyone.Close();
            if (active == this) active = null;
        }

        private static void AfterSound(EventReference __0, SoundParams __1, IPlayingSound __result)
        {
            if (active == null || replaying || __result == null || __1 == null) return;
            // A sound must never break what made it.
            try { active.Heard(GunSound.Asked, GunSound.AskedHow ?? __1); }
            catch (Exception error) { Debug.LogWarning("[Sound] " + error.Message); }
        }

        // For trials: from where to where a shot fades, for the guns of players and of enemies.
        internal static void TrialReach()
        {
            string Reach(EventReference sound)
            {
                try
                {
                    var known = RuntimeManager.GetEventDescription(sound.Guid);
                    known.getMinMaxDistance(out float near, out float far);
                    known.is3D(out bool placed);
                    known.getPath(out string path);
                    return $"{path} {near:0.#}-{far:0.#} m placed={placed}";
                }
                catch (Exception error) { return error.Message; }
            }
            foreach (var line in Footlong.Content.ContentLoadManager.GetAssetsOfType<Footlong.Content.AudioProfileGunShot>().Where(p => !p.Shots.IsNull).Select(p => Reach(p.Shots)).Distinct()) Debug.Log("[Sound] Player gun " + line);
            foreach (var line in Resources.FindObjectsOfTypeAll<SosigGun>().Where(g => !g.ShotSound.IsNull).Select(g => Reach(g.ShotSound)).Distinct()) Debug.Log("[Sound] Enemy gun " + line);
        }

        private bool Usable(FMOD.GUID id)
        {
            if (usable.TryGetValue(id, out bool known)) return known;
            bool good = false;
            try
            {
                var description = RuntimeManager.GetEventDescription(id);
                good = description.isValid() && description.is3D(out bool placed) == FMOD.RESULT.OK && placed &&
                    description.isOneshot(out bool once) == FMOD.RESULT.OK && once;
            }
            // Its bank may load later, so this is asked again.
            catch (EventNotFoundException) { return false; }
            usable[id] = good;
            return good;
        }

        private void Heard(EventReference sound, SoundParams p)
        {
            var at = p.Transform ? p.Transform.position : p.WorldPos;
            float now = Time.unscaledTime;
            recent.RemoveAll(r => now - r.Time > .5f);
            if (recent.Count < 128) recent.Add((sound.Guid, at, now));
            if (session.Tracks.Count == 0 || now - started < 3) return;
            var kind = p is SoundParamsGunshot ? CueKind.Gunshot : p is SoundParamsObjectImpact ? CueKind.ObjectImpact :
                p is SoundParamsProjectileImpact ? CueKind.ProjectileImpact : CueKind.Plain;
            var cue = new SoundCue { Kind = kind };
            if (!Classify(p, at, kind, cue)) return;
            // Nobody is sent what they could not hear.
            float reach = kind == CueKind.Gunshot && GunSound.Far.Value ? GunSound.Reach(sound.Guid) : 0;
            if (reach == 0) reach = Earshot;
            bool near = false;
            foreach (var track in session.Tracks.Values)
            {
                var head = track.Latest.Head;
                near |= (new Vector3(head.X, head.Y, head.Z) - at).sqrMagnitude < reach * reach;
            }
            if (!near || !Usable(sound.Guid)) return;
            bool important = kind == CueKind.Gunshot || p.UserData is string;
            budget = Mathf.Min(40, budget + (now - refilled) * 40);
            refilled = now;
            if (budget < 1 && !important) { Skipped++; return; }
            budget -= 1;
            var id = sound.Guid;
            cue.A = id.Data1; cue.B = id.Data2; cue.C = id.Data3; cue.D = id.Data4;
            cue.X = at.x; cue.Y = at.y; cue.Z = at.z;
            cue.Occlusion = (byte)Mathf.Clamp((int)p.OcclusionGroup, 0, 3);
            if (p is SoundParamsGunshot shot) { cue.First = shot.Intensity; cue.Second = shot.Subsonic ? 1 : 0; }
            if (p is SoundParamsObjectImpact impact) { cue.First = impact.Intensity; cue.Second = (int)impact.Strength; cue.Third = (int)impact.SurfaceType; }
            if (p is SoundParamsProjectileImpact hit) { cue.First = hit.Intensity; cue.Second = hit.Pitch; }
            if (p.UserData is string words) cue.Speech = words;
            else if (p.UserData != null) return;
            if (p.ExtraParameters != null)
            {
                cue.Parameters = new (string, float)[Mathf.Min(SoundCue.MaxParameters, p.ExtraParameters.Length)];
                Array.Copy(p.ExtraParameters, cue.Parameters, cue.Parameters.Length);
            }
            if (session.PublishSound(cue, important)) Sent++;
        }

        private bool Classify(SoundParams p, Vector3 at, CueKind kind, SoundCue cue)
        {
            // The host simulates every bullet. A guest's own bullets are heard there already.
            if (kind == CueKind.ProjectileImpact) return !guest;
            // What a guest throws or knocks about nearby. The host has all the rest.
            if (kind == CueKind.ObjectImpact) return !guest || (at - player.Head.position).sqrMagnitude < 4 * 4;
            var source = p.Transform;
            if (!source) return false;
            var actor = source.GetComponentInParent<Sosig>();
            if (!actor && source.TryGetComponent<SosigLink>(out var limb) && limb.body) actor = limb.body.sosig;
            if (actor)
            {
                if (guest || kind == CueKind.Gunshot || source.GetComponentInParent<SosigHoldable>()) return false;
                cue.Enemy = enemies.IdOf(actor);
                if (cue.Enemy == 0) return false;
                float best = float.MaxValue;
                for (int i = 0; i < EnemySnapshot.LinkCount; i++)
                {
                    var link = actor.body.links[i];
                    float away = link ? (link.transform.position - at).sqrMagnitude : float.MaxValue;
                    if (away < best) { best = away; cue.Part = (byte)i; }
                }
                return true;
            }
            // Menus are for the one who looks at them.
            if (source.GetComponentInParent<WristMenuManager>() || source.GetComponentInParent<GridStorage>()) return false;
            if (source.IsChildOf(player.Head)) { cue.Part = 1; return true; }
            var left = player.LeftInteractionHand;
            var right = player.RightInteractionHand;
            var item = source.GetComponentInParent<Interactable>();
            // Shots of a shared gun are part of its state.
            if (kind == CueKind.Gunshot && item && shared != null && shared.RegisteredItem(SharedItems.Primary(item))) return false;
            bool own = source.IsChildOf(player.transform) || left && source.IsChildOf(left.transform) || right && source.IsChildOf(right.transform) ||
                item && (item.Root.IsBeingHeld || item.IsBeingHeldCompound);
            if (!own) return false;
            float l = left ? (left.transform.position - at).sqrMagnitude : float.MaxValue, r = right ? (right.transform.position - at).sqrMagnitude : float.MaxValue;
            // A long gun is held by the hand that has it, not the one near the barrel.
            var gun = kind == CueKind.Gunshot ? source.GetComponentInParent<FirearmBase>() : null;
            if (gun && HeldGunView.Held(left) == gun) r = float.MaxValue;
            if (gun && HeldGunView.Held(right) == gun) { r = 0; l = 1; }
            if (Mathf.Min(l, r) < 1.5f * 1.5f) cue.Part = (byte)(l < r ? 2 : 3);
            return true;
        }

        // The effect at the muzzle, or at the end of what is screwed onto it.
        private readonly Action<ulong, int, SoundCue> flash;
        private static void Flashed(MuzzleVFXProfile __0, Transform __1, float __2, float __3)
        {
            try { active?.Flash(__0, __1, __2, __3); }
            catch (Exception error) { Debug.LogWarning("[Sound] " + error.Message); }
        }

        private void Flash(MuzzleVFXProfile profile, Transform muzzle, float smoke, float strength)
        {
            if (!profile || !muzzle || session.Tracks.Count == 0) return;
            var gun = muzzle.GetComponentInParent<FirearmBase>();
            byte side = gun && HeldGunView.Held(player.LeftInteractionHand) == gun ? (byte)2 : gun && HeldGunView.Held(player.RightInteractionHand) == gun ? (byte)3 : (byte)0;
            if (side == 0) return;
            var at = gun.transform.InverseTransformPoint(muzzle.position);
            var turn = Quaternion.Inverse(gun.transform.rotation) * muzzle.rotation;
            session.PublishSound(new SoundCue
            {
                Kind = CueKind.Flash, Part = side, A = 1, X = at.x, Y = at.y, Z = at.z, First = smoke, Second = strength, Speech = profile.name,
                Parameters = new[] { ("x", turn.x), ("y", turn.y), ("z", turn.z), ("w", turn.w) }
            }, true);
        }

        // Host: a bot plays a recording that every game has.
        internal static void Speak(Sosig actor, string take)
        {
            if (active == null || active.guest || active.enemies == null || active.session.Tracks.Count == 0) return;
            ulong id = active.enemies.IdOf(actor);
            if (id != 0 && active.session.PublishSound(new SoundCue { Kind = CueKind.Voice, A = 1, Enemy = id, Part = 3, Speech = take }, true)) Sent++;
        }

        private void Receive(ulong from, SoundCue cue)
        {
            if (cue.Kind == CueKind.Voice) { if (guest && enemies != null) BotVoice.Hear(enemies.LimbOf(cue.Enemy, 3), cue.Speech); return; }
            if (cue.Kind == CueKind.Flash) { if (cue.Part >= 2) flash(from, cue.Part - 2, cue); return; }
            var id = new FMOD.GUID { Data1 = cue.A, Data2 = cue.B, Data3 = cue.C, Data4 = cue.D };
            var at = new Vector3(cue.X, cue.Y, cue.Z);
            float now = Time.unscaledTime;
            if (cue.Kind == CueKind.Gunshot && cue.Part >= 2 && fire(from, cue.Part - 2)) Shots++;
            // This game had the same cause a moment ago.
            foreach (var (heard, place, time) in recent)
                if (now - time < .5f && heard.Equals(id) && (place - at).sqrMagnitude < 1) { Skipped++; return; }
            if (!Singleton<global::Audio>.I || !Usable(id)) return;
            Transform follow = cue.Enemy != 0 ? enemies.LimbOf(cue.Enemy, cue.Part) : cue.Part != 0 ? part(from, cue.Part) : null;
            SoundParams p;
            switch (cue.Kind)
            {
                case CueKind.Gunshot: p = new SoundParamsGunshot { Intensity = cue.First, Subsonic = cue.Second != 0 }; break;
                case CueKind.ObjectImpact: p = new SoundParamsObjectImpact { Intensity = cue.First, Strength = (AudioStrength)(int)cue.Second, SurfaceType = (AudioSurfaceType)(int)cue.Third }; break;
                case CueKind.ProjectileImpact: p = new SoundParamsProjectileImpact { Intensity = cue.First, Pitch = cue.Second }; break;
                default: p = new SoundParams(); break;
            }
            if (follow) p.Transform = follow; else p.WorldPos = at;
            p.OcclusionGroup = (AudioOcclusionGroup)cue.Occlusion;
            // The game never muffles what the player does, because it is always beside the ears. Here it can be behind walls.
            if (cue.Enemy == 0 && p.OcclusionGroup == AudioOcclusionGroup.None)
                p.OcclusionGroup = cue.Kind == CueKind.Gunshot ? AudioOcclusionGroup.Far : AudioOcclusionGroup.Near;
            if (cue.Parameters.Length != 0) p.ExtraParameters = cue.Parameters;
            if (cue.Speech.Length != 0) p.UserData = cue.Speech;
            replaying = true;
            try { if (Singleton<global::Audio>.I.PlaySound(new EventReference { Guid = id }, p) != null) Played++; }
            finally { replaying = false; }
        }
    }
}
