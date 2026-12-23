using Footlong;
using Footlong.Content;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class SharedItems
    {
        internal int ShardsSeen { get; private set; }

        // Pieces for the eye only. The host's copy did any damage.
        private void Shatter(uint id)
        {
            if (insertedIds.Contains(id) || !views.TryGetValue(id,out var view) || !view.Root ||
                !items.TryGetValue(view.State.Content,out var def)) return;
            var asset = def.Prefab.GetHandle();
            var broken = asset.Object ? asset.Object.GetComponentInChildren<SimpleDestructible>(true) : null;
            if (!broken || broken.Shards == null) { asset.Release(); return; }
            var root = new GameObject("Shattered " + def.name);
            root.AddComponent<Pieces>().Asset = asset;
            float life = Mathf.Clamp(broken.ShardDieTime.y,1,10);
            foreach (var shard in broken.Shards)
            {
                if (!shard) continue;
                var piece = new GameObject(shard.name);
                piece.transform.SetParent(root.transform,false);
                piece.transform.SetPositionAndRotation(
                    view.Root.TransformPoint(asset.Object.transform.InverseTransformPoint(shard.transform.position)),
                    view.Root.rotation*Quaternion.Inverse(asset.Object.transform.rotation)*shard.transform.rotation);
                if (EnemyView.AddRigidMeshes(shard.transform,piece.transform) == 0) { Object.Destroy(piece); continue; }
                piece.layer = shard.gameObject.layer;
                piece.AddComponent<SphereCollider>().radius = .02f;
                var body = piece.AddComponent<Rigidbody>();
                body.linearVelocity = (piece.transform.position-view.Root.position).normalized*Random.Range(.5f,2)+Vector3.up;
                body.angularVelocity = Random.insideUnitSphere*8;
                ShardsSeen++;
            }
            Object.Destroy(root,life);
        }

        // Keeps the shared meshes loaded until the last piece is gone.
        private sealed class Pieces : MonoBehaviour
        {
            internal ObjectHandle<GameObject> Asset;
            private void OnDestroy() => Asset?.Release();
        }
    }
}
