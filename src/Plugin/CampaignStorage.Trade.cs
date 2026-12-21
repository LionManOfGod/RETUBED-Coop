using System;
using System.Collections.Generic;
using Footlong.Content;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Kind = RetubedCoop.TradeDetail.Kind;

namespace RetubedCoop
{
    internal sealed partial class CampaignStorage
    {
        // Inspect the exact immutable listing once. Never instantiate a weapon
        // or expose its raw component state, transform or instance seed.
        private static TradeDetail[] Describe(string record,CombatItems catalog)
        {
            var result = new List<TradeDetail>();
            void Add(TradeDetail detail)
            {
                if (result.Count == TradeDetail.Limit) result[result.Count-1] = new TradeDetail(Kind.More);
                else result.Add(detail.Valid ? detail : new TradeDetail(Kind.Unknown));
            }
            try
            {
                var objects = Load(record).Objects;
                var data = (JArray)JObject.Parse(record)["Objects"];
                for (int i=0;i<objects.Count;i++)
                {
                    var def = objects[i].ItemDef.GetAsset() as ItemDef;
                    if (!def || !catalog.TryGetId(def,out var id))
                    {
                        Add(new TradeDetail(Kind.Unknown));
                        continue;
                    }
                    var components = data[i]["Components"] as JArray;
                    bool magazine = false, chamber = false;
                    if (components != null)
                    foreach (var component in components)
                    {
                        var state = component["State"] as JObject;
                        if (state == null) continue;
                        if ((string)component["Id"] == "Magazine" && state["LoadedRounds"] is JArray rounds)
                        {
                            int live = 0, spent = 0;
                            foreach (var round in rounds)
                            {
                                if (string.IsNullOrEmpty((string)round["ItemDef"]) || round["Fired"]?.Type != JTokenType.Boolean)
                                { live = -1; break; }
                                if ((bool)round["Fired"]) spent++;
                                else live++;
                            }
                            Add(new TradeDetail(Kind.Magazine,id,live,spent));
                            magazine = true;
                        }
                        if (!(state["Barrels"] is JArray barrels)) continue;
                        foreach (var barrel in barrels)
                        {
                            if (!(barrel["Chamber"] is JObject saved)) continue;
                            var loaded = saved["LoadedRound"];
                            var kind = loaded == null ? Kind.Unknown :
                                string.IsNullOrEmpty((string)loaded) ? Kind.Empty :
                                saved["Fired"]?.Type != JTokenType.Boolean ? Kind.Unknown :
                                (bool)saved["Fired"] ? Kind.Spent : Kind.Live;
                            Add(new TradeDetail(kind));
                            chamber = true;
                        }
                    }
                    if (i>0 && !magazine) Add(new TradeDetail(Kind.Part,id));
                    if ((!chamber && def.HasProperty<ItemFirearmDef>()) ||
                        (!magazine && def.HasProperty<ItemRoundContainerDef>())) Add(new TradeDetail(Kind.Unknown));
                }
                return result.ToArray();
            }
            catch (Exception e) when (e is JsonException || e is InvalidCastException ||
                e is ArgumentException || e is InvalidOperationException)
            {
                return new[] { new TradeDetail(Kind.Unknown) };
            }
        }
    }
}
