using System;
using System.Collections.Generic;
using Footlong.Content;
using Footlong.Save;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class PersonalRewards
    {
        private static PersonalRewards uploadOwner;
        private readonly Harmony saveHook = new("lionmanofgod.coop.uploads");

        private void ProtectUploadSaves()
        {
            var map = typeof(VersionedJsonSaveComponent).GetInterfaceMap(typeof(ISaveComponent));
            int index = Array.FindIndex(map.InterfaceMethods,m => m.Name == nameof(ISaveComponent.SaveToFile));
            saveHook.Patch(map.TargetMethods[index],
                prefix:new HarmonyMethod(typeof(PersonalRewards),nameof(BeforeUploadSave)),
                finalizer:new HarmonyMethod(typeof(PersonalRewards),nameof(AfterUploadSave)));
            uploadOwner = this;
        }

        private void StopUploadProtection()
        {
            if (uploadOwner != this) return;
            uploadOwner = null;
            saveHook.UnpatchSelf();
        }

        // SetDirtyAndSave queues a later save of the entire native profile.
        // Keep the campaign additions out of that file even if another component
        // initiated the save. The native writer still owns all other fields.
        private static void BeforeUploadSave(VersionedJsonSaveComponent __instance,
            out HashSet<ExternalReference> __state)
        {
            __state = null;
            var owner = uploadOwner;
            if (owner == null || !ReferenceEquals(__instance,owner.live)) return;
            var current = owner.live.UploadedItems;
            var additions = new HashSet<ExternalReference>(current);
            additions.ExceptWith(owner.baseline);
            if (additions.Count == 0) return;
            try
            {
                owner.CaptureUploads();
                owner.uploads.Flush();
            }
            catch (Exception error)
            {
                Debug.LogWarning("[VendOS] Personal upload save will retry. " + error.Message);
            }
            __state = additions;
            current.ExceptWith(additions);
        }

        private static void AfterUploadSave(VersionedJsonSaveComponent __instance,
            HashSet<ExternalReference> __state)
        {
            if (__state != null && uploadOwner != null && ReferenceEquals(__instance,uploadOwner.live))
                uploadOwner.live.UploadedItems.UnionWith(__state);
        }
    }
}
