using System;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedStores
    {
        private long started, releaseUntil;
        private uint target, product, delivered;
        private bool collected;
        private int price, solo;
        private bool funded;
        private readonly bool handheld;
        private long scanAt;
        private TrackedPose initial;
        public bool Verified { get; private set; }
        public bool Testing => trial && !Verified;

        public PoseFrame Reach(PoseFrame frame)
        {
            if (delivered != 0)
            {
                var parcel = shared.States().FirstOrDefault(x => x.Id == delivered);
                var hand = parcel.Pose;
                if (!hand.IsValid) return shared.Request(frame,false,false);
                var eye = new TrackedPose(hand.X,hand.Y+.1f,hand.Z,0,0,0,1);
                return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,eye,hand,hand),
                    false,!collected && now >= releaseUntil);
            }
            if (target == 0)
            {
                var offer = shared.States().FirstOrDefault(x => x.Stock.Price > 0);
                if (offer.Id == 0) return shared.Request(frame,false,false);
                initial = offer.Pose;
                target = offer.Id;
                product = offer.Stock.Product;
                price = offer.Stock.Price;
                releaseUntil = now+400;
                Debug.Log($"[Store] Reaching box={target} product={product} price={price}");
            }
            if (!funded && session.LocalBalance == price)
            {
                funded = true;
                releaseUntil = now+350;
            }
            var state = shared.States().FirstOrDefault(x => x.Id == target);
            var p = state.Pose;
            if (!p.IsValid) p = initial;
            var head = new TrackedPose(p.X,p.Y+.05f,p.Z,0,0,0,1);
            var left = p;
            if (handheld && now >= releaseUntil && state.Owner == session.LocalId && !shared.Retired(target))
            {
                var till = tills.First(x => x.type == StoreCheckOut.Type.Handheld);
                var view = shared.DisplayedBox(target);
                var volume = (Volume)scanVolume.GetValue(till);
                var code = view.barCodePoints[0];
                var root = view.gameObject.transform;
                var facing = code.WorldRotation(root)*Vector3.forward;
                var turn = Quaternion.FromToRotation(till.transform.forward,-facing);
                var center = volume.shape == Volume.Shape.Box ? volume.boxBounds.center : volume.shapeCenter;
                var origin = code.WorldPosition(root) - turn*(volume.transform.TransformPoint(center)-till.transform.position);
                var q = turn*till.transform.rotation;
                left = new TrackedPose(origin.x,origin.y,origin.z,q.x,q.y,q.z,q.w);
                if (scanAt == 0) scanAt = now+400;
                if (now >= scanAt)
                {
                    scanAt = now+1200;
                    Debug.Log($"[Store] Handheld requested={RequestScan(till,left)} distance={Vector3.Distance(origin,root.position)}");
                }
            }
            else scanAt = 0;
            return shared.Request(new PoseFrame(frame.Sequence,frame.TimeMilliseconds,head,left,p),false,now >= releaseUntil);
        }

        private void Inspect()
        {
            if (started == 0) { started = now; solo = EconomyManager.CurrentMoney; }
            if (now-started > 20000) throw new TimeoutException($"Store trial stalled box={target} funded={funded} price={price}");
            if (!guest && target == 0)
            {
                foreach (var box in stock)
                {
                    if (!box || !box.Shape.gameObject) continue;
                    var item = box.GetComponent<Interactable>();
                    ulong buyer = shared.CurrentHolder(item,now);
                    if (buyer == 0 || buyer == session.LocalId) continue;
                    target = shared.LooseId(item);
                    if (!shared.Catalog.TryGetId(box.Contents,out product)) throw new InvalidOperationException("Missing product.");
                    price = box.PriceWithDiscount;
                    if (handheld) break;
                    var till = tills.First(x => x.store == box.store && x.type == StoreCheckOut.Type.Static);
                    var volume = (Volume)AccessTools.Field(typeof(StoreCheckOut),"scanVolume").GetValue(till);
                    var code = box.Shape.barCodePoints[0];
                    var shape = box.Shape.gameObject.transform;
                    var facing = code.WorldRotation(shape)*Vector3.forward;
                    till.transform.rotation = Quaternion.FromToRotation(till.transform.forward,-facing)*till.transform.rotation;
                    var center = volume.shape == Volume.Shape.Box ? volume.boxBounds.center : volume.shapeCenter;
                    till.transform.position += code.WorldPosition(shape)-volume.transform.TransformPoint(center);
                    Debug.Log($"[Store] Testing box={target} product={product} price={price} aligned={Matches(till,box)} denied={box.store.DisallowCheckout()}");
                    break;
                }
            }
            if (!funded || session.LocalBalance != 0 || (guest ? !shared.Retired(target) : shared.FindBody(target) != null)) return;
            var products = shared.States().Where(x => x.Content == product).ToArray();
            if (products.Length == 0) return;
            if (products.Length != 1 || EconomyManager.CurrentMoney != solo)
                throw new InvalidOperationException($"Incorrect delivery count={products.Length}");
            if (delivered == 0)
            {
                delivered = products[0].Id;
                releaseUntil = now+300;
            }
            if (products[0].Id != delivered) throw new InvalidOperationException("Purchased item changed identity.");
            if (products[0].Owner != 0 && (guest ? products[0].Owner == session.LocalId : products[0].Owner != session.LocalId)) collected = true;
            if (!collected || products[0].Owner != 0) return;
            Debug.Log($"[Store] PASS checkout box={target} product={product} item={products[0].Id} price={price}");
            Verified = true;
        }

        private void Rejected(StoreBox box,ulong buyer,int amount)
        {
            if (funded || amount <= 0 || wallets.Balance(buyer) != 0 || box.Purchased ||
                !wallets.Deposit(buyer,uint.MaxValue-3,amount)) throw new InvalidOperationException("Unexpected store rejection.");
            funded = true;
            Debug.Log("[Store] PASS insufficient funds rejected");
        }

        private void Bought(ulong buyer,int amount)
        {
            if (!funded || amount != price || buyer == session.LocalId || wallets.Balance(buyer) != 0)
                throw new InvalidOperationException("Incorrect buyer.");
        }
    }
}
