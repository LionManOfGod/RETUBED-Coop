using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class FacilityDoors
    {
        private const uint UnlockedBit = 1u << 31;
        private static readonly System.Reflection.FieldInfo balance = AccessTools.Field(typeof(CoinLock), "balance"),
            display = AccessTools.Field(typeof(CoinLock), "balanceDisplay"),
            unlocked = AccessTools.Field(typeof(CoinLock), "unlocked");
        private static readonly System.Reflection.MethodInfo lights = AccessTools.Method(typeof(CoinLock), "UpdateLights");
        private static readonly System.Reflection.MethodInfo deposit = AccessTools.Method(typeof(CoinSlot), "Deposit");
        private static FacilityDoors payment;
        private readonly Dictionary<CoinSlot, int> slots = new Dictionary<CoinSlot, int>();
        private CoinLock[] locks;
        private uint[] totals;
        private long[] cooldown;
        private SharedItems shared;

        private void IndexLocks(Action<int> add)
        {
            locks = Object.FindObjectsByType<CoinLock>(FindObjectsSortMode.None)
                .Where(l => l.depositSlot).OrderBy(l => l.transform.position.x)
                .ThenBy(l => l.transform.position.y).ThenBy(l => l.transform.position.z)
                .ThenBy(l => l.transform.eulerAngles.y).ToArray();
            if (locks.Length > PoseSession.MaxCoinLocks) throw new InvalidOperationException("Too many coin locks.");
            totals = new uint[locks.Length];
            cooldown = new long[locks.Length];
            add(locks.Length);
            for (int i = 0; i < locks.Length; i++)
            {
                var gate = locks[i];
                var p = gate.depositSlot.transform.position;
                add(Mathf.RoundToInt(p.x*100));
                add(Mathf.RoundToInt(p.y*100));
                add(Mathf.RoundToInt(p.z*100));
                add(gate.Cost);
                slots.Add(gate.depositSlot, i);
            }
            Debug.Log("[Campaign] Coin locks=" + locks.Length + " costs=" + string.Join(",", locks.Select(l => l.Cost)));
        }

        private void StartLocks(SharedItems items)
        {
            testPayment = trial && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_COIN_LOCK") == "1";
            if (testPayment) PreparePayment();
            if (locks.Length == 0) return;
            shared = items;
            payment = this;
            if (guest) session.CoinLocksReceived += ApplyLocks;
            patch.Patch(AccessTools.Method(typeof(CoinSlot), "OnTriggerStay"),
                prefix: new HarmonyMethod(typeof(FacilityDoors), nameof(Pay)));
        }

        private void StopLocks()
        {
            session.CoinLocksReceived -= ApplyLocks;
            if (payment == this) payment = null;
        }

        private static bool Pay(CoinSlot __instance, Collider __0)
        {
            var owner = payment;
            if (owner == null || !owner.slots.TryGetValue(__instance, out int index)) return true;
            if (owner.guest) return owner.session.Playing && Handovers.TakesCoin(__0.attachedRigidbody);
            if (!owner.guest && owner.session.Playing && __instance.isActiveAndEnabled &&
                owner.now >= owner.cooldown[index] && __0.attachedRigidbody)
                owner.Deposit(index, __0.attachedRigidbody);
            return false;
        }

        private void Deposit(int index, Rigidbody body)
        {
            var gate = locks[index];
            if (!gate || gate.Unlocked || !gate.isActiveAndEnabled) return;
            var held = body.GetComponent<Interactable>();
            ulong payer = shared.CurrentHolder(held, now);
            if (payer == 0 || !session.CanInteract(payer)) return;
            var bundle = body.GetComponent<MultiGrabInstance>();
            if (bundle && bundle.children.Count == 0) return;
            var coin = bundle ? bundle.children[0].GetComponent<Interactable>() : held;
            if (!coin || !coin.isActiveAndEnabled) return;
            var money = SerializableObjectRoot.GetItemDefProperty<ItemMoneyDef>(coin.gameObject);
            if (!money || money.Denomination <= 0 || gate.depositSlot.onDeposit == null) return;
            if (testPayment && payer == session.LocalId) throw new InvalidOperationException("Expected guest payment.");
            if (testPayment && !checkedCoin) CheckDownedCoin(payer,index,body,held);
            cooldown[index] = now + 200;
            if (bundle)
                DownedFireGate.WithHandCollider(held.MainHoldingHand, () => bundle.RemoveChild(bundle.children[0]));
            shared.Consume(coin);
            deposit.Invoke(gate.depositSlot, new object[] { money });
        }

        internal int LockIndex(CoinSlot slot) => slots.TryGetValue(slot, out int index) ? index : -1;

        // A guest put their own coin in.
        internal bool PayFor(int index, ItemMoneyDef money, ulong payer, out Transform slot)
        {
            slot = null;
            if (locks == null || index < 0 || index >= locks.Length || !locks[index]) return false;
            var gate = locks[index];
            slot = gate.depositSlot.transform;
            if (gate.Unlocked || !gate.isActiveAndEnabled || money.Denomination <= 0 || gate.depositSlot.onDeposit == null || !session.CanInteract(payer)) return false;
            deposit.Invoke(gate.depositSlot, new object[] { money });
            return true;
        }

        private uint[] CaptureLocks()
        {
            for (int i = 0; i < locks.Length; i++)
                if (locks[i]) totals[i] = (uint)(int)balance.GetValue(locks[i]) | (locks[i].Unlocked ? UnlockedBit : 0);
            return totals;
        }

        private void ApplyLocks(byte[] packet, int offset, int count)
        {
            if (count != locks.Length) return;
            for (int i = 0; i < count; i++)
            {
                var gate = locks[i];
                uint value = PosePacket.Read(packet, offset + i*4);
                if (!gate || totals[i] == value) continue;
                int paid = (int)(value & ~UnlockedBit);
                bool open = (value & UnlockedBit) != 0;
                balance.SetValue(gate, paid);
                ((RotaryNumberDisplay)display.GetValue(gate)).SetValue(paid);
                // Only the host invokes onUnlock. Door state arrives in this same snapshot.
                if (gate.Unlocked != open)
                {
                    unlocked.SetValue(gate, open);
                    gate.depositSlot.enabled = !open;
                    lights.Invoke(gate, new object[] { open });
                }
                totals[i] = value;
            }
        }
    }
}
