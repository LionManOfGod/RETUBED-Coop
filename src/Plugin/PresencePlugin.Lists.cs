using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Footlong;
using Footlong.Content;
using Footlong.PCG;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        private static readonly bool lists = Environment.GetEnvironmentVariable("RETUBED_LISTS") == "1";
        private bool listed;

        // For the desk: what the game's own enemies, guns and levels are made of.
        private void WriteLists()
        {
            if (!lists || listed || !Singleton<Player>.I || Time.timeSinceLevelLoad < 12) return;
            listed = true;
            void Try(string what, Action act) { try { act(); } catch (Exception error) { Debug.Log($"[List] {what} failed: {error.Message}"); } }
            foreach (var p in ContentLoadManager.GetAssetsOfType<SosigProfile>().Where(p => p).OrderBy(p => p.name, StringComparer.Ordinal))
                Try(p.name, () =>
                {
                    var s = p.Stats.TryGetAsset(out var found) ? found : null;
                    var kit = p.Equipment.TryGetAsset(out var loot) ? Things(loot, 0) : "";
                    Debug.Log($"[List] sosig {p.name} \"{p.DisplayName}\" family={p.Family} role={p.Role} points={p.killPoints} stats={s?.name} speed={s?.Alacrity} strength={s?.Brawn} senses={s?.Perception} reflex={s?.Reflex} aim={s?.Coordination} grit={s?.Grit} nerve={s?.Nerve} all={(s ? JsonUtility.ToJson(s) : "")} kit={kit}");
                });
            foreach (var item in ItemDb.GetAllItems().Where(i => i && i.TryGetProperty<ItemFirearmDef>(out _)).OrderBy(i => i.name, StringComparer.Ordinal))
                Try(item.name, () =>
                {
                    var gun = item.GetProperty<ItemFirearmDef>();
                    Debug.Log($"[List] gun {item.name} \"{item.name}\" tier={GearRanks.Tier(item.RefId.RefId)} modes={string.Join("+", gun.FiringModes ?? new TagFirearmFiringMode[0])} action={gun.Action} feeds={string.Join("+", (gun.CompatibleContainers ?? new RoundContainerTypeDef[0]).Select(c => c.name))} holds={gun.Capacity} rounds={string.Join("+", (gun.RoundTypes ?? new RoundTypeDef[0]).Select(r => r.name))}");
                });
            foreach (var item in ItemDb.GetAllItems().Where(i => i && i.TryGetProperty<ItemRoundDef>(out _)).OrderBy(i => i.name, StringComparer.Ordinal))
                Try(item.name, () =>
                {
                    var r = item.GetProperty<ItemRoundDef>();
                    if (!System.Text.RegularExpressions.Regex.IsMatch(item.name, "32ACP|380ACP|9x19|12GA")) return;
                    Debug.Log($"[List] round {item.name} tier={GearRanks.Tier(item.RefId.RefId)} kind={r.Properties} pellets={r.NumProjectiles} speed={r.BaseProjectileVelocity} bullet={(r.ProjectileDef ? JsonUtility.ToJson(r.ProjectileDef) : "")}");
                });
            foreach (var item in ItemDb.GetAllItems().Where(i => i && i.TryGetProperty<ItemRoundContainerDef>(out _)))
                Try(item.name, () => { var b = item.GetProperty<ItemRoundContainerDef>(); Debug.Log($"[List] mag {item.name} type={(b.Type ? b.Type.name : "")} holds={b.Capacity} tier={GearRanks.Tier(item.RefId.RefId)}"); });
            foreach (var level in ContentLoadManager.GetAssetsOfType<FacilityLevel>().Where(l => l).OrderBy(l => l.name, StringComparer.Ordinal))
                Try(level.name, () =>
                {
                    var who = new SortedSet<string>(StringComparer.Ordinal);
                    Seek(level.layout, 0, new HashSet<object>(), who);
                    var table = level.lootTable.TryGetAsset(out var t) ? t : null;
                    Debug.Log($"[List] level {level.name} \"{level.displayName}\" loot={table?.name} budget={table?.TotalBudget} base={table?.BaseBudgetValue} enemies={string.Join(", ", who)}");
                });
            foreach (var table in ContentLoadManager.GetAssetsOfType<FacilityLootTableDef>().Where(t => t))
                foreach (var e in table.Entries)
                    Try(table.name, () => Debug.Log($"[List] loot {table.name} class={e.LootClass} often={e.Incidence} money={e.BudgetMultiplier} {(e.Loot as UnityEngine.Object)?.name} from={(e.ItemSource as UnityEngine.Object)?.name}: {Things(e.Loot, 0)} || {(e.ItemSource is ILootAsset a ? Things(a, 0) : "")}"));
            foreach (var room in ContentLoadManager.GetAssetsOfType<RoomProfile>().Where(r => r && System.Text.RegularExpressions.Regex.IsMatch(r.name, "xit|xtract|End", System.Text.RegularExpressions.RegexOptions.None)))
                Try(room.name, () => Debug.Log($"[List] room {room.name} class={room.lootClass} weight={room.lootBudgetWeight}"));
            foreach (var room in ContentLoadManager.GetAssetsOfType<RoomProfile>().Where(r => r).OrderBy(r => r.name, StringComparer.Ordinal))
                Try(room.name, () =>
                {
                    using (var handle = room.prefab.GetHandle())
                    {
                        var root = handle.Object;
                        if (!root || !root.GetComponentInChildren<FacilityExtractRoom>(true)) return;
                        var type = AccessToolsField(root.GetComponentInChildren<FacilityExtractRoom>(true), "roomType");
                        Debug.Log($"[List] exit {room.name} {type} class={room.lootClass} weight={room.lootBudgetWeight} junk={room.allowedJunk}");
                        foreach (var part in root.GetComponentsInChildren<MonoBehaviour>(true).Where(c => c))
                        {
                            if (part is LootPoint p) { Debug.Log($"[List]   point {p.name} {p.Type} {p.lootClass} most={p.maximumSpawnedItems} size={p.size} at={p.transform.position}"); continue; }
                            var named = new List<string>();
                            foreach (var field in part.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                            {
                                if (!field.FieldType.IsGenericType || !field.FieldType.Name.StartsWith("ExternalReference", StringComparison.Ordinal)) continue;
                                string of = field.FieldType.GetGenericArguments()[0].Name;
                                if (of is "ItemDef" or "ILootAsset" or "ILootItemSource" or "LootTable" or "RoomProfile" or "FacilityLootTableDef")
                                {
                                    object[] args = { null };
                                    field.FieldType.GetMethod("TryGetAsset", new[] { field.FieldType.GetGenericArguments()[0].MakeByRefType() })?.Invoke(field.GetValue(part), args);
                                    named.Add($"{field.Name}={(args[0] as UnityEngine.Object)?.name} {Things(args[0] as ILootAsset, 0)}");
                                }
                            }
                            if (named.Count > 0) Debug.Log($"[List]   {part.GetType().Name} {part.name}: {string.Join(", ", named)}");
                        }
                    }
                });
            Try("guards", () =>
            {
                foreach (string name in new[] { "SosigGun_R40DS", "SosigGun_APC9k" })
                    using (var handle = ContentLoadManager.GetAssetsOfType<ItemDef>().First(i => i && i.name == name).Prefab.GetHandle())
                    {
                        var g = handle.Object.GetComponent<SosigGun>();
                        g.ProjectileDef.TryGetAsset(out var bullet);
                        Debug.Log($"[List] guardgun {name} {g.fireMode} every={g.semiAutoFireTimeRange} least={g.semiAutoMinFireTime} holds={g.Capacity} reload={g.reloadDuration} speed={g.MuzzleVelocity} pellets={g.ProjectileCount} spread={g.ProjectileSpreadDegrees} moves={(bool)g.ReciprocatingPiece} {bullet?.name}");
                    }
                Debug.Log("[List] plain " + BotGear.Plain.Count);
            });
            foreach (var table in ContentLoadManager.GetAssetsOfType<FacilityLootTableDef>().Where(t => t && t.name.StartsWith("FLT_Level", StringComparison.Ordinal)).OrderBy(t => t.name, StringComparer.Ordinal))
                foreach (int money in new[] { 700, 1500, 4000 })
                    foreach (bool up in new[] { false, true })
                        Try(table.name, () =>
                        {
                            var random = new System.Random(5);
                            var tiers = new int[6];
                            int nothing = 0;
                            for (int i = 0; i < 400; i++)
                            {
                                var entry = table.GetLootEntry(LootClass.Firearm, random);
                                var context = new LootGenerationContext(random.Next()) { MaterialBudgetTotal = money, MaterialBudgetTarget = (int)(entry.BudgetMultiplier * table.BaseBudgetValue), OverrideItemsSource = entry.ItemSource };
                                entry.Loot.GenerateLoot(context);
                                if (up) { ExitLoot.Afford((LootPatternDef)entry.Loot, context); ExitLoot.Raise(context); }
                                var gun = context.GeneratedLoot.FirstOrDefault(l => l.ItemDef.TryGetProperty<ItemFirearmDef>(out _));
                                if (gun == null) nothing++; else tiers[GearRanks.Tier(gun.ItemDef.RefId.RefId)]++;
                            }
                            Debug.Log($"[List] roll {table.name} money={money} {(up ? "exit" : "level")} none={nothing} tiers1-5={tiers[1]} {tiers[2]} {tiers[3]} {tiers[4]} {tiers[5]} other={tiers[0]}");
                        });
            foreach (var item in ItemDb.GetAllItems().Where(i => i && i.TryGetProperty<ItemFirearmDef>(out _)))
                if (Mathf.Min(item.Bounds.size.x, Mathf.Min(item.Bounds.size.y, item.Bounds.size.z)) is var thin && Mathf.Min(item.Bounds.size.x, item.Bounds.size.z) > .3f || item.Bounds.size.z > 1.45f) Debug.Log($"[List] wide {item.name} {item.Bounds.size}");
            Debug.Log("[List] done");
            Application.Quit(0);
        }

        private static object AccessToolsField(object of, string name) => HarmonyLib.AccessTools.Field(of.GetType(), name).GetValue(of);

        private static string Things(ILootAsset loot, int depth)
        {
            if (loot == null || depth > 7) return "";
            if (loot is ItemDef item) return item.name + (GearRanks.Tier(item.RefId.RefId) is var t && t > 0 ? ":" + t : "");
            var inside = loot.GetReferencedLootAssets();
            return inside == null ? "" : "(" + string.Join(" ", inside.Where(i => i != null).Take(120).Select(i => Things(i, depth + 1))) + ")";
        }

        private static void Seek(object at, int depth, HashSet<object> seen, SortedSet<string> who)
        {
            if (at == null || depth > 9 || at is string || at.GetType().IsPrimitive || at.GetType().IsEnum) return;
            if (at is SosigProfile p) { who.Add(p.name); return; }
            if (!at.GetType().IsValueType && !seen.Add(at)) return;
            if (at is IEnumerable many && !(at is Transform)) { foreach (var one in many) Seek(one, depth + 1, seen, who); return; }
            var type = at.GetType();
            if (type.IsGenericType && type.Name.StartsWith("ExternalReference", StringComparison.Ordinal))
            {
                if (type.GetGenericArguments()[0].Name is "GameObject" or "Sprite" or "Texture2D" or "RoomProfile") return;
                object[] args = { null };
                try { if (type.GetMethod("TryGetAsset", new[] { type.GetGenericArguments()[0].MakeByRefType() })?.Invoke(at, args) is true) Seek(args[0], depth + 1, seen, who); } catch (Exception) { }
                return;
            }
            if (type.Namespace?.StartsWith("Footlong", StringComparison.Ordinal) != true || at is Component) return;
            for (var t = type; t != null && t.Namespace?.StartsWith("Footlong", StringComparison.Ordinal) == true; t = t.BaseType)
                foreach (var field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    Seek(field.GetValue(at), depth + 1, seen, who);
        }
    }
}
