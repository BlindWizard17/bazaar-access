using System;
using System.Collections.Generic;
using System.Reflection;
using BazaarAccess.Core;
using BazaarGameShared;
using BazaarGameShared.Domain.Core.Types;
using TheBazaar;
using TheBazaar.AppFramework;

namespace BazaarAccess.Gameplay;

/// <summary>
/// The cosmetics you have equipped, and moments in a run that show them off (descriptions/cosmetics.*.tsv), so a
/// player who can't see them still gets something from choosing them: the Looks tab of the hero menu (V), your hero's
/// skin when a run starts, your board and stash the first time you visit them in a run, and a PvP opponent's skin and
/// board when the fight starts. Each moment has its own Full / Short / Off setting.
/// </summary>
public static class LoadoutLooks
{
    /// <summary>One equipped cosmetic: its category ("Hero Skins"), its name and its collection item id.</summary>
    public class Look
    {
        public string Category;
        public string Name;
        public string Id;
        public string Type;    // the collection type, so a name is matched within its own kind
        public string LookupName; // the game's name, used to find the description

        public string Short => CosmeticDescriptions.Short(Id, LookupName ?? Name, Type);
        public string Full => CosmeticDescriptions.Full(Id, LookupName ?? Name, Type);

        /// <summary>"Hero Skins: Loose Cannon Vanessa. Vanessa as a swaggering pirate..." as the mode asks.</summary>
        public string Line(DescriptionMode mode, bool withCategory = true)
        {
            string head = withCategory ? $"{Category}: {Name}" : Name;
            string look = mode == DescriptionMode.Full ? Full : mode == DescriptionMode.Short ? Short : null;
            return string.IsNullOrEmpty(look) ? head : $"{head}. {look}";
        }
    }

    // The order of the Looks tab: the hero first, then the things around them.
    private static readonly BazaarInventoryTypes.ECollectionType[] Types =
    {
        BazaarInventoryTypes.ECollectionType.HeroSkins,
        BazaarInventoryTypes.ECollectionType.Boards,
        BazaarInventoryTypes.ECollectionType.Carpets,
        BazaarInventoryTypes.ECollectionType.Stash,
        BazaarInventoryTypes.ECollectionType.Bank,
        BazaarInventoryTypes.ECollectionType.CardBacks,
        BazaarInventoryTypes.ECollectionType.Album,
    };

    /// <summary>What you have equipped for the hero you are playing (the hero picked in the menu outside a run).</summary>
    public static List<Look> Mine()
    {
        var looks = new List<Look>();
        try
        {
            var manager = Services.Get<CollectionManager>();
            if (manager == null) return looks;
            EHero hero = Data.Run?.Player?.Hero ?? Data.SelectedHero;

            foreach (var type in Types)
            {
                var item = type == BazaarInventoryTypes.ECollectionType.HeroSkins
                    ? manager.GetEquippedHeroSkinSaleItem(hero)
                    : manager.GetEquippedSaleItem(type, hero);
                if (string.IsNullOrEmpty(item.Name) && string.IsNullOrEmpty(item.CollectionItemID)) continue;
                string gameName = string.IsNullOrEmpty(item.Name) ? null : TextHelper.CleanText(item.Name);
                looks.Add(new Look
                {
                    Category = Screens.CollectionScreen.GetCategoryName(type),
                    // A hero's default skin only has an internal code for a name ("DRA 01a").
                    Name = type == BazaarInventoryTypes.ECollectionType.HeroSkins && item.IsDefault
                        ? Loc.T("looks.default_skin", HeroName(hero))
                        : gameName ?? Loc.T("screen.collection.item_unknown"),
                    LookupName = gameName,
                    Id = item.CollectionItemID,
                    Type = type.ToString(),
                });
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"LoadoutLooks.Mine: {ex.Message}");
        }
        return looks;
    }

    private static string HeroName(EHero hero)
    {
        string name = Services.Get<HeroManager>()?.GetHeroName(hero);
        return string.IsNullOrEmpty(name) ? hero.ToString() : name;
    }

    private static Look MineOf(BazaarInventoryTypes.ECollectionType type)
    {
        string category = Screens.CollectionScreen.GetCategoryName(type);
        return Mine().Find(l => l.Category == category);
    }

    // ===== Moments in a run =====

    private static bool _introPending;
    private static readonly HashSet<string> _shownThisRun = new HashSet<string>();

    /// <summary>A run is starting: the next state announcement opens with your hero, and the board and stash are new again.</summary>
    public static void OnNewRun()
    {
        _introPending = true;
        _shownThisRun.Clear();
    }

    /// <summary>
    /// The board scene has loaded, before its first state announcement. The game's NewRun state never reaches the mod
    /// (the run is made before the board loads), so a run at its very start (day 1, hour 0) counts as a new one; a
    /// resumed run only gets its board and stash shown again.
    /// </summary>
    public static void OnEnterGameplay()
    {
        try
        {
            var run = Data.Run;
            bool fresh = run != null && (int)run.Day == 1 && (int)run.Hour == 0;
            Plugin.Logger.LogInfo($"LoadoutLooks: entered gameplay, day {run?.Day}, hour {run?.Hour}, new run: {fresh}");
            if (fresh) OnNewRun();
            else _shownThisRun.Clear();
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"LoadoutLooks.OnEnterGameplay: {ex.Message}");
        }
    }

    /// <summary>
    /// Run start: "You set out as Loose Cannon Vanessa", with the skin's look as the RunStartLook setting asks; once per
    /// run, on the run's first state announcement. Null when there is nothing to say.
    /// </summary>
    public static string TakeRunIntro()
    {
        if (!_introPending) return null;
        _introPending = false;

        var skin = MineOf(BazaarInventoryTypes.ECollectionType.HeroSkins);
        if (skin == null) return null;
        string look = LookFor(skin, Plugin.RunStartLook.Value);
        return string.IsNullOrEmpty(look) ? Loc.T("looks.run_intro", skin.Name) : Loc.T("looks.run_intro_described", skin.Name, look);
    }

    /// <summary>The first time each run you go to your board: its name and look, as the BoardStashLooks setting asks.</summary>
    public static string FirstBoardVisit() => FirstVisit(BazaarInventoryTypes.ECollectionType.Boards);

    /// <summary>The first time each run you open your stash: its name and look, as the BoardStashLooks setting asks.</summary>
    public static string FirstStashVisit() => FirstVisit(BazaarInventoryTypes.ECollectionType.Stash);

    private static string FirstVisit(BazaarInventoryTypes.ECollectionType type)
    {
        if (Plugin.BoardStashLooks.Value == DescriptionMode.Off) return null;
        if (!_shownThisRun.Add(type.ToString())) return null;
        var look = MineOf(type);
        return look?.Line(Plugin.BoardStashLooks.Value);
    }

    private static string LookFor(Look look, DescriptionMode mode)
        => mode == DescriptionMode.Full ? look.Full : mode == DescriptionMode.Short ? look.Short : null;

    // ===== A PvP opponent =====

    /// <summary>
    /// A PvP fight is starting: the opponent's hero skin and board, as the PvpOpponentLooks setting asks. The game gets
    /// the opponent's loadout with the match (Data.SimPvpOpponent.PlayerLoadout) and maps its instance ids to cosmetics
    /// in CollectionManager._opponentCollectibles. Null when the setting is Off or nothing is known.
    /// </summary>
    public static string Opponent()
    {
        var mode = Plugin.PvpOpponentLooks.Value;
        if (mode == DescriptionMode.Off) return null;
        try
        {
            var opponent = Data.SimPvpOpponent;
            if (opponent == null) return null;
            var loadout = opponent.PlayerLoadout;
            var map = CollectionManager._opponentCollectibles;
            var manager = Services.Get<CollectionManager>();
            EHero? heroValue = OpponentHero(opponent);
            string hero = heroValue?.ToString();
            Plugin.Logger.LogInfo($"LoadoutLooks.Opponent: hero {hero}, board id '{loadout?.boardId}', {loadout?.heroSkinIds?.Length ?? 0} skin ids, {map?.Count ?? 0} known cosmetics");

            var parts = new List<string>();

            // Their skin for the hero they are playing: the loadout lists one per hero. Ids are empty for a player
            // still on the defaults, as the game falls back to them too (CollectionManager.GetEquippedHeroSkin).
            Look skin = null;
            if (loadout?.heroSkinIds != null && map != null)
            {
                foreach (var instanceId in loadout.heroSkinIds)
                {
                    var c = Collectible(map, instanceId);
                    if (c == null || (hero != null && !string.Equals(c.HeroId, hero, StringComparison.OrdinalIgnoreCase))) continue;
                    skin = OpponentLook(c, BazaarInventoryTypes.ECollectionType.HeroSkins);
                    break;
                }
            }
            if (skin == null && heroValue.HasValue && manager != null)
            {
                skin = DefaultLook(manager, BazaarInventoryTypes.ECollectionType.HeroSkins, heroValue.Value);
                if (skin != null) skin.Name = Loc.T("looks.default_skin", HeroName(heroValue.Value));
            }
            if (skin != null) parts.Add(skin.Line(mode).TrimEnd('.', ' '));

            var boardItem = map != null ? Collectible(map, loadout?.boardId) : null;
            var board = boardItem != null
                ? OpponentLook(boardItem, BazaarInventoryTypes.ECollectionType.Boards)
                : manager != null ? DefaultLook(manager, BazaarInventoryTypes.ECollectionType.Boards, EHero.Common) : null;
            if (board != null) parts.Add(board.Line(mode).TrimEnd('.', ' '));

            if (parts.Count == 0) return null;
            string name = string.IsNullOrEmpty(opponent.Name) ? Loc.T("patch.combat.enemy_fallback") : opponent.Name;
            return Loc.T("looks.opponent", name, string.Join(". ", parts));
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"LoadoutLooks.Opponent: {ex.Message}");
            return null;
        }
    }

    private static Look OpponentLook(BazaarGameShared.Domain.Collectibles.TCollectible c, BazaarInventoryTypes.ECollectionType type)
    {
        return new Look
        {
            Category = Screens.CollectionScreen.GetCategoryName(type),
            Name = TextHelper.CleanText(string.IsNullOrEmpty(c.Name) ? c.InternalName : c.Name),
            Id = c.Id.ToString("N"),
            Type = type.ToString(),
        };
    }

    // The game's default for a kind of cosmetic (the hero's own skin, the standard board): its id is the asset's name,
    // which is how the defaults are keyed in the descriptions file.
    private static Look DefaultLook(CollectionManager manager, BazaarInventoryTypes.ECollectionType type, EHero hero)
    {
        var item = manager.GetDefaultCollectibleSaleItem(type, hero);
        if (string.IsNullOrEmpty(item.Name) && string.IsNullOrEmpty(item.CollectionItemID)) return null;
        string name = string.IsNullOrEmpty(item.Name) ? null : TextHelper.CleanText(item.Name);
        return new Look
        {
            Category = Screens.CollectionScreen.GetCategoryName(type),
            Name = name ?? Loc.T("screen.collection.item_unknown"),
            LookupName = name,
            Id = item.CollectionItemID,
            Type = type.ToString(),
        };
    }

    private static BazaarGameShared.Domain.Collectibles.TCollectible Collectible(Dictionary<string, string> map, string instanceId)
    {
        if (string.IsNullOrEmpty(instanceId) || !map.TryGetValue(instanceId, out var itemId)) return null;
        return Guid.TryParse(itemId, out var guid) ? Data.GetStatic()?.GetCollectibleById(guid) : null;
    }

    // SimPvpOpponent.Hero is read by reflection, as the encounter reader does.
    private static EHero? OpponentHero(object opponent)
    {
        var value = opponent?.GetType().GetProperty("Hero", BindingFlags.Public | BindingFlags.Instance)?.GetValue(opponent);
        return value is EHero hero && hero != EHero.Common ? hero : (EHero?)null;
    }
}
