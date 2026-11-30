using System;
using System.Collections.Generic;
using System.Linq;
using BazaarAccess.Core;
using BazaarGameShared.Domain.Core.Types;
using HarmonyLib;
using TheBazaar;
using TheBazaar.AppFramework;
using TheBazaar.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BazaarAccess.Screens;

/// <summary>
/// Player profile (career view). Its stats are numbers the game writes into known text fields, with the
/// labels as separate static texts, and the top-hero podiums and hero comparison bars show the hero only
/// as a picture. Pairing texts by position mismatched labels and values, so each value is read from the
/// game's own controllers and spoken with its label (and hero) as one line, in its place on the screen.
/// </summary>
public static class ProfileCareerReader
{
    // General statistics fields -> the game's career stat key (its localized label, used when no label is found on screen).
    private static readonly string[][] GeneralStats =
    {
        new[] { "_gamesPlayed", LocalizableProfileCareer.GamesPlayed },
        new[] { "_timePlayed", LocalizableProfileCareer.TimePlayed },
        new[] { "_playersDefeated", LocalizableProfileCareer.PlayersDefeated },
        new[] { "_monstersDefeated", LocalizableProfileCareer.MonstersDefeated },
        new[] { "_merchantsVisited", LocalizableProfileCareer.MerchantsVisited },
        new[] { "_itemsSold", LocalizableProfileCareer.ItemsSold },
        new[] { "_legendaries", LocalizableProfileCareer.LegendariesAquired },
        new[] { "_inGameDaysPlayed", LocalizableProfileCareer.DaysPlayed },
        new[] { "_chestsEarned", LocalizableProfileCareer.ChestEarned },
        new[] { "_coinsSpent", LocalizableProfileCareer.GoldSpent },
        new[] { "_damageDealt", LocalizableProfileCareer.DamageDealt },
    };

    private static readonly string[][] Trophies =
    {
        new[] { "_diamondTrophyValue", "screen.profile.trophy.diamond" },
        new[] { "_goldTrophyValue", "screen.profile.trophy.gold" },
        new[] { "_silverTrophyValue", "screen.profile.trophy.silver" },
        new[] { "_bronzeTrophyValue", "screen.profile.trophy.bronze" },
        new[] { "_totalTrophiesValue", "screen.profile.trophy.total" },
    };

    public static PanelEntries Read(Transform root)
    {
        var entries = new PanelEntries();
        var view = root.GetComponent<ProfileCareerViewController>() ?? root.GetComponentInChildren<ProfileCareerViewController>(true);
        if (view == null) return entries;

        try
        {
            var viewT = Traverse.Create(view);
            var values = new List<StatField>();

            var ranked = viewT.Field("_rankedInfosController").GetValue<Component>();
            AddField(values, ranked, "_rankName", () => Loc.T("screen.profile.rank"));
            AddField(values, ranked, "_seasonHighValue", () => Loc.T("screen.profile.season_high"));
            AddField(values, ranked, "_careerHighValue", () => Loc.T("screen.profile.career_high"));

            var heroInfos = viewT.Field("_heroInfosController").GetValue<Component>();
            AddField(values, heroInfos, "_gamesPlayedValue", () => LocalizableProfileCareer.GetLocalizedText(LocalizableProfileCareer.GamesPlayed));
            AddField(values, heroInfos, "_timePlayedValue", () => LocalizableProfileCareer.GetLocalizedText(LocalizableProfileCareer.TimePlayed));

            var stats = viewT.Field("_generalStatisticsController").GetValue<Component>();
            foreach (var stat in GeneralStats)
            {
                string key = stat[1];
                AddField(values, stats, stat[0], () => LocalizableProfileCareer.GetLocalizedText(key));
            }

            // The value fields are known; each label is the nearest other text around its value.
            var valueSet = new HashSet<TMP_Text>(values.Select(v => v.Value));
            foreach (var stat in values)
            {
                if (!IsShown(stat.Value)) continue;
                var label = FindLabel(stat.Value, valueSet);
                string labelText = label != null ? TextHelper.CleanText(label.text).Trim() : stat.FallbackLabel();
                if (label != null) entries.Skip.Add(label);
                entries.Replace[stat.Value] = $"{labelText}: {Clean(stat.Value)}";
            }

            // Trophy counts sit next to trophy icons, not words.
            var trophies = stats != null ? Traverse.Create(stats).Field("_trophiesInfosController").GetValue<Component>() : null;
            foreach (var trophy in Trophies)
            {
                var value = GetText(trophies, trophy[0]);
                if (IsShown(value)) entries.Replace[value] = $"{Loc.T(trophy[1])}: {Clean(value)}";
            }

            ReadTopHeroes(viewT.Field("_topHerosInfosController").GetValue<Component>(), entries);

            var comparison = stats != null ? Traverse.Create(stats).Field("_heroComparisonController").GetValue<Component>() : null;
            ReadHeroComparison(comparison, entries);
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"ProfileCareerReader: {ex.Message}");
        }
        return entries;
    }

    /// <summary>Podiums (gold, silver, bronze): the hero is only a picture, the number (their players defeated) is not shown.</summary>
    private static void ReadTopHeroes(Component topHeroes, PanelEntries entries)
    {
        if (topHeroes == null) return;
        var podiums = Traverse.Create(topHeroes).Field("_podiums").GetValue<List<SerializePodium>>();
        if (podiums == null) return;

        foreach (var podium in podiums)
        {
            if (podium._heroButton == null) continue;
            var button = Traverse.Create(podium._heroButton);
            var value = button.Field("_heroValue").GetValue<TMP_Text>();
            var data = button.Field("_data").GetValue<BazaarGameShared.TempoNet.Models.BazaarHeroStats>();
            var podiumObject = button.Field("_podiumObject").GetValue<GameObject>();
            if (data == null || podiumObject == null || !podiumObject.activeInHierarchy) continue;

            // The number's text stays hidden (it is not drawn on the podium), so the line is placed at the podium itself.
            int place = (int)podium._podiumType + 1;
            if (value != null) entries.Skip.Add(value);
            entries.Extra.Add(new PanelEntries.Line(podium._heroButton.transform,
                Loc.T("screen.profile.top_hero", place, HeroName(data.heroId), data.playerVictories)));
        }
    }

    /// <summary>Hero comparison bars show a portrait and a number; the bar takes the hero's colour, which names the hero.</summary>
    private static void ReadHeroComparison(Component comparison, PanelEntries entries)
    {
        if (comparison == null) return;
        var sliders = Traverse.Create(comparison).Field("_heroDataSliders").GetValue<List<ProfileCareerHeroDataSlider>>();
        if (sliders == null) return;

        var heroManager = Services.Get<HeroManager>();
        foreach (var slider in sliders)
        {
            if (slider == null) continue;
            var sliderT = Traverse.Create(slider);
            var value = sliderT.Field("_heroDataSliderValue").GetValue<TMP_Text>();
            if (!IsShown(value)) continue;

            var color = sliderT.Field("_heroDataSliderBgImage").GetValue<Image>()?.color;
            string hero = color.HasValue ? HeroByColor(heroManager, color.Value) : null;
            if (hero != null) entries.Replace[value] = $"{hero}: {Clean(value)}";
        }
    }

    private static string HeroByColor(HeroManager heroManager, Color color)
    {
        if (heroManager == null) return null;
        foreach (EHero hero in Enum.GetValues(typeof(EHero)))
        {
            if (hero == EHero.Common) continue;
            if (heroManager.TryGetHeroSO(hero, out var heroSo) && heroSo != null && heroSo.Color == color)
                return HeroName(hero);
        }
        return null;
    }

    private static string HeroName(EHero hero)
    {
        string name = Services.Get<HeroManager>()?.GetHeroName(hero);
        return string.IsNullOrEmpty(name) ? hero.ToString() : name;
    }

    /// <summary>
    /// The label of a stat: walking up from its value, the first container holding other words gives the
    /// candidates, and the one closest to the value (same row first) is its label.
    /// </summary>
    private static TMP_Text FindLabel(TMP_Text value, HashSet<TMP_Text> values)
    {
        var corners = new Vector3[4];
        value.rectTransform.GetWorldCorners(corners);
        var center = (corners[0] + corners[2]) / 2f;

        var container = value.transform.parent;
        for (int level = 0; level < 3 && container != null; level++, container = container.parent)
        {
            TMP_Text best = null;
            float bestDy = float.MaxValue, bestDx = float.MaxValue;
            foreach (var tmp in container.GetComponentsInChildren<TMP_Text>(false))
            {
                if (values.Contains(tmp) || !tmp.isActiveAndEnabled) continue;
                string text = TextHelper.CleanText(tmp.text);
                if (string.IsNullOrWhiteSpace(text) || TextPanelScreen.IsNumber(text)) continue;

                tmp.rectTransform.GetWorldCorners(corners);
                var c = (corners[0] + corners[2]) / 2f;
                float dy = Mathf.Abs(c.y - center.y), dx = Mathf.Abs(c.x - center.x);
                if (dy < bestDy - 0.01f || (Mathf.Abs(dy - bestDy) <= 0.01f && dx < bestDx))
                {
                    best = tmp;
                    bestDy = dy;
                    bestDx = dx;
                }
            }
            if (best != null) return best;
        }
        return null;
    }

    private static void AddField(List<StatField> values, Component owner, string field, Func<string> fallbackLabel)
    {
        var text = GetText(owner, field);
        if (text != null) values.Add(new StatField { Value = text, FallbackLabel = fallbackLabel });
    }

    private static TMP_Text GetText(Component owner, string field)
        => owner == null ? null : Traverse.Create(owner).Field(field).GetValue<TMP_Text>();

    private static bool IsShown(TMP_Text text)
        => text != null && text.isActiveAndEnabled && !string.IsNullOrWhiteSpace(TextHelper.CleanText(text.text));

    private static string Clean(TMP_Text text) => TextHelper.CleanText(text.text).Trim();

    private class StatField
    {
        public TMP_Text Value;
        public Func<string> FallbackLabel;
    }
}
