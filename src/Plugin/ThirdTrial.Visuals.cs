using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PoseSession
    {
        internal ulong ThirdActor;

        internal bool ThirdReady(ulong actor,ulong viewer,long now)
        {
            if (host != null || routes.Count != 2 || profiles.Count != 3 ||
                !profiles.ContainsKey(actor) || !profiles.ContainsKey(viewer) || profiles.Values.Distinct().Count() != 3)
                return false;
            foreach (ulong id in new[]{actor,viewer})
                if (!routes.TryGetValue(id,out var endpoint) || !profileRoutes.TryGetValue(id,out var address) ||
                    !address.Equals(endpoint) || !tracks.TryGetValue(id,out var track) || now-track.ReceivedAt > 400)
                    return false;
            ThirdActor = actor;
            return true;
        }

        internal void ThirdReceipt(ulong id,Appearance look)
        {
            if (ThirdActor != id || !droppedWear.TryGetValue(id,out var table) || table.Mask != look.RemovedGear ||
                table.Sequence != look.Sequence[0] || look.RightStack != 2)
                throw new InvalidOperationException("Wrong third client receipt.");
            Debug.Log($"[Third] receipt owner={id} seq={table.Sequence} stamp={look.EquipmentStamp} mask={table.Mask}");
            var tokens = new HashSet<uint>();
            for (int slot=Appearance.PhysicalSlots; slot<Appearance.DropSlots; slot++)
            {
                uint token = table.Tokens[slot];
                if ((table.Mask & (1u << slot)) == 0) continue;
                if (token == 0 || !tokens.Add(token) || !transferredWear.Contains((id,token)))
                    throw new InvalidOperationException("Invalid third client personal receipt.");
                Debug.Log($"[Third] drop owner={id} seq={table.Sequence} index={slot-Appearance.PhysicalSlots} token={token}");
            }
            if (tokens.Count != 6 || table.Mask != 0xFDD) throw new InvalidOperationException("Expected six personal and four wearable transfers.");
        }

        internal void ThirdNotice(ulong id,Appearance look)
        {
            if (host == null || !inactive.TryGetValue(id,out var parked) || parked.LastWearNotice != look.Sequence[0] ||
                parked.MissingMask != look.RemovedGear || parked.MissingOutfit.HasValue)
                throw new InvalidOperationException("Unconfirmed third client appearance removal.");
        }
    }

    internal sealed partial class PlayerView
    {
        internal ThirdSnapshot CaptureThird(Appearance state) => new ThirdSnapshot(this,state);

        // Save direct Unity references while still live. Nothing here invokes
        // SyncAppearance or hides a mesh on behalf of the renderer.
        internal sealed class ThirdSnapshot
        {
            private readonly PlayerView source;
            private readonly List<GameObject> objects = new();
            private readonly uint stamp, required;
            private readonly uint[] tokens;
            private int removalFrame = -1;
            internal readonly uint Sequence;

            private const uint FixtureWear = 0x1D; // Head, rig, belt and pack
            private readonly List<MeshRenderer> wornMeshes = new();
            private bool headRendered, beltRendered;

            private static bool ActiveMesh(MeshRenderer mesh) =>
                mesh.enabled && mesh.gameObject.activeInHierarchy &&
                mesh.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh &&
                filter.sharedMesh.vertexCount > 0 && mesh.sharedMaterial;

            // The Rookie worn prefab can consist entirely of pockets. Its
            // mount and the holstered gun are separate children of the avatar.
            private void CheckBelt(PlayerView view, Appearance state, Part belt)
            {
                if (view.items[belt.Id].RefId.ToString() != "extref://footlong.base/Item/Belt_Tac_Rookie")
                    throw new InvalidOperationException("Wrong third client trial belt.");
                if (!beltRendered && (!belt.Mount || belt.Mount.parent != view.root ||
                    state.Gear[1].Empty || !belt.Mount.gameObject.activeInHierarchy ||
                    belt.Visuals.Count != 1 || belt.Visuals[0] != belt.Mount.gameObject ||
                    belt.Mount.GetComponentInChildren<Renderer>(true)))
                    throw new InvalidOperationException("Third client belt mount absent or mesh suppressed.");

                // Require the actual pistol under the belt's exact mask bit.
                // Fitting meshes, the independently drawn magazine and coins
                // cannot satisfy this check on behalf of the pistol.
                for (int i=0; i<state.VisibleCount; i++)
                {
                    if (state.PocketMasks[3] != (1u << i) || state.StackSide(i) >= 0 ||
                        view.items[state.Items[i]].RefId.ToString() != "extref://footlong.base/M1911A1") continue;
                    var gun = view.parts[Appearance.Slots+i].Visuals[0].transform;
                    if (gun.parent != view.root) break;
                    var fittings = new List<Transform>();
                    for (int f=0; f<state.FittingCount; f++)
                    {
                        if (state.Fittings[f].Parent != i) continue;
                        var part = view.parts[FirstFitting+f];
                        if (part.Mount != gun || part.Visuals[0].transform.parent != gun)
                            throw new InvalidOperationException("Third client fitting detached from belt pistol.");
                        fittings.Add(part.Visuals[0].transform);
                    }
                    if (fittings.Count == 0) break;
                    var body = gun.GetComponentsInChildren<MeshRenderer>().FirstOrDefault(mesh =>
                        ActiveMesh(mesh) && !fittings.Any(f => mesh.transform.IsChildOf(f)));
                    if (!body) break;
                    wornMeshes.Add(body);
                    return;
                }
                throw new InvalidOperationException("Third client belt pistol was never drawn.");
            }

            private void CaptureWear(PlayerView view, Appearance state)
            {
                for (int i=0; i<Appearance.PhysicalSlots; i++)
                {
                    if ((FixtureWear & (1u << i)) == 0) continue;
                    var part = view.parts[i];
                    if (tokens[i] == 0 || state.Worn[i] == 0 || part == null || part.Id != state.Worn[i])
                        throw new InvalidOperationException($"Third client missing wearable identity at {i}.");
                    int before = wornMeshes.Count;
                    foreach (var obj in part.Visuals)
                    {
                        if (!obj || !obj.transform.IsChildOf(view.root))
                            throw new InvalidOperationException($"Invalid third client wearable root at {i}.");
                        objects.Add(obj);
                        foreach (var mesh in obj.GetComponentsInChildren<MeshRenderer>())
                            if (ActiveMesh(mesh)) wornMeshes.Add(mesh);
                    }
                    if (i == 0) headRendered = wornMeshes.Count > before;
                    else if (i == 3)
                    {
                        beltRendered = wornMeshes.Count > before;
                        CheckBelt(view,state,part);
                    }
                    else if (wornMeshes.Count == before)
                        throw new InvalidOperationException($"Third client wearable {i} has no active mesh.");
                }
            }

            private void CheckWearRemoved(PlayerView view, Appearance state, bool returned)
            {
                for (int i=0; i<Appearance.PhysicalSlots; i++)
                {
                    if ((FixtureWear & (1u << i)) == 0) continue;
                    var part = view.parts[i];
                    // Allow genuinely new equipment, even the same model, on return.
                    if (returned && state.Worn[i] != 0 && state.WearTokens[i] != 0 &&
                        !tokens.Contains(state.WearTokens[i]) && part?.Id == state.Worn[i]) continue;
                    if (state.Worn[i] != 0 || (part != null && (part.Id != 0 || part.Mount || part.Visuals.Count != 0)))
                        throw new InvalidOperationException($"Third client stale wearable at {i}.");
                }
                if (wornMeshes.Any(mesh => mesh))
                    throw new InvalidOperationException("Third client retained a transferred wearable renderer.");
            }

            internal ThirdSnapshot(PlayerView view,Appearance state)
            {
                source = view;
                Sequence = state.Sequence[0];
                stamp = state.EquipmentStamp;
                tokens = state.WearTokens.ToArray();
                if (view.Changed(state) || !view.Dressed || state.RightStack != 2 || state.RemovedGear != 0)
                    throw new InvalidOperationException("Missing rendered third client outfit.");
                int coins = 0, holsters = 0, fittings = 0;
                for (int i=0; i<state.VisibleCount; i++)
                {
                    var part = view.parts[Appearance.Slots+i];
                    if (part == null || part.Id != state.Items[i] || part.Visuals.Count == 0 ||
                        !part.Visuals[0] || !part.Visuals[0].activeInHierarchy || !part.Visuals[0].GetComponentInChildren<Renderer>())
                        throw new InvalidOperationException("Third client pocket was never drawn.");
                    int side = state.StackSide(i);
                    if (side == 1)
                    {
                        if (part.Visuals[0].transform.parent != view.markers[2] || view.parts[FirstHeld+1] != null)
                            throw new InvalidOperationException("Wrong third client hand parent.");
                        coins++;
                    }
                    else holsters++;
                    objects.AddRange(part.Visuals);
                    required |= 1u << (Appearance.PhysicalSlots+i);
                }
                for (int i=0; i<state.FittingCount; i++)
                {
                    if (state.Fittings[i].Parent >= state.VisibleCount) continue;
                    var part = view.parts[FirstFitting+i];
                    if (part == null || part.Visuals.Count == 0 || !part.Visuals[0] ||
                        !part.Visuals[0].GetComponentInChildren<Renderer>())
                        throw new InvalidOperationException("Third client fitting was never drawn.");
                    objects.AddRange(part.Visuals);
                    fittings++;
                }
                if (coins != 2 || holsters == 0 || fittings == 0 || tokens[0] == 0)
                    throw new InvalidOperationException("Incomplete third client stack or holster.");
                required |= FixtureWear;
                CaptureWear(view,state);
            }

            internal void RequireCurrent(Appearance state)
            {
                if (state.Sequence[0] != Sequence || state.EquipmentStamp != stamp || state.RightStack != 2)
                    throw new InvalidOperationException("Third client missed final outfit.");
            }

            internal bool Destroyed(PlayerView view, Appearance state)
            {
                RequireCurrent(state);
                if (view != source || (state.RemovedGear & required) != required || view.Changed(state))
                    throw new InvalidOperationException("Third client missing rendered removal.");
                view.CheckDropParts(state,false);
                if (removalFrame < 0) removalFrame = Time.frameCount;
                if (Time.frameCount == removalFrame) return false;
                CheckWearRemoved(view,state,false);
                if (objects.Any(o => o)) throw new InvalidOperationException("Third client retained transferred mesh.");
                Debug.Log($"[ThirdWear] seq={Sequence} stamp={stamp} rig=True belt={beltRendered} beltIdentity=True beltPistol=True pack=True head={headRendered} destroyed=True");
                return true;
            }

            internal bool Redrawn(PlayerView view, Appearance state)
            {
                if (unchecked((int)(state.Sequence[0]-Sequence)) <= 0 ||
                    unchecked((int)(state.EquipmentStamp-stamp)) <= 0) return false;
                CheckWearRemoved(view,state,true);
                if (view != source || view.Changed(state) || !view.Dressed || state.RightStack >= 2 ||
                    objects.Any(o => o) || state.WearTokens.Any(t => t != 0 && tokens.Contains(t)))
                    throw new InvalidOperationException("Third client restored stale gear.");
                return true;
            }
        }
    }
}
