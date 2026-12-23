using System.Collections.Generic;
using Footlong;
using Footlong.Ballistics.Content;
using Footlong.Content;
using Footlong.FirearmModules;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        private readonly List<ItemState.Cartridge> cartridgeBuffer = new List<ItemState.Cartridge>();

        private static Chamber[] One(FirearmBase gun) => new[] { gun.GetBarrel(0).chamber };

        internal static ChamberState Chambered(FirearmBase gun)
        {
            var state = ChamberState.Empty;
            foreach (var chamber in gun is SelfLoadingFirearm ? One(gun) : ManualGun.Chambers(gun))
            {
                if (!chamber.Loaded()) continue;
                if (!chamber.LoadedRound().fired) return ChamberState.Live;
                state = ChamberState.Spent;
            }
            return state;
        }

        private static void BindAction(View view, FirearmBase gun, Dictionary<Renderer,Renderer> copies)
        {
            view.Manual = true;
            view.SlideHandles = System.Array.Empty<GrabPoint>();
            view.Slide = new GameObject("Action").transform;
            view.Slide.SetParent(view.Root,false);
            var anchor = ManualGun.Anchor(gun);
            view.SlideOrigin = anchor;
            if (!ManualGun.Moving(gun,out var part,out var axis,out float amount)) return;
            view.Stroke = amount;
            if (axis != default)
            {
                view.Slide.localPosition = gun.transform.InverseTransformPoint(part.position);
                view.SlideOrigin = anchor-view.Slide.localPosition;
                view.Swing = gun.transform.InverseTransformDirection(part.TransformDirection(axis)).normalized;
            }
            else view.Stroke = -amount;
            foreach (var pair in copies)
                if (pair.Key.transform.IsChildOf(part)) pair.Value.transform.SetParent(view.Slide,true);
        }

        private void CaptureCartridge(Transform root, Transform t, RoundData data, bool chambered)
        {
            if (!t || data == null || !data.def || !items.TryGetId(data.def, out var id)) return;
            var p = root.InverseTransformPoint(t.position);
            var q = Quaternion.Inverse(root.rotation) * t.rotation;
            var pose = new TrackedPose(p.x, p.y, p.z, q.x, q.y, q.z, q.w);
            if (pose.IsValid && p.sqrMagnitude <= 4)
                cartridgeBuffer.Add(new ItemState.Cartridge(id, pose, data.fired, chambered));
        }

        private ItemState.Cartridge[] CaptureDisplays(Transform root, FirearmBase gun, Magazine magazine, int parts)
        {
            cartridgeBuffer.Clear();
            if (gun)
            {
                // The first entry has to agree with the reported chamber state,
                // so live rounds go ahead of spent ones.
                var chambers = gun is SelfLoadingFirearm ? One(gun) : ManualGun.Chambers(gun);
                int room = ItemState.DisplayLimit(parts);
                for (int pass = 0; pass < 2; pass++)
                    foreach (var chamber in chambers)
                        if (chamber.Loaded() && chamber.LoadedRound().fired == (pass == 1) &&
                            cartridgeBuffer.Count < System.Math.Min(room,ItemState.MaxChambers))
                            CaptureCartridge(root, chamber.transform, chamber.LoadedRound(), true);
            }
            if (magazine && magazine.RoundDisplays != null)
            {
                int limit = ItemState.DisplayLimit(parts);
                int count = Mathf.Min(magazine.RoundCount(), magazine.RoundDisplays.Length);
                for (int i = 0; i < count && cartridgeBuffer.Count < limit; i++)
                {
                    var display = magazine.RoundDisplays[i];
                    if (display?.Data != null && display.gameObject && display.gameObject.activeInHierarchy)
                        CaptureCartridge(root, display.transform, display.Data, false);
                }
            }
            return cartridgeBuffer.Count == 0 ? null : cartridgeBuffer.ToArray();
        }

        // Native RoundDisplay creates mesh renderers only. Never spawn a second
        // physical cartridge that could be picked up, chambered or saved.
        private void RenderDisplays(View view, ItemState state)
        {
            if (state.DisplayCount == 0 && view.Displays == null) return;
            var displays = view.Displays ?? (view.Displays = new List<RoundDisplay>());
            while (displays.Count > state.DisplayCount)
            {
                int last = displays.Count - 1;
                displays[last]?.Dispose();
                displays.RemoveAt(last);
            }
            for (int i = 0; i < state.DisplayCount; i++)
            {
                var d = state.Displays[i];
                if (i == displays.Count) displays.Add(null);
                var display = displays[i];
                if (display == null || view.State.Displays[i].Item != d.Item ||
                    view.State.Displays[i].Fired != d.Fired)
                {
                    display?.Dispose();
                    displays[i] = null;
                    if (!items.TryGetValue(d.Item, out var def) || !def.TryGetProperty<ItemRoundDef>(out var round)) continue;
                    var models = RoundModelCache.GetCachedRoundData(round);
                    if ((d.Fired ? models.FiredModels : models.UnfiredModels).Length == 0) continue;
                    displays[i] = display = new RoundDisplay(new RoundData(def) { fired = d.Fired });
                    display.transform.SetParent(view.Root, false);
                }
                display.transform.SetLocalPositionAndRotation(Position(d.Pose), Rotation(d.Pose));
            }
        }

        internal bool HasCartridge(uint id, bool chambered)
        {
            if (!views.TryGetValue(id, out var view) || view.Displays == null) return false;
            for (int i = 0; i < view.Displays.Count; i++)
            {
                var display = view.Displays[i];
                if (display != null && view.State.Displays[i].Chambered == chambered &&
                    !display.Data.fired && display.gameObject.activeInHierarchy &&
                    display.gameObject.GetComponentInChildren<MeshRenderer>()) return true;
            }
            return false;
        }
    }
}
