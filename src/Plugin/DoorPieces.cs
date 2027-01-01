using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.AI;
using Footlong.Ballistics;
using Footlong.Content;
using Footlong.PROcclusion;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // Doors that fall whole, have breakable tinted glass, and can be slid by hand. In raids, and in normal levels when the
    // host has switched it on. The host decides what breaks. Every PC lets its own pieces fly.
    internal sealed partial class DoorPieces : IDisposable
    {
        // Preserve the old armor ratio. Each panel takes damage independently.
        private const float ArmorFactor = 4.5f, LockHolds = 2, GlassHolds = 15;
        internal const float FrameStrength = 80000;
        private const float PhysicalResistance = 10, MinGlassImpact = 40;
        private const float BlastReach = 5, BlastForce = 9000;
        // Further away the glass is frosted again, and the game need not draw the rooms behind it.
        internal const float ClearWithin = 30;
        private const int MostDebris = 220;

        internal sealed class Wing : MonoBehaviour
        {
            internal DoorPieces Owner;
            internal Door Door;
            internal int Index, Number;
            internal DoorShape Shape;
            internal bool[] Gone;
            internal float[] Hurt;
            internal int Lost;
            internal bool Split, Fallen, Armored, Changed;
            internal MeshFilter Frame, Pane;
            internal MeshRenderer PaneLook;
            internal Material[] Frosted;
            internal bool Clear;
            internal BoxCollider[] Boxes;
            internal GameObject GlassPart, Barrier;
            internal Collider[] Barriers;
            internal Collider[] Solids;
            internal Rigidbody Body;
            internal Vector3 Start, Slide;
            internal Mesh GlassLook;
            // By hand: where it is now, and where it should be.
            internal float At, Goal, FrameHurt;
            internal Rigidbody FallenFrame;
            internal Transform Panel => FallenFrame ? Frame.transform : transform;
            internal bool SentRest;
            internal uint LastPose;
            internal float LastPush;
            // Until when another player counts as holding it, and the newest that each of them said of it.
            internal float HeldTill, LeftAt;
            internal readonly Dictionary<ulong, uint> Slid = new Dictionary<ulong, uint>();
            internal Interactable Handle;
            internal GameObject HandleLook;

            private void OnDestroy() { if (GlassLook) Destroy(GlassLook); }

            internal bool There(int i) => !Gone[i];
            internal Vector3 World(DoorShape.Cut cut) => Panel.TransformPoint(Shape.Out.MultiplyPoint3x4(new Vector3(cut.Middle.x, cut.Middle.y, (cut.Low + cut.High) / 2)));
            internal Vector2 Local(Vector3 world) => Shape.In.MultiplyPoint3x4(Panel.InverseTransformPoint(world));
            // Somebody swings something at it, or throws it.
            private void OnCollisionEnter(Collision hit) => Owner?.Bump(this, hit);
        }

        internal sealed class Leaves
        {
            internal Door Door;
            internal int Index;
            internal Wing[] Wings = Array.Empty<Wing>();
            // The game does not move it while it stands where somebody has slid it.
            internal bool Manual, Passable, NoButton, Counted, Moved;
            // Where it pushes back to when nobody holds it: shut, or open if it was opened the usual way.
            internal int Rest;
            internal float NextPush;
            internal float NextBash, WaitingUntil;
            internal DoorControlButton[] Controls = Array.Empty<DoorControlButton>();
            internal int PlateHits;
            internal DoorControlButton Button;
            internal PROcclusionPortal Portal;
            internal readonly Dictionary<(ulong, int), float> Pulls = new Dictionary<(ulong, int), float>();
            internal float PulledFor;
        }

        internal static DoorPieces Active;
        internal static int Broke, Shards, Shown;
        internal bool On { get; private set; }
        internal readonly Leaves[] All;
        private readonly Dictionary<Door, Leaves> of = new Dictionary<Door, Leaves>();
        private static readonly Dictionary<Mesh, DoorShape> shapes = new Dictionary<Mesh, DoorShape>();
        private static readonly Dictionary<SurfaceMaterial, Wing> surfaces = new Dictionary<SurfaceMaterial, Wing>();
        private static readonly HashSet<Collider> glass = new HashSet<Collider>();
        private static SurfaceMaterialDef glassDef, metalDef, armorDef;
        private readonly Dictionary<Material, Material> panes = new Dictionary<Material, Material>();
        private Material pattern;
        private readonly List<(Wing Wing, Vector3 At, float Energy, Vector3 Way, bool Physical)> hits = new();
        private readonly List<(Rigidbody Body, bool Glass)> debris = new List<(Rigidbody, bool)>();
        private bool guest;
        internal void SwitchSession(PoseSession next, bool asGuest)
        {
            players.Clear();
            foreach (var frame in frames) { frame.LastPose = 0; frame.SentRest = false; }
            frameTime = 0;
            session = next;
            guest = asGuest;
            BodyWalls.Gate = asGuest ? null : Gate;
        }
        private readonly Action<Door> forced;
        private int prepared;
        private float portalsAt;
        private PROcclusionPortal[] portals;
        private static Harmony patch;

        internal DoorPieces(IReadOnlyList<Door> doors, PoseSession session, bool guest, bool on, Action<Door> forced)
        {
            this.guest = guest;
            this.forced = forced;
            this.session = session;
            All = new Leaves[doors.Count];
            for (int i = 0; i < All.Length; i++)
            {
                All[i] = new Leaves { Door = doors[i], Index = i };
                if (doors[i]) of[doors[i]] = All[i];
            }
            Active = this;
            surfaces.Clear();
            glass.Clear();
            foreach (var old in shapes.Where(s => !s.Key).ToArray()) { old.Value.Drop(); shapes.Remove(old.Key); }
            BreakIn.Start();
            portals = null;
            BodyWalls.Gate = guest ? null : Gate;
            Patch();
            DoorSmash.Burst = Burst;
            DoorSmash.Glass = c => glass.Contains(c);
            DoorSmash.Lacking = Passable;
            if (on) Turn(true);
        }

        private void Turn(bool on)
        {
            if (On == on) return;
            On = on;
            prepared = 0;
            Debug.Log($"[Doors] Breakable windows: {on}, {All.Length} doors.");
        }

        internal Leaves Of(Door door) => door && of.TryGetValue(door, out var it) ? it : null;
        // One that has lost a whole wing stays open.
        internal static bool Passable(Door door) => Active != null && Active.Of(door) is { Passable: true };
        internal static bool Moved(Door door) => Active != null && Active.Of(door) is { } it && (it.Manual || it.Passable);

        // ---- Getting a door ready

        private void Prepare(Leaves door)
        {
            if (door.Counted || !door.Door) return;
            door.Counted = true;
            if (DoorSmash.Is(door.Door)) return;
            var wings = new List<Wing>();
            int number = 0;
            foreach (var (panel, slide) in Panels(door.Door))
            {
                try { if (Ready(door, panel, slide, number) is { } wing) wings.Add(wing); }
                catch (Exception error) { Debug.LogWarning($"[Doors] {door.Door.name}/{panel.name} stays whole. {error.Message}"); }
                number++;
            }
            door.Wings = wings.ToArray();
            door.Button = AccessTools.FieldRefAccess<Door, DoorControlButton>("controlButton")(door.Door);
            door.Button ??= door.Controls.FirstOrDefault();
            float near = 1.2f;
            portals ??= Object.FindObjectsByType<PROcclusionPortal>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var portal in portals)
            {
                if (!portal) continue;
                var gap = portal.transform.position - door.Door.transform.position;
                float far = Vector3.ProjectOnPlane(gap, Vector3.up).magnitude;
                if (Mathf.Abs(gap.y) < 3 && far < near) { near = far; door.Portal = portal; }
            }
            if (wings.Count > 0 && door.Door is DoorSlidingPhysical) Unblock(door.Door);
        }

        private static IEnumerable<(Transform Panel, Vector3 Slide)> Panels(Door door)
        {
            if (!(AccessTools.Field(door.GetType(), "panels")?.GetValue(door) is Array panels)) yield break;
            foreach (object panel in panels)
            {
                var type = panel.GetType();
                var part = AccessTools.Field(type, "transform")?.GetValue(panel) as Component ?? AccessTools.Field(type, "rigidbody")?.GetValue(panel) as Component;
                if (part) yield return (part.transform, (Vector3)AccessTools.Field(type, "slideOffset").GetValue(panel));
            }
        }

        private Wing Ready(Leaves door, Transform panel, Vector3 slide, int number)
        {
            var frame = panel.GetComponent<MeshFilter>();
            var box = panel.GetComponent<BoxCollider>();
            if (!frame || !frame.sharedMesh || !box) return null;
            var pane = panel.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(m => m != frame && m.sharedMesh && m.name.IndexOf("Window", StringComparison.OrdinalIgnoreCase) >= 0);
            if (!shapes.TryGetValue(frame.sharedMesh, out var shape)) shapes[frame.sharedMesh] = shape = new DoorShape(panel, frame, pane, new Bounds(box.center, box.size));
            var wing = panel.gameObject.AddComponent<Wing>();
            wing.Owner = this; wing.Door = door.Door; wing.Index = door.Index; wing.Number = number; wing.Shape = shape;
            wing.Gone = new bool[shape.Cuts.Length]; wing.Hurt = new float[shape.Cuts.Length];
            wing.Frame = frame; wing.Pane = pane; wing.Body = panel.GetComponent<Rigidbody>();
            wing.Armored = frame.sharedMesh.name.IndexOf("Armored", StringComparison.OrdinalIgnoreCase) >= 0;
            if (shape.LinedFrame) frame.sharedMesh = shape.LinedFrame;
            wing.Slide = slide;
            // The physical ones are at zero when shut. The others remember where they were.
            wing.Start = wing.Body ? Vector3.zero : panel.localPosition - (door.Door.IsOpen ? slide : Vector3.zero);
            wing.At = wing.Goal = door.Door.IsOpen ? 1 : 0;
            Definitions();
            var surface = panel.GetComponent<SurfaceMaterial>();
            if (!surface) surface = panel.gameObject.AddComponent<SurfaceMaterial>();
            wing.Boxes = new[] { box };
            if (shape.Window is { } hole)
            {
                var whole = shape.Whole;
                var parts = new[]
                {
                    Rect.MinMaxRect(whole.xMin, whole.yMin, hole.xMin, whole.yMax), Rect.MinMaxRect(hole.xMax, whole.yMin, whole.xMax, whole.yMax),
                    Rect.MinMaxRect(hole.xMin, whole.yMin, hole.xMax, hole.yMin), Rect.MinMaxRect(hole.xMin, hole.yMax, hole.xMax, whole.yMax)
                };
                wing.Boxes = parts.Select((p, i) => Fit(i == 0 ? box : panel.gameObject.AddComponent<BoxCollider>(), shape, p, shape.Low, shape.High)).ToArray();
                foreach (var part in wing.Boxes) { part.sharedMaterial = box.sharedMaterial; part.enabled = box.enabled; }
                wing.GlassPart = new GameObject("Co-op door glass");
                wing.GlassPart.transform.SetParent(panel, false);
                var sheet = Fit(wing.GlassPart.AddComponent<BoxCollider>(), shape, hole, shape.PaneLow, shape.PaneHigh);
                GlassCollision(sheet);
                wing.Barrier = new GameObject("Window body barrier") { layer = LayerMask.NameToLayer("PlayerBarrier") };
                wing.Barrier.transform.SetParent(wing.GlassPart.transform, false);
                Barrier(Fit(wing.Barrier.AddComponent<BoxCollider>(), shape, hole, shape.PaneLow, shape.PaneHigh));
                var face = wing.GlassPart.AddComponent<SurfaceMaterial>();
                if (glassDef) face.Def = glassDef;
                surfaces[face] = wing;
                wing.PaneLook = pane.GetComponent<MeshRenderer>();
                wing.Frosted = wing.PaneLook.sharedMaterials;
            }
            if (wing.Armored ? armorDef : metalDef) surface.Def = wing.Armored ? armorDef : metalDef;
            surfaces[surface] = wing;
            foreach (var part in wing.GetComponentsInChildren<Collider>(true)) Pass(part);
            AddHandle(wing);
            return wing;
        }

        // Keep the glass out of the opaque Environment sight mask. Override the
        // default collision matrix for solid contacts on the actual ballistic shape.
        private static void GlassCollision(Collider shape)
        {
            shape.layerOverridePriority = 1;
            shape.includeLayers = LayerMask.GetMask("Default", "DefaultNoSelfCollide", "PlayerBody");
            Pass(shape);
            glass.Add(shape);
        }

        // The motor queries PlayerBarrier but skips Default. The barrier only
        // participates in casts. Bullet and rigidbody hits use the original glass.
        private static void Barrier(Collider shape)
        {
            shape.excludeLayers = ~0;
            shape.layerOverridePriority = 2;
            glass.Add(shape);
        }

        private static BoxCollider Fit(BoxCollider box, DoorShape shape, Rect area, float low, float high)
        {
            box.center = shape.Out.MultiplyPoint3x4(new Vector3(area.center.x, area.center.y, (low + high) / 2));
            var size = shape.Out.MultiplyVector(new Vector3(area.width, area.height, high - low));
            box.size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
            return box;
        }

        // Rifles go through a door and lose some of their force. Pistols stay in it. Glass hardly slows anything.
        private static void Definitions()
        {
            if (metalDef && glassDef && armorDef) return;
            var all = Resources.FindObjectsOfTypeAll<SurfaceMaterialDef>();
            var field = AccessTools.Field(typeof(SurfaceMaterialDef), "_ballisticMaterial");
            if (!metalDef && all.FirstOrDefault(d => d.name == "MildSteel_5mm") is { } sheet)
            {
                metalDef = Object.Instantiate(sheet);
                metalDef.name = "Co-op door metal";
                metalDef.hideFlags = HideFlags.HideAndDontSave;
                var steel = (BallisticMaterial)field.GetValue(metalDef);
                // The game takes a shape for a hollow shell: a bullet goes through this twice.
                steel.Thickness = .0035f;
                field.SetValue(metalDef, steel);
            }
            armorDef = all.FirstOrDefault(d => d.name == "ArmorSteel500_12_7mm");
            var pattern = all.FirstOrDefault(d => d.name == "SafetyGlass_Solid");
            if (!pattern) { Debug.LogWarning("[Doors] The game has no glass."); return; }
            glassDef = Object.Instantiate(pattern);
            glassDef.name = "Co-op door glass";
            glassDef.hideFlags = HideFlags.HideAndDontSave;
            var stuff = (BallisticMaterial)field.GetValue(glassDef);
            stuff.PenetrationEnergyPerCm3 = 40; stuff.Density = 2500; stuff.Thickness = .006f; stuff.MinRicochetAngle = 88; stuff.InternalRoughness = 0;
            field.SetValue(glassDef, stuff);
            // A hole would hang in the air when the piece is gone.
            AccessTools.Field(typeof(SurfaceMaterialDef), "_bulletHole").SetValue(glassDef, null);
            Debug.Log($"[Doors] Bullets meet {metalDef?.name}, {armorDef?.name} and {glassDef.name}.");
        }

        // The game lets a door slide into its walls by telling the two not to touch. New shapes have to be told as well.
        private static void Unblock(Door door)
        {
            var type = typeof(DoorSlidingPhysical);
            var mask = (LayerMask)AccessTools.Field(type, "ignoreCollisionsMask").GetValue(door);
            float reach = (float)AccessTools.Field(type, "ignoreCollisionsRadius").GetValue(door);
            // Its own frame as well. The button on a wing sticks out and catches on it.
            var home = door.transform;
            while (home.parent && home.parent.GetComponentsInChildren<Door>(true).Length == 1) home = home.parent;
            var walls = Physics.OverlapSphere(door.transform.position, reach, mask).Concat(home.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger && !c.GetComponentInParent<Wing>(true))).ToArray();
            foreach (object panel in (Array)AccessTools.Field(type, "panels").GetValue(door))
                AccessTools.Method(panel.GetType(), "IgnoreCollisions").Invoke(panel, new object[] { walls });
        }

        // Broken pieces lie somewhere else on every PC. None of them may stop a door here that opens for the others.
        private static void Pass(Collider shape) => shape.excludeLayers |= 1 << loose;

        // What lies still is only something to look at, and costs nothing any more.
        private float restAt;
        private void Rest()
        {
            if (Time.time < restAt) return;
            restAt = Time.time + .5f;
            for (int i = debris.Count - 1; i >= 0; i--)
            {
                var body = debris[i].Body;
                if (!body) { debris.RemoveAt(i); continue; }
                if (body.isKinematic || !body.TryGetComponent<Piece>(out var piece)) continue;
                bool old = Time.time > piece.Since + 8;
                if (!old && !body.IsSleeping()) continue;
                // Down a shaft.
                if (old && body.linearVelocity.sqrMagnitude > 4) { Object.Destroy(body.gameObject); debris.RemoveAt(i); continue; }
                body.isKinematic = true;
                body.detectCollisions = false;
            }
        }

        private Material ClearGlass(Material original)
        {
            if (!original) return null;
            if (panes.TryGetValue(original, out var cached)) return cached;
            if (!pattern) pattern = Resources.FindObjectsOfTypeAll<Material>().Where(m => m && m.shader && m.renderQueue >= 3000 && m.shader.name == "Universal Render Pipeline/Unlit").OrderBy(m => m.name.StartsWith("dropShadow", StringComparison.Ordinal) ? 0 : 1).FirstOrDefault();
            if (!pattern) return null;
            var clear = new Material(pattern) { name = "Co-op tinted glass", hideFlags = HideFlags.HideAndDontSave };
            // The frosted shader stores the diamond wire and tint in RGB, smoothness in alpha.
            const string source = "_TintSmoothnessMap";
            var map = original.HasProperty(source) ? original.GetTexture(source) : null;
            var texture = map ? WindowTexture(map) : Texture2D.whiteTexture;
            // The frosted shader repeats the wire across the surface before sampling.
            var repeat = new Vector2(20, 16);
            Color tint = original.HasProperty("_Tint") ? original.GetColor("_Tint") : Color.white;
            tint.a = map && texture != Texture2D.grayTexture ? 1 : .28f;
            if (!map) tint *= new Color(.32f, .37f, .35f);
            foreach (string key in clear.GetTexturePropertyNames())
            {
                if (key != "_BaseMap" && key != "_MainTex") { clear.SetTexture(key, null); continue; }
                clear.SetTexture(key, texture);
                clear.SetTextureScale(key, map ? Vector2.Scale(original.GetTextureScale(source), repeat) : Vector2.one);
                clear.SetTextureOffset(key, map ? original.GetTextureOffset(source) : Vector2.zero);
            }
            foreach (string key in new[] { "_BaseColor", "_Color" }) if (clear.HasProperty(key)) clear.SetColor(key, tint);
            panes[original] = clear;
            return clear;
        }

        private readonly Dictionary<Texture, Texture2D> windowTextures = new Dictionary<Texture, Texture2D>();
        private Texture2D WindowTexture(Texture source)
        {
            if (windowTextures.TryGetValue(source, out var cached)) return cached;
            // Imported textures aren't CPU readable. Convert once per shared pattern.
            int width = Mathf.Min(512, source.width), height = Mathf.Min(512, source.height);
            var previous = RenderTexture.active;
            var buffer = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var result = new Texture2D(width, height, TextureFormat.RGBA32, true) { name = "Co-op window wire", wrapMode = source.wrapMode };
            try
            {
                Graphics.Blit(source, buffer);
                RenderTexture.active = buffer;
                result.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                var pixels = result.GetPixels32();
                int peak = pixels.Max(c => c.g);
                int low = pixels.Min(c => c.g);
                float scale = 66f / Mathf.Max(1, peak);
                for (int i = 0; i < pixels.Length; i++)
                {
                    var p = pixels[i];
                    float pane = peak == low ? 1 : Mathf.InverseLerp(low, peak, p.g);
                    pixels[i] = new Color32((byte)Mathf.Min(255, p.r * scale * .82f), (byte)(p.g * scale),
                        (byte)Mathf.Min(255, p.b * scale * .65f), (byte)Mathf.Lerp(245, 92, pane));
                }
                result.SetPixels32(pixels);
                result.Apply(true, true);
                windowTextures[source] = result;
                return result;
            }
            catch (Exception e)
            {
                Object.Destroy(result);
                Debug.LogWarning($"[Doors] Window texture unavailable: {e.Message}");
                return windowTextures[source] = Texture2D.grayTexture;
            }
            finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(buffer); }
        }

        // ---- What is hit

        private static void Patch()
        {
            if (patch != null) return;
            patch = new Harmony("lionmanofgod.coop.doorpieces");
            foreach (var method in AccessTools.GetDeclaredMethods(typeof(SurfaceMaterial)))
                if (method.Name == "OnHit" || method.Name.EndsWith(".OnHit", StringComparison.Ordinal))
                    patch.Patch(method, postfix: new HarmonyMethod(typeof(DoorPieces), nameof(Surface)));
            patch.Patch(AccessTools.Method(typeof(DoorControlButton), nameof(DoorControlButton.OnHit)), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(ButtonHit)));
            patch.Patch(AccessTools.Method(typeof(DoorControlButton), nameof(DoorControlButton.Press)), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(MayPress)));
            patch.Patch(AccessTools.Method(typeof(DoorControlButton), "DoAction"), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(MayPress)));
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.AgentOpen)), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(AgentOpens)) { priority = Priority.First });
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.Open)), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(Opens)));
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.Close)), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(Closes)));
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.SetOpen)), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(Sets)));
        }

        // The bullets are still being worked out here, so nothing may change yet.
        private static void Surface(SurfaceMaterial __instance, in HitSummary __0)
        {
            var doors = Active;
            if (doors == null || !doors.On || __0.Hits.Length == 0) return;
            if (!surfaces.TryGetValue(__instance, out var wing))
            {
                if (__instance.TryGetComponent<FramePlate>(out var plate) && plate.Frame)
                    plate.Strike(__0.Hits[0].Hit.point, __0.AverageVelocity, __0.TotalEnergy);
                return;
            }
            if (doors.guest || !wing || wing.Owner != doors) return;
            for (int i = 0; i < __0.Hits.Length; i++)
            {
                var hit = __0.Hits[i];
                float energy = .5f * hit.Mass * hit.Velocity.sqrMagnitude;
                if (energy > 0 && !float.IsInfinity(energy)) doors.Hit(wing, hit.Hit.point, energy, hit.Velocity);
            }
        }

        internal void Hit(Wing wing, Vector3 at, float energy, Vector3 way, bool physical = false)
        {
            if (On && !guest && wing && energy > 0 && !float.IsInfinity(energy)) hits.Add((wing, at, energy, way, physical));
        }

        private readonly HashSet<Wing> pendingDamage = new();

        private void HitFrame(Leaves door, Wing wing, float energy, Vector3 way)
        {
            if (wing.Fallen || !Whole(door) || !(energy > 0) || float.IsInfinity(energy)) return;
            wing.FrameHurt += energy / (wing.Armored ? ArmorFactor : 1) / (door.Door.IsLocked ? LockHolds : 1);
            if (session != null && !guest) pendingDamage.Add(wing);
            if (wing.FrameHurt < FrameStrength) return;
            if (door.Door.IsLocked) Force(door);
            Detach(door, wing, way);
        }

        private bool Whole(Leaves door) => door.Door && !DoorSmash.Is(door.Door) && (DoorSmash.Spared == null || !DoorSmash.Spared(door.Door));

        // Host, once a picture: everything that hit since the last one.
        private void Settle()
        {
            if (hits.Count == 0) return;
            var lost = new Dictionary<Wing, (HashSet<int> Pieces, Vector3 Way, float Power)>();
            void Lose(Wing wing, int piece, Vector3 way, float power)
            {
                if (!lost.TryGetValue(wing, out var so)) so = (new HashSet<int>(), way, power);
                so.Pieces.Add(piece);
                lost[wing] = (so.Pieces, power >= so.Power ? way : so.Way, Mathf.Max(power, so.Power));
            }
            foreach (var (wing, at, energy, way, physical) in hits)
            {
                if (!wing || !(Of(wing.Door) is { } door) || !wing.Fallen && !Whole(door)) continue;
                var spot = wing.Local(at);
                if (!(wing.Shape.Window is { } window && window.Contains(spot)))
                {
                    HitFrame(door, wing, energy, way);
                    continue;
                }
                int piece = wing.Shape.At(spot, wing.There, true);
                if (piece < 0 || DoorShape.Away(wing.Shape.Cuts[piece], spot) > .002f) continue;
                if (physical && energy < MinGlassImpact) continue;
                Hurt(piece, physical ? energy / PhysicalResistance : energy, 0);

                void Hurt(int i, float force, int round)
                {
                    var cut = wing.Shape.Cuts[i];
                    if (wing.Hurt[i] >= GlassHolds) return;
                    wing.Hurt[i] += force;
                    if (wing.Hurt[i] >= GlassHolds) Lose(wing, i, way, energy);
                    if (round < 3 && force > 900)
                        foreach (int n in cut.Near)
                            if (wing.There(n) && wing.Shape.Cuts[n].Glass) Hurt(n, force * .45f, round + 1);
                }
            }
            hits.Clear();
            foreach (var pair in lost)
            {
                var wing = pair.Key;
                var door = Of(wing.Door);
                var gone = (bool[])wing.Gone.Clone();
                foreach (int i in pair.Value.Pieces) gone[i] = true;
                foreach (int i in wing.Shape.Loose(gone)) if (wing.Shape.Cuts[i].Glass) pair.Value.Pieces.Add(i);
                Fell(door, wing, pair.Value.Pieces.ToArray(), pair.Value.Way, pair.Value.Power, true);
                TellLost(wing, pair.Value.Pieces, pair.Value.Way, pair.Value.Power);
            }
        }

        // Every PC: these pieces are gone.
        private void Fell(Leaves door, Wing wing, int[] pieces, Vector3 way, float power, bool seen)
        {
            if (!wing || !wing.GlassPart) return;
            pieces = pieces.Where(i => i >= 0 && i < wing.Gone.Length && wing.Shape.Cuts[i].Glass && wing.There(i)).Distinct().ToArray();
            if (pieces.Length == 0) return;
            Split(wing);
            foreach (int i in pieces) { wing.Gone[i] = true; wing.Solids[i].enabled = wing.Barriers[i].enabled = false; }
            wing.Lost += pieces.Length;
            wing.Changed = true;
            Broke += pieces.Length;
            if (seen) Fly(wing, pieces.Select(i => wing.Shape.Cuts[i]).ToList(), way, power);
            if (!guest) Noise(wing.World(wing.Shape.Cuts[pieces[0]]), 30);
        }

        // Only replace the sheet. The frame keeps its original mesh and ballistic surfaces.
        private void Split(Wing wing)
        {
            if (wing.Split) return;
            wing.Split = true;
            var shape = wing.Shape;
            var sheet = wing.GlassPart.GetComponent<BoxCollider>();
            wing.Solids = new Collider[shape.Cuts.Length];
            wing.Barriers = new Collider[shape.Cuts.Length];
            for (int i = shape.MetalParts; i < shape.Cuts.Length; i++)
            {
                var solid = wing.GlassPart.AddComponent<MeshCollider>();
                solid.convex = true;
                solid.sharedMesh = shape.Solid(shape.Cuts[i]);
                solid.enabled = sheet.enabled;
                Pass(solid);
                wing.Solids[i] = solid;
                GlassCollision(solid);
                var barrier = wing.Barrier.AddComponent<MeshCollider>();
                barrier.convex = true;
                barrier.sharedMesh = solid.sharedMesh;
                barrier.enabled = solid.enabled;
                Barrier(barrier);
                wing.Barriers[i] = barrier;
            }
            sheet.enabled = wing.Barrier.GetComponent<BoxCollider>().enabled = false;
            if (!wing.Fallen && wing.Door is DoorSlidingPhysical) Unblock(wing.Door);
        }

        private static void Redraw(Wing wing)
        {
            wing.Changed = false;
            if (!wing.Pane) return;
            var old = wing.GlassLook;
            var left = Enumerable.Range(wing.Shape.MetalParts, wing.Shape.GlassParts).Where(wing.There);
            wing.Pane.sharedMesh = wing.GlassLook = wing.Shape.Look(left, wing.There, true);
            if (old) Object.Destroy(old);
        }

        // ---- Pieces that fly

        private void Fly(Wing wing, List<DoorShape.Cut> pieces, Vector3 way, float power)
        {
            if (pieces.Count == 0) return;
            way = way.sqrMagnitude > .001f ? way.normalized : wing.Door.transform.forward;
            float push = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0, power)) * .06f, .6f, 9);
            Crack(wing.World(pieces[0]), true, pieces.Count);
            int lumps = pieces.Count <= 10 ? pieces.Count : Mathf.Min(14, 6 + pieces.Count / 12);
            var seeds = pieces.OrderBy(_ => UnityEngine.Random.value).Take(lumps).ToArray();
            foreach (var lump in pieces.GroupBy(c => seeds.OrderBy(s => (s.Middle - c.Middle).sqrMagnitude).First()))
                Drop(wing, lump.ToArray(), way, push);
        }

        // The game's layer for mere effects: bullets, hands, players, enemies and items do not know it. Only floors and walls stop it.
        private const int loose = 1, ground = 3;
        private static void Litter(Rigidbody body)
        {
            body.excludeLayers = ~(1 << ground);
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.maxDepenetrationVelocity = 1.5f;
            body.sleepThreshold = .06f;
            body.angularDamping = .6f;
        }

        internal System.Action<Rigidbody, Wing> InspectShards;

        private void Drop(Wing wing, DoorShape.Cut[] cuts, Vector3 way, float push)
        {
            var shape = wing.Shape;
            var middle = shape.Out.MultiplyPoint3x4(new Vector3(cuts.Average(c => c.Middle.x), cuts.Average(c => c.Middle.y), (cuts[0].Low + cuts[0].High) / 2));
            var root = new GameObject("Co-op glass piece") { layer = loose };
            root.SetActive(false);
            root.transform.SetPositionAndRotation(wing.Panel.TransformPoint(middle), wing.Panel.rotation);
            root.transform.localScale = wing.Panel.lossyScale;
            var inside = new GameObject("Shape");
            inside.transform.SetParent(root.transform, false);
            inside.transform.localPosition = -middle;
            var own = new List<Mesh>();
            var mesh = shape.Look(cuts);
            own.Add(mesh);
            // Nothing but the floor meets it, so one plain box will do.
            var solid = root.AddComponent<BoxCollider>();
            solid.center = mesh.bounds.center - middle;
            solid.size = Vector3.Max(mesh.bounds.size * .9f, Vector3.one * .01f);
            inside.AddComponent<MeshFilter>().sharedMesh = mesh;
            var look = inside.AddComponent<MeshRenderer>();
            var from = wing.PaneLook;
            look.sharedMaterials = from.sharedMaterials;
            var body = root.AddComponent<Rigidbody>();
            float area = cuts.Sum(c => c.Area);
            body.mass = Mathf.Max(.05f, area * 15);
            Litter(body);
            root.AddComponent<Piece>().Own = own;
            root.SetActive(true);
            var normal = wing.Panel.TransformDirection(shape.Out.MultiplyVector(Vector3.forward)).normalized;
            if (Vector3.Dot(way, normal) < 0) normal = -normal;
            var scatter = Vector3.ProjectOnPlane(UnityEngine.Random.insideUnitSphere, normal) * .45f;
            var carry = wing.FallenFrame ? wing.FallenFrame.GetPointVelocity(root.transform.position) : Vector3.zero;
            body.position = root.transform.position += normal * .05f;
            body.linearVelocity = carry + way * (push * UnityEngine.Random.Range(.75f, 1.1f)) + scatter;
            if (InspectShards != null) InspectShards(body, wing);
            body.angularVelocity = UnityEngine.Random.insideUnitSphere * (2 + push);
            Track(body, true);
        }

        private void Track(Rigidbody body, bool isGlass)
        {
            Shards++;
            debris.Add((body, isGlass));
            if (debris.Count <= MostDebris) return;
            debris.RemoveAll(d => !d.Body);
            if (debris.Count <= MostDebris) return;
            int old = debris.FindIndex(d => d.Glass);
            if (old < 0) old = 0;
            Object.Destroy(debris[old].Body.gameObject);
            debris.RemoveAt(old);
        }

        internal int Lying => debris.Count(d => d.Body && (d.Body.isKinematic || d.Body.IsSleeping()));
        internal int Flying => debris.Count(d => d.Body && !d.Body.isKinematic && !d.Body.IsSleeping());

        private sealed class Piece : MonoBehaviour
        {
            internal List<Mesh> Own;
            internal float Since;
            private void Awake() => Since = Time.time;
            private void OnDestroy() { if (Own != null) foreach (var mesh in Own) if (mesh) Destroy(mesh); }
        }

        private sealed class FramePlate : MonoBehaviour
        {
            internal Rigidbody Frame;
            internal Leaves Door;
            internal void Strike(Vector3 point, Vector3 way, float energy)
            {
                if (!(energy > 0) || float.IsInfinity(energy)) return;
                Door.PlateHits++;
                Frame.WakeUp();
                Frame.AddForceAtPosition(way.normalized * Mathf.Min(45, Mathf.Sqrt(energy) * .7f), point, ForceMode.Impulse);
            }
        }

        private void Detach(Leaves door, Wing wing, Vector3 way, bool sound = true)
        {
            if (!wing || wing.Fallen) return;
            var normal = DoorSmash.Through(door.Door);
            if (Vector3.Dot(normal, way) < 0) normal = -normal;
            Burst(door.Door, wing.transform, normal);
            if (door.Wings.All(w => !w || w.Fallen))
            {
                door.Manual = false;
                DoorSmash.Break(door.Door, normal, sound);
            }
            else if (sound) DoorSmash.Crash(wing.FallenFrame.worldCenterOfMass);
        }

        private sealed class FallenContact : MonoBehaviour
        {
            internal Wing Wing;
            private void OnCollisionEnter(Collision hit)
            {
                if (Wing && Wing.Owner == Active) Wing.Owner.Bump(Wing, hit);
            }
        }

        // Native full-door breaks also call this once for each panel.
        private bool Burst(Door it, Transform panel, Vector3 way)
        {
            if (!On || !(Of(it) is { } door)) return false;
            Prepare(door);
            var w = door.Wings.FirstOrDefault(x => x && x.transform == panel);
            if (!w) return false;
            if (w.Fallen) return true;
            foreach (var pair in held.ToArray()) if (pair.Value.Wing == w && pair.Key) pair.Key.ForceDrop();
            Handle(w, false);
            w.Fallen = true;
            w.HeldTill = 0;
            var root = new GameObject("Co-op fallen door");
            root.transform.SetPositionAndRotation(panel.TransformPoint(w.Frame.sharedMesh.bounds.center), it.transform.rotation);
            var part = new GameObject("Frame", typeof(MeshFilter), typeof(MeshRenderer)) { layer = panel.gameObject.layer };
            part.transform.SetPositionAndRotation(panel.position, panel.rotation);
            part.transform.localScale = panel.lossyScale;
            part.transform.SetParent(root.transform, true);
            var from = w.Frame.GetComponent<MeshRenderer>();
            var paint = part.GetComponent<MeshRenderer>();
            paint.sharedMaterials = from.sharedMaterials;
            var block = new MaterialPropertyBlock();
            from.GetPropertyBlock(block);
            paint.SetPropertyBlock(block);
            var mesh = w.Frame.sharedMesh;
            w.Frame = part.GetComponent<MeshFilter>();
            w.Frame.sharedMesh = mesh;
            var material = part.AddComponent<SurfaceMaterial>();
            material.Def = w.GetComponent<SurfaceMaterial>().Def;
            var plate = part.AddComponent<FramePlate>();
            foreach (var box in w.Boxes)
            {
                var solid = part.AddComponent<BoxCollider>();
                solid.center = box.center;
                solid.size = box.size;
                solid.sharedMaterial = box.sharedMaterial;
                Pass(solid);
            }
            if (w.GlassPart)
            {
                w.GlassPart.transform.SetParent(part.transform, false);
                var pane = new GameObject("Window", typeof(MeshFilter), typeof(MeshRenderer));
                pane.transform.SetPositionAndRotation(w.Pane.transform.position, w.Pane.transform.rotation);
                pane.transform.localScale = w.Pane.transform.lossyScale;
                pane.transform.SetParent(part.transform, true);
                pane.GetComponent<MeshFilter>().sharedMesh = w.Pane.sharedMesh;
                pane.GetComponent<MeshRenderer>().sharedMaterials = w.PaneLook.sharedMaterials;
                w.Pane = pane.GetComponent<MeshFilter>();
                w.PaneLook = pane.GetComponent<MeshRenderer>();
            }
            // Leave the original transform for the game's sliding motor and its sibling.
            foreach (var box in w.Boxes) box.enabled = false;
            from.forceRenderingOff = true;
            foreach (var look in panel.GetComponentsInChildren<MeshRenderer>(true)) look.forceRenderingOff = true;
            var body = w.FallenFrame = root.AddComponent<Rigidbody>();
            root.AddComponent<FallenContact>().Wing = w;
            body.mass = Mathf.Max(1, w.Shape.Whole.width * w.Shape.Whole.height * (w.Armored ? 95 : 45));
            plate.Frame = body;
            plate.Door = door;
            frames.Add(w);
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.maxDepenetrationVelocity = 2;
            body.sleepThreshold = .04f;
            body.angularDamping = .55f;
            body.position += way * .35f;
            body.linearVelocity = way * 8 + Vector3.up;
            body.angularVelocity = Vector3.Cross(Vector3.up, way) * 3;
            return true;
        }

        internal void Blast(Vector3 at, Object source)
        {
            if (!On || guest || source is not (FragExplosion or ForceExplosion)) return;
            foreach (var door in All)
            {
                foreach (var wing in door.Wings)
                {
                    if (!wing || wing.Fallen || (wing.transform.position + Vector3.up - at).sqrMagnitude > (BlastReach + 3) * (BlastReach + 3)) continue;
                    float best = BlastReach;
                    Vector3 point = default;
                    for (int i = 0; i < wing.Gone.Length; i++)
                    {
                        if (wing.Gone[i]) continue;
                        var spot = wing.World(wing.Shape.Cuts[i]);
                        float far = (spot - at).magnitude;
                        if (far >= BlastReach) continue;
                        if (wing.Shape.Cuts[i].Glass) Hit(wing, spot, BlastForce * Mathf.Pow(1 - far / BlastReach, 2), spot - at);
                        else if (far < best) { best = far; point = spot; }
                    }
                    if (best < BlastReach) Hit(wing, point, best < 3 ? FrameStrength : FrameStrength / 2, point - at);
                }
            }
        }

        // The game puts the wings where it thinks they belong. They stay where they are.
        private static void Keep(Leaves door, Action change)
        {
            change();
            foreach (var wing in door.Wings) if (wing) Place(wing, wing.At);
        }

        private static void Place(Wing wing, float at)
        {
            if (wing.Fallen) return;
            wing.At = at;
            var spot = wing.Start + wing.Slide * at;
            if ((wing.transform.localPosition - spot).sqrMagnitude < 1e-10f) return;
            wing.transform.localPosition = spot;
            if (wing.Body) wing.Body.position = wing.transform.position;
        }

        private void Force(Leaves door)
        {
            if (guest || !door.Door) return;
            Debug.Log($"[Doors] {door.Door.name} was forced.");
            door.Door.SetLocked(false);
            forced?.Invoke(door.Door);
            TellAlarm(door);
        }

        // ---- Every picture

        internal void Tick(long now)
        {
            if (session != null) Talk(now);
            BreakIn.Tick();
            if (!On) return;
            for (int n = 0; n < 4 && prepared < All.Length; n++, prepared++)
            {
                Prepare(All[prepared]);
                if (prepared == All.Length - 1) Debug.Log($"[Doors] Ready: {All.Sum(d => d.Wings.Length)} wings of {shapes.Count} kinds, {All.Count(d => d.Portal)} between rooms.");
            }
            foreach (var shape in shapes.Values) if (!shape.Ready) { shape.Cook(4); break; }
            if (!guest) Settle();
            Hands();
            Rest();
            foreach (var wing in pendingDamage)
                if (wing) Tell(Say(Damage, to => { to.Write((ushort)wing.Index); to.Write((byte)wing.Number); to.Write(wing.FrameHurt); }));
            pendingDamage.Clear();
            SyncFrames();
            foreach (var door in All) foreach (var wing in door.Wings) if (wing && wing.Changed) Redraw(wing);
            if (Time.unscaledTime < portalsAt) return;
            portalsAt = Time.unscaledTime + .2f;
            Look();
        }

        // Whether a door can be seen through, for the game's own drawing.
        private void Look()
        {
            var player = Singleton<Player>.I;
            if (!player) return;
            var eye = player.Head.position;
            Shown = 0;
            foreach (var door in All)
            {
                if (!door.Door || door.Wings.Length == 0) continue;
                bool near = !frost && (door.Door.transform.position - eye).sqrMagnitude < ClearWithin * ClearWithin, open = !door.Door.IsFullyClosed || door.Passable;
                foreach (var wing in door.Wings)
                {
                    if (!wing) continue;
                    if (wing.Fallen || wing.Lost > 0 || wing.At > .01f) open = true;
                    if (!wing.PaneLook || wing.Fallen) continue;
                    if (near) open = true;
                    if (wing.Clear == near) continue;
                    var material = near ? ClearGlass(wing.Frosted.FirstOrDefault()) : null;
                    if (near && !material) continue;
                    wing.PaneLook.sharedMaterials = near ? Enumerable.Repeat(material, wing.Frosted.Length).ToArray() : wing.Frosted;
                    wing.Clear = near;
                }
                if (open) Shown++;
                if (door.Portal && door.Door.blocksVisibility) door.Portal.closed = !open;
            }
        }

        public void Dispose()
        {
            if (Active != this) return;
            Active = null;
            DoorSmash.Burst = null;
            DoorSmash.Glass = null;
            DoorSmash.Lacking = null;
            surfaces.Clear();
            glass.Clear();
            foreach (var door in frames) if (door.FallenFrame) Object.Destroy(door.FallenFrame.gameObject);
            frames.Clear();
            foreach (var piece in debris) if (piece.Body) Object.Destroy(piece.Body.gameObject);
            BodyWalls.Gate = null;
            foreach (var material in panes.Values) if (material) Object.Destroy(material);
            panes.Clear();
            foreach (var texture in windowTextures.Values) if (texture && texture != Texture2D.grayTexture) Object.Destroy(texture);
            windowTextures.Clear();
            Silence();
        }

        // A dead body that flies at a door.
        private void Gate(Vector3 at, Vector3 speed)
        {
            if (!On || speed.sqrMagnitude < CrashSpeed * CrashSpeed) return;
            var flat = Vector3.ProjectOnPlane(speed, Vector3.up);
            if (flat.magnitude < CrashSpeed) return;
            foreach (var door in All)
            {
                if (!door.Door || (door.Door.transform.position - at).sqrMagnitude > 9) continue;
                if (Ahead(new Vector3(at.x, door.Door.transform.position.y, at.z), flat, .4f + flat.magnitude * .05f) is not { } hit) return;
                if (DoorSmash.Breakable(hit.Door)) Ram(hit, at, flat, false);
                return;
            }
        }

        private bool frost;
        internal void TrialFrost(bool on) { frost = on; portalsAt = 0; }

        // ---- Sounds

        private const int Rate = 24000;
        private static byte[] tinkle, clank, siren;
        private static float crackedAt;

        private static void Crack(Vector3 at, bool isGlass, int count)
        {
            if (Time.unscaledTime < crackedAt + .04f) return;
            crackedAt = Time.unscaledTime;
            tinkle ??= Tinkle();
            clank ??= Clank();
            var place = new GameObject("Door sound");
            place.transform.position = at;
            Object.Destroy(place, 3);
            GameSound.Play(isGlass ? tinkle : clank, Rate, 1, place.transform, Mathf.Clamp(.7f + count * .06f, .7f, 1.8f));
        }

        // Splinters: many short high tones, each at its own moment, over a sharp crack.
        private static byte[] Tinkle()
        {
            var samples = new float[(int)(Rate * .9f)];
            var dice = new System.Random(11);
            for (int n = 0; n < 26; n++)
            {
                int from = (int)(dice.NextDouble() * dice.NextDouble() * .55 * Rate);
                double pitch = 2600 + dice.NextDouble() * 6200, loud = .05 + .13 * dice.NextDouble(), fall = 18 + dice.NextDouble() * 40;
                for (int i = from; i < samples.Length; i++)
                {
                    double t = (double)(i - from) / Rate;
                    samples[i] += (float)(loud * System.Math.Exp(-fall * t) * (System.Math.Sin(2 * System.Math.PI * pitch * t) + .5 * System.Math.Sin(2 * System.Math.PI * pitch * 1.53 * t)));
                }
            }
            for (int i = 0; i < Rate / 8; i++) samples[i] += (float)(dice.NextDouble() * 2 - 1) * .55f * Mathf.Exp(-45f * i / Rate);
            return GameSound.Pcm(samples);
        }

        // Sheet metal: tones that do not fit together, and a dull knock.
        private static byte[] Clank()
        {
            var samples = new float[(int)(Rate * .8f)];
            var dice = new System.Random(3);
            double[] tones = { 187, 311, 463, 742, 1129, 1687, 2453 };
            for (int i = 0; i < samples.Length; i++)
            {
                double t = (double)i / Rate, sum = 0;
                for (int n = 0; n < tones.Length; n++) sum += System.Math.Sin(2 * System.Math.PI * tones[n] * t + n) * System.Math.Exp(-(5 + n * 2.6) * t) / (1 + n * .45);
                samples[i] = (float)System.Math.Tanh(.55 * sum + (dice.NextDouble() * 2 - 1) * .8 * System.Math.Exp(-60 * t)) * .8f;
            }
            return GameSound.Pcm(samples);
        }

        // Guards hear it with the game's ears, the bosses with ours.
        private static void Noise(Vector3 at, float reach)
        {
            Gunfire.Noise(at, reach);
            if (Singleton<AIManager>.I) Singleton<AIManager>.I.SoundEvent(at, AIAudio.SoundType.BulletImpact, 1, reach, AIManager.Team.Friendly);
        }
    }
}
