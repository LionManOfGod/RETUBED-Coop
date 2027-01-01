using System;
using System.Linq;
using System.Reflection;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // A guest holding the real card slides it in with the game's own reader. The
    // host then runs the card through its reader, which opens the lock for everyone.
    internal sealed partial class FacilityDoors
    {
        private static readonly MethodInfo startInserting = AccessTools.Method(typeof(SecCardSlot), "StartInserting"),
            noMore = AccessTools.Method(typeof(SecCardSlot), "NoMoreInteraction");
        private static readonly FieldInfo slider = CardField("insertInteractable"), original = CardField("cardOriginal");
        private bool[] swiped;
        internal Action<int, Interactable> Swiped;

        private void StartSwipes()
        {
            swiped = new bool[readers.Length];
            if (guest) patch.Patch(AccessTools.Method(typeof(SecCardSlot), "AcceptCard"),
                prefix: new HarmonyMethod(typeof(FacilityDoors), nameof(AcceptSwipe)));
        }

        // The host fires the reader's events. The guest shows the same result now.
        private static bool AcceptSwipe(SecCardSlot __instance)
        {
            var owner = cardOwner;
            int i = owner == null || !owner.guest ? -1 : Array.IndexOf(owner.readers, __instance);
            if (i < 0) return true;
            accepted.SetValue(__instance, true);
            inserting.SetValue(__instance, false);
            var card = (Interactable)slider.GetValue(__instance);
            card.OnDrop += (Interactable.InteractEvent)Delegate.CreateDelegate(typeof(Interactable.InteractEvent), __instance, noMore);
            ((GameObject)acceptLight.GetValue(__instance)).SetActive(true);
            if (!owner.cards[i].Accepted) sound.Invoke(__instance, new object[] { true });
            owner.swiped[i] = true;
            owner.QuietGrids(i);
            if (original.GetValue(__instance) is SecCard used && used) owner.Swiped?.Invoke(i, used.Interactable);
            return false;
        }

        internal bool Swipe(int index, Interactable item, ulong player)
        {
            if (guest || cards == null || (uint)index >= readers.Length || !session.Playing || !session.CanInteract(player)) return false;
            var reader = readers[index];
            if (!reader || !reader.isActiveAndEnabled || reader.Unlocked || (bool)inserting.GetValue(reader) ||
                !item.TryGetComponent<SecCard>(out var card) || !(bool)canUnlock.Invoke(reader, new object[] { card })) return false;
            cardIds[index] = contents[index] = 0;
            if (item.TryGetComponent<SerializableObjectRoot>(out var root))
                shared.Catalog.TryGetId(root.ItemDef.GetAsset(), out contents[index]);
            startInserting.Invoke(reader, new object[] { card });
            return true;
        }

        // Both computers pick the same reader and the card that opens it.
        internal int TrialReader(out ItemDef card)
        {
            card = null;
            var defs = ContentLoadManager.GetAssetsOfType<ItemDef>().Where(d => d && d.name.StartsWith("SecCard_", StringComparison.Ordinal))
                .OrderBy(d => d.name, StringComparer.Ordinal).ToArray();
            for (int i = 0; i < readers.Length; i++)
                foreach (var def in defs)
                {
                    if (!readers[i] || !readers[i].isActiveAndEnabled) break;
                    var handle = def.Prefab.GetHandle();
                    try
                    {
                        if (!handle.Object.TryGetComponent<SecCard>(out var found) || !readers[i].CanUnlockWith(found)) continue;
                        card = def;
                        return i;
                    }
                    finally { handle.Release(); }
                }
            throw new InvalidOperationException("No keycard reader to test.");
        }

        internal bool TrialOpen(int index) => readers[index].Unlocked && cards[index].Accepted;
        internal void TrialTouch(int index, Interactable card)
        {
            var reader = readers[index];
            var solid = card.GetComponentsInChildren<Collider>().First(c => c.attachedRigidbody == card.Rigidbody);
            if (!InsertCard(reader, solid)) throw new InvalidOperationException("The guest's reader refused a real card.");
            reader.OnTriggerEnter(solid);
            if (!(bool)inserting.GetValue(reader)) throw new InvalidOperationException("The guest's reader did not take the card.");
        }

        private static readonly AccessTools.FieldRef<DoorControlButton, BoolTimer> pressDelay =
            AccessTools.FieldRefAccess<DoorControlButton, BoolTimer>("pressDelay");
        private static readonly MethodInfo pressSound = AccessTools.Method(typeof(DoorControlButton), "PlayPressSound");
        private static readonly FieldInfo pressParticle = AccessTools.Field(typeof(DoorControlButton), "pressParticle");

        // The host moves the door. The click and spark belong to the finger on it.
        private static void ShowPress(DoorControlButton button)
        {
            pressSound.Invoke(button, new object[] { true });
            if (pressParticle.GetValue(button) is ParticleSystem spark && spark) spark.Play();
        }
    }
}
