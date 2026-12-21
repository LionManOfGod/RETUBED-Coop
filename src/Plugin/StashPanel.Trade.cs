using System;
using System.Linq;
using UnityEngine;

namespace RetubedCoop
{
    internal sealed partial class StashPanel
    {
        private enum View { Stash, Board, Pick, Price, Review }
        private View view;
        private int row, price, detailPage;
        private uint revision, selected;
        private PoseSession.Offer review;
        private string NameOf(uint id) =>
            catalog.TryGetValue(id,out var def) ? def.name.Replace('_',' ') : "Unavailable";

        private void Click(int button,long now)
        {
            if (button == 11)
            {
                view = view == View.Stash ? View.Board : View.Stash;
                return;
            }
            if (view == View.Board)
            {
                if (button == PoseSession.Deposit && !session.Offers.Any(o => o.Mine)) view = View.Pick;
                else if (button < session.Offers.Length && session.Offers[button].Token != 0)
                {
                    detailPage = 0;
                    review = session.Offers[button];
                    view = View.Review;
                }
                return;
            }
            if (view == View.Price || view == View.Review)
            {
                if (button == PoseSession.Previous) { view = View.Board; return; }
                if (view == View.Price)
                {
                    if (button == 21) price = 0;
                    else if (button == 23) price /= 10;
                    else if (button >= 12 && price <= PoseSession.MaxPrice/10)
                        price = price*10 + (button == 22 ? 0 : button-11);
                    if (button == PoseSession.Deposit)
                    {
                        if (revision == session.StashRevision && session.Visible[row] == selected)
                            session.Choose(PoseSession.ListItem,now,(uint)row,(uint)price);
                        view = View.Board;
                    }
                }
                else if (button == PoseSession.Next && review.Details.Length>4)
                    detailPage = (detailPage+1)%((review.Details.Length+3)/4);
                else if (button == PoseSession.Deposit)
                {
                    session.Choose(review.Mine ? PoseSession.Unlist : PoseSession.BuyItem,now,review.Token,(uint)review.Price);
                    view = View.Board;
                }
                return;
            }
            if (button == PoseSession.Deposit)
            {
                if (view == View.Pick) view = View.Board;
                return;
            }
            if (button < PoseSession.Rows)
            {
                if (session.Visible[button] == 0) return;
                if (view == View.Pick)
                {
                    selected = session.Visible[button];
                    row = button;
                    price = 0;
                    revision = session.StashRevision;
                    view = View.Price;
                    return;
                }
            }
            session.Choose(button,now);
        }

        private void Render()
        {
            if (view == View.Price && revision != session.StashRevision) view = View.Board;
            if (view == View.Review && !session.Offers.Any(o => o.Token == review.Token)) view = View.Board;
            for (int i=0;i<=PoseSession.Deposit;i++) labels[i].text = "";
            for (int i=12;i<labels.Length;i++) backgrounds[i].gameObject.SetActive(view == View.Price);
            for (int i=2;i<6;i++) backgrounds[i].gameObject.SetActive(view != View.Price);
            labels[11].text = view == View.Stash ? "Trade" : "My stash";
            string balance = $"Wallet  {session.LocalBalance:N0}";
            if (view == View.Stash || view == View.Pick)
            {
                string title = view == View.Stash ? "MY STASH" : "PICK AN ITEM";
                labels[9].text = $"{title}    {session.StashCount} items    {1+session.PageStart/6}/{Math.Max(1,(session.StashCount+5)/6)}";
                labels[10].text = view == View.Stash ? "Right trigger to take   /   Hold gear over Store" : "Choose one of your items to offer to the party";
                for (int i=0;i<PoseSession.Rows && session.PageStart+i<session.StashCount;i++)
                    labels[i].text = NameOf(session.Visible[i]);
                labels[6].text = "Previous";
                labels[7].text = "Next";
                labels[8].text = view == View.Stash ? "Store" : "Back";
            }
            else if (view == View.Board)
            {
                labels[9].text = "PARTY TRADE     " + balance;
                for (int i=0;i<session.Offers.Length;i++)
                {
                    var offer = session.Offers[i];
                    if (offer.Token != 0) labels[i].text = (offer.Mine ? "Yours   " : "") +
                        NameOf(offer.Product) + (offer.Price == 0 ? "    Free" : $"    {offer.Price:N0}");
                }
                if (session.Offers[0].Token == 0) labels[0].text = "No offers yet";
                if (!session.Offers.Any(o => o.Mine)) labels[8].text = "List item";
                labels[10].text = session.TradeStatus switch
                {
                    PoseSession.TradeResult.Listed => "Listed for everyone. Select your offer to remove it.",
                    PoseSession.TradeResult.Removed => "Offer removed",
                    PoseSession.TradeResult.Sold => "Sold. Payment added to your wallet.",
                    PoseSession.TradeResult.Bought => "Received in your private stash",
                    PoseSession.TradeResult.Changed => "Offer or stash changed. Check again.",
                    PoseSession.TradeResult.Refused => "Trade declined. Check funds and available space.",
                    _ => "Select an offer to review it"
                };
            }
            else if (view == View.Price)
            {
                labels[9].text = "SET PRICE";
                labels[0].text = NameOf(selected);
                labels[1].text = price == 0 ? "Free" : $"{price:N0}";
                labels[10].text = "Anyone in the party can buy this item";
                labels[6].text = "Cancel";
                labels[8].text = price == 0 ? "List free" : $"List {price:N0}";
            }
            else
            {
                labels[9].text = "REVIEW     " + balance;
                labels[0].text = NameOf(review.Product);
                labels[1].text = review.Price == 0 ? "Free" : $"Price    {review.Price:N0}";
                var details = review.Details;
                for (int i=0;i<4 && detailPage*4+i<details.Length;i++)
                {
                    var d = details[detailPage*4+i];
                    labels[2+i].text = d.Type switch
                    {
                        TradeDetail.Kind.Part => "Included    " + NameOf(d.Product),
                        TradeDetail.Kind.Magazine => NameOf(d.Product) + $"    {d.Rounds} live" +
                            (d.Spent>0 ? $"    {d.Spent} spent" : ""),
                        TradeDetail.Kind.Empty => "Chamber    Empty",
                        TradeDetail.Kind.Live => "Chamber    Live round",
                        TradeDetail.Kind.Spent => "Chamber    Spent case",
                        TradeDetail.Kind.More => "Additional parts not shown",
                        _ => "Details unavailable"
                    };
                }
                if (details.Length>4) labels[7].text = $"More  {detailPage+1}/{(details.Length+3)/4}";
                bool enough = session.LocalBalance >= review.Price;
                labels[10].text = review.Mine ? "Remove your listing and keep the item" :
                    enough ? "The item goes to your private stash" : "Insufficient funds";
                labels[6].text = "Back";
                labels[8].text = review.Mine ? "Remove" : !enough ? "" : review.Price == 0 ? "Accept" : "Buy";
            }
            if (session.Choosing) labels[10].text = "Waiting for host";
            for (int i=0;i<labels.Length;i++)
                if (i != 10) backgrounds[i].color = labels[i].text == "" ? Color.clear :
                    hover == i ? new Color(.15f,.35f,.6f) : i == 8 || i == 11 ? active : normal;
        }
    }
}
