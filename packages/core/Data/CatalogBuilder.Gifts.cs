using System.Text.Json;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Data;

public sealed partial class CatalogBuilder
{
    void BuildGifts()
    {
        var goods = T("GoodsDataTable").Rows.Select(g => g.Row).ToLookup(g => g.S("ItemID"), StringComparer.OrdinalIgnoreCase);
        Each("DT_LikeabilityGiftData", (id, row) =>
        {
            var liked = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            // The game's own spelling of "special".
            foreach (var x in row.A("SpeicalGiftDatas").Concat(row.A("SpecialGiftDatas"))) liked[x.S("RoleId")] = x.I("LikeabilityValue");
            _catalog.Gifts.Add(new Gift(id, row.I("DefaultLikeabilityValue"), liked, row.S("ExclusiveLikeabilityID") is { Length: > 0 } only ? only : null, Offers(goods[id])));
        });
    }

    /// <summary>The same shop has many branches with the same price; one of each is enough.</summary>
    List<Offer> Offers(IEnumerable<JsonElement> goods)
    {
        var offers = new List<Offer>();
        foreach (var g in goods)
        {
            var amount = Math.Max(1, g.I("MixAmount"));
            var price = g.B("bUseOff") && !g.B("bUseOffTime") ? g.D("OffPrice") : g.D("Price");
            if (price <= 0 || g.S("CurrencyID") == "") continue;
            // Ordinary shops state a limit nobody reaches. A negative one means: only what the tycoon level adds.
            var amounts = g.A("LimitsFunctionAmount").Sum(a => a.I("AddAmount"));
            var stated = g.I("LimitAmount");
            int? limit = stated < 0 ? amounts : stated is > 0 and < 50 ? stated + amounts : null;
            var until = g.B("UseLimitEndTime") ? Time(g.O("LimitEndTime")) : null;
            if (until <= _now) continue;
            // Dates centuries ahead mean "always".
            if (until > _now.AddYears(5)) until = null;
            var shop = T("ShopDataTable")[g.S("OwnerShopID")];
            offers.Add(new Offer(g.S("CurrencyID"), price / amount, _texts.Get(shop.O("ShopName")), limit, until));
        }
        return [.. offers.DistinctBy(o => (o.CurrencyId, o.Price, o.Shop.En, o.Limit, o.Until)).OrderBy(o => o.CurrencyId, StringComparer.Ordinal).ThenBy(o => o.Price)];
    }

    static DateTime? Time(JsonElement time)
    {
        var t = time.O("OverseaTime");
        try { return t.I("Year") < 2000 ? null : new DateTime(t.I("Year"), t.I("Month"), t.I("Day"), t.I("Hour"), t.I("minute"), t.I("Second"), DateTimeKind.Utc); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
