using System;
using System.Collections.Generic;
using System.Linq;
using LaMulana2RandomizerShared;
using LM2RandomiserMod;

namespace LM2Tracker.Logic
{
    /// <summary>ItemIDs que el bridge del mod puede reportar: los que tienen flag en ItemDB del mod.</summary>
    public static class FlagTrackedItems
    {
        public static readonly IReadOnlyList<ItemID> All = Enum.GetValues(typeof(ItemID)).Cast<ItemID>()
            .Where(id => ItemDB.GetItemInfo(id) is ItemInfo i && i.ItemSheet >= 0 && i.ItemFlag >= 0)
            .Distinct().ToList();
    }
}
