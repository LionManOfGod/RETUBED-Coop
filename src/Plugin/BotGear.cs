using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Hand = Footlong.Input.XRHand;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // What a bot looks like. Everybody builds it alone from the names that the host sends:
    // a player's gun with its magazine, two gloved hands on it and the squad's shirt.
    internal static class BotGear
    {
        internal sealed class Arm
        {
            internal ItemDef Gun, Mag;
            internal ItemRoundDef Round;
            internal int Capacity;
            // Taken from the gun, so it shoots in a bot's hands like in a player's.
            internal float Speed, Moa, Interval;
            // Seconds between two pulls of the trigger, for guns that fire one at a time. Zero for an automatic.
            internal Vector2 Pulls;
            internal FMODUnity.EventReference Shot;
        }

        // Milliseconds between two shots, measured by firing each gun with this magazine.
        private static Dictionary<string, float> rates;
        internal static float Interval(ItemDef gun)
        {
            if (rates == null)
            {
                rates = new Dictionary<string, float>();
                foreach (string line in System.Text.Encoding.UTF8.GetString(GuideShirt.Resource("rates.txt")).Split('\n'))
                {
                    var part = line.Trim().Split(' ');
                    if (part.Length == 2 && float.TryParse(part[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float ms)) rates[part[0]] = ms / 1000;
                }
            }
            return rates.TryGetValue(gun.name, out float found) ? found : .085f;
        }

        // The same sums as in FirearmBase.Fire.
        private static void Measure(Arm arm)
        {
            using (var handle = arm.Gun.Prefab.GetHandle())
            {
                var gun = handle.Object.GetComponentInChildren<FirearmBase>(true);
                var barrel = gun.GetBarrels()[0];
                var curve = arm.Round.VelMultCurve == null ? null : arm.Round.VelMultCurve.VelMultCurve;
                arm.Speed = arm.Round.BaseProjectileVelocity * (curve?.Evaluate(barrel.Length()) ?? 1);
                arm.Moa = Mathf.Max(0, barrel.inaccuracyMOA + arm.Round.InaccuracyMOA);
                if (AccessTools.Field(typeof(FirearmBase), "audio_shot").GetValue(gun) is ExternalReference<AudioProfileGunShot> sound && sound.TryGetAsset(out var profile))
                {
                    profile.LoadSampleData();
                    arm.Shot = profile.Shots;
                }
            }
            arm.Interval = Interval(arm.Gun);
        }

        // Once per game: everything that would stop the picture for a moment when the first bots come. One part for each
        // call, while the others are still loading. True once nothing is left.
        private static IEnumerator<bool> warming;
        internal static bool Warm(bool guest)
        {
            if (warming == null) warming = Parts(guest).GetEnumerator();
            try { return !warming.MoveNext(); }
            // Whoever needs it later says what is wrong.
            catch (Exception error) { Debug.LogWarning("[Bots] Could not prepare everything. " + error.Message); warming = Enumerable.Empty<bool>().GetEnumerator(); return true; }
        }
        private static IEnumerable<bool> Parts(bool guest)
        {
            // Reading the recordings from the disk.
            VoiceBank.Refresh(); yield return true;
            _ = Arms; yield return true;
            _ = Big; yield return true;
            _ = Plain; yield return true;
            if (!guest) { RaidBots.Bombs(); yield return true; }
            if (!GuideShirt.Worn) yield break;
            for (int kind = 0; kind < RaidBots.Kinds; kind++)
                for (int number = 1; number <= (kind == 0 ? RaidBots.StyleOf(kind).Most : 1); number++)
                    if (RaidBots.StyleOf(kind).Shirt != null) { Shirt(kind, number); yield return true; }
            Debug.Log("[Bots] Everything for the squads is ready.");
        }

        private static List<Arm> arms;
        // Fully automatic player guns with a frangible round, the simplest first.
        internal static List<Arm> Arms => arms ??= Find();
        private static List<Arm> big;
        // The same guns with the biggest magazine there is, forty rounds or more. Several that are joined together do not count.
        internal static List<Arm> Big => big ??= Find(40, 250);
        private static ItemDef Thing(string name) => ItemDb.GetAllItems().FirstOrDefault(i => i && i.name == name);
        // Brass knuckles, one that says BEAT and one that says MEAT.
        internal static bool IsFist(ItemDef item) => item && item.name.StartsWith("BrassKnuckles_", StringComparison.Ordinal);
        private static Arm fist;
        internal static Arm Fist => fist ??= new Arm { Gun = Thing("BrassKnuckles_Beat") ?? throw new InvalidOperationException("The game has no brass knuckles anymore.") };
        private static ItemDef otherFist;
        internal static ItemDef OtherFist => otherFist ? otherFist : otherFist = Thing("BrassKnuckles_Meat");
        private static List<Arm> plain;
        // Plain guns with the cheapest ordinary round there is for them, one shot at a time.
        // The Timmies pull and pump as fast as a quick hand can, always. The rifle is the Sniper's.
        internal static List<Arm> Plain => plain ??= FindPlain();
        private static List<Arm> FindPlain()
        {
            var found = new List<Arm>();
            var all = ItemDb.GetAllItems();
            foreach (var (name, load, box, pulls) in new[]
            {
                ("G17Gen3", "Round_9x19mm_FMJ_115gr", "GPistol_9mm_17rd_Magazine", new Vector2(.15f, .15f)),
                ("Model37_Stakeout", "Round_12GA_1_75_No4Buck", null, new Vector2(.5f, .5f)),
                ("HPoint380", "Round_380ACP_FMJ_95gr", "HPoint380_Magazine_8rd", new Vector2(.18f, .18f)),
                ("PPC", "Round_32ACP_FMJ_71gr", "PPC_Magazine", new Vector2(.15f, .15f)),
                ("M24A2", "Round_762x51mm_FMJ_M118LR", "Magazine_M24A2", new Vector2(2, 3)),
            })
            {
                ItemDef Named(string wanted) => all.FirstOrDefault(i => i && i.name == wanted);
                var gun = Named(name);
                var round = Named(load);
                var mag = box == null ? null : Named(box);
                if (!gun || !round || box != null && !mag) { Debug.LogWarning($"[Bots] The game has no {name} with {load} anymore."); continue; }
                var shot = round.GetProperty<ItemRoundDef>();
                // A tube holds as many as fit one behind the other.
                int holds = mag ? (int)mag.GetProperty<ItemRoundContainerDef>().Capacity : Mathf.Clamp((int)(gun.GetProperty<ItemFirearmDef>().Capacity / Mathf.Max(1, shot.LoadedLength)), 1, 8);
                var arm = new Arm { Gun = gun, Mag = mag, Round = shot, Capacity = holds, Pulls = pulls };
                Measure(arm);
                found.Add(arm);
            }
            Debug.Log("[Bots] Plain guns: " + string.Join(", ", found.Select(a => FormattableString.Invariant($"{a.Gun.name} {a.Capacity} {a.Round.Item.name} speed={a.Speed:F0} moa={a.Moa:F1} pellets={a.Round.NumProjectiles}"))));
            return found;
        }
        private static List<Arm> Find(int least = 15, int most = 50)
        {
            var found = new List<Arm>();
            var mags = ItemDb.GetAllItems().Where(i => i.TryGetProperty<ItemRoundContainerDef>(out _)).ToArray();
            foreach (var item in ItemDb.GetAllItems())
            {
                int rank = GearRanks.Tier(item.RefId.RefId);
                if (rank == 0 || !item.TryGetProperty<ItemFirearmDef>(out var gun) || gun.FiringModes?.Contains(TagFirearmFiringMode.FullAuto) != true ||
                    gun.RoundTypes == null || gun.RoundTypes.Length == 0 || gun.CompatibleContainers == null) continue;
                var round = gun.RoundTypes.Select(Frangible).FirstOrDefault(r => r);
                if (!round || !round.ProjectileDef) continue;
                var mag = mags.Where(m => m.GetProperty<ItemRoundContainerDef>() is var box && gun.CompatibleContainers.Contains(box.Type) &&
                        box.CompatibleRoundTypes.Contains(round.ParentType) && box.Capacity >= least && box.Capacity <= most && !m.name.Contains("Coupled") && !m.name.Contains("Pentamag"))
                    .OrderBy(m => least > 15 ? -m.GetProperty<ItemRoundContainerDef>().Capacity : Mathf.Abs(m.GetProperty<ItemRoundContainerDef>().Capacity - 30)).ThenBy(m => m.RefId.RefId, StringComparer.Ordinal).FirstOrDefault();
                if (mag) found.Add(new Arm { Gun = item, Mag = mag, Round = round, Capacity = (int)mag.GetProperty<ItemRoundContainerDef>().Capacity });
            }
            found = found.OrderBy(a => GearRanks.Tier(a.Gun.RefId.RefId)).ThenBy(a => a.Gun.RefId.RefId, StringComparer.Ordinal).ToList();
            foreach (var arm in found) Measure(arm);
            Debug.Log($"[Bots] Guns from {least} rounds: " + string.Join(", ", found.Select(a => $"{a.Gun.name}/{a.Mag.name} {a.Capacity}/{a.Round.Item.name}")));
            return found;
        }

        // The same gun with the best ordinary round up to this tier. The lists have the weakest one, which hardly gets
        // through a vest.
        private static readonly Dictionary<(Arm, int), Arm> loaded = new Dictionary<(Arm, int), Arm>();
        internal static Arm Loaded(Arm arm, int tier)
        {
            // The plain guns have theirs already.
            if (arm.Round == null || ((byte)arm.Round.Properties & RaidLoot.Frangible) == 0) return arm;
            if (loaded.TryGetValue((arm, tier), out var ready)) return ready;
            bool Odd(string name) => new[] { "Tracer", "FMJT", "APT", "Subsonic", "Blank", "API" }.Any(o => name.Contains(o));
            var rounds = new List<(ItemRoundDef Round, int Tier)>();
            foreach (var one in ItemDb.GetRoundTypeRounds(arm.Round.ParentType))
                if (one && one.Item && one.ProjectileDef && ((byte)one.Properties & RaidLoot.Frangible) == 0 && !Odd(one.Item.name) && GearRanks.Tier(one.Item.RefId.RefId) is var rank && rank > 0) rounds.Add((one, rank));
            var best = rounds.OrderBy(r => r.Tier <= tier ? tier - r.Tier : 10 + r.Tier).ThenBy(r => r.Round.Item.name, StringComparer.Ordinal).FirstOrDefault().Round;
            var made = arm;
            if (best)
            {
                made = new Arm { Gun = arm.Gun, Mag = arm.Mag, Capacity = arm.Capacity, Pulls = arm.Pulls, Round = best };
                Measure(made);
            }
            Debug.Log($"[Bots] {arm.Gun.name} for tier {tier} has {made.Round.Item.name}, {made.Speed:F0} m/s.");
            return loaded[(arm, tier)] = made;
        }

        private static ItemRoundDef Frangible(RoundTypeDef caliber)
        {
            foreach (var round in ItemDb.GetRoundTypeRounds(caliber))
                if (round && round.Item && ((byte)round.Properties & RaidLoot.Frangible) != 0) return round;
            return null;
        }

        // A squad comes and goes many times in a raid. What it carries stays loaded until the raid is over.
        private static readonly Dictionary<ItemDef, IDisposable> kept = new Dictionary<ItemDef, IDisposable>();
        // Vests and trousers lie around as another object than the one an enemy wears.
        private static readonly Dictionary<ItemDef, IDisposable> worn = new Dictionary<ItemDef, IDisposable>();
        private static readonly Dictionary<ItemDef, GameObject> models = new Dictionary<ItemDef, GameObject>();
        internal const string Vest = "OperatorRiflerRig", Trousers = "SosigClothing_WorkPants_Black";
        internal static bool VestPart(string name) => name is Vest or Trousers;
        internal static GameObject WornModel(ItemDef item)
        {
            if (models.TryGetValue(item, out var model) && model) return model;
            if (!item.TryGetProperty<ItemWearableDef>(out var wear) || wear.sosigWornPrefab == null) return null;
            var handle = wear.sosigWornPrefab.GetHandle();
            if (worn.TryGetValue(item, out var old)) old.Dispose();
            worn[item] = handle;
            return models[item] = handle.Object;
        }

        internal static void Keep(ItemDef item)
        {
            if (!kept.ContainsKey(item)) kept.Add(item, item.Prefab.GetHandle());
        }
        internal static void Release()
        {
            foreach (var handle in kept.Values) handle.Dispose();
            kept.Clear();
            foreach (var handle in worn.Values) handle.Dispose();
            worn.Clear();
            models.Clear();
        }

        internal sealed class Figure : IDisposable
        {
            internal Transform Root;
            internal Vector3 Grip, Muzzle, Tip = Vector3.forward;
            internal bool Blade;
            internal Quaternion MuzzleTurn = Quaternion.identity;
            internal int Meshes, Hands;
            // The first hand's wrist, as seen from the thing it holds.
            internal Pose Wrist = Pose.identity;
            internal LineRenderer Beam;
            internal Transform Dot;
            internal FMODUnity.EventReference Shot;
            private readonly List<IDisposable> handles = new List<IDisposable>();
            internal GameObject Open(ItemDef item)
            {
                Keep(item);
                var handle = item.Prefab.GetHandle();
                handles.Add(handle);
                return handle.Object;
            }
            public void Dispose()
            {
                if (Root) Object.Destroy(Root.gameObject);
                foreach (var handle in handles) handle.Dispose();
                handles.Clear();
            }
        }

        // Who has two guns holds each with one hand.
        internal static Figure Build(ItemDef item, Transform parent, bool twin = false, bool left = false)
        {
            if (IsFist(item)) return Knuckles(item, parent, left);
            if (!item.HasProperty<ItemFirearmDef>())
            {
                var blade = Knuckles(item, parent, left);
                blade.Blade = true;
                // From the hand to the far end.
                var way = item.Bounds.center - blade.Grip;
                blade.Tip = Mathf.Abs(way.z) > .02f ? new Vector3(0, 0, Mathf.Sign(way.z)) : Vector3.forward;
                return blade;
            }
            var arm = twin ? Big.FirstOrDefault(a => a.Gun == item) : Arms.FirstOrDefault(a => a.Gun == item) ?? Plain.FirstOrDefault(a => a.Gun == item);
            if (arm == null) return null;
            var made = new Figure { Root = Child(parent, "Bot gun " + item.name), Shot = arm.Shot };
            var gun = made.Open(item).GetComponentInChildren<FirearmBase>(true);
            made.Meshes = EnemyView.AddRigidMeshes(gun.transform, made.Root, shownOnly: true);
            var barrel = gun.GetBarrels()[0].MuzzleTransform;
            made.Muzzle = gun.transform.InverseTransformPoint(barrel.position);
            made.MuzzleTurn = Quaternion.Inverse(gun.transform.rotation) * barrel.rotation;
            var well = gun.GetComponentInChildren<MagazineWell>(true);
            if (well && arm.Mag)
            {
                var seat = well.GetMagazinePose(1);
                var mag = Child(made.Root, "Magazine");
                mag.SetLocalPositionAndRotation(gun.transform.InverseTransformPoint(well.transform.TransformPoint(seat.position)),
                    Quaternion.Inverse(gun.transform.rotation) * well.transform.rotation * seat.rotation);
                made.Meshes += EnemyView.AddRigidMeshes(made.Open(arm.Mag).transform, mag, shownOnly: true);
            }
            var main = gun.mainGrip;
            if (!main) return made;
            made.Grip = gun.transform.InverseTransformPoint(main.transform.position);
            Hold(made, gun.transform, main, left ? Hand.Left : Hand.Right);
            if (twin) return made;
            var other = SharedItems.Foregrips(gun.gameObject, main)?.OrderBy(p => (p.transform.position - main.transform.position).sqrMagnitude).First() ??
                SharedItems.SupportPoint(gun.gameObject, main);
            if (other) Hold(made, gun.transform, other, Hand.Left);
            return made;
        }

        // The left hand lets go of the gun while it holds the blade. At the hip nobody holds it.
        internal static void Draw(Figure gun, Figure blade, Transform chest)
        {
            if (blade == null || !blade.Root || !chest) return;
            var at = chest.InverseTransformPoint(blade.Root.TransformPoint(blade.Grip));
            bool drawn = at.y > -.25f || at.z > .2f;
            Show(blade.Root, drawn);
            if (gun != null && gun.Root) Show(gun.Root, !drawn);
            void Show(Transform root, bool on)
            {
                var hand = root.Find("Bot Left");
                if (hand && hand.gameObject.activeSelf != on) hand.gameObject.SetActive(on);
            }
        }

        private static Figure Knuckles(ItemDef item, Transform parent, bool left)
        {
            var made = new Figure { Root = Child(parent, "Bot fist " + item.name) };
            var thing = made.Open(item);
            made.Meshes = EnemyView.AddRigidMeshes(thing.transform, made.Root, shownOnly: true);
            var points = thing.GetComponentsInChildren<GrabPoint>(true);
            var point = points.FirstOrDefault(p => p.mainPose) ?? points.FirstOrDefault();
            if (!point) return made;
            made.Grip = thing.transform.InverseTransformPoint(point.transform.position);
            made.Wrist = new Pose(made.Grip, Quaternion.identity);
            Hold(made, thing.transform, point, left ? Hand.Left : Hand.Right);
            return made;
        }

        // The Sniper's laser. Everybody draws it alone, from the rifle to whatever is in the way.
        private static Material red;
        internal static int Beams;
        internal static void Beam(Figure figure, bool on)
        {
            if (!on || !figure.Root) { if (figure.Beam && figure.Beam.enabled) { figure.Beam.enabled = false; if (figure.Dot) figure.Dot.gameObject.SetActive(false); } return; }
            if (!figure.Beam)
            {
                if (!red)
                {
                    var shader = Resources.FindObjectsOfTypeAll<Shader>().FirstOrDefault(s => s.name == "Universal Render Pipeline/Unlit" && s.isSupported);
                    if (!shader) return;
                    red = new Material(shader) { name = "Co-op laser" };
                    red.SetColor("_BaseColor", new Color(4, .05f, .03f));
                }
                var line = figure.Beam = Child(figure.Root, "Laser").gameObject.AddComponent<LineRenderer>();
                line.sharedMaterial = red;
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                dot.name = "Laser dot";
                var solid = dot.GetComponent<Collider>();
                solid.enabled = false;
                Object.Destroy(solid);
                dot.GetComponent<Renderer>().sharedMaterial = red;
                figure.Dot = dot.transform;
                figure.Dot.SetParent(figure.Root, false);
            }
            if (!figure.Beam.enabled || Beams == 0) Beams++;
            figure.Beam.enabled = true;
            figure.Dot.gameObject.SetActive(true);
            var from = figure.Root.TransformPoint(figure.Muzzle);
            var way = figure.Root.rotation * figure.MuzzleTurn * Vector3.forward;
            float far = Physics.Raycast(from + way * .3f, way, out var hit, 120, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.distance + .3f : 120;
            var end = from + way * far;
            figure.Beam.SetPosition(0, from);
            figure.Beam.SetPosition(1, end);
            // Thicker where it is far from the eye, or nobody would see it over there.
            var eye = Camera.main ? Camera.main.transform.position : from;
            float Wide(Vector3 at) => Mathf.Clamp((at - eye).magnitude * .0012f, .003f, .05f);
            figure.Beam.startWidth = Wide(from);
            figure.Beam.endWidth = Wide(end);
            figure.Dot.position = end;
            figure.Dot.localScale = Vector3.one * Wide(end) * 5;
        }

        private static Gloves gloves;
        internal static Gloves PlainGloves()
        {
            if (gloves) return gloves;
            var closet = Singleton<Player>.I ? Singleton<Player>.I.GetComponentInChildren<GloveSwitcher>(true) : null;
            return gloves = closet ? (Gloves)AccessTools.Field(typeof(GloveSwitcher), "defaultGloves").GetValue(closet) : null;
        }

        private static void Hold(Figure made, Transform gun, GrabPoint point, Hand which)
        {
            if (!point.mainPose) return;
            if (!PlainGloves()) return;
            var hand = Child(made.Root, "Bot " + which);
            var joints = PlayerView.CopyGlove(gloves, which, hand);
            var pose = point.mainPose.GetHandPose(which);
            if (joints == null || !joints[1] || pose.bonePositions == null) { Object.Destroy(hand.gameObject); return; }
            Vector3 At(int i) => made.Root.TransformPoint(gun.InverseTransformPoint(point.transform.TransformPoint(pose.bonePositions[i])));
            joints[1].SetPositionAndRotation(At(1), made.Root.rotation * Quaternion.Inverse(gun.rotation) * point.transform.rotation * pose.boneRotations[1]);
            for (int i = 2; i < joints.Length && i < pose.boneRotations.Length; i++) if (joints[i]) joints[i].localRotation = pose.boneRotations[i];
            if (made.Hands == 0) made.Wrist = new Pose(made.Root.InverseTransformPoint(joints[1].position), Quaternion.Inverse(made.Root.rotation) * joints[1].rotation);
            made.Hands++;
        }

        private static readonly Dictionary<int, Material> shirts = new Dictionary<int, Material>();
        // A Timmy has his own number and face. The other squads share one shirt, and the Stalker's is plain and dark.
        internal static Material Shirt(int kind, int number)
        {
            string file = RaidBots.StyleOf(kind).Shirt;
            int key = kind * 16 + (kind == 0 ? number : 0);
            if (shirts.TryGetValue(key, out var known) && known) return known;
            var art = file == "" ? null : GuideShirt.Art(kind == 0 ? file + number + ".png" : file + ".png");
            int wide = Clothes.Side * 2;
            var joined = new Texture2D(wide, Clothes.High, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Clamp, anisoLevel = 8 };
            var dots = art ? art.GetPixels32() : Enumerable.Repeat(new Color32(24, 25, 28, 255), Clothes.Side * Clothes.Tall).ToArray();
            joined.SetPixels32(new Color32[wide * Clothes.High]);
            joined.SetPixels32(0, Clothes.Patch, Clothes.Side, Clothes.Tall, dots);
            joined.SetPixels32(Clothes.Side, Clothes.Patch, Clothes.Side, Clothes.Tall, dots);
            joined.Apply(true);
            var shirt = shirts[key] = GuideShirt.Tailor(joined);
            shirt.name = "Bot shirt " + key;
            Object.Destroy(joined);
            if (art) Object.Destroy(art);
            return shirt;
        }

        internal static bool IsShirt(SosigSkinner skin) => skin.name == "Shirt" && skin.Mesh && skin.Mesh.GetMesh(false, false, false) == GuideShirt.ShirtMesh;

        private static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }
    }
}
