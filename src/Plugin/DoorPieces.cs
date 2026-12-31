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
    // Doors that break piece by piece, have clear glass, and can be slid by hand. In raids, and in normal levels when the
    // host has switched it on. The host decides what breaks. Every PC lets its own pieces fly.
    internal sealed partial class DoorPieces : IDisposable
    {
        // In joules. A piece of metal takes about four rounds of 9 mm or two of a rifle.
        private const float MetalHolds = 2000, ArmorHolds = 9000, LockHolds = 2, GlassHolds = 15, ButtonHolds = 2500;
        // The rest of a wing falls when less than this is left of its metal.
        private const float Stands = .35f;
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
            internal GameObject MetalPart, GlassPart;
            internal Collider[] Solids;
            internal Rigidbody Body;
            internal Vector3 Start, Slide;
            internal Mesh FrameLook, GlassLook;
            // By hand: where it is now, and where it should be.
            internal float At, Goal;
            internal Interactable Handle;
            internal GameObject HandleLook;

            internal bool There(int i) => !Gone[i];
            internal Vector3 World(DoorShape.Cut cut) => transform.TransformPoint(Shape.Out.MultiplyPoint3x4(new Vector3(cut.Middle.x, cut.Middle.y, (cut.Low + cut.High) / 2)));
            internal Vector2 Local(Vector3 world) => Shape.In.MultiplyPoint3x4(transform.InverseTransformPoint(world));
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
            internal float ButtonHurt;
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
        private static Material clear;
        private readonly List<(Wing Wing, Vector3 At, float Energy, Vector3 Way)> hits = new List<(Wing, Vector3, float, Vector3)>();
        private readonly List<(Rigidbody Body, bool Glass)> debris = new List<(Rigidbody, bool)>();
        private readonly bool guest;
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
            Debug.Log($"[Doors] Piece by piece: {on}, {All.Length} doors.");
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
                wing.GlassPart = new GameObject("Co-op door glass") { layer = 0 };
                wing.GlassPart.transform.SetParent(panel, false);
                var sheet = Fit(wing.GlassPart.AddComponent<BoxCollider>(), shape, hole, shape.PaneLow, shape.PaneHigh);
                glass.Add(sheet);
                var face = wing.GlassPart.AddComponent<SurfaceMaterial>();
                if (glassDef) face.Def = glassDef;
                surfaces[face] = wing;
                wing.PaneLook = pane.GetComponent<MeshRenderer>();
                wing.Frosted = wing.PaneLook.sharedMaterials;
            }
            if (wing.Armored ? armorDef : metalDef) surface.Def = wing.Armored ? armorDef : metalDef;
            surfaces[surface] = wing;
            AddHandle(wing);
            return wing;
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

        private static Material ClearGlass()
        {
            if (clear) return clear;
            var pattern = Resources.FindObjectsOfTypeAll<Material>().Where(m => m && m.shader && m.renderQueue >= 3000 && m.shader.name == "Universal Render Pipeline/Unlit").OrderBy(m => m.name.StartsWith("dropShadow", StringComparison.Ordinal) ? 0 : 1).FirstOrDefault();
            if (!pattern) return null;
            clear = new Material(pattern) { name = "Co-op clear glass", hideFlags = HideFlags.HideAndDontSave };
            foreach (string map in clear.GetTexturePropertyNames()) clear.SetTexture(map, map == "_BaseMap" || map == "_MainTex" ? Texture2D.whiteTexture : null);
            foreach (string tint in new[] { "_BaseColor", "_Color" }) if (clear.HasProperty(tint)) clear.SetColor(tint, new Color(.55f, .75f, .8f, .13f));
            Debug.Log($"[Doors] Clear glass from {pattern.name}.");
            return clear;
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
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.AgentOpen)), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(AgentOpens)));
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.Open)), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(Opens)));
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.Close)), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(Closes)));
            patch.Patch(AccessTools.Method(typeof(Door), nameof(Door.SetOpen)), prefix: new HarmonyMethod(typeof(DoorPieces), nameof(Sets)));
        }

        // The bullets are still being worked out here, so nothing may change yet.
        private static void Surface(SurfaceMaterial __instance, in HitSummary __0)
        {
            var doors = Active;
            if (doors == null || !doors.On || doors.guest || __0.Hits.Length == 0 || !surfaces.TryGetValue(__instance, out var wing) || !wing || wing.Owner != doors) return;
            for (int i = 0; i < __0.Hits.Length; i++)
            {
                var hit = __0.Hits[i];
                float energy = .5f * hit.Mass * hit.Velocity.sqrMagnitude;
                if (energy > 0 && !float.IsInfinity(energy)) doors.hits.Add((wing, hit.Hit.point, energy, hit.Velocity));
            }
        }

        internal void Hit(Wing wing, Vector3 at, float energy, Vector3 way)
        {
            if (On && !guest && wing && energy > 0 && !float.IsNaN(energy)) hits.Add((wing, at, energy, way));
        }

        private float Holds(Leaves door, Wing wing, DoorShape.Cut cut) => cut.Glass ? GlassHolds :
            (wing.Armored ? ArmorHolds : MetalHolds) * cut.Area / .034f * (door.Door.IsLocked ? LockHolds : 1);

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
            foreach (var (wing, at, energy, way) in hits)
            {
                if (!wing || wing.Fallen || !(Of(wing.Door) is { } door) || !Whole(door)) continue;
                var spot = wing.Local(at);
                int piece = wing.Shape.At(spot, wing.There);
                if (piece < 0 || DoorShape.Away(wing.Shape.Cuts[piece], spot) > .12f) continue;
                Hurt(piece, energy, 0);

                void Hurt(int i, float force, int round)
                {
                    var cut = wing.Shape.Cuts[i];
                    float holds = Holds(door, wing, cut);
                    bool fell = wing.Hurt[i] < holds && wing.Hurt[i] + force >= holds;
                    wing.Hurt[i] += force;
                    if (fell) Lose(wing, i, way, energy);
                    // Metal bends what is beside it. Glass cracks on: the harder the hit, the further.
                    if (cut.Glass)
                    {
                        if (round < 3 && force > 900) foreach (int n in cut.Near) if (wing.There(n) && wing.Shape.Cuts[n].Glass && wing.Hurt[n] < GlassHolds) Hurt(n, force * .45f, round + 1);
                    }
                    else if (round == 0) foreach (int n in cut.Near) if (wing.There(n) && !wing.Shape.Cuts[n].Glass) Hurt(n, force * .2f, 1);
                }
            }
            hits.Clear();
            foreach (var pair in lost)
            {
                var wing = pair.Key;
                var door = Of(wing.Door);
                var gone = (bool[])wing.Gone.Clone();
                foreach (int i in pair.Value.Pieces) gone[i] = true;
                foreach (int i in wing.Shape.Loose(gone)) { pair.Value.Pieces.Add(i); gone[i] = true; }
                float left = 0, all = 0;
                for (int i = 0; i < gone.Length; i++) if (!wing.Shape.Cuts[i].Glass) { all += wing.Shape.Cuts[i].Area; if (!gone[i]) left += wing.Shape.Cuts[i].Area; }
                if (left < all * Stands) for (int i = 0; i < gone.Length; i++) if (!gone[i]) { pair.Value.Pieces.Add(i); gone[i] = true; }
                Fell(door, wing, pair.Value.Pieces.ToArray(), pair.Value.Way, pair.Value.Power, true);
                TellLost(wing, pair.Value.Pieces, pair.Value.Way, pair.Value.Power);
                if (door.Door.IsLocked && door.Wings.Sum(w => w.Lost) >= 6) Force(door);
            }
        }

        // Every PC: these pieces are gone.
        private void Fell(Leaves door, Wing wing, int[] pieces, Vector3 way, float power, bool seen)
        {
            pieces = pieces.Where(i => i < wing.Gone.Length && !wing.Gone[i]).ToArray();
            if (pieces.Length == 0) return;
            Split(wing);
            foreach (int i in pieces) { wing.Gone[i] = true; if (wing.Solids[i]) wing.Solids[i].enabled = false; }
            wing.Lost += pieces.Length;
            wing.Changed = true;
            Broke += pieces.Length;
            if (seen) Fly(wing, pieces, way, power);
            if (!guest) Noise(wing.World(wing.Shape.Cuts[pieces[0]]), pieces.Any(i => !wing.Shape.Cuts[i].Glass) ? 45 : 30);
            // The button hangs on the metal behind it.
            if (!door.NoButton && door.Button && door.Button.transform.IsChildOf(wing.transform) && pieces.Any(i => DoorShape.Away(wing.Shape.Cuts[i], wing.Local(ButtonAt(door))) < .02f)) DropButton(door, way, seen);
            if (wing.Gone.All(g => g)) { wing.Fallen = true; Handle(wing, false); if (!door.Passable) Pass(door); }
        }

        private void Split(Wing wing)
        {
            if (wing.Split) return;
            wing.Split = true;
            var shape = wing.Shape;
            wing.MetalPart = new GameObject("Co-op door metal") { layer = wing.gameObject.layer };
            wing.MetalPart.transform.SetParent(wing.transform, false);
            wing.Solids = new Collider[shape.Cuts.Length];
            bool on = wing.Boxes[0].enabled;
            foreach (bool isGlass in new[] { false, true })
            {
                var part = isGlass ? wing.GlassPart : wing.MetalPart;
                if (!part) continue;
                for (int i = 0; i < shape.Cuts.Length; i++)
                {
                    if (shape.Cuts[i].Glass != isGlass) continue;
                    var solid = part.AddComponent<MeshCollider>();
                    solid.convex = true;
                    solid.sharedMesh = shape.Solid(shape.Cuts[i]);
                    solid.enabled = on;
                    wing.Solids[i] = solid;
                    if (isGlass) glass.Add(solid);
                }
                var surface = part.GetComponent<SurfaceMaterial>();
                if (!surface) surface = part.AddComponent<SurfaceMaterial>();
                var def = isGlass ? glassDef : wing.Armored ? armorDef : metalDef;
                if (def) surface.Def = def;
                surfaces[surface] = wing;
            }
            foreach (var box in wing.Boxes) box.enabled = false;
            if (wing.GlassPart && wing.GlassPart.TryGetComponent<BoxCollider>(out var sheet)) sheet.enabled = false;
            if (wing.Door is DoorSlidingPhysical) Unblock(wing.Door);
        }

        private static void Redraw(Wing wing)
        {
            wing.Changed = false;
            var left = Enumerable.Range(0, wing.Gone.Length).Where(wing.There).ToArray();
            var old = wing.FrameLook;
            wing.Frame.sharedMesh = wing.FrameLook = wing.Shape.Look(left, wing.There, false);
            if (old) Object.Destroy(old);
            if (!wing.Pane) return;
            old = wing.GlassLook;
            wing.Pane.sharedMesh = wing.GlassLook = wing.Shape.Look(left, wing.There, true);
            if (old) Object.Destroy(old);
        }

        // ---- Pieces that fly

        private void Fly(Wing wing, int[] pieces, Vector3 way, float power)
        {
            way = way.sqrMagnitude > .001f ? way.normalized : wing.Door.transform.forward;
            float push = Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0, power)) * .06f, .6f, 9);
            foreach (bool isGlass in new[] { false, true })
            {
                var some = pieces.Where(i => wing.Shape.Cuts[i].Glass == isGlass).ToList();
                if (some.Count == 0) continue;
                Crack(wing.World(wing.Shape.Cuts[some[0]]), isGlass, some.Count);
                // Many at once stay together in lumps, or it would be hundreds of things in the air.
                int lumps = some.Count <= 10 ? some.Count : Mathf.Min(14, 6 + some.Count / 12);
                var seeds = some.OrderBy(_ => UnityEngine.Random.value).Take(lumps).ToArray();
                foreach (var lump in some.GroupBy(i => seeds.OrderBy(s => (wing.Shape.Cuts[s].Middle - wing.Shape.Cuts[i].Middle).sqrMagnitude).First()))
                    Drop(wing, lump.ToArray(), isGlass, way, push);
            }
        }

        // Where the game's own loose things are.
        private const int loose = 0;
        private void Drop(Wing wing, int[] lump, bool isGlass, Vector3 way, float push)
        {
            var shape = wing.Shape;
            var cuts = lump.Select(i => shape.Cuts[i]).ToArray();
            var middle = shape.Out.MultiplyPoint3x4(new Vector3(cuts.Average(c => c.Middle.x), cuts.Average(c => c.Middle.y), (cuts[0].Low + cuts[0].High) / 2));
            var root = new GameObject(isGlass ? "Co-op glass piece" : "Co-op door piece") { layer = loose };
            root.SetActive(false);
            root.transform.SetPositionAndRotation(wing.transform.TransformPoint(middle), wing.transform.rotation);
            root.transform.localScale = wing.transform.lossyScale;
            var inside = new GameObject("Shape") { layer = loose };
            inside.transform.SetParent(root.transform, false);
            inside.transform.localPosition = -middle;
            foreach (var cut in cuts)
            {
                var solid = inside.AddComponent<MeshCollider>();
                solid.convex = true;
                solid.sharedMesh = shape.Solid(cut);
            }
            var there = new HashSet<int>(lump);
            var mesh = shape.Look(lump, there.Contains, isGlass, shape.Out);
            inside.AddComponent<MeshFilter>().sharedMesh = mesh;
            var look = inside.AddComponent<MeshRenderer>();
            var from = isGlass ? wing.PaneLook : wing.Frame.GetComponent<MeshRenderer>();
            look.sharedMaterials = from.sharedMaterials;
            var surface = inside.AddComponent<SurfaceMaterial>();
            var def = isGlass ? glassDef : wing.Armored ? armorDef : metalDef;
            if (def) surface.Def = def;
            var body = root.AddComponent<Rigidbody>();
            float area = cuts.Sum(c => c.Area);
            body.mass = Mathf.Max(.05f, area * (isGlass ? 15 : wing.Armored ? 95 : 45));
            body.collisionDetectionMode = isGlass ? CollisionDetectionMode.ContinuousSpeculative : CollisionDetectionMode.ContinuousDynamic;
            body.maxDepenetrationVelocity = 1.5f;
            // It goes to sleep soon once it lies still, and wakes when something hits it.
            body.sleepThreshold = .06f;
            body.angularDamping = .6f;
            root.AddComponent<Piece>().Look = mesh;
            root.SetActive(true);
            body.position = root.transform.position += way * .05f;
            body.linearVelocity = way * (push * UnityEngine.Random.Range(.6f, 1.1f)) + UnityEngine.Random.insideUnitSphere * .5f;
            body.angularVelocity = UnityEngine.Random.insideUnitSphere * (2 + push);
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

        internal int Lying => debris.Count(d => d.Body && d.Body.IsSleeping());
        internal int Flying => debris.Count(d => d.Body && !d.Body.IsSleeping());

        private sealed class Piece : MonoBehaviour
        {
            internal Mesh Look;
            private void OnDestroy() { if (Look) Destroy(Look); }
        }

        // For whoever runs a door down: the wing goes in lumps and not as one board.
        private bool Burst(Door it, Transform panel, Vector3 way)
        {
            if (!On || !(Of(it) is { } door)) return false;
            Prepare(door);
            var wing = door.Wings.FirstOrDefault(w => w && w.transform == panel);
            if (!wing) return false;
            var left = Enumerable.Range(0, wing.Gone.Length).Where(wing.There).ToArray();
            if (left.Length > 0) Fly(wing, left, way, 9000);
            Handle(wing, false);
            for (int i = 0; i < wing.Gone.Length; i++) wing.Gone[i] = true;
            wing.Fallen = true;
            return true;
        }

        internal void Blast(Vector3 at, Object source)
        {
            if (!On || guest || source is not (FragExplosion or ForceExplosion)) return;
            foreach (var door in All)
                foreach (var wing in door.Wings)
                {
                    if (!wing || wing.Fallen || (wing.transform.position + Vector3.up - at).sqrMagnitude > (BlastReach + 3) * (BlastReach + 3)) continue;
                    for (int i = 0; i < wing.Gone.Length; i++)
                    {
                        if (wing.Gone[i]) continue;
                        var spot = wing.World(wing.Shape.Cuts[i]);
                        float far = (spot - at).magnitude;
                        if (far < BlastReach) hits.Add((wing, spot, BlastForce * (1 - far / BlastReach) * (1 - far / BlastReach), spot - at));
                    }
                }
        }

        // ---- A whole wing is gone: nothing keeps anybody from going through.

        private void Pass(Leaves door)
        {
            door.Passable = true;
            door.Door.autoClose = false;
            Keep(door, () => door.Door.SetOpenInstantly(true));
            if (guest) return;
            Debug.Log($"[Doors] {door.Door.name} has lost a wing.");
            if (door.Door.IsLocked) Force(door);
        }

        // The game puts the wings where it thinks they belong. They stay where they are.
        private static void Keep(Leaves door, Action change)
        {
            change();
            foreach (var wing in door.Wings) if (wing) Place(wing, wing.At);
        }

        private static void Place(Wing wing, float at)
        {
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
                    if (wing.Lost > 0 || wing.At > .01f) open = true;
                    if (!wing.PaneLook || wing.Fallen) continue;
                    if (near) open = true;
                    if (wing.Clear == near) continue;
                    var material = near ? ClearGlass() : null;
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
            foreach (var piece in debris) if (piece.Body) Object.Destroy(piece.Body.gameObject);
            BodyWalls.Gate = null;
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
