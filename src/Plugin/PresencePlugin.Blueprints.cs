using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using Footlong.VendOS.ChipR;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UploadData = Footlong.VendOS.VendOS.VendOsSaveData;
using Object = UnityEngine.Object;

namespace RetubedCoop
{
    // A blueprint that one player uploads goes into everybody's own save. The upload
    // screen also has a button that sends all of this player's blueprints.
    public sealed partial class PresencePlugin
    {
        private static readonly AccessTools.FieldRef<ChipR, Button> uploadButton = AccessTools.FieldRefAccess<ChipR, Button>("_uploadButton");
        private readonly Dictionary<ChipR, (Button Button, TMP_Text Text)> shareButtons = new Dictionary<ChipR, (Button, TMP_Text)>();
        // Sent again a little later, in case the first one is lost.
        private readonly List<(long At, uint[] Items)> resharing = new List<(long, uint[])>();
        private long sharedUntil, nextShareLook;
        private string sharedText;
        internal static int BlueprintsSent, BlueprintsLearned;
        internal static IEnumerable<(ChipR Screen, Button Button)> TrialShares => walker.shareButtons.Select(s => (s.Key, s.Value.Button));

        private void PatchBlueprints()
        {
            bumping.Patch(AccessTools.Method(typeof(UploadPanel), nameof(UploadPanel.StartUpload)), postfix: new HarmonyMethod(typeof(PresencePlugin), nameof(AfterUpload)));
            bumping.Patch(AccessTools.Method(typeof(ChipR), nameof(ChipR.StartUpload)), prefix: new HarmonyMethod(typeof(PresencePlugin), nameof(MayUpload)));
            bumping.Patch(AccessTools.Method(typeof(ChipR), "Opened"), postfix: new HarmonyMethod(typeof(PresencePlugin), nameof(AfterUploadScreen)));
        }

        private static UploadData Blueprints => SaveManager.CurrentProfile?.GetOrCreateComponent<UploadData>("footlong.base", "VendOS");

        // A click on the share button also reached the game's own upload, which then worked outside the Hub.
        private static int sharedFrame = -1;
        internal static int UploadsStopped;
        private static bool MayUpload(ChipR __instance)
        {
            if (!walker || walker.session == null || __instance.VendOS && __instance.VendOS.InHubMode && Time.frameCount != sharedFrame) return true;
            UploadsStopped++;
            return false;
        }

        // Nobody learns anything from the others in the middle of a raid.
        private bool KeepsBlueprints => session != null && session.Raid;

        // The game has saved these for this player already.
        private static void AfterUpload(HashSet<ItemDef> __1)
        {
            if (!walker || walker.session == null || walker.items == null || __1 == null || walker.KeepsBlueprints) return;
            walker.SendBlueprints(__1, "Uploaded");
        }

        private int SendBlueprints(IEnumerable<ItemDef> defs, string what)
        {
            var ids = new List<uint>();
            foreach (var def in defs) if (def && items.TryGetId(def, out uint id)) ids.Add(id);
            if (!session.PublishBlueprints(ids)) return 0;
            long now = clock.ElapsedMilliseconds;
            var all = ids.ToArray();
            resharing.Add((now + 700, all));
            resharing.Add((now + 2500, all));
            BlueprintsSent += all.Length;
            Debug.Log($"[Blueprints] {what} {all.Length} for everybody.");
            return all.Length;
        }

        private void OnBlueprints(ulong from, uint[] ids)
        {
            var own = Blueprints;
            if (own == null || items == null || KeepsBlueprints) return;
            int added = 0;
            foreach (uint id in ids)
                if (items.TryGetValue(id, out var def) && def.TryGetProperty<ItemSpawnerDef>(out _) && own.UploadedItems.Add(def.RefId)) added++;
            if (added == 0) return;
            own.SetDirtyAndSave();
            BlueprintsLearned += added;
            Debug.Log($"[Blueprints] Learned {added} from another player.");
            // Every machine's screens show them at once.
            foreach (var vendo in Object.FindObjectsByType<Vendo>(FindObjectsSortMode.None)) vendo.OnChipsChanged?.Invoke();
            Say($"+{added} blueprint{(added == 1 ? "" : "s")} from a friend");
        }

        private void Say(string text)
        {
            sharedText = text;
            sharedUntil = clock.ElapsedMilliseconds + 4000;
            nextShareLook = 0;
        }

        private static void AfterUploadScreen(ChipR __instance)
        {
            if (walker && walker.session != null) walker.AddShareButton(__instance);
        }

        private void AddShareButton(ChipR screen)
        {
            if (shareButtons.TryGetValue(screen, out var had) && had.Button) return;
            var model = uploadButton(screen);
            if (!model) return;
            var made = Object.Instantiate(model.gameObject, model.transform.parent);
            made.name = "Co-op share blueprints";
            var button = made.GetComponent<Button>();
            // The game's own click stays with the original.
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(ShareAll);
            var texts = made.GetComponentsInChildren<TMP_Text>(true);
            var text = texts.FirstOrDefault(t => t.gameObject.activeSelf) ?? texts.FirstOrDefault();
            if (!text) { Object.Destroy(made); return; }
            foreach (var other in texts) if (other != text) other.gameObject.SetActive(false);
            foreach (var translated in made.GetComponentsInChildren<I2.Loc.Localize>(true)) Object.Destroy(translated);
            for (var part = text.transform; part != made.transform; part = part.parent) part.gameObject.SetActive(true);
            for (var part = text.rectTransform; part != made.transform; part = (RectTransform)part.parent)
            {
                part.anchorMin = Vector2.zero;
                part.anchorMax = Vector2.one;
                part.offsetMin = part.offsetMax = Vector2.zero;
                part.localScale = Vector3.one;
            }
            var room = ((RectTransform)made.transform).rect;
            text.margin = new Vector4(room.width * .04f, room.height * .12f, room.width * .04f, room.height * .12f);
            text.alignment = TextAlignmentOptions.Center;
            Fit(text);
            // The game's own words have half the room now, so the reason goes below the title.
            foreach (var own in model.GetComponentsInChildren<TMP_Text>(true)) Fit(own);
            if (AccessTools.Field(typeof(ChipR), "_uploadButtonDisabledText").GetValue(screen) is GameObject off && off && off.TryGetComponent<TMP_Text>(out var title))
            {
                var size = title.rectTransform.rect.size;
                title.margin = new Vector4(size.x * .03f, size.y * .06f, size.x * .03f, size.y * .5f);
                foreach (string name in new[] { "_mustUploadInHubText", "_noChipText", "_noNewItemsText" })
                {
                    if (AccessTools.Field(typeof(ChipR), name).GetValue(screen) is not GameObject line || !line || line.transform.parent != off.transform) continue;
                    var rect = (RectTransform)line.transform;
                    rect.anchorMin = new Vector2(.03f, .06f);
                    rect.anchorMax = new Vector2(.97f, .5f);
                    rect.offsetMin = rect.offsetMax = Vector2.zero;
                    if (line.TryGetComponent<TMP_Text>(out var words)) words.margin = Vector4.zero;
                }
            }
            PlaceShareButton((RectTransform)model.transform, (RectTransform)made.transform);
            shareButtons[screen] = (button, text);
            nextShareLook = 0;
        }

        private static void Fit(TMP_Text text)
        {
            if (text.enableAutoSizing) return;
            text.fontSizeMax = text.fontSize;
            text.fontSizeMin = 1;
            text.enableAutoSizing = true;
        }

        // Both buttons share the room that the upload button had.
        private static void PlaceShareButton(RectTransform old, RectTransform made)
        {
            made.SetSiblingIndex(old.GetSiblingIndex() + 1);
            if (old.parent.GetComponent<HorizontalOrVerticalLayoutGroup>()) return;
            float width = old.rect.width, half = width * .49f;
            var at = old.localPosition;
            float middle = (.5f - old.pivot.x) * width;
            old.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, half);
            made.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, half);
            float own = (old.pivot.x - .5f) * half;
            old.localPosition = at + Vector3.right * (middle - width * .255f + own);
            made.localPosition = at + Vector3.right * (middle + width * .255f + own);
        }

        private void ShareAll()
        {
            sharedFrame = Time.frameCount;
            if (KeepsBlueprints) return;
            if (session == null || Blueprints == null || clock.ElapsedMilliseconds < sharedUntil) return;
            var defs = new List<ItemDef>();
            foreach (var item in Blueprints.UploadedItems) if (item.TryGetAsset<ItemDef>(out var def)) defs.Add(def);
            int sent = SendBlueprints(defs, "Shared");
            Say(sent == 0 ? "Nothing to share" : $"Shared {sent} blueprint{(sent == 1 ? "" : "s")}");
        }

        private void UpdateBlueprints(long now)
        {
            for (int i = resharing.Count - 1; i >= 0; i--)
                if (now >= resharing[i].At) { session.PublishBlueprints(resharing[i].Items); resharing.RemoveAt(i); }
            if (now < nextShareLook || shareButtons.Count == 0) return;
            nextShareLook = now + 300;
            foreach (var screen in shareButtons.Keys.ToArray())
            {
                var (button, text) = shareButtons[screen];
                if (!screen || !button) { shareButtons.Remove(screen); continue; }
                bool company = session.Tracks.Count > 0, some = Blueprints?.UploadedItems.Count > 0;
                button.interactable = !KeepsBlueprints && company && some && now >= sharedUntil;
                string say = KeepsBlueprints ? "Not in a raid" : now < sharedUntil ? sharedText : !company ? "No one to share with" : !some ? "Nothing to share" : "Share my blueprints";
                if (text.text != say) text.text = say;
            }
        }

        private void CloseBlueprints()
        {
            foreach (var pair in shareButtons)
            {
                if (!pair.Key || !pair.Value.Button) continue;
                var old = (RectTransform)uploadButton(pair.Key).transform;
                var made = (RectTransform)pair.Value.Button.transform;
                if (!old.parent.GetComponent<HorizontalOrVerticalLayoutGroup>())
                {
                    float half = old.rect.width;
                    old.localPosition = (old.localPosition + made.localPosition) * .5f;
                    old.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, half / .49f);
                }
                Object.Destroy(made.gameObject);
            }
            shareButtons.Clear();
            resharing.Clear();
            sharedUntil = 0;
        }
    }
}
