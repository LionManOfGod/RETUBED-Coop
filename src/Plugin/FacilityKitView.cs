using Footlong;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace RetubedCoop
{
    // Keep the game's kit cards, highlights, unlock checks and pointer targets.
    // A temporary background on the overlay hides the campaign controls beneath it.
    internal sealed class FacilityKitView
    {
        private readonly RectTransform backdrop;
        private readonly TMP_Text selected, cost, wallet, hint;
        private readonly GameObject back;
        private readonly bool wasBack;
        private readonly bool guest;
        private FacilityLoadout previous;
        private int balance = -1;
        private string status;

        internal FacilityKitView(FacilityCampaignScreen screen, GameObject overlay, bool guest, UnityEngine.Events.UnityAction goBack = null)
        {
            this.guest = guest;
            var panel = screen.GetComponentInParent<FacilityPanel>(true);
            back = (GameObject)AccessTools.Field(typeof(FacilityPanel),"_backButton").GetValue(panel);
            wasBack = back.activeSelf;
            if (guest) back.SetActive(false);
            HubStyle.Find();
            var rect = (RectTransform)screen.transform;
            backdrop = HubStyle.Box(rect,"Loadout",0,0,rect.rect.width,rect.rect.height,HubStyle.Back).rectTransform;
            backdrop.position = rect.TransformPoint(rect.rect.center);
            backdrop.SetParent(overlay.transform,true);
            backdrop.SetAsFirstSibling();
            float w = rect.rect.width;
            float left = -w*.337f;
            float width = w*.29f;
            if (goBack != null) RaidScreen.Button(backdrop,left,backdrop.rect.height*.423f,width,60,goBack).text = "Back";
            var block = HubStyle.Box(backdrop,"Selection",left,-20,width,516,HubStyle.Off).rectTransform;
            HubStyle.Label(block,0,205,width-32,54,"YOUR LOADOUT",28,HubStyle.Soft,true);
            selected = HubStyle.Label(block,0,130,width-28,94,"",46,Color.white,true);
            cost = HubStyle.Label(block,0,49,width-28,60,"",36,Color.white);
            wallet = HubStyle.Label(block,0,-24,width-28,60,"",32,HubStyle.Soft);
            hint = HubStyle.Label(block,0,-159,width-38,142,"",30,Color.white);
        }

        internal void Show(FacilityLoadout kit,int price,int money,string notice = null)
        {
            if (previous == kit && balance == money && status == notice) return;
            status = notice;
            previous = kit;
            balance = money;
            selected.text = kit ? kit.displayName : "Choose a kit";
            cost.text = !kit ? "" : price == 0 ? "Free" : $"Cost   {price:N0}";
            wallet.text = $"Balance   {money:N0}";
            hint.text = !string.IsNullOrEmpty(notice) ? notice : !kit ? "Select a loadout to enable the lever." :
                price > money ? (guest ? "Not enough funds. You’ll start with Scavenger." : "Choose a kit you can afford.") :
                guest ? "Ready. The host starts the run." : "Pull the lever to begin.";
        }

        internal void Close()
        {
            if (backdrop) Object.Destroy(backdrop.gameObject);
            if (guest && back) back.SetActive(wasBack);
        }
    }
}
