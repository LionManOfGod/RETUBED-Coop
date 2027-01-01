using System;
using System.Collections.Generic;
using Footlong.Serialization;
using UnityEngine;

namespace RetubedCoop
{
    // Guests see a copy of what lies around, made from the plain item. For an outfit's shirt that copy had the
    // pictures of whoever looked at it. The host tells which outfit each one is, by the number the shirt carries.
    internal sealed partial class SharedItems
    {
        private const int ShirtChannel = 8, MostShirts = 64;
        private float shirtsAt;

        private void UpdateShirts()
        {
            if (Time.unscaledTime < shirtsAt) return;
            shirtsAt = Time.unscaledTime + .4f;
            if (!guest)
            {
                var data = new List<byte>();
                foreach (var pair in bodies)
                {
                    if (!pair.Key || pair.Value.Away || data.Count >= MostShirts * 8 || !pair.Key.GetComponent<OutfitShirt>() ||
                        !pair.Key.TryGetComponent<SerializableObjectRoot>(out var root)) continue;
                    data.AddRange(BitConverter.GetBytes(pair.Value.Lease.Id));
                    data.AddRange(BitConverter.GetBytes(root.InstanceSeed));
                }
                if (data.Count != 0 || toldShirts) session.SetWord(ShirtChannel, data.ToArray());
                toldShirts |= data.Count != 0;
                return;
            }
            var word = session.WordOf(session.HostId, ShirtChannel);
            if (word == null) return;
            for (int i = 0; i + 8 <= word.Length; i += 8)
            {
                if (!views.TryGetValue(BitConverter.ToUInt32(word, i), out var view) || !view.Root ||
                    !view.Asset.Object || !view.Asset.Object.GetComponent<OutfitShirt>()) continue;
                if (!view.Root.TryGetComponent<OutfitShirt>(out var shirt)) shirt = view.Root.gameObject.AddComponent<OutfitShirt>();
                shirt.Seed = BitConverter.ToInt32(word, i + 4);
            }
        }
        private bool toldShirts;
    }
}
