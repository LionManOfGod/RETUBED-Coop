using System;
using System.Collections;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Serialization;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;
using Field = System.Reflection.FieldInfo;

namespace RetubedCoop
{
    internal sealed partial class FacilityDoors
    {
        private static Field CardField(string name) => AccessTools.Field(typeof(SecCardSlot), name);
        private static readonly Field accepted = CardField("accepted"), inserting = CardField("inserting"),
            acceptLight = CardField("acceptLight"), rejectLight = CardField("rejectLight"),
            socket = CardField("insertPosMax"), lockAsset = CardField("secLockAsset");
        private static readonly System.Reflection.MethodInfo canUnlock = AccessTools.Method(typeof(SecCardSlot), "CanUnlockWith"),
            reject = AccessTools.Method(typeof(SecCardSlot), "RejectCoroutine"),
            sound = AccessTools.Method(typeof(SecCardSlot), "PlayResultSound");
        private static FacilityDoors cardOwner;
        private SecCardSlot[] readers;
        private PoseSession.ReaderState[] cards;
        private uint[] cardIds, contents;
        private ObjectHandle<GameObject>[] cardAssets;
        private Transform[] visuals;

        private void IndexReaders(Action<int> add)
        {
            readers = Object.FindObjectsByType<SecCardSlot>(FindObjectsSortMode.None)
                .OrderBy(r => r.transform.position.x).ThenBy(r => r.transform.position.y)
                .ThenBy(r => r.transform.position.z).ThenBy(r => r.transform.eulerAngles.y).ToArray();
            if (readers.Length > PoseSession.MaxReaders) throw new InvalidOperationException("Too many card readers.");
            add(readers.Length);
            foreach (var r in readers)
            {
                var p = r.transform.position;
                add(Mathf.RoundToInt(p.x*100));
                add(Mathf.RoundToInt(p.y*100));
                add(Mathf.RoundToInt(p.z*100));
                add(Mathf.RoundToInt(r.transform.eulerAngles.y));
                var asset = lockAsset.GetValue(r) as SecLockDef;
                if (asset) foreach (char c in asset.RefId.ToString()) add(c);
            }
            Debug.Log("[Campaign] Card readers=" + readers.Length);
        }

        private void StartReaders()
        {
            if (readers.Length == 0) return;
            cards = new PoseSession.ReaderState[readers.Length];
            cardIds = new uint[readers.Length];
            contents = new uint[readers.Length];
            cardAssets = new ObjectHandle<GameObject>[readers.Length];
            visuals = new Transform[readers.Length];
            cardOwner = this;
            StartSwipes();
            if (guest) session.ReadersReceived += ApplyReaders;
            patch.Patch(AccessTools.Method(typeof(SecCardSlot), "OnTriggerEnter"),
                prefix: new HarmonyMethod(typeof(FacilityDoors), nameof(InsertCard)));
        }

        private static bool InsertCard(SecCardSlot __instance, Collider __0)
        {
            var owner = cardOwner;
            if (owner == null) return true;
            int i = Array.IndexOf(owner.readers, __instance);
            if (i < 0) return true;
            if (owner.guest)
                return owner.Swiped != null && owner.session.Playing && owner.session.CanInteract(owner.session.LocalId) &&
                    __0.attachedRigidbody && __0.attachedRigidbody.TryGetComponent<SecCard>(out var own) &&
                    !LevelRecycler.IsActivePreview(own.Interactable);
            if (!owner.session.Playing || !__instance.isActiveAndEnabled ||
                __instance.Unlocked || (bool)inserting.GetValue(__instance) || !__0.attachedRigidbody ||
                !__0.attachedRigidbody.TryGetComponent<SecCard>(out var card)) return false;
            var item = card.Interactable;
            var holder = owner.shared.CurrentHolder(item,owner.now);
            if (holder == 0 || !owner.session.CanInteract(holder)) return false;
            if (owner.testCards && i == owner.readerIndex && item == owner.right && !owner.checkedCard)
                owner.CheckDownedCard(holder, __instance, __0);
            // An invalid remote card stays gripped so the guest can pull it away.
            if (holder != owner.session.LocalId && !(bool)canUnlock.Invoke(__instance,new object[] { card }))
            {
                if (!((GameObject)rejectLight.GetValue(__instance)).activeSelf)
                    __instance.StartCoroutine((IEnumerator)reject.Invoke(__instance,null));
                return false;
            }
            if (owner.releasePending) owner.ObserveReleaseCard(i,item,holder);
            owner.cardIds[i] = owner.shared.LooseId(item);
            owner.contents[i] = 0;
            if (item.TryGetComponent<SerializableObjectRoot>(out var root))
                owner.shared.Catalog.TryGetId(root.ItemDef.GetAsset(), out owner.contents[i]);
            // Native insertion automatically advances when no local hand controls the slider.
            return true;
        }

        private void PublishReaders()
        {
            if (cards == null) return;
            for (int i = 0; i < readers.Length; i++)
            {
                var r = readers[i];
                if (!r) continue;
                cards[i] = r.Unlocked ? new PoseSession.ReaderState(true,false,contents[i],cardIds[i]) :
                    new PoseSession.ReaderState(false,((GameObject)rejectLight.GetValue(r)).activeSelf);
            }
            session.PublishReaders(cards);
        }

        private void ApplyReaders(PoseSession.ReaderState[] states, int count)
        {
            if (count != readers.Length) return;
            for (int i = 0; i < count; i++)
            {
                var r = readers[i];
                var next = states[i];
                if (!r || cards[i].Accepted || (!next.Accepted && next.Rejected == cards[i].Rejected)) continue;
                cards[i] = next;
                if (swiped[i]) continue;
                ((GameObject)rejectLight.GetValue(r)).SetActive(next.Rejected);
                if (next.Accepted || next.Rejected) sound.Invoke(r,new object[] { next.Accepted });
                if (!next.Accepted) continue;
                accepted.SetValue(r,true);
                ((GameObject)acceptLight.GetValue(r)).SetActive(true);
                if (!shared.Catalog.TryGetValue(next.Content,out var def)) continue;
                var handle = cardAssets[i] = def.Prefab.GetHandle();
                if (!handle.Object || !handle.Object.GetComponent<SecCard>()) continue;
                shared.RetireCard(next.LooseId,next.Content);
                var mesh = visuals[i] = new GameObject("Inserted keycard").transform;
                mesh.SetParent((Transform)socket.GetValue(r),false);
                EnemyView.AddRigidMeshes(handle.Object.transform,mesh);
            }
        }

        private void StopReaders()
        {
            if (cardOwner == this) cardOwner = null;
            session.ReadersReceived -= ApplyReaders;
            if (visuals == null) return;
            for (int i = 0; i < visuals.Length; i++)
            {
                if (visuals[i]) Object.Destroy(visuals[i].gameObject);
                cardAssets[i]?.Release();
            }
        }
    }
}
