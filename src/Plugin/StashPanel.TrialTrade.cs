using System;
using Footlong;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class StashPanel
    {
        private int tradeStep, priceRestarts;
        private void TrialTrade(Player player,long now)
        {
            if (Verified || session.Choosing || now < trialAt) return;
            void Snapshot(string file)
            {
                Render();
                Canvas.ForceUpdateCanvases();
                Capture(panel.position-panel.forward*.55f,panel,file);
            }
            void Tap(int index)
            {
                var tip = backgrounds[index].transform.position;
                Select(tip,true,now);
                Select(tip,false,now);
                Debug.Log($"[Trade] panel step={tradeStep} mode={view} button={index}");
                tradeStep++;
                trialAt = now+350;
            }
            if (tradeStep == 0)
            {
                if (session.StashCount == 1 && session.ProfilesReady && session.Tracks.Count == 1) Tap(11);
                return;
            }
            if (!guest)
            {
                // A tutorial payout refreshes the stash while the price is being typed.
                // Let Render close the stale selection, then reselect via the board.
                if (tradeStep >= 3 && tradeStep <= 5 && revision != session.StashRevision)
                {
                    Render();
                    if (view != View.Board || session.StashCount != 1 || session.Visible[0] != selected ||
                        selected == 0 || session.Offers[0].Token != 0 || ++priceRestarts > 2)
                        throw new InvalidOperationException("Sale row changed during price entry.");
                    Debug.Log("[Trade] Reselecting unchanged sale row after stash refresh.");
                    tradeStep = 1;
                    trialAt = now + 350;
                    return;
                }
                switch (tradeStep)
                {
                    case 1: Tap(8); return;
                    case 2: Tap(0); return;
                    case 3: Tap(12); return;
                    case 4: Tap(22); return;
                    case 5:
                        if (view != View.Price || price != 10) throw new InvalidOperationException("Wrong sale price.");
                        Snapshot("trade-price.png");
                        Tap(8);
                        return;
                }
                if (session.TradeStatus != PoseSession.TradeResult.Sold || session.StashCount != 0 ||
                    session.LocalBalance != 10 || session.Offers[0].Token != 0) return;
            }
            else
            {
                if (tradeStep == 1)
                {
                    if (session.Offers[0].Token == 0 || session.LocalBalance != 30) return;
                    if (labels[0].text == "No offers yet") return;
                    Snapshot("trade-board.png");
                    Tap(0);
                    return;
                }
                if (tradeStep == 2)
                {
                    if (view != View.Review || review.Mine || review.Price != 10)
                        throw new InvalidOperationException("Incorrect guest offer.");
                    Snapshot("trade-review.png");
                    if (review.Details.Length != 3 || labels[2].text != "Chamber    Live round" ||
                        !labels[3].text.Contains("7rd") || !labels[3].text.Contains("3 live") ||
                        !labels[4].text.Contains("Magma45"))
                        throw new InvalidOperationException($"Incorrect preview {labels[2].text}, {labels[3].text}, {labels[4].text}");
                    Debug.Log("[Trade] PASS loaded magazine, live chamber and suppressor preview");
                    Tap(8);
                    return;
                }
                if (session.TradeStatus != PoseSession.TradeResult.Bought || session.StashCount != 2 ||
                    session.Visible[1] != review.Product || session.LocalBalance != 20 || session.Offers[0].Token != 0) return;
            }
            Verified = true;
        }
    }
}
