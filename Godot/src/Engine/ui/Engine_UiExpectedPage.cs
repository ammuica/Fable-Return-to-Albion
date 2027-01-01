using System;

namespace Refii.Ui;

/// <summary>
/// The page a player has just picked from a menu, built a part at a time while the menu still stands.
/// </summary>
/// <remarks>
/// The press only asks the guest for the screen, which it shows some frames later. Left until then, all
/// of a page's first build fell on the one frame that shows it, a freeze of over a second on a phone.
/// Started at the press, its two long parts, the art read from the screen's file and the book copied from
/// it, get a frame each that still draws the menu. Only the picked page is built, so nothing is held
/// that opening it would not hold: building every page ahead cost about 1 GB
/// (<see cref="Engine_UiBookPrebuild"/>).
///
/// Nothing waits for this. A screen shown before its book is done builds what is left itself.
/// </remarks>
public sealed class Engine_UiExpectedPage
{
    private uint _screenId;
    private string _presentation = string.Empty;

    /// <summary>Whether a picked page still has a part to build: false on every frame but those after a press.</summary>
    public bool IsPending => _presentation.Length != 0;

    /// <summary>States the page that was picked. A later pick replaces it: that is the page that will show.</summary>
    public void Expect(uint screenId, string presentation)
    {
        _screenId = screenId;
        _presentation = presentation;
    }

    /// <summary>
    /// Builds the next part, at most one a frame, and forgets the page once its book exists, whoever built it.
    /// </summary>
    /// <param name="hasBook">Whether the screen has its book already.</param>
    /// <param name="hasArt">Whether the presentation's art has been read.</param>
    /// <param name="buildArt">Reads the art of a presentation.</param>
    /// <param name="buildBook">Builds the screen's book from its art and sets it aside for the screen to claim.</param>
    public void Step(Func<uint, bool> hasBook, Func<string, bool> hasArt, Action<string> buildArt, Action<uint, string> buildBook)
    {
        if (!IsPending) return;

        (uint screenId, string presentation) = (_screenId, _presentation);
        if (!hasBook(screenId) && !hasArt(presentation))
        {
            buildArt(presentation);

            // Art that cannot be read now is not asked for again every frame: the screen reports it when it opens.
            if (!hasArt(presentation)) _presentation = string.Empty;
            return;
        }

        _presentation = string.Empty;
        if (!hasBook(screenId)) buildBook(screenId, presentation);
    }
}
