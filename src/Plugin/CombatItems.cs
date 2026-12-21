using System;
using System.Collections.Generic;
using Footlong.Content;

namespace RetubedCoop
{
    internal sealed class CombatItems
    {
        private readonly Dictionary<ItemDef, uint> ids = new Dictionary<ItemDef, uint>();
        private readonly Dictionary<uint, ItemDef> items = new Dictionary<uint, ItemDef>();

        public CombatItems()
        {
            foreach (var item in ContentLoadManager.GetAssetsOfType<ItemDef>())
            {
                uint id = 2166136261;
                foreach (char ch in item.RefId.ToString()) id = unchecked((id ^ ch) * 16777619);
                if (id == 0 || items.ContainsKey(id))
                    throw new InvalidOperationException("Ambiguous remote item: " + item.name);
                items.Add(id, item);
                ids.Add(item, id);
            }
        }

        public ItemDef this[uint id] => items[id];
        public bool TryGetValue(uint id, out ItemDef item) => items.TryGetValue(id, out item);
        public bool TryGetId(ItemDef item, out uint id) => ids.TryGetValue(item, out id);

        public ItemDef TrialItem(string reference)
        {
            foreach (var item in items.Values)
                if (item.RefId.ToString() == reference) return item;
            throw new InvalidOperationException("Missing trial item " + reference);
        }
    }
}
