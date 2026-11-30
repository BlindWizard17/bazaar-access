using System;
using System.Collections.Generic;
using System.Linq;
using BazaarAccess.Core;
using BazaarAccess.Gameplay.CardReading;
using BazaarGameClient.Domain.Models.Cards;
using BazaarGameShared.Domain.Core.Types;
using TheBazaar;

namespace BazaarAccess.Gameplay.Navigation;

/// <summary>
/// Ctrl+Left/Right: steps slot by slot along the player's board, independent of item navigation, and says what
/// sits in each slot (an item or nothing) and the slot's own effects (Jules' stove and freezer, the Dragons' notes...).
/// </summary>
public class BoardSlotScanner
{
    private const int SlotCount = 10;

    private int _slot = -1;

    /// <summary>Moves one unlocked slot left (-1) or right (+1) and reads it; at an end, reads the end slot again.</summary>
    public void Scan(int direction)
    {
        try
        {
            var container = Data.Run?.Player?.Hand?.Container;
            if (container == null)
            {
                TolkWrapper.Speak(Loc.T("nav.board.info_unavailable"));
                return;
            }

            var unlocked = Enumerable.Range(0, SlotCount)
                .Where(i => !container.IsSocketLocked((EContainerSocketId)i))
                .ToList();
            if (unlocked.Count == 0)
            {
                TolkWrapper.Speak(Loc.T("nav.board.info_unavailable"));
                return;
            }

            int position = unlocked.IndexOf(_slot);
            if (position < 0)
                position = direction > 0 ? 0 : unlocked.Count - 1; // first press, or the board changed under the cursor
            else
                position = Math.Max(0, Math.Min(unlocked.Count - 1, position + direction));
            _slot = unlocked[position];

            TolkWrapper.Speak(Describe(_slot, position + 1, unlocked.Count));
        }
        catch (Exception ex)
        {
            Plugin.Logger.LogError($"BoardSlotScanner error: {ex.Message}");
            TolkWrapper.Speak(Loc.T("nav.board.read_error"));
        }
    }

    private static string Describe(int slot, int number, int total)
    {
        var player = Data.Run.Player;
        var socket = (EContainerSocketId)slot;
        var parts = new List<string> { Loc.T("nav.slot.position", number, total) };

        var item = Data.GetCards<Card>(ECombatantId.Player, EInventorySection.Hand)
            .FirstOrDefault(c => c is ItemCard && Covers(c, socket));
        parts.Add(item != null ? CardProperties.GetCardName(item) : Loc.T("nav.slot.empty"));

        var effects = SocketEffectReader.GetEffectsAtSocket(player, EInventorySection.Hand, socket);
        parts.AddRange(effects.Count > 0 ? effects : new List<string> { Loc.T("nav.slot.no_effect") });

        return string.Join(", ", parts);
    }

    /// <summary>A card covers its left socket and the ones its size reaches to the right.</summary>
    internal static bool Covers(Card card, EContainerSocketId socket)
    {
        if (!card.LeftSocketId.HasValue) return false;
        int left = (int)card.LeftSocketId.Value;
        int size = Math.Max(1, (int)card.Size);
        return (int)socket >= left && (int)socket < left + size;
    }
}
