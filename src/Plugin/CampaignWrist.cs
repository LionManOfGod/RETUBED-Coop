using System;
using System.Collections.Generic;
using System.Linq;
using Footlong;
using Footlong.WorkOrders;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;
using Data = Footlong.WorkOrderDefinition.WorkOrderData;
using Objective = Footlong.WorkOrderDefinition.WorkOrderObjective;

namespace RetubedCoop
{
    internal sealed class CampaignWrist : IDisposable
    {
        private sealed class Row : Data
        {
            public string Id, RewardText;
            public override string ToString() => Id;
        }
        private sealed class Goal : Objective
        {
            public string Help;
        }

        private static CampaignWrist current;
        private readonly List<Row> rows = new List<Row>();
        private readonly HashSet<string> read = new HashSet<string>();
        private readonly Harmony hooks;
        private long next;
        private byte[] shown;
        private readonly HubShopBoard projectedShops;
        private readonly PoseSession menuHub;
        // Host sets this before Tick. Guests consume it only after a complete board.
        internal uint? ShopMask { get; set; }
        internal bool? CannedMeatVisible { get; set; }
        private bool verified;
        private readonly bool trial;
        private static readonly System.Reflection.FieldInfo ModalData = AccessTools.Field(typeof(WorkOrderModal), "_data");
        private static readonly System.Reflection.FieldInfo ListData = AccessTools.Field(typeof(WorkOrderDataSource), "_dataList");

        public CampaignWrist(bool guest, bool trial, bool shopTrial, PoseSession menuHub = null)
        {
            this.trial = trial;
            if (menuHub != null)
            {
                if (trial || shopTrial || !menuHub.CampaignEnabled || menuHub.CampaignSeed.HasValue ||
                    menuHub.Sandbox || menuHub.Returning)
                    throw new InvalidOperationException("Menu shop board requires an ordinary Hub.");
                this.menuHub = menuHub;
                if (!guest) menuHub.WatchMenuSales();
            }
            if (!guest) return;
            if (trial && shopTrial) projectedShops = new HubShopBoard();
            hooks = new Harmony("lionmanofgod.coop.wrist");
            current = this;
            void Hook(Type type, string name, string prefix)
            {
                hooks.Patch(AccessTools.Method(type, name), prefix: new HarmonyMethod(typeof(CampaignWrist), prefix));
            }
            try
            {
                Hook(typeof(WorkOrderDataSource), "AddUniqueData", nameof(UseHost));
                Hook(typeof(Data), "MarkSeen", nameof(Read));
                Hook(typeof(Data), "GetRewardString", nameof(Reward));
                Hook(typeof(WorkOrderLocalizer), "HumanizeObjective", nameof(Help));
                Hook(typeof(WorkOrderModal), "Abandon", nameof(AllowAbandon));
                hooks.Patch(AccessTools.Method(typeof(WorkOrderModal), "SetData"),
                    postfix: new HarmonyMethod(typeof(CampaignWrist), nameof(HideAbandon)));
            }
            catch { hooks.UnpatchSelf(); current = null; throw; }
        }

        private static void UseHost(HashSet<Data> ____currentValidSet)
        {
            if (current == null) return;
            ____currentValidSet.Clear();
            ____currentValidSet.UnionWith(current.rows);
        }
        private static bool Read(Data __instance)
        {
            if (!(__instance is Row row)) return true;
            row.isSeen = true;
            current?.read.Add(row.Id);
            return false;
        }
        private static bool Reward(Data __instance, ref string __result)
        {
            if (!(__instance is Row row)) return true;
            __result = row.RewardText;
            return false;
        }
        private static bool Help(Objective __0, ref string __result)
        {
            if (!(__0 is Goal goal)) return true;
            __result = goal.Help;
            return false;
        }
        private static bool AllowAbandon(Data ____data) => !(____data is Row);
        private static void HideAbandon(Data __0, GameObject ____abandonButton)
        {
            if (__0 is Row) ____abandonButton.SetActive(false);
        }

        internal static OrderCard Capture(Data data)
        {
            var card = new OrderCard {
                Id = data.ToString() + "/" + data.procGenID, Title = data.workOrderName,
                Description = data.description, Procedural = data.isProcGen,
                Owner = data.assignedNPC ? data.assignedNPC.Name : "",
                Reward = data.reward == null ? "" : data.GetRewardString(),
                Unlocked = data.isUnlocked, Completed = data.isCompleted,
                Steps = new OrderCard.Step[data.objectives.Count]
            };
            for (int i = 0; i < card.Steps.Length; i++)
            {
                var goal = data.objectives[i];
                card.Steps[i] = new OrderCard.Step {
                    Title = goal.GetObjectiveName(), Help = WorkOrderLocalizer.HumanizeObjective(goal),
                    Unlocked = goal.isUnlocked, Completed = goal.isCompleted,
                    Counter = goal.useProgress, Current = goal.progress, Target = goal.completeProgress
                };
            }
            return card;
        }

        internal string TrialReturnOrders(PoseSession session)
        {
            var bytes = session.OrderBoard;
            if (bytes == null || hooks != null && shown != bytes) return null;
            var cards = OrderCard.Unpack(bytes);
            if (cards == null || cards.Length == 0 || cards.Sum(c => c.Steps.Length) == 0) return null;
            if (hooks != null)
            {
                if (rows.Count != cards.Length) throw new InvalidOperationException("Missing returned order.");
                foreach (var card in cards)
                {
                    var row = rows.Single(r => r.Id == card.Id);
                    if (row.isCompleted != card.Completed || row.isUnlocked != card.Unlocked ||
                        row.objectives.Count != card.Steps.Length) throw new InvalidOperationException("Changed returned order.");
                    for (int i=0; i<card.Steps.Length; i++)
                    {
                        var actual = row.objectives[i];
                        var step = card.Steps[i];
                        if (actual.objectiveName != step.Title || actual.isUnlocked != step.Unlocked ||
                            actual.isCompleted != step.Completed || actual.progress != step.Current ||
                            actual.completeProgress != step.Target || actual.useProgress != step.Counter)
                            throw new InvalidOperationException("Changed returned objective.");
                    }
                }
            }
            else if (!OrderCard.Pack(Singleton<WorkOrderManager>.I.runningWorkOrders.Distinct().Select(Capture).ToArray())
                .SequenceEqual(OrderCard.Pack(cards))) return null;
            using var hash = System.Security.Cryptography.SHA256.Create();
            return $"{cards.Length}/{cards.Sum(c => c.Steps.Length)}/" +
                BitConverter.ToString(hash.ComputeHash(OrderCard.Pack(cards))).Replace("-","");
        }

        private void Refresh()
        {
            foreach (var modal in Object.FindObjectsByType<WorkOrderModal>(FindObjectsSortMode.None))
            {
                if (!(ModalData.GetValue(modal) is Row previous))
                {
                    if (current != null) modal.Close();
                    continue;
                }
                modal.Close();
                var replacement = rows.Find(row => row.Id == previous.Id);
                if (replacement != null) modal.SetData(replacement);
            }
            foreach (var source in Object.FindObjectsByType<WorkOrderDataSource>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                source.UpdateBubble();
                source.HandleWorkOrdersChanged();
                if (!trial || verified || rows.Count == 0) continue;
                var list = (List<Data>)ListData.GetValue(source);
                if (list.Count != rows.Count || !rows.All(row => list.Contains(row) && row.GetRewardString() == row.RewardText))
                    throw new InvalidOperationException("Guest wrist list differs from host.");
                var modal = Object.FindFirstObjectByType<WorkOrderModal>(FindObjectsInactive.Include);
                if (!modal) throw new InvalidOperationException("Missing guest wrist detail panel.");
                var seen = Singleton<WorkOrderManager>.I.SaveData.SeenWorkOrdersRefs;
                var original = new HashSet<string>(seen);
                var row = rows[0];
                row.MarkSeen();
                modal.SetData(row);
                var abandon = (GameObject)AccessTools.Field(typeof(WorkOrderModal), "_abandonButton").GetValue(modal);
                var goals = (Transform)AccessTools.Field(typeof(WorkOrderModal), "_workOrderObjectiveList").GetValue(modal);
                if (!row.isSeen || !seen.SetEquals(original) || abandon.activeSelf ||
                    goals.childCount != row.objectives.Count || ModalData.GetValue(modal) != row)
                    throw new InvalidOperationException("Guest order detail or read isolation failed.");
                modal.Close();
                verified = true;
                Debug.Log("[Orders] PASS guest read-only wrist detail.");
                Debug.Log("[Orders] PASS guest wrist list orders=" + rows.Count + " objectives=" + rows.Sum(row => row.objectives.Count));
            }
        }

        private void ClearShopBoard(OrderGreetings greetings)
        {
            ShopMask = null;
            CannedMeatVisible = null;
            rows.Clear();
            greetings?.ShowStories(null);
            greetings?.ShowGenerated(new Dictionary<string,ProceduralOffer>(StringComparer.Ordinal));
        }

        public void Tick(PoseSession session, long now, OrderGreetings greetings)
        {
            if (menuHub != null)
            {
                try
                {
                    if (!ReferenceEquals(session,menuHub) || session.CampaignSeed.HasValue || session.Returning)
                        throw new InvalidOperationException("Shop board outlived its Hub.");
                    if (hooks != null && !session.MenuBoardReady(now)) return;
                }
                catch
                {
                    ClearShopBoard(greetings);
                    throw;
                }
            }
            if (hooks == null)
            {
                if (now < next || session.Tracks.Count == 0) return;
                next = now + 1000;
                var manager = Singleton<WorkOrderManager>.I;
                if (!manager || !manager.IsInitialized) return;
                OrderCard[] cards;
                try
                {
                    cards = manager.runningWorkOrders.Distinct().Select(Capture).ToArray();
                    var stories = greetings?.CaptureStories(manager);
                    uint? shops = session.Playing ? null : ShopMask;
                    bool? visible = session.Playing ? null : CannedMeatVisible;
                    var encoded = OrderCard.Pack(cards,stories,greetings?.CaptureGenerated(),visible,shops);
                    if (encoded == null || encoded.Length > PoseSession.MaxOrderBytes)
                        encoded = OrderCard.Pack(cards,stories,null,visible,shops);
                    if (encoded == null || encoded.Length > PoseSession.MaxOrderBytes)
                        encoded = OrderCard.Pack(cards,cannedMeatVisible:visible,shopMask:shops);
                    if (encoded.Length > PoseSession.MaxOrderBytes)
                        throw new InvalidOperationException("Work order display exceeds packet budget.");
                    session.PublishOrders(encoded,menuHub == null ? (long?)null : now);
                }
                catch (Exception e) when (!trial)
                {
                    Debug.LogWarning("[Orders] Could not refresh wrist list: " + e.Message);
                    next = now + 10000;
                    return;
                }
                if (trial && !verified && cards.Length > 0)
                {
                    verified = true;
                    Debug.Log("[Orders] Host wrist list orders=" + cards.Length + " objectives=" + cards.Sum(c => c.Steps.Length));
                }
                return;
            }
            if (session.OrderBoard == null || session.OrderBoard == shown) return;
            shown = session.OrderBoard;
            var incoming = OrderCard.Unpack(shown,out var offers,out var procedural,out var visibleOnHost,out var shopsOnHost);
            if (projectedShops != null && !projectedShops.Accept(incoming,shopsOnHost))
            {
                // A complete corrupt revision must not leave the previous
                // sellers or offers usable until the next publication.
                ClearShopBoard(greetings);
                throw new InvalidOperationException("Invalid or changed shop board in the disposable Hub.");
            }
            if (incoming == null) return;
            CannedMeatVisible = session.Playing ? null : visibleOnHost;
            ShopMask = session.Playing ? null : shopsOnHost;
            greetings?.ShowStories(offers);
            greetings?.ShowGenerated(procedural);
            rows.Clear();
            foreach (var card in incoming)
            {
                var row = new Row {
                    Id = card.Id, workOrderName = card.Title, description = card.Description,
                    isSeen = read.Contains(card.Id), isRunning = true, isProcGen = card.Procedural,
                    RewardText = card.Reward, isUnlocked = card.Unlocked, isCompleted = card.Completed,
                    assignedNPC = string.IsNullOrEmpty(card.Owner) ? null :
                        Footlong.Content.ContentLoadManager.GetAssetsOfType<NPCIdentity>().FirstOrDefault(n => n.Name == card.Owner)
                };
                foreach (var step in card.Steps)
                    row.objectives.Add(new Goal {
                        assosciatedWorkOrderData = row, objectiveName = step.Title, Help = step.Help,
                        isUnlocked = step.Unlocked, isCompleted = step.Completed, useProgress = step.Counter,
                        progress = step.Current, completeProgress = step.Target
                    });
                rows.Add(row);
                if (trial && row.isProcGen && Environment.GetEnvironmentVariable("RETUBED_COOP_TRIAL_PAYOUT") == "read")
                    foreach (var goal in row.objectives)
                        Debug.Log($"[Orders] Guest wrist progress {row.Id} {goal.progress}/{goal.completeProgress}");
            }
            Refresh();
        }

        public void Dispose()
        {
            CannedMeatVisible = null;
            ShopMask = null;
            if (hooks == null) return;
            menuHub?.ConfirmMenuShops(0,null);
            current = null;
            hooks.UnpatchSelf();
            rows.Clear();
            Refresh();
        }
    }
}
