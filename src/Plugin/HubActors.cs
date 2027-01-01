using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // Every game has its own Hub characters, because they talk and trade with their own
    // player. Their bodies follow the host's, so a shove or a blow shows for everybody.
    internal sealed class HubActors : IDisposable
    {
        private const ulong Mark = 1UL << 63;
        private const float Stale = 1;
        private static HubActors active;
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.hubactors");
        private readonly PoseSession session;
        private readonly EnemyReplication enemies;
        private readonly bool guest;
        private readonly Dictionary<ulong, Sosig> actors = new Dictionary<ulong, Sosig>();
        private readonly Dictionary<Sosig, ulong> ids = new Dictionary<Sosig, ulong>();
        private readonly Dictionary<ulong, Driven> driven = new Dictionary<ulong, Driven>();
        private readonly TrackedPose[] links = new TrackedPose[EnemySnapshot.LinkCount];
        private readonly EnemyPart.CutLog cuts = new EnemyPart.CutLog();
        private long nextSend, nextFind;
        internal static int Following, Forwarded;

        private sealed class Driven
        {
            internal Sosig Actor;
            internal readonly Rigidbody[] Bodies = new Rigidbody[EnemySnapshot.LinkCount];
            // Smoothed twice, so that twenty places a second do not show as twenty small steps.
            internal readonly Vector3[] Near = new Vector3[EnemySnapshot.LinkCount], At = new Vector3[EnemySnapshot.LinkCount];
            internal readonly Quaternion[] NearTurn = new Quaternion[EnemySnapshot.LinkCount], Turn = new Quaternion[EnemySnapshot.LinkCount];
            internal bool Placed;
        }

        internal HubActors(PoseSession session, EnemyReplication enemies, bool guest)
        {
            this.session = session;
            this.enemies = enemies;
            this.guest = guest;
            enemies.Other = id => (id & Mark) != 0 && actors.TryGetValue(id, out var actor) && Fit(actor) ? actor : null;
            enemies.OtherId = actor => ids.TryGetValue(actor, out ulong id) ? id : 0;
            enemies.OtherLimb = (id, limb) => actors.TryGetValue(id, out var actor) && actor && actor.body && limb < actor.body.links.Length && actor.body.links[limb] ?
                actor.body.links[limb].transform : null;
            if (!guest) return;
            active = this;
            void Hook(string name, string prefix) => patch.Patch(AccessTools.Method(typeof(SosigLink), name), prefix: new HarmonyMethod(typeof(HubActors), prefix));
            Hook(nameof(SosigLink.BluntHit), nameof(Blunt));
            Hook(nameof(SosigLink.StartCut), nameof(CutStarts));
            Hook(nameof(SosigLink.UpdateCut), nameof(CutGoesOn));
            Hook(nameof(SosigLink.EndCut), nameof(CutEnds));
        }

        public void Dispose()
        {
            patch.UnpatchSelf();
            if (active == this) active = null;
            enemies.Other = null;
            enemies.OtherId = null;
            enemies.OtherLimb = null;
            foreach (var entry in driven.Values) Free(entry);
            driven.Clear();
            session.Actors.Clear();
        }

        private static ulong Key(string name)
        {
            ulong hash = 14695981039346656037;
            foreach (char c in name) hash = unchecked((hash ^ c) * 1099511628211);
            return hash | Mark;
        }

        private static bool Fit(Sosig actor) => actor && actor.isActiveAndEnabled && actor.body &&
            actor.body.links != null && actor.body.links.Length == EnemySnapshot.LinkCount;

        private void Find()
        {
            actors.Clear();
            ids.Clear();
            if (Guide.Actor && Fit(Guide.Actor))
            {
                ulong own = Key("co-op guide");
                actors.Add(own, Guide.Actor);
                ids[Guide.Actor] = own;
            }
            if (SosigNPCSpawner.All == null) return;
            foreach (var npc in SosigNPCSpawner.All)
            {
                if (!npc || !Fit(npc.Sosig) || npc.identity == null || !npc.identity.TryGetAsset(out var identity) || !identity) continue;
                ulong id = Key(identity.name);
                if (actors.ContainsKey(id)) continue;
                actors.Add(id, npc.Sosig);
                ids[npc.Sosig] = id;
            }
        }

        internal void Update(long now)
        {
            if (now >= nextFind) { nextFind = now + 500; Find(); }
            if (!guest)
            {
                if (now < nextSend || session.Tracks.Count == 0) return;
                nextSend = now + 50;
                foreach (var pair in actors)
                {
                    if (!Fit(pair.Value) || pair.Value.body.links.Any(l => !l || l.IsExploded || l.IsJointSevered)) continue;
                    for (int i = 0; i < links.Length; i++) links[i] = PresencePlugin.Capture(pair.Value.body.links[i].transform);
                    session.PublishActor(pair.Key, links);
                }
                return;
            }
            foreach (var pair in actors) Follow(pair.Key, pair.Value, now);
            foreach (ulong id in driven.Keys.ToArray())
                if (!driven[id].Actor || !actors.TryGetValue(id, out var still) || still != driven[id].Actor) { Free(driven[id]); driven.Remove(id); }
            if (Following != driven.Count) Debug.Log($"[Hub] Characters that move with the host's: {driven.Count} of {actors.Count}");
            Following = driven.Count;
        }

        private void Follow(ulong id, Sosig actor, long now)
        {
            bool fresh = session.Actors.TryGetValue(id, out var track) && now - track.ReceivedAt < Stale * 1000 && Fit(actor) &&
                !HubNpc.SuppressedActor(actor) && !actor.body.links.Any(l => !l || l.IsExploded || l.IsJointSevered || !l.rigidbody ||
                    l.Interactable && l.Interactable.IsBeingHeldOrJointedBodyIsHeld);
            if (!fresh)
            {
                if (driven.TryGetValue(id, out var old)) { Free(old); driven.Remove(id); }
                return;
            }
            if (!driven.TryGetValue(id, out var entry) || entry.Actor != actor)
            {
                if (entry != null) Free(entry);
                driven[id] = entry = new Driven { Actor = actor };
            }
            float blend = 1 - Mathf.Exp(-Time.unscaledDeltaTime * 28);
            for (int i = 0; i < entry.Bodies.Length; i++)
            {
                var body = entry.Bodies[i] = actor.body.links[i].rigidbody;
                if (!body.isKinematic) body.isKinematic = true;
                // Else the physics moves it back between its own steps, and everybody here twitched.
                if (body.interpolation != RigidbodyInterpolation.None) body.interpolation = RigidbodyInterpolation.None;
                var pose = track.Links[i];
                var place = new Vector3(pose.X, pose.Y, pose.Z);
                var turn = new Quaternion(pose.Qx, pose.Qy, pose.Qz, pose.Qw).normalized;
                var link = actor.body.links[i].transform;
                if (!entry.Placed) { entry.Near[i] = entry.At[i] = link.position; entry.NearTurn[i] = entry.Turn[i] = link.rotation; }
                bool jump = (entry.At[i] - place).sqrMagnitude > 1;
                entry.Near[i] = jump ? place : Vector3.Lerp(entry.Near[i], place, blend);
                entry.NearTurn[i] = jump ? turn : Quaternion.Slerp(entry.NearTurn[i], turn, blend);
                place = entry.At[i] = jump ? place : Vector3.Lerp(entry.At[i], entry.Near[i], blend);
                turn = entry.Turn[i] = jump ? turn : Quaternion.Slerp(entry.Turn[i], entry.NearTurn[i], blend);
                // With a hat or glasses on, the head and they hang on one body. That one moves, or they stay behind.
                var whole = actor.body.links[i].virtualRigidbody ? actor.body.links[i].virtualRigidbody.parent : null;
                if (whole && link.IsChildOf(whole.transform))
                {
                    var by = turn * Quaternion.Inverse(link.rotation);
                    whole.transform.SetPositionAndRotation(place + by * (whole.transform.position - link.position), by * whole.transform.rotation);
                }
                else link.SetPositionAndRotation(place, turn);
            }
            entry.Placed = true;
        }

        private static void Free(Driven entry)
        {
            // A character that is hidden for a shop has its own keeper.
            if (!entry.Actor || HubNpc.SuppressedActor(entry.Actor)) return;
            foreach (var body in entry.Bodies)
            {
                if (!body) continue;
                if (body.isKinematic) body.isKinematic = false;
                body.interpolation = RigidbodyInterpolation.Interpolate;
            }
        }

        internal static Transform[] TrialHeads() => active == null ? Array.Empty<Transform>() : active.driven.Values.Select(d => d.Actor.body.links[3].transform).ToArray();

        // How far what somebody here wears is from where it belongs, in meters. Worn things sit right on their limb.
        internal static (int Things, float Off, string What) TrialWorn()
        {
            int things = 0;
            float off = 0;
            string what = "";
            if (active != null) foreach (var entry in active.driven.Values)
                foreach (var item in entry.Actor.body.wearing)
                {
                    if (!item || item.hardAttaches == null) continue;
                    foreach (var part in item.hardAttaches)
                    {
                        if (part == null || !part.attachObject) continue;
                        things++;
                        float away = (part.attachObject.transform.position - entry.Actor.body.links[(int)part.link].transform.position).magnitude;
                        if (away > off) { off = away; what = item.name + " of " + entry.Actor.name; }
                    }
                }
            return (things, off, what);
        }

        // The host's character takes the blow. This one only shows it.
        private static bool Ours(SosigLink link, out ulong id)
        {
            id = 0;
            return active != null && link && link.body && link.body.sosig && active.ids.TryGetValue(link.body.sosig, out id) && active.driven.ContainsKey(id);
        }
        private static byte Index(SosigLink link) => (byte)Mathf.Max(0, Array.IndexOf(link.body.links, link));

        private static bool Blunt(SosigLink __instance, BluntHitSummary __0)
        {
            if (!Ours(__instance, out ulong id)) return true;
            EnemyPart.ReportBlunt(id, Index(__instance), __0);
            EnemyPart.ReportShove(id, Index(__instance), __0.position, __0.normal, __instance.transform.position, __0.relativeVelocity, __0.rigidbody);
            Forwarded++;
            return false;
        }
        private static bool CutStarts(SosigLink __instance, MeleeBlade.Cut __0)
        {
            if (!Ours(__instance, out ulong id)) return true;
            active.cuts.Start(__0, id, Index(__instance));
            Forwarded++;
            return false;
        }
        private static bool CutGoesOn(SosigLink __instance, MeleeBlade.Cut __0)
        {
            if (!Ours(__instance, out ulong id)) return true;
            active.cuts.Update(__0, id, Index(__instance), __instance.transform, __instance.collider ? __instance.collider.radius : .1f);
            return false;
        }
        private static bool CutEnds(SosigLink __instance, MeleeBlade.Cut __0)
        {
            if (!Ours(__instance, out ulong id)) return true;
            active.cuts.End(__0, id, Index(__instance));
            return false;
        }
    }
}
