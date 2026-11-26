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
        string[] targets, int targetIndex, Action<int> targetChanged, bool enabled, bool collapsed, Action toggle)
    {
        var heading = Localization.Get("S262150836f0a599e");
        if (collapsed && sourceIndex >= 0 && sourceIndex < sources.Length && targetIndex >= 0 && targetIndex < targets.Length)
            heading = $"{sources[sourceIndex]} → {targets[targetIndex]}";

        var toggleName = collapsed ? Localization.Get("S4f93fdcf15345103") : Localization.Get("S041dd3d4e309f8b6");
        var header = Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
            BodyStrong(heading).TextTrimming(TextTrimming.CharacterEllipsis).ToolTip(heading)
                .VAlign(VerticalAlignment.Center),
            Button(Icon(FontIcon(collapsed ? "\uE70D" : "\uE70E", fontSize: 12)), toggle)
                .SubtleButton().Width(32).Height(28).MinWidth(0).MinHeight(0).Padding(0)
                .AutomationName(toggleName).ToolTip(toggleName).Grid(column: 1))
            .Set(grid => grid.ColumnSpacing = 8);

        var selectors = Grid([GridSize.Star(), GridSize.Star()], [GridSize.Auto],
            ComboBox(sources, sourceIndex, sourceChanged)
                .Header(Localization.Get("S4968bbcf1aff9e7a"))
                .AutomationName(Localization.Get("S4968bbcf1aff9e7a"))
                .MinWidth(0).HAlign(HorizontalAlignment.Stretch).IsEnabled(enabled),
            ComboBox(targets, targetIndex, targetChanged)
                .Header(Localization.Get("S966a23e84aedeea5"))
                .AutomationName(Localization.Get("S966a23e84aedeea5"))
                .MinWidth(0).HAlign(HorizontalAlignment.Stretch).IsEnabled(enabled).Grid(column: 1))
            // Align each selector with its card's content: 16 gap + two 16-pixel card insets.
            .Set(grid => grid.ColumnSpacing = 48);

        return Border(VStack(8, header, selectors.IsVisible(!collapsed)))
            .Padding(16, 8).Background(Theme.Ref("WindCardBackgroundBrush"))
            .WithBorder(Theme.Ref("WindCardStrokeBrush"), 1).CornerRadius(8);
    }
}
