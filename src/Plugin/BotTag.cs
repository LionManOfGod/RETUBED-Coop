using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    // A bot's name around its head, like a player's.
    internal sealed class BotTag : IDisposable
    {
        private readonly NameTag tag = new NameTag();
        private uint? hat;
        internal bool Shown => tag.Shown;

        internal void Show(Transform head, SosigSkeleton skeleton, Func<Renderer> body, uint wears, Func<IEnumerable<Renderer>> onHead, string name, Vector3 eye, Color32 color)
        {
            if (hat != wears)
            {
                var rest = ((SosigSkeleton.Bone)AccessTools.Field(typeof(SosigSkeleton), "bone3").GetValue(skeleton)).bindPose;
                var pieces = new List<(Renderer, Matrix4x4)> { (body(), Matrix4x4.TRS(rest.position, rest.rotation, Vector3.one)) };
                foreach (var r in onHead().Where(r => r && r.enabled && r.TryGetComponent<MeshFilter>(out var mesh) && mesh.sharedMesh))
                    pieces.Add((r, head.worldToLocalMatrix * r.transform.localToWorldMatrix));
                if (!NameTag.Measured(pieces) && !Heavy.Room()) { tag.Hide(); return; }
                hat = wears;
                tag.Fit(pieces);
            }
            tag.Show(head, name, eye, color, true);
        }

        internal void Hide() => tag.Hide();
        public void Dispose() => tag.Dispose();
    }
}
