using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.Content;
using Footlong.VendOS.ChipR;
using HarmonyLib;
using UnityEngine;

namespace RetubedCoop
{
    public sealed partial class PresencePlugin
    {
        // Two games with their own saves, in the real Hub. The host uploads two blueprints on
        // the game's own screen. Then the guest shares everything with the button.
        private static readonly bool BlueprintTrial = Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_INVENTORY") == "blueprints";
        private long blueprintAt;
        private int blueprintStep;
        private ItemDef[] blueprintItems;

        private static ChipR OpenUploads()
        {
            foreach (var vendo in UnityEngine.Object.FindObjectsByType<Footlong.VendOS.VendOS>(FindObjectsSortMode.None))
            {
                var app = vendo.AllApps.OfType<ChipR>().FirstOrDefault();
                if (!app || !vendo.InHubMode) continue;
                vendo.NavigateAppState(app, null);
                return app;
            }
            throw new InvalidOperationException("The Hub has no upload screen. " + string.Join(" | ", UnityEngine.Object.FindObjectsByType<Footlong.VendOS.VendOS>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Select(v => $"{v.name} on={v.isActiveAndEnabled} hub={v.InHubMode} apps={string.Join(",", v.AllApps.Select(a => a.GetType().Name))}")) +
                " vendos=" + UnityEngine.Object.FindObjectsByType<Vendo>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length);
        }

        private void UpdateBlueprintTrial(long now)
        {
            if (blueprintAt == 0)
            {
                blueprintAt = now + 5000;
                // A new save has not unlocked the Hub's machine yet.
                foreach (var vendo in UnityEngine.Object.FindObjectsByType<Footlong.VendOS.VendOS>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    for (var part = vendo.transform; part; part = part.parent) part.gameObject.SetActive(true);
            }
            if (now > blueprintAt + 60000) throw new TimeoutException($"Blueprint trial stalled {ownTrial} step={blueprintStep} learned={BlueprintsLearned}");
            if (now < blueprintAt) return;
            blueprintItems ??= ContentLoadManager.GetAssetsOfType<ItemDef>().Where(i => i.TryGetProperty<ItemSpawnerDef>(out _))
                .OrderBy(i => i.RefId.ToString(), StringComparer.Ordinal).Take(3).ToArray();
            bool Has(int i) => Blueprints.UploadedItems.Contains(blueprintItems[i].RefId);
            void Step(string what)
            {
                Debug.Log($"[OwnTrial] PASS {ownTrial} {what}");
                blueprintStep++;
                blueprintAt = now + 2500;
            }
            bool host = ownTrial == "host";
            switch (blueprintStep)
            {
                case 0:
                    if (BlueprintsLearned == 0 && Enumerable.Range(0, 3).Any(Has)) throw new InvalidOperationException("The empty save already has blueprints.");
                    if (!host)
                    {
                        Blueprints.UploadedItems.Add(blueprintItems[2].RefId);
                        OpenUploads();
                    }
                    else
                    {
                        var screen = OpenUploads();
                        var panel = (UploadPanel)AccessTools.Field(typeof(ChipR), "_uploadPanel").GetValue(screen);
                        panel.StartUpload(screen, new HashSet<ItemDef> { blueprintItems[0], blueprintItems[1] });
                    }
                    Step("opened the upload screen");
                    break;
                case 1:
                    if (!Has(0) || !Has(1)) return;
                    if (host && Has(2)) throw new InvalidOperationException("The host learned what nobody shared.");
                    if (!host && BlueprintsLearned != 2) throw new InvalidOperationException($"Learned {BlueprintsLearned} blueprints.");
                    Step("has both uploaded blueprints");
                    if (!host) blueprintAt += 2500;
                    break;
                case 2:
                    var (app, button) = TrialShares.First(s => s.Screen.IsCurrentApp);
                    StashPanel.Capture(app.transform.position - app.transform.forward * 1.7f, app.transform, "blueprints.png");
                    StashPanel.Capture(button.transform.position - button.transform.forward * .5f, button.transform, "share.png");
                    if (!host)
                    {
                        if (!button.interactable) throw new InvalidOperationException("The share button is off.");
                        button.onClick.Invoke();
                    }
                    Step("saw the share button");
                    break;
                case 3:
                    if (!Has(2)) return;
                    if (BlueprintsLearned != (host ? 1 : 2)) throw new InvalidOperationException($"Learned {BlueprintsLearned} blueprints.");
                    Step("has every blueprint once");
                    blueprintAt += 2000;
                    break;
                case 4:
                    Application.Quit();
                    blueprintStep++;
                    break;
            }
        }
    }
}
