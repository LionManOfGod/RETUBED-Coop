using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Footlong;
using Footlong.Content;
using Footlong.VendOS.ItemSpawner;
using Footlong.VendOS.UpgradR;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;
using VendOsApp = Footlong.VendOS.VendOS;

namespace RetubedCoop
{
    // This player's own stash, upgrades and spawner, as the other players may use them. Every
    // change is made here, in its owner's game, which checks it, saves it and may say no.
    internal sealed class StationDesk
    {
        internal const byte Page = 1, Change = 2, Buy = 3, List = 4, Spawn = 5, Give = 6, Take = 7;
        internal const byte No = 0, Ok = 1, Busy = 2, Poor = 3, Full = 4, Gone = 5;

        internal sealed class ChangeOf
        {
            public int Page;
            public List<uint> Out = new List<uint>();
            public List<GridStorage.SavedState.SavedItem> In = new List<GridStorage.SavedState.SavedItem>();
        }

        private static readonly FieldInfo shown = AccessTools.Field(typeof(InVentO), "displayingPage"), changing = AccessTools.Field(typeof(InVentO), "pageChangeState");
        private static readonly FieldInfo isChanging = AccessTools.Field(changing.FieldType, "changingPage"), rewards = AccessTools.Field(typeof(ItemSpawner), "_levelUpRewards");
        private static readonly MethodInfo turn = AccessTools.Method(typeof(InVentO), "ChangePage"), valid = AccessTools.PropertyGetter(typeof(InVentO), "ValidPageCount");
        private readonly PoseSession session;
        private readonly CombatItems catalog;
        private readonly Vendo vendo;
        private readonly bool guest;
        private InVentO[] screens;
        private float nextCard;
        internal int Changes { get; private set; }

        internal StationDesk(PoseSession session, CombatItems catalog, Vendo vendo, bool guest)
        {
            this.session = session;
            this.catalog = catalog;
            this.vendo = vendo;
            this.guest = guest;
            session.Answering = (from, data) => PresencePlugin.Answers(session, from, data) ?? HubRecyclers.Hear(from, data) ?? Answer(from, data);
            current = this;
            session.StationError = error => Debug.LogWarning("[Station] " + error);
        }

        internal void Dispose()
        {
            session.Answering = (from, data) => PresencePlugin.Answers(session, from, data);
            if (current == this) current = null;
            session.SetCard(new StationCard());
        }

        private static List<GridStorage.SavedState> Pages => Singleton<InventoryManager>.I.Pages;
        private int Open => screens.Length == 0 ? 0 : (int)valid.Invoke(screens[0], null);

        internal void Update()
        {
            if (Time.unscaledTime < nextCard) return;
            nextCard = Time.unscaledTime + .5f;
            Sharing.Host = guest ? session.HostId : 0;
            screens = UnityEngine.Object.FindObjectsByType<InVentO>(FindObjectsSortMode.None);
            if (!Singleton<InventoryManager>.I || !Singleton<EconomyManager>.I || screens.Length == 0) return;
            ushort Mask(int use)
            {
                int bits = 0;
                foreach (ulong id in session.StationOwners)
                    if (session.StationOf(id) is >= 0 and < 16 and var at && Sharing.May(use, id)) bits |= 1 << at;
                // The host has the first station, whether or not its card is here yet.
                if (guest && session.HostId != 0 && Sharing.May(use, session.HostId)) bits |= 1;
                return (ushort)bits;
            }
            var money = EconomyManager.GetCurrencies();
            uint revision = 17;
            foreach (var page in Pages)
            {
                revision = revision * 31 + 1;
                foreach (var item in page.items) revision = unchecked(revision * 16777619 + Key(item));
            }
            session.SetCard(new StationCard
            {
                InHub = true, Choices = (ushort)SharePanel.Pack(), Stash = Mask(Sharing.Stash), Items = Mask(Sharing.Items), Upgrades = Mask(Sharing.Upgrades), Spawner = Mask(Sharing.Spawner),
                Meat = money.Meat, Metal = money.Metal, Mustard = money.Mustard, Money = money.Money,
                Pages = (byte)Mathf.Min(Pages.Count, 255), Open = (byte)Mathf.Min(Open, 255), Revision = revision
            });
        }

        // The same thing at the same place, on both sides. A stack counts as another thing when a part of it leaves.
        internal static uint Key(GridStorage.SavedState.SavedItem item)
        {
            uint key = unchecked(2166136261 ^ (uint)(item.rectMin.x + item.rectMin.y * 64));
            if (item.contents?.Objects != null) foreach (var part in item.contents.Objects) key = unchecked((key ^ (uint)part.InstanceSeed) * 16777619);
            return key;
        }

        internal static byte[] Say(byte command, string json)
        {
            var packed = OwnSaves.Pack(json);
            var data = new byte[packed.Length + 1];
            data[0] = command;
            packed.CopyTo(data, 1);
            return data;
        }

        internal static T Hear<T>(byte[] data) => JsonConvert.DeserializeObject<T>(OwnSaves.Unzip(data.Skip(1).ToArray()), SaveManager.GetJsonSettings());
        internal static string Json(object value) => JsonConvert.SerializeObject(value, SaveManager.GetJsonSettings());

        // Nothing that would break a page goes into a save or onto a screen.
        internal static bool Sound(GridStorage.SavedState.SavedItem item)
        {
            if (item == null || !OwnSaves.Sound(item.contents)) return false;
            var size = InventoryManager.InventoryGridSize;
            if (item.rectMin.x < 0 || item.rectMin.y < 0 || item.rectSize.x < 1 || item.rectSize.y < 1 ||
                item.rectSize.x > size.x || item.rectSize.y > size.y || item.rectMin.x + item.rectSize.x > size.x || item.rectMin.y + item.rectSize.y > size.y) return false;
            bool Real(float v) => !float.IsNaN(v) && Mathf.Abs(v) < 100;
            var p = item.position;
            var q = item.rotation;
            return Real(p.x) && Real(p.y) && Real(p.z) && Real(q.x) && Real(q.y) && Real(q.z) && Real(q.w);
        }

        private byte[] Answer(ulong from, byte[] data)
        {
            if (session.Playing || screens == null || !session.Tracks.ContainsKey(from) || !Singleton<InventoryManager>.I) return null;
            Sharing.Host = guest ? session.HostId : 0;
            switch (data[0])
            {
                case Page: return data.Length == 2 && data[1] < Pages.Count ? Say(Ok, Json(Pages[data[1]])) : new[] { Gone };
                case Change: return new[] { Sharing.May(Sharing.Stash, from) ? Apply(from, Hear<ChangeOf>(data)) : No };
                case Buy: return new[] { Sharing.May(Sharing.Upgrades, from) && data.Length == 6 ? Upgrade(from, PosePacket.Read(data, 1), data[5]) : No };
                case List: return Unlocked();
                case Spawn: return new[] { Sharing.May(Sharing.Spawner, from) && data.Length == 5 ? Pay(from, PosePacket.Read(data, 1)) : No };
                case Give:
                case Take: return new[] { Sharing.May(Sharing.Spawner, from) && data.Length == 13 ? Money(from, data) : No };
                default: return null;
            }
        }

        private static StationDesk current;
        // No page is on its way in or out.
        internal static bool Still() => current != null && current.screens != null && !Singleton<InventoryManager>.I.isDumping &&
            !current.screens.Any(s => s && (bool)isChanging.GetValue(changing.GetValue(s)));

        // Shows a page again after its contents changed.
        internal static void Reload(int page)
        {
            foreach (var screen in current.screens)
                if (screen && (int)shown.GetValue(screen) == page) turn.Invoke(screen, new object[] { page, false });
            current.nextCard = 0;
        }

        private byte Apply(ulong from, ChangeOf change)
        {
            if (change?.Out == null || change.In == null || change.Out.Count > 200 || change.In.Count > 200 || change.In.Any(i => !Sound(i))) return No;
            if (Singleton<InventoryManager>.I.isDumping || screens.Any(s => s && (bool)isChanging.GetValue(changing.GetValue(s)))) return Busy;
            if (change.Page < 0 || change.Page >= Pages.Count) return Gone;
            if (change.In.Count != 0 && change.Page >= Open) return Full;
            var page = Pages[change.Page];
            var leaving = new List<GridStorage.SavedState.SavedItem>();
            foreach (uint key in change.Out)
            {
                var item = page.items.FirstOrDefault(i => !leaving.Contains(i) && Key(i) == key);
                if (item == null) return Gone;
                leaving.Add(item);
            }
            var before = page.items.ToList();
            page.items.RemoveAll(leaving.Contains);
            if (page.gridSize == Vector2Int.zero) page.gridSize = InventoryManager.InventoryGridSize;
            foreach (var item in change.In)
            {
                if (page.CheckOverlap(item.rectMin, item.rectSize))
                {
                    page.items.Clear();
                    page.items.AddRange(before);
                    return Full;
                }
                page.items.Add(item);
            }
            string old = Sharing.With;
            Sharing.With = "With " + (session.NameOf(from) ?? "another player");
            // Its owner can have what somebody took out again. What only got smaller is still here.
            var stays = new HashSet<int>(change.In.SelectMany(Seeds));
            foreach (var item in leaving) if (!Seeds(item).Any(stays.Contains)) TakenItems.Add(item.contents, false);
            Sharing.With = old;
            foreach (var item in change.In) TakenItems.Home(item.contents);
            Changes++;
            Singleton<InventoryManager>.I.SetDirty();
            SaveManager.CurrentProfile.Save(true);
            foreach (var screen in screens)
                if (screen && (int)shown.GetValue(screen) == change.Page) turn.Invoke(screen, new object[] { change.Page, false });
            nextCard = 0;
            Debug.Log($"[Station] Player={from} changed page {change.Page + 1} of this stash: out={leaving.Count} in={change.In.Count}");
            return Ok;
        }

        internal static IEnumerable<int> Seeds(GridStorage.SavedState.SavedItem item) =>
            item.contents?.Objects == null ? Enumerable.Empty<int>() : item.contents.Objects.Select(o => o.InstanceSeed).Where(s => s != 0);

        private static bool Covers(Currencies have, Currencies cost) =>
            have.Meat >= cost.Meat && have.Metal >= cost.Metal && have.Mustard >= cost.Mustard && have.Money >= cost.Money;

        private byte Upgrade(ulong from, uint id, int level)
        {
            var def = Upgrades(vendo).FirstOrDefault(u => RoomUpgrades.Id(u.Flag) == id);
            if (!def) return No;
            int own = FlagManager.GetFlagValue(def.Flag), at = own - def.Flag.MinValue;
            if (own != level || own >= def.Flag.MaxValue || at < 0 || at >= def.Levels.Count) return Gone;
            var next = def.Levels[at];
            if (next.BlockingFlags != null && next.BlockingFlags.Any(b => FlagManager.GetFlagValue(b.Flag.GetAsset()) < b.MinValue)) return No;
            if (!Covers(EconomyManager.GetCurrencies(), next.Cost)) return Poor;
            EconomyManager.SubtractCurrency(next.Cost);
            FlagManager.SetFlagValue(def.Flag, own + 1);
            SaveManager.CurrentProfile.Save(true);
            nextCard = 0;
            Changes++;
            Debug.Log($"[Station] Player={from} bought {def.name} level {own + 1} here.");
            return Ok;
        }

        // Something was recycled here, or resources were taken out or used to fill something.
        private byte Money(ulong from, byte[] data)
        {
            uint meat = PosePacket.Read(data, 1), metal = PosePacket.Read(data, 5), mustard = PosePacket.Read(data, 9);
            if (meat > 1000000 || metal > 1000000 || mustard > 1000000) return No;
            var amount = new Currencies { Meat = (int)meat, Metal = (int)metal, Mustard = (int)mustard };
            if (data[0] == Take && !Covers(EconomyManager.GetCurrencies(), amount)) return Poor;
            if (data[0] == Take) EconomyManager.SubtractCurrency(amount); else EconomyManager.AddCurrency(amount);
            SaveManager.CurrentProfile.Save(true);
            nextCard = 0;
            Changes++;
            Debug.Log($"[Station] Player={from} {(data[0] == Take ? "took" : "added")} {amount} here.");
            return Ok;
        }

        // What the game's own upgrade screen offers.
        internal static List<BaseUpgradeDef> Upgrades(Vendo vendo)
        {
            var screen = App<UpgradR>(vendo);
            var hidden = screen ? (List<BaseUpgradeCategoryDef>)AccessTools.Field(typeof(UpgradR), "_hiddenCategories").GetValue(screen) : null;
            var cheats = screen ? ((ExternalReference<BaseUpgradeCategoryDef>)AccessTools.Field(typeof(UpgradR), "_cheatCategory").GetValue(screen)).GetAsset() : null;
            return ContentLoadManager.GetAssetsOfType<BaseUpgradeDef>().Where(u => u && u.Flag && u.Category && u.Category != cheats && hidden?.Contains(u.Category) != true)
                .OrderBy(u => u.Category.name).ThenBy(u => u.Order).ToList();
        }

        // The machine's screen may hang somewhere else in the scene.
        private static T App<T>(Vendo vendo) where T : Component
        {
            var os = vendo ? (VendOsApp)screenOf.GetValue(vendo) : null;
            return os ? os.GetComponentInChildren<T>(true) : null;
        }
        private static readonly FieldInfo screenOf = AccessTools.Field(typeof(Vendo), "_vendOS");
        internal static HashSet<ExternalReference> Uploads => SaveManager.CurrentProfile.GetOrCreateComponent<VendOsApp.VendOsSaveData>("footlong.base", "VendOS").UploadedItems;

        private HashSet<ItemDef> Items()
        {
            var found = new HashSet<ItemDef>();
            var app = App<ItemSpawner>(vendo);
            var levels = app ? (LevelUpRewardsSO)rewards.GetValue(app) : Resources.FindObjectsOfTypeAll<LevelUpRewardsSO>().FirstOrDefault();
            int level = ExperienceManager.GetLevelAndRemainder(ExperienceManager.CurrentExperience, out _);
            if (levels) foreach (var item in levels.GetTotalItemsForLevel(level)) if (item) found.Add(item);
            foreach (var refer in Uploads) if (refer.TryGetAsset<ItemDef>(out var item)) found.Add(item);
            foreach (var chip in vendo.AttachedCHIPs) if (chip) foreach (var item in chip.StoredItems) if (item) found.Add(item);
            found.RemoveWhere(i => !i.TryGetProperty<ItemSpawnerDef>(out var place) || place.IsHidden);
            return found;
        }

        private byte[] Unlocked()
        {
            var ids = Items().Select(i => catalog.TryGetId(i, out uint id) ? id : 0).Where(i => i != 0).ToArray();
            Debug.Log($"[Station] The spawner has {ids.Length} items.");
            var data = new byte[1 + ids.Length * 4];
            data[0] = Ok;
            for (int i = 0; i < ids.Length; i++) PosePacket.Write(data, 1 + i * 4, ids[i]);
            return data;
        }

        private byte Pay(ulong from, uint id)
        {
            if (!catalog.TryGetValue(id, out var item) || !Items().Contains(item)) return Gone;
            var cost = item.TryGetProperty<ItemVendableDef>(out var price) ? price.Currencies : default;
            if (!Covers(EconomyManager.GetCurrencies(), cost)) return Poor;
            EconomyManager.SubtractCurrency(cost);
            SaveManager.CurrentProfile.Save(true);
            nextCard = 0;
            Changes++;
            Debug.Log($"[Station] Player={from} spawned {item.name} with this player's resources.");
            return Ok;
        }
    }
}
