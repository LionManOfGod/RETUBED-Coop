using System;
using Footlong;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // This player's own body, seen through their own eyes: outfit, shirt and wounds, without the head.
    // The game already draws the hands, the rig, the belt and the pack, so those are left out.
    internal static class OwnFigure
    {
        private static Harmony patch;
        private static readonly Appearance look = new Appearance();
        private static readonly Posture stance = new Posture();
        private static readonly Pose[] limbs = new Pose[4];
        private static CombatItems items;
        private static Footlong.Content.ItemDef unknown;
        private static PlayerView view;
        private static Transform[] markers;
        private static Player owner;
        private static float height, nextTry;
        private static int failures;
        internal static bool Shown = true;
        // Without a headset the head is at the floor.
        internal static float TrialHeight;
        // Somebody who is down sees their whole body lie there instead.
        internal static bool Fallen;
        // Paints the wounds that this player already has.
        internal static Action<PlayerView> Repaint;
        internal static PlayerView View => view;

        internal static void Start()
        {
            if (patch != null) return;
            patch = new Harmony("lionmanofgod.coop.ownbody");
            if (TrialHeight > 0) patch.Patch(AccessTools.Method(typeof(Player), "Update_TorsoTransform"), prefix: new HarmonyMethod(typeof(OwnFigure), nameof(Lift)));
            // After the game has turned the torso, and after a lying player's gear was laid down.
            patch.Patch(AccessTools.Method(typeof(Player), "Update_TorsoTransform"), postfix: new HarmonyMethod(typeof(OwnFigure), nameof(Follow)) { priority = Priority.Last });
        }

        internal static void Stop()
        {
            patch?.UnpatchSelf();
            patch = null;
            Hide();
        }

        // Lifts the head to where a standing player has it, before the game places the gear under it.
        private static Vector3? low;
        private static void Lift(Player __instance)
        {
            var head = __instance.Head;
            if (!head || !__instance.Playspace) return;
            if (TrialHeight > 0 && !Fallen)
            {
                if (low == null) Debug.Log($"[Trial] The headset is {TrialHeight:F2} m above the floor.");
                low ??= head.localPosition;
                head.position = new Vector3(head.position.x, __instance.Playspace.position.y + TrialHeight, head.position.z);
            }
            else if (low is { } was) { head.localPosition = was; low = null; }
        }

        private static void Follow(Player __instance, Transform ____transTorso)
        {
            if (failures > 4) return;
            try { Show(__instance, ____transTorso); }
            catch (Exception error)
            {
                failures++;
                nextTry = Time.unscaledTime + 5;
                Debug.LogWarning("[Body] Cannot show this player's own body. " + error);
                try { Hide(); } catch (Exception again) { Debug.LogWarning("[Body] " + again.Message); }
            }
        }

        private static void Show(Player player, Transform torso)
        {
            if (!player.Head || !torso || !player.Playspace) return;
            float now = player.Head.position.y - player.Playspace.position.y;
            // Zero is a headset without a position. One that has been up is really that low.
            if (owner != player) height = 0;
            if (now > .5f || height > 0) height = Mathf.Clamp(now, Appearance.Lowest, 3);
            if (!Shown || Fallen || height <= 0) { Hide(); owner = player; return; }
            if (view != null && (owner != player || !view.Alive || !view.HasBody)) Hide();
            owner = player;
            if (view == null)
            {
                if (Time.unscaledTime < nextTry) return;
                nextTry = Time.unscaledTime + 1;
                PlayerView.CacheMirror();
                if (!PlayerView.BodyKnown) return;
                items ??= new CombatItems();
                markers = new Transform[3];
                for (int i = 0; i < markers.Length; i++)
                {
                    markers[i] = new GameObject("Co-op own marker").transform;
                    var dot = new GameObject("Dot");
                    dot.transform.SetParent(markers[i], false);
                    dot.AddComponent<MeshRenderer>().enabled = false;
                }
                view = new PlayerView(items, markers);
                Dress(player, true);
                if (view == null) return;
                Repaint?.Invoke(view);
                Debug.Log("[Body] This player sees their own body.");
            }
            Dress(player, false);
            if (view == null) return;
            markers[0].SetPositionAndRotation(player.Head.position, player.Head.rotation);
            // The body hangs under the neck where the rig is made to fit, and does not swing when the player looks down.
            var turn = Quaternion.Euler(0, torso.eulerAngles.y, 0);
            stance.Update(player.Head.position, turn, OwnGear.TrialHead?.Height ?? height, Time.unscaledDeltaTime);
            float lying = (OwnGear.On || OwnGear.TrialHead != null) && OwnGear.Body.Down ? OwnGear.Body.Lying : 0;
            for (int i = 0; i < limbs.Length; i++)
            {
                var limb = stance.Limbs[i];
                if (lying > 0)
                {
                    var laid = OwnGear.Body.Limbs[i];
                    limb = new Pose(Vector3.Lerp(limb.position, laid.position, lying), Quaternion.Slerp(limb.rotation, laid.rotation, lying));
                }
                limbs[i] = limb;
            }
            view.Wear(Clothes.Shown ? Clothes.Own : null, false);
            view.ShowOwn(look, limbs, player.Head.position, turn);
        }

        private static void Dress(Player player, bool fresh)
        {
            var w = player.wearableSlots;
            bool news = fresh;
            void Slot(int i, WearableSlot slot)
            {
                var item = slot && slot.Worn && slot.Worn.Def ? slot.Worn.Def.Item : null;
                uint id = 0;
                if (item && !items.TryGetId(item, out id) && item != unknown)
                {
                    // Something that came into the game after this list was made.
                    unknown = item;
                    items = new CombatItems();
                    items.TryGetId(item, out id);
                    nextTry = 0;
                    Hide();
                    news = true;
                }
                if (look.Worn[i] == id) return;
                look.Worn[i] = id;
                news = true;
            }
            Slot(0, w.head); Slot(1, w.face); Slot(2, w.chest); Slot(3, w.belt); Slot(4, w.backpack); Slot(5, w.ears); Slot(6, w.outfit);
            if (news) look.Sequence[0]++;
        }

        internal static void Hide()
        {
            view?.Dispose();
            view = null;
            stance.Reset();
            if (markers != null) foreach (var marker in markers) if (marker) Object.Destroy(marker.gameObject);
            markers = null;
        }
    }
}
