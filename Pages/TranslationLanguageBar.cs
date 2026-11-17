using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using System;
using Windtranslator.Services;
using static Microsoft.UI.Reactor.Factories;

namespace Windtranslator;

internal static class TranslationLanguageBar
{
    public static Element Create(string[] sources, int sourceIndex, Action<int> sourceChanged,
        string[] targets, int targetIndex, Action<int> targetChanged, bool enabled) => Border(
            Grid([GridSize.Star(), GridSize.Star()], [GridSize.Auto],
                ComboBox(sources, sourceIndex, sourceChanged)
                    .Header(Localization.Get("S4968bbcf1aff9e7a"))
                    .AutomationName(Localization.Get("S4968bbcf1aff9e7a"))
                    .MinWidth(0).HAlign(HorizontalAlignment.Stretch).IsEnabled(enabled),
                ComboBox(targets, targetIndex, targetChanged)
                    .Header(Localization.Get("S966a23e84aedeea5"))
                    .AutomationName(Localization.Get("S966a23e84aedeea5"))
                    .MinWidth(0).HAlign(HorizontalAlignment.Stretch).IsEnabled(enabled).Grid(column: 1))
                // Align each selector with its card's content: 16 gap + two 16-pixel card insets.
                .Set(grid => grid.ColumnSpacing = 48))
        .Padding(16, 12).Background(Theme.Ref("WindCardBackgroundBrush"))
        .WithBorder(Theme.Ref("WindCardStrokeBrush"), 1).CornerRadius(8);
}
