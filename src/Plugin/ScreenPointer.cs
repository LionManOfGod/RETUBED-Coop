using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace RetubedCoop
{
    // Lets the game's own ray, or a finger, use a screen of this mod as it uses the game's screens: point and pull the trigger.
    internal sealed class ScreenPointer
    {
        // The game's screens carry these two. The first is for the mouse, the second for the ray and the finger.
        internal static ScreenPointer On(RectTransform screen)
        {
            screen.gameObject.AddComponent<GraphicRaycaster>();
            screen.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>().ignoreReversedGraphics = true;
            return new ScreenPointer();
        }

        internal sealed class Key : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
        {
            internal ScreenPointer Owner;
            internal int Index;
            private readonly HashSet<int> over = new HashSet<int>(); // Both hands can point at it.

            public void OnPointerEnter(PointerEventData eventData) { over.Add(eventData.pointerId); Owner.pointed.Add(this); all.Add(this); }
            public void OnPointerExit(PointerEventData eventData) { over.Remove(eventData.pointerId); if (over.Count == 0) Leave(); }
            public void OnPointerClick(PointerEventData eventData) { Owner.clicked = Index; Owner.frame = Time.frameCount; }
            private void OnDisable() { over.Clear(); Leave(); }
            private void Leave() { Owner?.pointed.Remove(this); all.Remove(this); }
        }

        private static readonly HashSet<Key> all = new HashSet<Key>();
        private readonly HashSet<Key> pointed = new HashSet<Key>();
        private int clicked = -1, frame;

        // A trigger that is pulled now belongs to a screen.
        internal static bool Busy => all.Count != 0;

        internal void Add(Image button, int index)
        {
            var key = button.gameObject.AddComponent<Key>();
            key.Owner = this;
            key.Index = index;
        }

        internal bool Over(int index) => pointed.Any(k => k && k.Index == index);
        internal void Clear() => clicked = -1;

        // The button that was clicked since the last time, or -1. An old click does not count.
        internal int Take()
        {
            int index = Time.frameCount - frame <= 3 ? clicked : -1;
            clicked = -1;
            return index;
        }

        // For trials: what the ray of a hand in front of this button finds, and a click on it.
        internal static bool TrialClick(Image button)
        {
            var events = EventSystem.current;
            var at = button.rectTransform.TransformPoint(button.rectTransform.rect.center);
            var way = button.transform.forward;
            var data = new TrackedDeviceEventData(events) { layerMask = 1 | 1 << 5, rayPoints = new List<Vector3> { at - way * 1.5f, at + way * .5f }, button = PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>();
            // The raycaster looks through the player's eyes. A trial's player can stand with its back to the screen.
            var canvas = button.canvas;
            var before = canvas.worldCamera;
            var eye = new GameObject("Trial eye").AddComponent<Camera>();
            eye.enabled = false;
            eye.transform.SetPositionAndRotation(at - way * 1.5f, button.transform.rotation);
            canvas.worldCamera = eye;
            events.RaycastAll(data, hits);
            canvas.worldCamera = before;
            Object.Destroy(eye.gameObject);
            var target = hits.Count == 0 ? null : ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
            Debug.Log($"[Pointer] The ray finds {(hits.Count == 0 ? "nothing" : hits[0].gameObject.name)} at {(hits.Count == 0 ? 0 : hits[0].distance):F2} m.");
            // A button that appeared in this frame is not drawn yet, so no ray can find it. A person is never that fast.
            if (button.depth == -1) Debug.Log($"[Pointer] {button.name} is new. Clicked without the ray.");
            else if (target != button.gameObject) return false;
            else data.pointerCurrentRaycast = hits[0];
            target = button.gameObject;
            return ExecuteEvents.Execute(target, data, ExecuteEvents.pointerClickHandler);
        }
    }
}
