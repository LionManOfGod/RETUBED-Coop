using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class PlayerView
    {
        internal static bool Tags = true;
        private NameTag tag;
        private (uint Hat, bool Built) tagged;
        internal NameTag Tag => tag;

        internal void ShowTag(string name, Vector3 eye, Color32? color = null)
        {
            if (!Tags || !HasBody || !built || Emerging) { tag?.Hide(); return; }
            uint hat = parts[0]?.Id ?? 0;
            if (tag == null || !tagged.Built || tagged.Hat != hat)
            {
                tag ??= new NameTag();
                tagged = (hat, true);
                tag.Fit(OnHead());
            }
            tag.Show(bones[3], name, eye, color ?? NameTag.Squad);
        }

        private IEnumerable<(Renderer, Matrix4x4)> OnHead()
        {
            // The game keeps the way from the mesh into each limb.
            var still = Matrix4x4.TRS(bind[3].position, bind[3].rotation, Vector3.one);
            yield return (skins[0], still);
            if (parts[0] == null) yield break;
            foreach (var r in parts[0].Gear.Where(r => r && r.enabled && r.TryGetComponent<MeshFilter>(out var mesh) && mesh.sharedMesh))
                yield return (r, skins.Contains(r) ? still : bones[3].worldToLocalMatrix * r.transform.localToWorldMatrix);
        }
    }
}
