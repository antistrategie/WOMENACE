using Il2CppMenace.Items;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Each view or transaction gets an immutable catalogue. Gift values are read from the live
// templates when it is created, so prices need no separate refresh lifecycle.
public sealed class ShopCatalogue
{
    public const int PartPrice = 100;
    // Support team kit: Kalina sells the shared accessories and each team's Basic box at one price,
    // and buys back accessories and Basic boxes at one price and Standard boxes at another. Elite
    // boxes come only from Procurement and affinity, and she never buys them.
    public const int SupportItemPrice = 200;
    public const int SupportItemSalePrice = 50;
    public const int StandardBoxSalePrice = 100;

    private static readonly (bool Buy, LocalisedText Name, Func<IEnumerable<Group>> Groups)[] Definitions =
    {
        (true, new LocalisedText("WOMENACE::ui/procurement/pieces", "Collapse Pieces"), PieceGroups),
        (true, new LocalisedText("WOMENACE::ui/workshop/weapon_parts", "Weapon Parts"), PartGroups),
        (true, new LocalisedText("WOMENACE::ui/kalina/support_teams", "Armed Echelons"), SupportBuyGroups),
        (false, new LocalisedText("WOMENACE::ui/kalina/gifts", "Gifts"), GiftGroups),
        (false, new LocalisedText("WOMENACE::ui/kalina/support_teams", "Armed Echelons"), SupportSellGroups),
    };

    public IReadOnlyList<Category> Categories { get; }
    public IReadOnlyDictionary<string, Entry> Items { get; }

    private ShopCatalogue(IEnumerable<Category> categories)
    {
        Categories = categories.ToList();
        var items = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var category in Categories)
            foreach (var group in category.Groups)
                foreach (var entry in group.Items)
                    items.Add(entry.Template.GetID(), entry);
        Items = items;
    }

    public static ShopCatalogue Create(bool buy)
        => new(Definitions.Where(definition => definition.Buy == buy)
            .Select(definition => new Category(definition.Name, definition.Groups().ToList())));

    private static IEnumerable<Group> PieceGroups()
    {
        if (Templates.ById<CommodityTemplate>(Procurement.PieceId) is { } template)
            yield return new Group(null, new[] { new Entry(template, Procurement.PiecePrice) });
    }

    private static IEnumerable<Group> PartGroups()
    {
        foreach (var weaponClass in WeaponClasses.All)
        {
            var entries = new List<Entry>();
            foreach (var id in WeaponParts.ForClass(weaponClass))
                if (Templates.ById<CommodityTemplate>(id) is { } template)
                    entries.Add(new Entry(template, PartPrice));
            yield return new Group(WeaponClasses.Code(weaponClass), entries);
        }
    }

    private static IEnumerable<Group> GiftGroups()
    {
        // Gift sale prices use the same TradeValue as their base Doll affinity.
        yield return new Group(null, GiftCatalog.All().Select(template => new Entry(template, template.TradeValue)).ToList());
    }

    private static IEnumerable<Group> SupportBuyGroups()
    {
        yield return new Group(Locale.Text("WOMENACE::ui/kalina/support_accessories", "ACCESSORIES"),
            SupportTeams.SharedItems().Select(template => new Entry(template, SupportItemPrice)).ToList());
        yield return new Group(Locale.Text("WOMENACE::ui/kalina/support_ammo", "AMMO"),
            BoxEntries(box => box.Tier == AmmoLoadout.Tier.Basic ? SupportItemPrice : 0).ToList());
    }

    private static IEnumerable<Group> SupportSellGroups()
    {
        yield return new Group(Locale.Text("WOMENACE::ui/kalina/support_accessories", "ACCESSORIES"),
            SupportTeams.SharedItems().Select(template => new Entry(template, SupportItemSalePrice)).ToList());
        foreach (var team in SupportTeams.All)
            yield return new Group(team.Name.ToUpperInvariant(),
                BoxEntries(box => box.Team != team.Name ? 0 : box.Tier switch
                {
                    AmmoLoadout.Tier.Basic => SupportItemSalePrice,
                    AmmoLoadout.Tier.Standard => StandardBoxSalePrice,
                    _ => 0,
                }).ToList());
    }

    // The boxes a price rule gives a positive price, in registry order.
    private static IEnumerable<Entry> BoxEntries(Func<AmmoLoadout.Box, int> price)
    {
        foreach (var box in AmmoLoadout.Boxes)
            if (price(box) is var amount and > 0 && Templates.ById<AccessoryTemplate>(box.Id) is { } template)
                yield return new Entry(template, amount);
    }

    public long Total(IReadOnlyDictionary<string, int> selection)
    {
        long total = 0;
        foreach (var (id, count) in selection)
        {
            if (count == 0)
                continue;
            if (count < 0 || !Items.TryGetValue(id, out var entry) || entry.Price <= 0)
                return -1;
            total += (long)count * entry.Price;
            if (total > int.MaxValue)
                return -1;
        }
        return total;
    }

    public sealed class Category(LocalisedText name, IReadOnlyList<Group> groups)
    {
        public readonly LocalisedText Name = name;
        public readonly IReadOnlyList<Group> Groups = groups;
    }

    public sealed class Group(string name, IReadOnlyList<Entry> items)
    {
        public readonly string Name = name;
        public readonly IReadOnlyList<Entry> Items = items;
    }

    public sealed class Entry(BaseItemTemplate template, int price)
    {
        public readonly BaseItemTemplate Template = template;
        public readonly int Price = price;
    }
}
