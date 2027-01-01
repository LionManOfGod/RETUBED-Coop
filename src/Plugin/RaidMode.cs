using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Footlong;
using Footlong.AI;
using Footlong.Content;
using Footlong.PCG;
using Footlong.ProcGen;
using HarmonyLib;
using Unity.Entities;
using UnityEngine;

namespace RetubedCoop
{
    // Everything that is different while a raid runs. Installed with every co-op session,
    // and without effect until its level is a raid.
    internal sealed partial class RaidMode : IDisposable
    {
        private static RaidMode current;
        private PoseSession session;
        private bool guest;
        internal RaidMode Rebind(PoseSession next, bool isGuest)
        {
            session = next;
            guest = isGuest;
            current = this;
            return this;
        }
        private readonly Harmony patch = new Harmony("lionmanofgod.coop.raid");
        private RaidMap map;
        private RaidLoot loot;
        private Action restore;
        private readonly List<(PlayerArmorDef Armor, float Before)> vests = new List<(PlayerArmorDef, float)>();
        internal static bool Active => current?.session.Raid == true;
        internal static RaidMode Current => Active ? current : null;
        internal RaidMap Map => map;
        internal static Func<Entity, bool> IsPlayer;

        internal RaidMode(PoseSession network, bool isGuest)
        {
            session = network;
            guest = isGuest;
            current = this;
            CampaignTravel.ShareKeepTaking();
            if (!quickClose)
            {
                // Stays after the raid, since a level can still go after its room closed.
                quickClose = true;
                new Harmony("lionman.coop.raidclose").Patch(AccessTools.Method(typeof(Footlong.PROcclusion.PROccludable), "RoomsChanged"),
                    prefix: new HarmonyMethod(typeof(RaidMode), nameof(StillSeen)));
                new Harmony("lionman.coop.raidclose").Patch(AccessTools.Method(AccessTools.Field(typeof(DoorSlidingPhysical), "panels").FieldType.GetElementType(), "IgnoreCollisions"),
                    prefix: new HarmonyMethod(typeof(RaidMode), nameof(SlideFree)));
                new Harmony("lionman.coop.raidclose").Patch(releaseFiles, prefix: new HarmonyMethod(typeof(RaidMode), nameof(ReleaseLater)));
                new Harmony("lionman.coop.raidclose").Patch(AccessTools.Method(typeof(ContentLoadManager), "ReleaseSceneBundle"),
                    prefix: new HarmonyMethod(typeof(RaidMode), nameof(SceneGoes)), finalizer: new HarmonyMethod(typeof(RaidMode), nameof(SceneGone)));
                FLSceneManager.BeforeSceneExit += CloseLevel;
                UnityEngine.SceneManagement.SceneManager.sceneUnloaded += scene => { if (scene.handle == closing) closing = -1; };
            }
            HarmonyMethod Own(string name, int priority = Priority.Normal) => new HarmonyMethod(typeof(RaidMode), name) { priority = priority };
            // Before Facility Shuffle looks at the level.
            patch.Patch(AccessTools.Method(typeof(Facility), "Start"), prefix: Own(nameof(Begin), Priority.First));
            patch.Patch(AccessTools.Method(typeof(DifficultyManager), nameof(DifficultyManager.GetCurrentDifficulty)), postfix: Own(nameof(NormalOnly), Priority.Last));
            patch.Patch(AccessTools.PropertyGetter(typeof(Player), nameof(Player.PlayerDamageScale)), postfix: Own(nameof(ScaleHead), Priority.Last));
            patch.Patch(AccessTools.Method(typeof(Player), nameof(Player.ProjectileHit)), prefix: Own(nameof(BeforeBullet)), finalizer: Own(nameof(AfterBullet)));
            foreach (var type in new[] { typeof(TippyTerminal), typeof(TippyTerminalOld) })
                patch.Patch(AccessTools.Method(type, "TryGetFrangibleRound"), postfix: Own(nameof(ChooseRound), Priority.Last));
            patch.Patch(AccessTools.Method(typeof(LootPatternDef), nameof(LootPatternDef.GenerateLoot)),
                prefix: Own(nameof(RollLoot), Priority.First), postfix: Own(nameof(SiftLoot), Priority.Last));
            patch.Patch(AccessTools.Method(typeof(LevelLayoutUtils.GenericLootSpawner), "GetAllLootRooms"), postfix: Own(nameof(StockHotRoom)));
            patch.Patch(AccessTools.Method(typeof(SecuritySystem), nameof(SecuritySystem.Alert)), prefix: Own(nameof(ChooseResponders)));
            PatchGates();
            // A raid loads without it, only slower.
            try { LightPoints.Open(patch); } catch (Exception error) { Debug.LogWarning("[Raid] Light points load one by one: " + error.Message); }
            foreach (var step in new[] { typeof(RaidLoad.Loot), typeof(RaidLoad.Doorways), typeof(RaidLoad.SmallRooms) })
                try { patch.CreateClassProcessor(step).Patch(); } catch (Exception error) { Debug.LogWarning($"[Raid] {step.Name} load at the game's own pace: {error.Message}"); }
            patch.CreateClassProcessor(typeof(RaidMap.OwnMachines)).Patch();
            patch.CreateClassProcessor(typeof(RaidMap.EveryStart)).Patch();
        }

        public void Dispose()
        {
            Leave();
            patch.UnpatchSelf();
            if (current == this) current = null;
        }

        // The game notes every wall around a door as a pair that may not touch. With all the pieces of a door that is a
        // hundred thousand pairs, and physics looks through them for each shape that goes: half a second for one
        // backpack, a minute and a half for a level. One rule for the door's whole body does the same.
        private static readonly HashSet<(int, int)> paired = new HashSet<(int, int)>();
        internal static int DoorPairs => paired.Count;
        private static bool SlideFree(Rigidbody ___rigidbody, Vector3 ___slideOffset, Collider[] __0)
        {
            if (current == null || !___rigidbody) return true;
            const int walls = 3;
            ___rigidbody.excludeLayers |= 1 << walls;
            var own = ___rigidbody.GetComponentsInChildren<Collider>(true).Where(c => !c.isTrigger).ToArray();
            Bounds? all = null;
            foreach (var shape in own)
            {
                var box = shape.bounds;
                if (!shape.enabled || box.size == Vector3.zero) continue;
                if (all is { } so) { so.Encapsulate(box); all = so; } else all = box;
            }
            if (!(all is { } path)) return false;
            // Wherever it stands now, this is all the room it can slide through.
            var slide = ___rigidbody.transform.parent.TransformVector(___slideOffset);
            var there = new Bounds(path.center + slide, path.size);
            var back = new Bounds(path.center - slide, path.size);
            path.Encapsulate(there);
            path.Encapsulate(back);
            path.Expand(.1f);
            foreach (var other in __0)
            {
                // Few things near a door are fixed and not a wall. Those still go one by one.
                if (!other || other.gameObject.layer == walls || !other.bounds.Intersects(path)) continue;
                var body = other.attachedRigidbody;
                if (body && !body.isKinematic) continue;
                foreach (var shape in own) if (shape != other && paired.Add((shape.GetInstanceID(), other.GetInstanceID()))) Physics.IgnoreCollision(shape, other);
            }
            return false;
        }

        // Every room that goes makes everything in the level look for its rooms again.
        // In a raid that took minutes and in any other level seconds, for a level nobody will see again.
        private static bool quickClose;
        private static int closing = -1, level = -1;
        // The screen is black and the next scene is ready.
        private static void CloseLevel()
        {
            if (level == -1 || level != UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle) return;
            closing = level;
            level = -1;
            // Every sliding door told physics to ignore all shapes around it. That list is
            // searched for each shape that goes, so the doors go first and take it along.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int count = 0, pairs = paired.Count;
            paired.Clear();
            var panels = AccessTools.Field(typeof(DoorSlidingPhysical), "panels");
            var body = AccessTools.Field(panels.FieldType.GetElementType(), "rigidbody");
            foreach (var door in UnityEngine.Object.FindObjectsByType<DoorSlidingPhysical>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                foreach (var panel in (Array)panels.GetValue(door))
                {
                    if (!(body.GetValue(panel) is Rigidbody moving) || !moving) continue;
                    foreach (var shape in moving.GetComponentsInChildren<Collider>(true)) { UnityEngine.Object.DestroyImmediate(shape); count++; }
                }
            Debug.Log($"[Raid] Closed the level's doors in {clock.ElapsedMilliseconds} ms, {count} shapes, {pairs} pairs.");
        }
        private static readonly MethodInfo releaseFiles = AccessTools.Method(typeof(ContentLoadManager), "DecrementBundleRefCount");
        private static readonly Queue<object> unreleased = new Queue<object>();
        private static bool releasing;
        // The game closes hundreds of files in the middle of clearing the level, each
        // slowed down by everything still in it. They wait until the level is gone.
        private static bool ReleaseLater(object __0)
        {
            if (releasing) return true;
            if (closing != -1) { unreleased.Enqueue(__0); return false; }
            return !Keep(__0);
        }

        // The game closes an item's files with the last one of its kind and reads them again for the next. Every look into a
        // stash and every thing that changes hands paid for that. In a room the last ones used stay open until the next loading.
        private const int MostKept = 80;
        private static readonly LinkedList<object> kept = new LinkedList<object>();
        private static readonly Dictionary<object, LinkedListNode<object>> keptAt = new Dictionary<object, LinkedListNode<object>>();
        private static bool sceneGoes;
        internal static int FilesKept => kept.Count;
        private static void SceneGoes() => sceneGoes = true;
        private static void SceneGone() => sceneGoes = false;
        private static bool Keep(object file)
        {
            if (current == null || sceneGoes || FLSceneManager.IsLoadingNewScene) return false;
            if (keptAt.TryGetValue(file, out var had))
            {
                // One hold is enough. This one goes the usual way.
                kept.Remove(had);
                kept.AddLast(had);
                return false;
            }
            keptAt[file] = kept.AddLast(file);
            if (kept.Count > MostKept) LetGo();
            return true;
        }
        private static void LetGo()
        {
            var file = kept.First.Value;
            kept.RemoveFirst();
            keptAt.Remove(file);
            unreleased.Enqueue(file);
        }
        internal static void ReleaseFiles()
        {
            if (kept.Count != 0 && (current == null || FLSceneManager.IsLoadingNewScene)) while (kept.Count != 0) LetGo();
            if (unreleased.Count == 0 || closing != -1) return;
            bool level = unreleased.Count > 1;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            releasing = true;
            try
            {
                while (unreleased.Count > 0 && clock.ElapsedMilliseconds < 3) releaseFiles.Invoke(null, new[] { unreleased.Dequeue() });
                if (unreleased.Count == 0 && level) Debug.Log("[Raid] The old level's files are closed.");
            }
            finally { releasing = false; }
        }
        private static bool StillSeen(Component __instance) => closing == -1 || __instance.gameObject.scene.handle != closing;

        // Puts back what belongs to the game's own levels.
        private void Leave()
        {
            Hurry(false);
            BotGear.Release();
            restore?.Invoke();
            restore = null;
            map = null;
            foreach (var squad in Bots) squad.Dispose();
            Bots.Clear();
            botsTried = false;
            Returning = null;
            hot.Clear();
            Captives.Clear();
            foreach (var (armor, before) in vests) if (armor) passthrough(armor) = before;
            vests.Clear();
            sleeping.Clear();
            if (siren) UnityEngine.Object.Destroy(siren.gameObject);
            siren = null;
        }

        // The three sections: Upper Reach or Infected Reach, Offices or Warehouses, Habs or Stilts.
        internal static int[] Sections(int seed)
        {
            var random = new System.Random(unchecked(seed ^ 0x52414944));
            int first = random.Next(2) == 0 ? 0 : 6, second = random.Next(2) + 1, third = random.Next(2) + 3;
            // The Stilts are one cavern and little else, so more of the second facility lies behind it.
            return third == 4 ? new[] { first, second, third, second } : new[] { first, second, third };
        }

        // One piece of each facility, and a start for every squad in the first one. Three of each made a map
        // where nobody met anybody, and it cost frames and loading time.
        internal static int Pieces(int section, int starts) => section == 0 ? System.Math.Min(3, starts) : 1;

        // The screen is black while a raid is built, so loading may take more of each frame.
        private static ThreadPriority? usualLoading;
        internal static void Hurry(bool on)
        {
            if (on) { usualLoading ??= Application.backgroundLoadingPriority; Application.backgroundLoadingPriority = ThreadPriority.High; }
            else if (usualLoading.HasValue) { Application.backgroundLoadingPriority = usualLoading.Value; usualLoading = null; }
        }

        private static void Begin()
        {
            var raid = Current;
            if (current != null) level = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (raid == null) return;
            raid.Leave();
            // By name, since Facility Shuffle may have changed their order.
            var names = new[] { "Upper Reach", "Offices", "Warehouses", "Habs", "Stilts", "", "Infected Reach" };
            var levels = Facility.Run.bakedCampaign[0].levels.Select(l => l.GetLevel())
                .Concat(ContentLoadManager.GetAssetsOfType<FacilityLevel>().Where(l => l).OrderBy(l => l.name, StringComparer.Ordinal)).ToArray();
            FacilityLevel Stage(int i) => levels.First(l => l && l.displayName == names[i]);
            var stages = Sections(Facility.Run.seed);
            // The boss and the lock on its exit belong to the Warehouses. A raid has them everywhere.
            raid.FindBoss(ContentLoadManager.GetAssetsOfType<FacilityLevel>());
            raid.map = RaidMap.Install(Facility.Run.GetCurrentLevel().GetLevel(), stages.Select((s, i) => (Stage(s), Pieces(i, raid.session.RaidStarts))).ToArray(), out raid.restore);
            raid.map.Raid = raid;
            foreach (var part in raid.map.Parts.Where(p => p.Creator is LevelLayoutCreatorLinear2Layer))
            {
                endRoomLock.SetValue(part.Creator, Activator.CreateInstance(endRoomLock.FieldType));
                bossSquad.SetValue(part.Creator, Activator.CreateInstance(bossSquad.FieldType));
            }
            raid.loot = new RaidLoot();
            for (int section = 0; section < 3; section++) raid.loot.Add(RaidLoot.Table(section));
            raid.WeakenVests();
            Hurry(true);
            Debug.Log($"[Raid] Seed {Facility.Run.seed}: {string.Join(", ", raid.map.Parts.Select(p => p.Name))}. Squad {raid.session.OwnSquad}.");
        }

        // Vests take off a fifth at most.
        private const float VestLetsThrough = .8f;
        private static readonly AccessTools.FieldRef<PlayerArmorDef, float> passthrough = AccessTools.FieldRefAccess<PlayerArmorDef, float>("_minimumDamagePassthrough");
        private void WeakenVests()
        {
            foreach (var item in ItemDb.GetAllItems().Where(RaidLoot.IsVest))
                foreach (var slot in item.GetProperty<ItemWearableDef>().PlayerArmorSlots)
                {
                    var armor = slot.ArmorDef.GetAsset();
                    if (!armor || vests.Any(v => v.Armor == armor)) continue;
                    vests.Add((armor, passthrough(armor)));
                    passthrough(armor) = Mathf.Max(VestLetsThrough, passthrough(armor));
                }
        }

        private static void NormalOnly(ref DifficultyManager.Difficulty __result) { if (Active) __result = DifficultyManager.Difficulty.Normal(); }

        // A bullet from a player to the head of another does its whole damage.
        private static bool headshot;
        private static readonly AccessTools.FieldRef<Player, PlayerHitbox> headBox = AccessTools.FieldRefAccess<Player, PlayerHitbox>("_hitboxHead");
        private static void BeforeBullet(Player __instance, PlayerHitbox __0, Footlong.Ballistics.HitSummary __1) =>
            headshot = Active && __0 == headBox(__instance) && IsPlayer?.Invoke(__1.Source.Source.entity) == true;
        private static void AfterBullet() => headshot = false;
        private static void ScaleHead(ref float __result) { if (headshot) __result = 1; }
        internal static float HeadScale => Active ? 1 / Player.PlayerDamageScale : 1;

        private static void ChooseRound(object __instance, RoundTypeDef __0, ref ItemRoundDef __1, ref bool __result)
        {
            if (!Active || !__0) return;
            var field = AccessTools.Field(__instance.GetType(), __instance is TippyTerminal ? "bodiesInSensor" : "_objectsInSensor");
            var inside = new List<string>();
            foreach (var thing in (System.Collections.IEnumerable)field.GetValue(__instance))
            {
                var body = thing as GameObject ?? (thing as Component)?.gameObject;
                if (!body || !body.activeInHierarchy) continue;
                foreach (var part in body.GetComponentsInChildren<ILoadable>())
                {
                    if (!Takes(part, __0)) continue;
                    var root = ((Component)part).GetComponentInParent<Footlong.Serialization.SerializableObjectRoot>();
                    inside.Add(root ? root.ItemDef.RefId : "");
                }
            }
            var round = RaidLoot.Dispense(__0, inside);
            __result = round;
            __1 = round;
        }

        private static bool Takes(ILoadable part, RoundTypeDef caliber)
        {
            if (part is Magazine mag && (mag.IsInserted || mag.IsInternal)) return false;
            foreach (var holder in part.LoadableRoundHolders)
                foreach (var type in holder.CompatibleRoundTypes)
                    if (type.TryGetAsset(out var known) && known == caliber) return true;
            return false;
        }

        private static bool RollLoot(LootPatternDef __instance, LootGenerationContext __0)
        {
            var part = Current?.map?.Filling;
            if (part == null) return true;
            try { return !current.loot.Fill(__instance, __0, part.Depth); }
            // Then this shelf has the game's own loot. The raid goes on.
            catch (Exception error) { Debug.LogWarning("[Raid] " + error.Message); return true; }
        }

        private static void SiftLoot(LootGenerationContext __0)
        {
            var part = Current?.map?.Filling;
            if (part != null) current.loot.Sift(__0, part.Depth);
        }
    }
}
