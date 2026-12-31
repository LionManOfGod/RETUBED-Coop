using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // The game's own enemy, to copy bodies, grips and stars from.
    internal static class Enemy
    {
        private static SosigBody body;
        internal static SosigBody Body
        {
            get
            {
                if (!body) body = Resources.FindObjectsOfTypeAll<SosigBody>()
                    .Where(b => b && b.links != null && b.links.Length == 4 && b.links.All(l => l && l.GetComponent<CapsuleCollider>()) && b.links.Skip(1).All(l => l.GetComponent<ConfigurableJoint>()))
                    .OrderBy(b => b.gameObject.scene.IsValid()).FirstOrDefault();
                return body;
            }
        }
    }

    // A downed player's body: the four parts of an enemy with their shapes, joints, weights and
    // sounds. The host simulates it. Everybody else moves the same parts along, so that things
    // lie on them there too.
    internal sealed class FallenBody
    {
        // What the parts of a living enemy weigh, from the hips to the head.
        private static readonly float[] Mass = { 10, 10, 30, 11 };
        // How quickly a hand moves the part it holds, without and with the strength effect.
        private const float Pull = 100, StrongPull = 500;
        // An enemy that goes limp gets a random twist of this many radians per second.
        private const float Twist = 8;

        private readonly GameObject root;
        private readonly Rigidbody[] parts = new Rigidbody[4];
        private readonly Collider[] shapes = new Collider[4];
        private readonly bool host;
        private readonly float eagerness, heldMass;
        internal long NextSend;
        internal readonly TrackedPose[] Links = new TrackedPose[4];
        internal static int Thuds;
        private const float Drag = 25;
        private bool slides;
        private int ground;
        internal static float Fastest;

        internal bool Alive => root;

        // Host: a body that falls from where its player stood, with their speed and the blow that felled them.
        internal FallenBody(TrackedPose head, int ground, Vector3 speed) : this(true)
        {
            this.ground = ground;
            var yaw = Quaternion.Euler(0, new Quaternion(head.Qx,head.Qy,head.Qz,head.Qw).eulerAngles.y, 0);
            var origin = new Vector3(head.X,head.Y,head.Z);
            float height = Physics.Raycast(origin, Vector3.down, out var floor, 2.2f, ground, QueryTriggerInteraction.Ignore)
                ? Mathf.Clamp(floor.distance,.4f,1.65f) : 1.65f;
            // Somebody who crouched starts bent forward, clear of the floor.
            var tilt = yaw * Quaternion.Euler(Mathf.Acos(Mathf.Clamp01((height-.3f)/1.2f))*Mathf.Rad2Deg,0,0);
            Set(i => (origin - Vector3.up*.12f - tilt*Vector3.up*(.4f*(3-i)), tilt));
            for (int i = 0; i < 4; i++) stood[i] = (origin - Vector3.up*.12f - tilt*Vector3.up*(.4f*(3-i)), tilt);
            for (int i = 0; i < 4; i++)
            {
                parts[i].linearVelocity = speed;
                if (i > 0) parts[i].AddTorque(UnityEngine.Random.onUnitSphere * Twist, ForceMode.VelocityChange);
            }
            // From standing, the head goes first and not straight down.
            parts[3].AddForce(yaw * Vector3.forward * .6f, ForceMode.VelocityChange);
            Read();
        }

        // Guest: follows what the host sends.
        internal FallenBody(TrackedPose[] links) : this(false)
        {
            Set(i => (At(links[i]), Turn(links[i])));
            Read();
        }

        private FallenBody(bool host)
        {
            this.host = host;
            var model = Enemy.Body;
            if (!model) throw new InvalidOperationException("There is no enemy to copy a body from.");
            root = new GameObject("Co-op fallen player");
            root.SetActive(false);
            for (int i = 0; i < 4; i++)
            {
                var link = model.links[i];
                var part = new GameObject("Co-op fallen part " + i) { layer = link.gameObject.layer };
                part.transform.SetParent(root.transform, false);
                part.transform.localPosition = Vector3.up * (.3f + .4f * i);
                var from = link.GetComponent<CapsuleCollider>();
                var shape = part.AddComponent<CapsuleCollider>();
                shape.radius = from.radius; shape.height = from.height; shape.direction = from.direction; shape.center = from.center;
                shape.sharedMaterial = from.sharedMaterial;
                shapes[i] = shape;
                if (link.TryGetComponent<SurfaceMaterial>(out var surface)) CopyFields(surface, part.AddComponent<SurfaceMaterial>());
                var weight = link.GetComponent<Rigidbody>();
                var body = parts[i] = part.AddComponent<Rigidbody>();
                body.mass = Mass[i];
                // The solid copies of what other players hold are where their real hands are, and
                // that can be right inside. Their blows reach the body as messages.
                body.excludeLayers = 1 << 10;
                body.maxDepenetrationVelocity = 2;
                body.linearDamping = weight.linearDamping;
                body.angularDamping = weight.angularDamping;
                body.maxAngularVelocity = weight.maxAngularVelocity;
                body.isKinematic = !host;
                if (host) body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                if (i == 0 || !host) continue;
                var joint = part.AddComponent<ConfigurableJoint>();
                joint.connectedBody = parts[i - 1];
                var pattern = link.GetComponent<ConfigurableJoint>();
                foreach (var property in typeof(ConfigurableJoint).GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(p =>
                    p.CanRead && p.CanWrite && typeof(Joint).IsAssignableFrom(p.DeclaringType) && !typeof(Object).IsAssignableFrom(p.PropertyType) && p.PropertyType != typeof(ArticulationBody)))
                    property.SetValue(joint, property.GetValue(pattern));
            }
            var throwable = model.links[2].GetComponent<Throwable>();
            eagerness = throwable ? throwable.responsiveness : 1;
            heldMass = 1;
            if (throwable)
            {
                if (((ExternalReference<HeldObjectMassDef>)AccessTools.Field(typeof(Throwable), "massWhenHeld").GetValue(throwable)).TryGetAsset(out var def) && def.Mass > 0) heldMass = def.Mass;
            }
            root.SetActive(true);
            if (host) BodyWalls.Watch(root, parts, parts[2], float.PositiveInfinity);
            Debug.Log($"[Fall] A body with an enemy's parts, eager={eagerness} held={heldMass}.");
        }

        private static void CopyFields<T>(T from, T to) where T : Component
        {
            foreach (var field in typeof(T).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                field.SetValue(to, field.GetValue(from));
        }

        private static Vector3 At(TrackedPose p) => new Vector3(p.X, p.Y, p.Z);
        private static Quaternion Turn(TrackedPose p) => new Quaternion(p.Qx, p.Qy, p.Qz, p.Qw);

        private void Set(Func<int, (Vector3, Quaternion)> place)
        {
            for (int i = 0; i < 4; i++)
            {
                var (at, turn) = place(i);
                parts[i].transform.SetPositionAndRotation(at, turn);
                parts[i].position = at;
                parts[i].rotation = turn;
                last[i] = at;
            }
            if (root.TryGetComponent<BodyWalls>(out var walls)) walls.Moved();
        }

        private void Read()
        {
            for (int i = 0; i < 4; i++)
            {
                var at = parts[i].position;
                var turn = parts[i].rotation;
                Links[i] = new TrackedPose(at.x,at.y,at.z,turn.x,turn.y,turn.z,turn.w);
            }
        }

        internal void Dispose()
        {
            if (root) Object.Destroy(root);
        }

        // Hands that carry or drag this body. Each holds the nearest part where it took hold.
        private sealed class Grip { internal int Part; internal Vector3 Offset, Target; internal Quaternion Turned, Turn; internal bool Lost, Strong; }
        private readonly Dictionary<(ulong By, Side Side), Grip> grips = new Dictionary<(ulong, Side), Grip>();
        internal int Held => grips.Values.Count(g => !g.Lost);
        internal bool Holds(ulong by, Side side) => grips.ContainsKey((by, side));

        private int Nearest(Vector3 at)
        {
            int part = 0;
            for (int i = 1; i < 4; i++) if ((parts[i].position - at).sqrMagnitude < (parts[part].position - at).sqrMagnitude) part = i;
            return part;
        }

        internal void Take(ulong by, Side side, TrackedPose hand)
        {
            int part = Nearest(At(hand));
            var back = Quaternion.Inverse(Turn(hand));
            grips[(by, side)] = new Grip { Part = part, Offset = back * (parts[part].position - At(hand)), Turned = back * parts[part].rotation,
                Target = parts[part].position, Turn = parts[part].rotation };
        }

        internal void Follow(ulong by, Side side, TrackedPose hand, bool strong)
        {
            var grip = grips[(by, side)];
            grip.Target = At(hand) + Turn(hand) * grip.Offset;
            grip.Turn = Turn(hand) * grip.Turned;
            grip.Strong = strong;
            // Something holds the body back. The hand has to let go and grab again.
            if ((parts[grip.Part].position - grip.Target).sqrMagnitude > Squad.Slip * Squad.Slip) grip.Lost = true;
        }

        internal void Keep(HashSet<(ulong, Side)> live)
        {
            foreach (var key in grips.Keys.Where(k => !live.Contains(k)).ToArray()) grips.Remove(key);
        }

        // Newton seconds at a point, on the part nearest to it.
        internal void Push(Vector3 at, Vector3 impulse)
        {
            parts[Nearest(at)].AddForceAtPosition(impulse, at, ForceMode.Impulse);
        }

        // The blow that fells somebody moves all of them, and the part it hit more.
        internal void Fell(Vector3 at, Vector3 impulse)
        {
            // A little upward, or the floor would hold them at once.
            foreach (var part in parts) part.AddForce((impulse + Vector3.up * (impulse.magnitude * .2f)) * (.75f / Mass.Sum()), ForceMode.VelocityChange);
            Push(at, impulse * .25f);
        }

        // All of them as fast as they were thrown, tumbling over backward.
        internal void Launch(Vector3 speed)
        {
            var over = Vector3.Cross(Vector3.up, speed).normalized * 5;
            var middle = Middle;
            slides = true;
            foreach (var part in parts)
            {
                part.linearVelocity = speed + Vector3.Cross(over, part.position - middle);
                part.angularVelocity = over;
            }
        }

        // Nobody could help somebody who lies in a pit. Back to where they stood.
        private readonly (Vector3 At, Quaternion Turn)[] stood = new (Vector3, Quaternion)[4];
        internal bool OutOfReach(int ground)
        {
            if (!host || !root || Middle.y > stood[0].At.y - 6 || Physics.Raycast(Middle, Vector3.down, 40, ground, QueryTriggerInteraction.Ignore)) return false;
            for (int i = 0; i < 4; i++)
            {
                parts[i].transform.SetPositionAndRotation(stood[i].At, stood[i].Turn);
                parts[i].position = stood[i].At;
                parts[i].rotation = stood[i].Turn;
                parts[i].linearVelocity = parts[i].angularVelocity = Vector3.zero;
            }
            if (root.TryGetComponent<BodyWalls>(out var walls)) walls.Moved();
            return true;
        }

        internal Vector3 Middle => (parts[1].position + parts[2].position) * .5f;

        // The way the game moves an enemy in a hand: straight for the hand, with a limit on how hard.
        internal void FixedUpdate(TrackedPose[] links)
        {
            if (!root) return;
            if (!host)
            {
                if (links == null) return;
                bool far = (parts[2].position - At(links[2])).sqrMagnitude > 4;
                for (int i = 0; i < 4; i++)
                    if (far) { parts[i].position = At(links[i]); parts[i].rotation = Turn(links[i]); last[i] = At(links[i]); }
                    else
                    {
                        parts[i].MovePosition(Vector3.Lerp(parts[i].position, At(links[i]), .4f));
                        parts[i].MoveRotation(Quaternion.Slerp(parts[i].rotation, Turn(links[i]), .4f));
                    }
                return;
            }
            float step = Time.fixedDeltaTime;
            bool any = Held > 0;
            // Their clothes would let a thrown body slide on for fifty meters. Whatever touches the floor drags.
            if (slides && !any)
                foreach (var part in parts)
                {
                    var flat = Vector3.ProjectOnPlane(part.linearVelocity, Vector3.up);
                    if (flat.sqrMagnitude < .01f || !Physics.Raycast(part.position, Vector3.down, .45f, ground, QueryTriggerInteraction.Ignore)) continue;
                    part.linearVelocity -= Vector3.ClampMagnitude(flat, Drag * step);
                }
            for (int i = 0; i < 4; i++) parts[i].mass = any ? heldMass : Mass[i];
            foreach (var grip in grips.Values)
            {
                if (grip.Lost) continue;
                var body = parts[grip.Part];
                float most = (grip.Strong ? StrongPull : Pull) * step;
                body.linearVelocity = Vector3.MoveTowards(body.linearVelocity, (grip.Target - body.position) * (eagerness / step), most);
                // Two hands on one part would only fight over how it turns.
                if (grips.Values.Count(g => !g.Lost && g.Part == grip.Part) > 1) continue;
                (grip.Turn * Quaternion.Inverse(body.rotation)).ToAngleAxis(out float angle, out var axis);
                if (angle > 180) angle -= 360;
                if (float.IsNaN(axis.x) || float.IsInfinity(axis.x)) continue;
                body.angularVelocity = Vector3.MoveTowards(body.angularVelocity, axis * (angle * Mathf.Deg2Rad * eagerness * eagerness / step), most);
            }
        }

        internal void Update()
        {
            if (!root) return;
            if (host) Read();
            Listen();
        }

        // A limp enemy lands without a sound of its own, so this is the game's dull blow on a body.
        // Every PC hears it from the motion it sees.
        private const float Quietest = 1.5f;
        private readonly Vector3[] last = new Vector3[4], pace = new Vector3[4];
        private readonly float[] quiet = new float[4];
        private static readonly Collider[] around = new Collider[16];
        private float heardAt;
        private void Listen()
        {
            float passed = Time.time - heardAt;
            if (passed < .05f) return;
            heardAt = Time.time;
            for (int i = 0; i < 4; i++)
            {
                var at = parts[i].position;
                var now = (at - last[i]) / passed;
                float lost = (pace[i] - now).magnitude;
                bool slower = pace[i].sqrMagnitude > now.sqrMagnitude;
                Fastest = Mathf.Max(Fastest, now.magnitude);
                last[i] = at;
                pace[i] = passed > .3f ? Vector3.zero : now;
                if (passed > .3f || !slower || lost < Quietest || Time.time < quiet[i]) continue;
                int count = Physics.OverlapSphereNonAlloc(at, .33f, around, 1 | 1 << 3, QueryTriggerInteraction.Ignore);
                var other = around.Take(count).FirstOrDefault(c => c && Array.IndexOf(shapes, c) < 0 && !c.GetComponentInParent<Player>());
                if (!other) continue;
                quiet[i] = Time.time + .25f;
                PresencePlugin.Thud(at, Mathf.Min(20, lost * 3), (byte)(lost > 4 ? 1 : 0));
                Thuds++;
            }
        }

        // A hand that carries the body passes through it, as it does with an enemy, and so do
        // the hands of whoever lies there.
        private readonly Dictionary<InteractionHand, float> passing = new Dictionary<InteractionHand, float>();
        internal void PassThrough(InteractionHand hand, bool through)
        {
            if (!hand || !root) return;
            bool was = passing.TryGetValue(hand, out float until);
            if (through) { passing[hand] = Time.time + .4f; if (!was) Ignore(hand, true); }
            else if (was && Time.time > until) { passing.Remove(hand); Ignore(hand, false); }
        }

        private void Ignore(InteractionHand hand, bool ignore)
        {
            if (!hand.collider) return;
            foreach (var c in hand.collider.GetComponentsInChildren<Collider>(true))
                foreach (var shape in shapes) Physics.IgnoreCollision(c, shape, ignore);
        }
    }
}
