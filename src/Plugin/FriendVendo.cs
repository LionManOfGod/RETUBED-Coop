using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using TMPro;
using UnityEngine;
using ItemType = Footlong.Content.ItemSpawnerDef.ItemType;

namespace RetubedCoop
{
    // The screen on another player's vendo: what they have, their upgrades and their spawner.
    internal sealed class FriendVendo : TouchScreen
    {
        private const int UpgradeRows = 7, ItemRows = 12;
        private static readonly (string Name, ItemType Kind)[] kinds =
        {
            ("Guns", ItemType.Firearm | ItemType.SosigWeapon), ("Magazines", ItemType.RoundContainer), ("Ammo", ItemType.Round), ("Parts", ItemType.Attachment | ItemType.Module),
            ("Explosives", ItemType.Explosive), ("Melee", ItemType.MeleeWeapon), ("Other", ItemType.Tool | ItemType.Misc)
        };

        private readonly PoseSession session;
        private readonly CombatItems catalog;
        private readonly ulong owner;
        private readonly List<BaseUpgradeDef> upgrades;
        private readonly Action<ItemDef> arrive;
        private List<ItemDef> items;
        private bool spawner, waiting;
        private int page, kind;
        private uint version;
        private string message = "";
        private long nextAsk;
        private StationCard card;
        private string who;
        internal int Items => items?.Count ?? -1;
        internal string Message => message;

        internal FriendVendo(PoseSession session, CombatItems catalog, ulong owner, List<BaseUpgradeDef> upgrades, Transform parent, Action<ItemDef> arrive) : base("Friend's vendo", 1500, 750, parent)
        {
            this.session = session;
            this.catalog = catalog;
            this.owner = owner;
            this.upgrades = upgrades;
            this.arrive = arrive;
        }

        internal void Update(Player player, long now, bool near)
        {
            if (!(session.CardOf(owner) is { } latest)) return;
            card = latest;
            who = session.NameOf(owner) ?? "This player";
            if (near && spawner && items == null && now > nextAsk)
            {
                nextAsk = now + 4000;
                Ask(new[] { StationDesk.List }, answer =>
                {
                    if (answer == null || answer[0] != StationDesk.Ok) return;
                    items = new List<ItemDef>();
                    for (int i = 1; i + 4 <= answer.Length; i += 4) if (catalog.TryGetValue(PosePacket.Read(answer, i), out var item)) items.Add(item);
                    items = items.OrderBy(NameOf).ToList();
                }, now);
            }
            Refresh();
            if (near && !waiting) Touch(player);
        }

        private void Ask(byte[] question, Action<byte[]> done, long now)
        {
            waiting = true;
            version++;
            if (session.Call(owner, question, answer => { waiting = false; version++; done(answer); }, now)) return;
            waiting = false;
            message = "They are not here right now.";
        }

        private static string NameOf(ItemDef item) => item.TryGetProperty<ItemSpawnerDef>(out var entry) && !string.IsNullOrEmpty(entry.ItemName) ? entry.ItemName : item.name;

        private static string Price(Currencies cost)
        {
            var parts = new List<string>();
            if (cost.Meat != 0) parts.Add(cost.Meat + " meat");
            if (cost.Metal != 0) parts.Add(cost.Metal + " metal");
            if (cost.Mustard != 0) parts.Add(cost.Mustard + " mustard");
            if (cost.Money != 0) parts.Add("$" + cost.Money);
            return parts.Count == 0 ? "Free" : string.Join("   ", parts);
        }

        protected override string State()
        {
            var levels = session.LevelsOf(owner);
            return string.Join("|", who, card.Meat, card.Metal, card.Mustard, card.Money, card.Upgrades, card.Spawner, session.Station, spawner, page, kind, version, message, items?.Count,
                levels == null ? "" : string.Join(",", levels.Values));
        }

        protected override void Draw()
        {
            Text(-370, 330, 700, 60, who, 46, Color.white, TextAlignmentOptions.Left, true);
            Text(330, 330, 780, 50, $"{card.Meat} meat    {card.Metal} metal    {card.Mustard} mustard    ${card.Money}", 30, HubStyle.Soft, TextAlignmentOptions.Right);
            Button("Upgrades", -600, 262, 260, 62, 30, () => Turn(false), !spawner);
            Button("Spawner", -326, 262, 260, 62, 30, () => Turn(true), spawner);
            bool may = card.Allows(spawner ? Sharing.Spawner : Sharing.Upgrades, session.Station);
            int pages = spawner ? DrawItems(may) : DrawUpgrades(may);
            page = Mathf.Clamp(page, 0, pages - 1);
            Text(-230, -335, 1000, 54, waiting ? "Asking..." : message != "" ? message : may ? "What you buy here uses " + who + "'s resources." : "Look only. " + who + " has not allowed you to use this.", 25, HubStyle.Soft);
            if (pages < 2) return;
            Button("<", 400, -335, 100, 58, 34, page > 0 ? () => { page--; version++; } : null);
            Text(530, -335, 140, 50, $"{page + 1} / {pages}", 26, Color.white, TextAlignmentOptions.Center);
            Button(">", 660, -335, 100, 58, 34, page < pages - 1 ? () => { page++; version++; } : null);
        }

        private void Turn(bool to) { spawner = to; page = 0; message = ""; version++; }

        private int DrawUpgrades(bool may)
        {
            var levels = session.LevelsOf(owner);
            for (int i = 0; i < UpgradeRows && page * UpgradeRows + i < upgrades.Count; i++)
            {
                var def = upgrades[page * UpgradeRows + i];
                float y = 185 - i * 70;
                uint id = RoomUpgrades.Id(def.Flag);
                int level = levels != null && levels.TryGetValue(id, out int known) ? known : def.Flag.MinValue, at = level - def.Flag.MinValue, top = def.Flag.MaxValue - def.Flag.MinValue;
                HubStyle.Box(root, "Row", 0, y, 1460, 64, HubStyle.Off);
                Text(-420, y, 580, 54, def.Title.ToString(), 30, Color.white);
                Text(-20, y, 180, 54, $"Level {at} / {top}", 27, HubStyle.Soft, TextAlignmentOptions.Center);
                if (at < 0 || at >= def.Levels.Count || level >= def.Flag.MaxValue) { Text(610, y, 180, 54, "Done", 27, HubStyle.Soft, TextAlignmentOptions.Center); continue; }
                Text(300, y, 420, 54, Price(def.Levels[at].Cost), 25, HubStyle.Soft, TextAlignmentOptions.Center);
                var name = def.Title.ToString();
                Button("Buy", 620, y, 180, 54, 28, may ? () => Buy(name, id, level) : null);
            }
            return Mathf.Max(1, (upgrades.Count + UpgradeRows - 1) / UpgradeRows);
        }

        internal void TrialBuy(BaseUpgradeDef def, int level) => Buy(def.Title.ToString(), RoomUpgrades.Id(def.Flag), level);

        private void Buy(string name, uint id, int level)
        {
            var question = new byte[6];
            question[0] = StationDesk.Buy;
            PosePacket.Write(question, 1, id);
            question[5] = (byte)level;
            Ask(question, answer => message = Said(answer, name + " is upgraded."), Now());
        }

        internal static Func<long> Now;

        private string Said(byte[] answer, string good) => answer == null ? "No answer from " + who + "." : answer[0] switch
        {
            StationDesk.Ok => good,
            StationDesk.Poor => who + " does not have enough resources.",
            StationDesk.Gone => "That has changed. Please try again.",
            _ => who + "'s game said no."
        };

        private int DrawItems(bool may)
        {
            for (int i = 0; i < kinds.Length; i++)
            {
                int to = i;
                Button(kinds[i].Name, -640 + i * 200, 190, 192, 54, 25, () => { kind = to; page = 0; version++; }, kind == i);
            }
            if (items == null) { Text(0, 0, 1000, 60, "Loading...", 30, HubStyle.Soft, TextAlignmentOptions.Center); return 1; }
            var list = items.Where(i => i.TryGetProperty<ItemSpawnerDef>(out var entry) && (entry.Type & kinds[kind].Kind) != 0).ToList();
            if (list.Count == 0) Text(0, 0, 1000, 60, "Nothing unlocked here yet.", 30, HubStyle.Soft, TextAlignmentOptions.Center);
            for (int i = 0; i < ItemRows && page * ItemRows + i < list.Count; i++)
            {
                var item = list[page * ItemRows + i];
                float x = i % 2 == 0 ? -368 : 368, y = 122 - i / 2 * 70;
                HubStyle.Box(root, "Row", x, y, 724, 64, HubStyle.Off);
                Text(x - 160, y + 13, 390, 34, NameOf(item), 27, Color.white);
                Text(x - 160, y - 17, 390, 26, Price(item.TryGetProperty<ItemVendableDef>(out var price) ? price.Currencies : default), 19, HubStyle.Soft);
                Button("Spawn", x + 270, y, 170, 54, 28, may ? () => Spawn(item) : null);
            }
            return Mathf.Max(1, (list.Count + ItemRows - 1) / ItemRows);
        }

        internal ItemDef TrialSpawn()
        {
            var item = items.First(i => i.TryGetProperty<ItemSpawnerDef>(out var entry) && (entry.Type & ItemType.RoundContainer) != 0);
            Spawn(item);
            return item;
        }

        private void Spawn(ItemDef item)
        {
            if (!catalog.TryGetId(item, out uint id)) return;
            var question = new byte[5];
            question[0] = StationDesk.Spawn;
            PosePacket.Write(question, 1, id);
            Ask(question, answer =>
            {
                message = Said(answer, NameOf(item) + " is on the shelf.");
                if (answer != null && answer[0] == StationDesk.Ok) arrive(item);
            }, Now());
        }
    }
}
