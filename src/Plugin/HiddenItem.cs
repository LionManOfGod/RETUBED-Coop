using System.Collections.Generic;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    // Takes an item out of the room without switching it off. The game stores
    // loose Hub items on exit, but only the active ones.
    internal sealed class HiddenItem
    {
        private readonly List<Renderer> seen = new List<Renderer>();
        private readonly List<Collider> solid = new List<Collider>();
        private readonly List<Rigidbody> moving = new List<Rigidbody>();
        internal bool On { get; private set; }

        internal void Hide(Interactable item, IEnumerable<GameObject> members)
        {
            On = true;
            foreach (var member in members)
            {
                if (!member) continue;
                foreach (var part in member.GetComponentsInChildren<Renderer>(true)) if (part.enabled) { part.enabled = false; seen.Add(part); }
                foreach (var part in member.GetComponentsInChildren<Collider>(true)) if (part.enabled) { part.enabled = false; solid.Add(part); }
            }
            if (!item || !item.Rigidbody || item.Rigidbody.isKinematic) return;
            item.Rigidbody.linearVelocity = item.Rigidbody.angularVelocity = Vector3.zero;
            item.Rigidbody.isKinematic = true;
            moving.Add(item.Rigidbody);
        }

        internal void Show()
        {
            if (!On) return;
            On = false;
            foreach (var part in seen) if (part) part.enabled = true;
            foreach (var part in solid) if (part) part.enabled = true;
            foreach (var body in moving) if (body) body.isKinematic = false;
            seen.Clear();
            solid.Clear();
            moving.Clear();
        }
    }
}
