using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using UnityEngine;
using UploadData = Footlong.VendOS.VendOS.VendOsSaveData;

namespace RetubedCoop
{
    internal sealed partial class PersonalRewards
    {
        private readonly Guid profile;
        private Guid expectedScope;
        private readonly UploadJournal uploads = new();
        private UploadData live;
        private HashSet<ExternalReference> baseline;
        private int uploadedCount;
        private float retryUploads;
        private bool applyUploads, inLevel;

        // Only the native upload decision adds to UploadedItems. Socket contents,
        // available apps and XP rewards are not permanent blueprint uploads.
        private void CaptureUploads()
        {
            if (live == null || uploadedCount == live.UploadedItems.Count) return;
            foreach (var item in live.UploadedItems)
                if (!baseline.Contains(item) && item.TryGetAsset<ItemDef>(out _))
                    uploads.Record(item.RefId);
            uploadedCount = live.UploadedItems.Count;
        }

        private void RestoreUploads()
        {
            if (live == null) return;
            live.UploadedItems.IntersectWith(baseline);
            live = null;
        }

        private void UpdateUploads(Guid scope,bool playing)
        {
            try
            {
                if (expectedScope == Guid.Empty) expectedScope = scope;
                if (expectedScope != scope)
                {
                    // Never carry a bound overlay into a different or disconnected room.
                    if (live != null) CloseUploads();
                    return;
                }
                if (Time.realtimeSinceStartup < retryUploads || SaveManager.CurrentProfile == null) return;
                if (inLevel != playing) { inLevel = playing; applyUploads = true; }
                CaptureUploads();
                var current = SaveManager.CurrentProfile.GetOrCreateComponent<UploadData>("footlong.base","VendOS");
                if (!ReferenceEquals(current,live))
                {
                    RestoreUploads();
                    baseline = new HashSet<ExternalReference>(current.UploadedItems);
                    live = current;
                    uploadedCount = current.UploadedItems.Count;
                    applyUploads = true;
                }
                if (uploads.Scope == Guid.Empty && scope != Guid.Empty)
                {
                    uploads.Bind(directory,profile,scope);
                    applyUploads = true;
                }
                if (applyUploads)
                {
                    // Resolve only actual installed items. Retain unavailable
                    // references in the journal in case content returns later.
                    var resolved = new List<ExternalReference>();
                    foreach (string id in uploads.Items)
                        if (ExternalReference.TryCreate(id,out var item) && item.TryGetAsset<ItemDef>(out _))
                            resolved.Add(item);
                    live.UploadedItems.UnionWith(resolved);
                    uploadedCount = live.UploadedItems.Count;
                    applyUploads = false;
                }
                uploads.Flush();
            }
            catch (Exception error)
            {
                retryUploads = Time.realtimeSinceStartup + 5f;
                Debug.LogWarning("[VendOS] Personal uploads delayed. " + error.Message);
            }
        }

        private void CloseUploads()
        {
            try
            {
                CaptureUploads();
                uploads.Flush();
            }
            catch (Exception error) { Debug.LogWarning("[VendOS] Could not save personal uploads. " + error.Message); }
            finally { RestoreUploads(); }
        }
    }
}
