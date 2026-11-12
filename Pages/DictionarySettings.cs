using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using Windtranslator.Services;
using static Microsoft.UI.Reactor.Factories;

namespace Windtranslator;

public static class DictionarySettingsUi
{
    public static Element Card(SettingsPageStore store, SettingsPageState state) =>
        SettingsUi.Card(store, state, "dictionary", "S854581a8f04ce575", "S5eb6d1b705e16608",
            Icon(FontIcon("\uE82D", fontSize: 20)),
            VStack(12,
                TextBlock(Localization.Text("软件不附带词库。支持 ECDICT CSV、SQLite（.db、.sqlite、.sqlite3）和 StarDict（.ifo）词典。"))
                    .TextWrapping().Foreground(Theme.SecondaryText),
                TextBlock(Localization.Text("从发布页下载的 StarDict 词典请先解压，再选择 .ifo 文件；同名的 .idx（或 .idx.gz）和 .dict（或 .dict.dz）文件应放在同一目录，无需转换。"))
                    .TextWrapping().Foreground(Theme.SecondaryText),
                HyperlinkButton(Localization.Text("获取 ECDICT 词典文件"), new Uri("https://github.com/skywind3000/ECDICT"))
                    .Padding(0).HAlign(HorizontalAlignment.Left),
                VStack(4,
                    BodyStrong(state.Dictionary?.FileName ?? string.Empty).TextWrapping(),
                    TextBlock(state.Dictionary is null ? string.Empty : Localization.Text("{0:N0} 个词条 · 导入于 {1}",
                        state.Dictionary.EntryCount, state.Dictionary.ImportedAt.ToLocalTime().ToString("g", Localization.Culture)))
                        .TextWrapping().Foreground(Theme.SecondaryText))
                    .IsVisible(state.Dictionary is not null),
                TextBlock(Localization.Text("尚未导入词典")).IsVisible(state.Dictionary is null && !state.DictionaryBusy),
                TextBlock(state.DictionaryStatus).TextWrapping().IsVisible(state.DictionaryStatus.Length > 0),
                Progress(0).Set(bar => bar.IsIndeterminate = true).IsVisible(state.DictionaryBusy),
                HStack(8,
                    Button(Localization.Text(state.Dictionary is null ? "导入词典" : "替换词典"), () => store.DictionaryAction("import"))
                        .AutomationName(Localization.Text("导入词典")).IsEnabled(!state.DictionaryBusy),
                    Button(Localization.Text("移除词典"), () => store.DictionaryAction("remove"))
                        .AutomationName(Localization.Text("移除词典")).IsEnabled(state.Dictionary is not null && !state.DictionaryBusy),
                    Button(Localization.Text("取消"), () => store.DictionaryAction("cancel"))
                        .AutomationName(Localization.Text("取消")).IsVisible(state.DictionaryCanCancel))))
            .WithKey("dictionary-settings");

    public static Element ConfirmRemove(SettingsPageStore store, SettingsPageState state) => ContentDialog(
        Localization.Text("移除词典"),
        TextBlock(Localization.Text("移除应用中保存的词典？你导入的原始文件将保留。")).TextWrapping(),
        Localization.Text("移除词典")) with
    {
        IsOpen = state.DictionaryConfirmRemove,
        CloseButtonText = Localization.Text("取消"),
        DefaultButton = ContentDialogButton.Close,
        OnClosed = result => store.DictionaryAction(result == ContentDialogResult.Primary ? "confirm-remove" : "cancel-remove"),
    };

}
