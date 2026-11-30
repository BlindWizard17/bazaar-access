using System;
using BazaarAccess.Core;
using BazaarGameShared.Domain.Core.Types;
using TheBazaar;

namespace BazaarAccess.Gameplay;

/// <summary>How much of a description to say at a moment: in full, its one-sentence form, or not at all (the name only).</summary>
public enum DescriptionMode
{
    Full,
    Short,
    Off,
}

/// <summary>
/// Who you are visiting and what they look like (descriptions/encounters.*.tsv): said once when you arrive at a merchant
/// or an event, as the ShopDescriptions setting asks, and in full at any time with L.
/// </summary>
public static class EncounterLook
{
    private static Guid? _lastAnnounced;

    /// <summary>
    /// True when the game may not have recorded the encounter being entered yet (no current encounter, or still the one
    /// already described), so arrival code can wait a moment and ask again.
    /// </summary>
    public static bool ArrivalPending
    {
        get
        {
            var id = Data.CurrentEncounterId;
            return id == null || id.Value == Guid.Empty || id == _lastAnnounced;
        }
    }

    /// <summary>
    /// The visit's name and look to add to the state announcement, the first time it is announced for this visit;
    /// null when it was already said, there is no current encounter, or the setting is Off.
    /// </summary>
    public static string ForArrival()
    {
        var id = Data.CurrentEncounterId;
        if (id == null || id.Value == Guid.Empty || id == _lastAnnounced) return null;
        _lastAnnounced = id;

        var card = Current();
        if (card == null) return null;

        string name = Name(card);
        var mode = Plugin.ShopDescriptions.Value;
        string look = mode == DescriptionMode.Full ? EncounterDescriptions.Full(card.ArtKey, name)
            : mode == DescriptionMode.Short ? EncounterDescriptions.Short(card.ArtKey, name)
            : null;
        return string.IsNullOrEmpty(look) ? name : $"{name}. {look}";
    }

    /// <summary>L: the current merchant's or event host's full description.</summary>
    public static void SpeakFull()
    {
        var card = Current();
        if (card == null)
        {
            TolkWrapper.Speak(Loc.T("nav.look.nobody"));
            return;
        }
        string name = Name(card);
        string full = EncounterDescriptions.Full(card.ArtKey, name);
        TolkWrapper.Speak(string.IsNullOrEmpty(full) ? Loc.T("nav.look.no_description", name) : $"{name}. {full}");
    }

    private static BazaarGameShared.Domain.Cards.ITCard Current()
    {
        try
        {
            var id = Data.CurrentEncounterId;
            if (id == null || id.Value == Guid.Empty) return null;
            var card = Data.GetStatic()?.GetCardById(id.Value);
            return card != null && card.Type == ECardType.EventEncounter ? card : null;
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogWarning($"EncounterLook: {ex.Message}");
            return null;
        }
    }

    private static string Name(BazaarGameShared.Domain.Cards.ITCard card)
    {
        var title = card.Localization?.Title;
        string text = title != null ? CardReading.TextResolver.GetLocalizedText(title) : null;
        return string.IsNullOrEmpty(text) ? card.InternalName : text;
    }
}
