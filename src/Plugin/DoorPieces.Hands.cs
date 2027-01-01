using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Doors that are slid by hand, run down, or that have lost their button.
    internal sealed partial class DoorPieces
    {
        // As far as a door that is locked gives way, and how hard two people have to pull for how long.
        private const float Gives = .02f, Strain = .12f, Together = 1.5f;
        // Bots and the game's own things count it as open from here on, in meters.
        private const float Room = .8f;
        internal const float CrashSpeed = 6;
        // For trials.
        internal static int Grabbed, Crashed, Forced;
        internal static string GripFrom = "";
        internal static Vector3? TrialPalm;
        private static Vector3 Palm(InteractionHand hand) => TrialPalm ?? hand.animator.GetUnanimatedPalmPosition();

        private static GrabPoint rail;
        private static Quaternion railTurn;
        private readonly Dictionary<InteractionHand, (Wing Wing, float Offset)> held = new Dictionary<InteractionHand, (Wing, float)>();
        private readonly Dictionary<Wing, float> told = new Dictionary<Wing, float>();
        private float crashedAt = -9;

        // The hand closes the way it does on the rail of a ladder.
        private static float railAt = -99;
        private static bool Rail()
        {
            if (rail) return true;
            if (Time.unscaledTime < railAt + 20 && Time.unscaledTime >= railAt) return false;
            railAt = Time.unscaledTime;
            var ladder = Resources.FindObjectsOfTypeAll<Ladder>().FirstOrDefault(l => l && l.GetComponentsInChildren<GrabPoint>(true).Any(g => g.name.StartsWith("ladder rail", StringComparison.Ordinal)));
            var pattern = ladder ? ladder.GetComponentsInChildren<GrabPoint>(true).Where(g => g.name.StartsWith("ladder rail", StringComparison.Ordinal)).OrderBy(g => g.name.Length).First() : null;
            if (!pattern) return false;
            var keep = new GameObject("Co-op door grip");
            keep.SetActive(false);
            Object.DontDestroyOnLoad(keep);
            railTurn = Quaternion.Inverse(ladder.transform.rotation) * pattern.transform.rotation;
            rail = Object.Instantiate(pattern, keep.transform);
            rail.parentInteractables.Clear();
            // The rail brings its own solid shape, as long as the ladder.
            foreach (var solid in rail.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(solid);
            foreach (var look in rail.GetComponentsInChildren<Renderer>(true)) Object.DestroyImmediate(look);
            GripFrom = ladder.name;
            Debug.Log($"[Doors] Hands hold a door like {ladder.name}/{pattern.name}, {AccessTools.Field(typeof(GrabPoint), "shape").GetValue(pattern)} of {AccessTools.Field(typeof(GrabPoint), "shapeLength").GetValue(pattern)} m.");
            return true;
        }

        private float Inward(Wing wing) => Mathf.Sign(wing.Shape.In.MultiplyVector(wing.transform.InverseTransformVector(wing.transform.parent.TransformVector(wing.Slide))).x);

        private void AddHandle(Wing wing)
        {
            if (wing.Slide.sqrMagnitude < .01f || wing.Door.GetComponentInParent<ItemDestroyerGate>(true) || !Rail()) return;
            var shape = wing.Shape;
            float inward = Inward(wing), x = (inward > 0 ? shape.Whole.xMin : shape.Whole.xMax) + inward * .012f;
            var root = new GameObject("Co-op door handle") { layer = LayerMask.NameToLayer("InteractionTrigger") };
            root.SetActive(false);
            root.transform.SetParent(wing.transform, false);
            root.transform.localPosition = shape.Out.MultiplyPoint3x4(new Vector3(x, 1.2f, (shape.Low + shape.High) / 2));
            root.transform.rotation = Quaternion.LookRotation(wing.transform.TransformVector(shape.Out.MultiplyVector(Vector3.forward)), Vector3.up);
            var body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            var reach = root.AddComponent<BoxCollider>();
            reach.isTrigger = true;
            float deep = (shape.High - shape.Low) / 2;
            reach.size = new Vector3(.09f, 1.12f, deep * 2 + .12f);
            var grip = root.AddComponent<Interactable>();
            grip.twoHandGrabAllowed = true;
            foreach (float side in new[] { -1f, 1f })
            {
                var point = Object.Instantiate(rail, root.transform);
                point.name = "Door handle";
                point.transform.localPosition = new Vector3(0, 0, side * deep);
                point.transform.localRotation = (side < 0 ? Quaternion.identity : Quaternion.Euler(0, 180, 0)) * railTurn;
                AccessTools.Field(typeof(GrabPoint), "shapeLength").SetValue(point, 1.06f);
                point.twoHandGrabAllowed = true;
                grip.AddGrabPoint(point);
            }
            grip.OnGrab += hand => Take(wing, hand);
            grip.OnDrop += hand => Leave(wing, hand);
            wing.Handle = grip;
            wing.HandleLook = root;
            root.SetActive(true);
        }

        private static void Handle(Wing wing, bool there)
        {
            if (!wing.HandleLook) return;
            if (!there && wing.Handle.IsBeingHeld) wing.Handle.ForceDrop();
            wing.HandleLook.SetActive(there);
        }

        // Along the way it slides: 0 is shut, 1 is in the wall.
        private static float Along(Wing wing, Vector3 at) => Vector3.Dot(wing.transform.parent.InverseTransformPoint(at) - wing.Start, wing.Slide) / wing.Slide.sqrMagnitude;

        private void Take(Wing wing, InteractionHand hand)
        {
            if (!hand || !On) return;
            // Align the closing fingers at the palm's actual height along the seam.
            var point = hand.grabInfo.grabPoint;
            if (point && point.transform.IsChildOf(wing.Handle.transform)) point.AlignShapeOffset(hand.animator);
            wing.At = wing.Goal = Along(wing, wing.transform.position);
            held[hand] = (wing, Along(wing, Palm(hand)) - wing.At);
            Grabbed++;
        }

        private void Leave(Wing wing, InteractionHand hand)
        {
            if (!hand || !held.Remove(hand)) return;
            var door = Of(wing.Door);
            Pull(door, session?.LocalId ?? 0, wing.Number, 0);
            TellSlide(door, wing, false, 0);
        }

        // From now on it stands where hands have slid it.
        private static void ByHand(Leaves door)
        {
            if (door.Manual) return;
            door.Rest = door.Door.IsNotOpen ? 0 : 1;
            door.Manual = true;
        }

        internal static bool TrialStays;
        // Something that cannot be pushed away, in the way of every wing.
        internal GameObject[] TrialBlock(Leaves door) => door.Wings.Select(wing =>
        {
            var block = new GameObject("Trial block", typeof(BoxCollider), typeof(Rigidbody)) { layer = loose };
            block.transform.position = wing.transform.parent.TransformPoint(wing.Start + wing.Slide * .5f) + wing.transform.parent.TransformVector(wing.Slide) * .35f + Vector3.up * .3f;
            block.GetComponent<BoxCollider>().size = Vector3.one * .15f;
            var body = block.GetComponent<Rigidbody>();
            body.isKinematic = true;
            debris.Add((body, false));
            return block;
        }).ToArray();

        private const float PushSpeed = 1.1f, PushAfter = .35f;
        private bool Holds(Wing wing) => Time.time < wing.HeldTill || held.Values.Any(h => h.Wing == wing);

        // Host: a door that nobody holds pushes back, but not onto somebody who stands in it.
        private void PushBack(Leaves door)
        {
            if (Time.time < door.NextPush || TrialStays) return;
            door.NextPush = Time.time + .1f;
            bool? blocked = null;
            foreach (var wing in door.Wings)
            {
                if (!wing || wing.Fallen) continue;
                if (Holds(wing)) { wing.LeftAt = Time.time; continue; }
                // Somebody has shut it. It stays shut.
                if (Time.time < wing.LeftAt + PushAfter || wing.At < .03f && door.Rest == 1) { if (wing.At < .03f && Time.time >= wing.LeftAt + PushAfter) wing.Goal = 0; continue; }
                float goal = door.Rest == 0 && (blocked ??= InTheWay(door)) ? wing.At : door.Rest;
                if (Mathf.Abs(goal - wing.Goal) < .002f) continue;
                wing.Goal = goal;
                TellSlide(door, wing, false, 0);
            }
        }

        private bool InTheWay(Leaves door)
        {
            var through = DoorSmash.Through(door.Door);
            bool In(Vector3 at)
            {
                var gap = at - door.Door.transform.position;
                float deep = Vector3.Dot(gap, through);
                return gap.y > -.5f && gap.y < 2.6f && Mathf.Abs(deep) < .45f && Vector3.ProjectOnPlane(gap - through * deep, Vector3.up).magnitude < 1.4f;
            }
            var player = Singleton<Player>.I;
            if (player && player.Head && In(player.Head.position)) return true;
            if (session != null) foreach (var track in session.Tracks.Values) { var head = track.Latest.Head; if (head.IsValid && In(new Vector3(head.X, head.Y, head.Z))) return true; }
            return Singleton<AIManager>.I && Singleton<AIManager>.I.sosigs.Any(s => s && s.isActiveAndEnabled && !s.Dead && In(s.transform.position + Vector3.up));
        }

        // Its own motor is at work, or starts with the next picture.
        private static bool Moves(Leaves door) => door.Door.Animating || door.Door.IsNotOpen == door.Door.IsOpen;

        // Where a hand has dragged it. More than that is force against the lock.
        internal void Drag(Leaves door, Wing wing, float wish, ulong by)
        {
            if (wing.Fallen) return;
            bool locked = door.Door.IsLocked;
            float most = locked && !door.Passable ? Gives : 1, at = Mathf.Clamp(wish, 0, most);
            if (!door.Manual && Mathf.Abs(at - wing.At) < .004f && (!locked || wish < Gives * 2)) return;
            if (Moves(door)) return;
            if (!locked) ByHand(door);
            wing.Goal = at;
            wing.HeldTill = Mathf.Max(wing.HeldTill, Time.time + .2f);
            Place(wing, Mathf.MoveTowards(wing.At, at, Time.deltaTime * 3.5f));
            float strain = locked ? Mathf.Max(0, (wish - most) * wing.Slide.magnitude) : 0;
            Pull(door, by, wing.Number, strain);
            if (told.TryGetValue(wing, out float last) && Time.unscaledTime < last + .05f) return;
            told[wing] = Time.unscaledTime;
            TellSlide(door, wing, true, strain);
        }

        // Host: one player alone cannot pull a locked door open. Two can.
        private void Pull(Leaves door, ulong by, int wing, float strain)
        {
            if (guest || door == null) return;
            if (strain < Strain) door.Pulls.Remove((by, wing)); else door.Pulls[(by, wing)] = Time.time;
        }

        private void Pullers(Leaves door)
        {
            if (door.Pulls.Count == 0) { door.PulledFor = 0; return; }
            foreach (var old in door.Pulls.Where(p => Time.time > p.Value + 1).Select(p => p.Key).ToArray()) door.Pulls.Remove(old);
            if (!door.Door.IsLocked || !Whole(door) || door.Pulls.Keys.Select(p => p.Item1).Distinct().Count() < 2) { door.PulledFor = 0; return; }
            door.PulledFor += Time.deltaTime;
            if (door.PulledFor < Together) return;
            door.PulledFor = 0;
            door.Pulls.Clear();
            Forced++;
            Force(door);
        }

        private void Hands()
        {
            foreach (var pair in held.ToArray())
            {
                var hand = pair.Key;
                var (wing, offset) = pair.Value;
                if (!hand || !wing || wing.Fallen || hand.HoldingInteractable != wing.Handle || DoorSmash.Is(wing.Door)) { if (hand) held.Remove(hand); else held.Clear(); continue; }
                var palm = Palm(hand);
                var spread = palm - wing.Handle.transform.position;
                if (Vector3.ProjectOnPlane(spread, wing.transform.parent.TransformVector(wing.Slide)).magnitude > 1.1f) { hand.ForceDrop(); continue; }
                Drag(Of(wing.Door), wing, Along(wing, palm) - offset, session?.LocalId ?? 0);
            }
            foreach (var door in All)
            {
                if (!door.Door) continue;
                if (!guest)
                {
                    Pullers(door);
                    if (door.NoButton && door.WaitingUntil > Time.time && door.NextBash <= Time.time) TryBash(door);
                }
                bool moves = Moves(door);
                if (moves && !door.Moved && door.Wings.Length > 0 && door.Door is DoorSlidingPhysical) Unblock(door.Door);
                door.Moved = moves;
                if (door.Manual && !door.Passable && moves) { door.Manual = false; foreach (var wing in door.Wings) if (wing) wing.At = wing.Goal = door.Door.IsNotOpen ? 0 : 1; }
                if (!door.Manual && !door.Passable) continue;
                if (!guest && !door.Passable) PushBack(door);
                foreach (var wing in door.Wings)
                    if (wing && !wing.Fallen && !held.Values.Any(h => h.Wing == wing) && Mathf.Abs(wing.At - wing.Goal) > .0005f)
                        // News comes twenty times a second. In between it glides, and does not stop and go.
                        Place(wing, Time.time < wing.HeldTill ? Mathf.MoveTowards(Mathf.Lerp(wing.At, wing.Goal, 1 - Mathf.Exp(-20 * Time.deltaTime)), wing.Goal, Time.deltaTime * .1f)
                            : Mathf.MoveTowards(wing.At, wing.Goal, Time.deltaTime * PushSpeed / Mathf.Max(.2f, wing.Slide.magnitude)));
                if (!guest && !door.Passable) Weigh(door);
            }
            Crash();
        }

        // Host: whether the game should count it as open.
        private void Weigh(Leaves door)
        {
            float wide = door.Wings.Sum(w => w && !w.Fallen ? w.At * w.Slide.magnitude : 0), all = door.Wings.Sum(w => w && !w.Fallen ? w.Slide.magnitude : 0);
            bool open = door.Door.IsOpen, want = wide > Mathf.Min(Room, all * .6f) - (open ? .1f : 0);
            if (want != open && !door.Door.Animating) { door.Door.autoClose = false; Keep(door, () => door.Door.SetOpenInstantly(want)); }
            if (held.Values.Any(h => h.Wing.Door == door.Door) || door.Wings.Any(w => w && Time.time < w.HeldTill) || door.Wings.Any(w => !w || !w.Fallen && (w.Goal is > .004f and < .97f || w.At is > .004f and < .97f))) return;
            // All the way open or shut: the game has it back, as long as its wings agree.
            if (door.Wings.Where(w => !w.Fallen).Select(w => w.At > .5f).Distinct().Count() > 1) return;
            // Opened by hand: it is on its way back.
            if (want && door.Rest == 0) return;
            Keep(door, () => door.Door.SetOpenInstantly(want));
            foreach (var wing in door.Wings) Place(wing, wing.Goal = want ? 1 : 0);
            door.Manual = false;
            TellFree(door, want);
        }

        // ---- The button

        private static bool ButtonHit(DoorControlButton __instance, in Footlong.Ballistics.HitSummary __0)
        {
            var doors = Active;
            if (doors == null || !doors.On || doors.Of(__instance.door) is not { } door) return true;
            doors.Prepare(door);
            if (!door.Button || door.Wings.Length == 0 || !doors.Whole(door)) return MayPress(__instance);
            // Guest rounds are replayed on the host. Never turn a local hit into a Press.
            if (!doors.guest && !door.NoButton && __0.Hits.Length > 0 && __0.TotalEnergy > 0)
                doors.LoseButton(door, __instance.transform.position);
            return false;
        }

        internal void LoseButton(Leaves door, Vector3 at)
        {
            if (door.NoButton || !door.Button) return;
            DropButton(door, at, true);
            TellButton(door, at);
        }

        private static byte[] zap;
        private static byte[] ShortCircuit()
        {
            var samples = new float[Rate / 3];
            var noise = new System.Random(82);
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / Rate;
                float arc = Mathf.Sin(6.283185f * (2300 - 3200 * t) * t);
                float burst = Mathf.Exp(-14 * t) + (t > .095f ? .65f * Mathf.Exp(-25 * (t - .095f)) : 0);
                samples[i] = burst * (.36f * Mathf.Sign(arc) + .55f * (float)(2 * noise.NextDouble() - 1));
            }
            return GameSound.Pcm(samples);
        }

        private void DropButton(Leaves door, Vector3 at, bool seen)
        {
            door.NoButton = true;
            var controls = door.Controls.Append(door.Button).Where(b => b).Distinct().ToArray();
            if (seen)
            {
                var struck = controls.OrderBy(b => (b.transform.position - at).sqrMagnitude).First();
                var place = new GameObject("Door short circuit");
                place.transform.position = struck.transform.position;
                Object.Destroy(place, 2);
                GameSound.Play(zap ??= ShortCircuit(), Rate, 1, place.transform, 1);
                var sparks = place.AddComponent<ParticleSystem>();
                sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = sparks.main;
                main.loop = false;
                main.gravityModifier = 1.4f;
                main.maxParticles = 24;
                var emission = sparks.emission;
                emission.enabled = false;
                var render = sparks.GetComponent<ParticleSystemRenderer>();
                var source = struck.GetComponentInChildren<ParticleSystemRenderer>(true);
                if (source) render.sharedMaterial = source.sharedMaterial;
                render.renderMode = ParticleSystemRenderMode.Stretch;
                render.velocityScale = .035f;
                render.lengthScale = 1;
                sparks.Play();
                for (int i = 0; i < 24; i++)
                    sparks.Emit(new ParticleSystem.EmitParams { startColor = i % 2 == 0 ? Color.white : Color.cyan,
                        startSize = .015f, startLifetime = UnityEngine.Random.Range(.08f, .35f),
                        velocity = UnityEngine.Random.insideUnitSphere * 4 + Vector3.up }, 1);
                if (!guest) Noise(place.transform.position, 14);
            }
            foreach (var button in controls)
            {
                foreach (var shape in button.GetComponentsInChildren<Collider>(true)) shape.enabled = false;
                foreach (var look in button.GetComponentsInChildren<MeshRenderer>(true)) look.forceRenderingOff = true;
            }
            Debug.Log($"[Doors] {door.Door.name} lost {controls.Length} controls.");
        }

        internal static bool MayPress(DoorControlButton __instance) => Active == null || !Active.On ||
            !__instance.door || Active.Of(__instance.door) is not { NoButton: true };

        // Native navigation and raid bots both call AgentOpen while waiting at the link.
        private static bool AgentOpens(Door __instance)
        {
            var doors = Active;
            if (doors == null || !doors.On || doors.Of(__instance) is not { NoButton: true } door) return true;
            if (!doors.guest && !__instance.IsOpen && doors.Whole(door))
                door.WaitingUntil = Time.time + 2.1f;
            return false;
        }

        // The navigation link retries every two seconds. Only strike while a living
        // NPC is actually within reach. Its physics links can be detached from the AI root.
        private void TryBash(Leaves door)
        {
            door.NextBash = Time.time + .2f;
            var manager = Singleton<AIManager>.I;
            if (!manager || !Whole(door) || door.Door.IsOpen) { door.WaitingUntil = 0; return; }
            var center = door.Door.transform.position + Vector3.up;
            foreach (var npc in manager.sosigs)
            {
                if (!npc || !npc.isActiveAndEnabled || npc.Dead || !npc.body || !npc.body.FullyInControl) continue;
                var torso = npc.body.links[2].transform;
                var delta = center - torso.position;
                if (delta.sqrMagnitude > 4 || Mathf.Abs(delta.y) > 1.1f) continue;
                var way = delta.normalized;
                if (torso.TryGetComponent<Rigidbody>(out var chest) && !chest.isKinematic)
                    chest.AddForce(way * 1.8f, ForceMode.VelocityChange);
                var wing = door.Wings.Where(w => w && !w.Fallen)
                    .OrderBy(w => (w.transform.TransformPoint(w.Frame.sharedMesh.bounds.center) - torso.position).sqrMagnitude).FirstOrDefault();
                Bash(door, wing, way);
                return;
            }
        }

        private void Bash(Leaves door, Wing wing, Vector3 way)
        {
            if (!wing) return;
            door.NextBash = Time.time + .85f;
            var at = door.Door.transform.position + Vector3.up;
            Crack(at, false, 3);
            Noise(at, 24);
            Tell(Say(Bashed, to => to.Write((ushort)door.Index)));
            HitFrame(door, wing, 2800, way);
            Debug.Log($"[Doors] NPC struck {door.Door.name} at {Time.time:F2}, frame damage {wing.FrameHurt:F0} J.");
        }

        // The button works from wherever somebody has left the door.
        private static void Opens(Door __instance) => Back(__instance, true);
        private static bool Closes(Door __instance)
        {
            if (Passable(__instance)) return false;
            Back(__instance, false);
            return true;
        }

        private static void Back(Door it, bool open)
        {
            var doors = Active;
            if (doors == null || !(doors.Of(it) is { Manual: true } door) || door.Passable) return;
            foreach (var pair in doors.held.ToArray()) if (pair.Value.Wing.Door == it) pair.Key.ForceDrop();
            door.Manual = false;
            // It has to be the other way around first, or the game sees nothing to do.
            if (!it.IsNotOpen == open) Keep(door, () => it.SetOpenInstantly(!open));
            foreach (var wing in door.Wings) wing.Goal = wing.At = open ? 1 : 0;
            if (!doors.guest) doors.TellFree(door, open);
        }

        // What the host says of a door does not move one that somebody has slid.
        private static bool Sets(Door __instance, bool value)
        {
            var doors = Active;
            if (doors == null || !(doors.Of(__instance) is { } door) || !door.Manual && !door.Passable) return true;
            if (door.Passable) return false;
            if (!doors.guest) { Back(__instance, value); return true; }
            if (__instance.IsOpen != value) Keep(door, () => __instance.SetOpenInstantly(value));
            return false;
        }

        // ---- Things and people that hit it

        private void Bump(Wing wing, Collision hit)
        {
            if (!On || hit.contactCount == 0) return;
            float speed = hit.relativeVelocity.magnitude;
            if (speed < 2.5f) return;
            var hand = hit.rigidbody ? hit.rigidbody.GetComponent<HandCollider>() : null;
            var item = hit.rigidbody ? hit.rigidbody.GetComponent<Interactable>() : null;
            if (!hand && !item) return;
            var at = hit.GetContact(0).point;
            float weight = hand ? 1.2f : Mathf.Clamp(hit.rigidbody.mass, .2f, 8);
            // An arm behind it is worth more than the thing alone.
            float energy = .5f * weight * speed * speed * (hand || item.IsBeingHeld ? 6 : 1);
            if (energy < 12) return;
            // The solid copies of what others hold are not theirs to swing here. Their own PC tells of it.
            if (hit.rigidbody.gameObject.layer == 10) return;
            // Orient the relative velocity into the struck surface. Contact normals
            // on the receiving panel point away from the incoming object.
            var way = hit.relativeVelocity;
            if (Vector3.Dot(way, hit.GetContact(0).normal) < 0) way = -way;
            if (Vector3.Dot(way, wing.Panel.position + Vector3.up - at) < 0 && Mathf.Abs(Vector3.Dot(way.normalized, wing.Panel.TransformDirection(wing.Shape.Out.MultiplyVector(Vector3.forward)))) < .3f) return;
            if (guest) TellHit(wing, at, energy, way); else Hit(wing, at, energy, way, physical: true);
        }

        // Whoever is fast enough goes through, on their own legs or thrown. The hit is worked out before the wall of the door stops them.
        private void Crash()
        {
            var player = Singleton<Player>.I;
            if (!player || Time.unscaledTime < crashedAt + .3f) return;
            var pace = Vector3.ProjectOnPlane(player.CharacterController.Velocity, Vector3.up);
            if (pace.magnitude < CrashSpeed) return;
            var feet = player.CharacterController.transform.position;
            if (!(Ahead(feet, pace, .45f + pace.magnitude * .06f) is { } door)) return;
            crashedAt = Time.unscaledTime;
            Ram(door, feet + Vector3.up, pace, true);
        }

        // A shut door in the way of somebody who moves like this.
        internal Leaves Ahead(Vector3 feet, Vector3 pace, float reach)
        {
            foreach (var door in All)
            {
                if (!door.Door || door.Passable || !Whole(door) || door.Door.IsFullyOpen) continue;
                var gap = door.Door.transform.position - feet;
                if (Mathf.Abs(gap.y) > 1.5f || gap.sqrMagnitude > 9) continue;
                var through = DoorSmash.Through(door.Door);
                float slant = Vector3.Dot(pace.normalized, through);
                if (Mathf.Abs(slant) < .5f) continue;
                float far = Vector3.Dot(gap, through) / slant;
                if (far < -.1f || far > reach) continue;
                var spot = feet + pace.normalized * far + Vector3.up * 1.1f;
                if (door.Wings.Any(w => Touches(w, spot))) return door;
            }
            return null;
        }

        // Project the runner's chest onto the panel plane. Its width can span the
        // seam even though the center point lies on only one panel.
        private static bool Touches(Wing wing, Vector3 spot)
        {
            if (!wing || wing.Fallen) return false;
            var local = wing.Local(spot);
            var bounds = wing.Shape.Whole;
            var player = Singleton<Player>.I;
            float radius = player ? player.CharacterController.Motor.Capsule.radius : .26f;
            var width = wing.transform.TransformVector(wing.Shape.Out.MultiplyVector(Vector3.right)).magnitude;
            return local.y >= bounds.yMin && local.y <= bounds.yMax &&
                Mathf.Abs(local.x - Mathf.Clamp(local.x, bounds.xMin, bounds.xMax)) * width <= radius;
        }

        internal void Ram(Leaves door, Vector3 at, Vector3 pace, bool mine)
        {
            var through = DoorSmash.Through(door.Door);
            float speed = Vector3.Dot(through, pace);
            if (pace.magnitude < CrashSpeed || Mathf.Abs(speed) < pace.magnitude * .5f || !Whole(door)) return;
            var spot = at + pace * (Vector3.Dot(door.Door.transform.position - at, through) / speed);
            var struck = door.Wings.Where(w => Touches(w, spot)).ToArray();
            if (struck.Length == 0) return;
            Crashed++;
            if (guest && mine) TellCrash(door, at, pace);
            if (DoorSmash.Breakable(door.Door))
            {
                Debug.Log($"[Doors] Somebody hits {struck.Length} panels of {door.Door.name} at {pace.magnitude:F1} m/s.");
                foreach (var wing in struck) Detach(door, wing, pace);
            }
            else if (!guest)
                foreach (var wing in struck) HitFrame(door, wing, 40 * pace.sqrMagnitude, pace);
        }
    }
}
