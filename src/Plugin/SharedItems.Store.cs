using Footlong;
using Footlong.Content;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        internal System.Func<Interactable,bool> AcceptPickup;
        internal bool HasDeliverySpace => bodies.Count < Limit;

        internal bool DeliverProduct(Interactable item,ItemDef product)
        {
            if (!item || !item.Rigidbody || item.IsCompoundBody || bodies.Count >= Limit) return false;
            if (Deploy(item)) return true;
            if (guest || !items.TryGetId(product,out uint content)) return false;
            bodies.Add(item,new Body { Lease=new ItemLease(++nextId),Content=content,Generated=true });
            return true;
        }

        internal uint StockEpoch(Interactable item) =>
            item && bodies.TryGetValue(item,out var body) && body.Stock ? body.Lease.Epoch : 0;

        internal bool StockBox(StoreBox box)
        {
            var item = box.GetComponent<Interactable>();
            if (!item || !box.Contents || !items.TryGetId(box.Contents,out _)) return false;
            if (bodies.ContainsKey(item) || bodies.Count >= Limit) return false;
            var key = (ExternalReference<ItemDef>)AccessTools.Field(typeof(Store),"boxDef").GetValue(box.store);
            if (!key.TryGetAsset(out var def) || !items.TryGetId(def,out uint content)) return false;
            if (!item.Rigidbody || item.IsCompoundBody) return false;
            var body = new Body { Stock=box, Lease=new ItemLease(++nextId), Content=content, Generated=true };
            bodies.Add(item,body);
            return true;
        }

        internal void Sell(Interactable item, ulong buyer)
        {
            if (!bodies.TryGetValue(item,out var body)) return;
            body.Parcel = body.Stock;
            body.Stock = null;
            body.Buyer = buyer;
        }

        internal StoreBox.BoxShape DisplayedBox(uint id) => views.TryGetValue(id,out var view) ? view.Box?.shape : null;

        // Configure the native box under an inactive parent. Only the selected
        // display mesh and its labels enter the guest scene.
        private sealed class BoxDisplay
        {
            internal readonly StoreBox.BoxShape shape;
            private readonly ObjectHandle<Texture2D> decal;
            private readonly Material material;
            internal readonly PullStrip Strip;
            private bool sold;

            public BoxDisplay(Transform root,GameObject prefab,ItemDef product,ItemState.Offer stock)
            {
                var hidden = new GameObject("Stock template");
                hidden.SetActive(false);
                try
                {
                    var box = Object.Instantiate(prefab,hidden.transform,false).GetComponent<StoreBox>();
                    box.customPrice = stock.Price;
                    box.SetContents(product,stock.Quantity);
                    decal = (ObjectHandle<Texture2D>)AccessTools.Field(typeof(StoreBox),"loadedDecal").GetValue(box);
                    shape = box.Shape;
                    foreach (var collider in shape.gameObject.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                    material = shape.gameObject.GetComponent<MeshRenderer>().sharedMaterial;
                    Strip = new PullStrip(root,box);
                    shape.gameObject.transform.SetParent(root,false);
                }
                finally { Object.Destroy(hidden); }
            }
            public void SetPrice(int price) => shape.SetPrice(price);
            public void Sell()
            {
                if (sold) return;
                sold = true;
                shape.SetPriceSold();
            }
            public bool Sold => sold;
            public void Dispose()
            {
                Strip.Dispose();
                if (material && decal != null && decal.Object) Object.Destroy(material);
                decal?.Release();
            }
        }
    }
}
