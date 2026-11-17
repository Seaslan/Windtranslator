using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using Windtranslator.Models;
using Windtranslator.Services;
using static Microsoft.UI.Reactor.Factories;

namespace Windtranslator;

public sealed record DictionaryPageState
{
    public string Query { get; init; } = string.Empty;
    public DictionaryInfo? Dictionary { get; init; }
    public IReadOnlyList<DictionaryEntry> Results { get; init; } = Array.Empty<DictionaryEntry>();
    public int SelectedIndex { get; init; } = -1;
    public bool IsSearching { get; init; }
    public bool IsImporting { get; init; }
    public bool IsSynthesizing { get; init; }
    public string Status { get; init; } = string.Empty;
    public double Width { get; init; } = 800;
}

public sealed class DictionaryPageStore
{
    private event Action? Changed;
    public DictionaryPageState State { get; private set; } = new();
    public Action<string> QueryChanged { get; init; } = _ => { };
    public Action Search { get; init; } = () => { };
    public Action<string> Speak { get; init; } = _ => { };
    public Action OpenSettings { get; init; } = () => { };
    public Action Subscribe(Action callback) { Changed += callback; return () => Changed -= callback; }
    public void Update(Func<DictionaryPageState, DictionaryPageState> update)
    {
        var next = update(State);
        if (next == State) return;
        State = next;
        Changed?.Invoke();
    }
}

public sealed class DictionaryPageView(DictionaryPageStore store) : Component
{
    public override Element Render()
    {
        var state = UseExternalStore(store.Subscribe, () => store.State);
        var hasDictionary = state.Dictionary is not null;
        var narrow = state.Width < 640;
        var entry = state.SelectedIndex >= 0 && state.SelectedIndex < state.Results.Count ? state.Results[state.SelectedIndex] : null;
        var search = TextBox(state.Query, store.QueryChanged, placeholderText: Localization.Text("输入英文单词或短语"))
            .MaxLength(256).AutomationName(Localization.Text("查词"))
            .OnKeyDown((_, args) => { if (args.Key == Windows.System.VirtualKey.Enter) { store.Search(); args.Handled = true; } })
            .IsEnabled(hasDictionary);

        var list = ListView((int?)state.SelectedIndex,
                index => { if (index >= 0 && index < store.State.Results.Count) store.Update(s => s with { SelectedIndex = index }); },
                state.Results.Select(item => VStack(4,
                    BodyStrong(item.Word).TextWrapping(),
                    Caption(item.Translation.Length > 0 ? item.Translation : item.Definition)
                        .TextTrimming(TextTrimming.CharacterEllipsis).MaxHeight(36).Foreground(Theme.SecondaryText))
                    .Padding(8).WithKey(item.Word)).ToArray())
            .AutomationName(Localization.Text("候选词"))
            .Set(control => Microsoft.UI.Xaml.Controls.ScrollViewer.SetHorizontalScrollBarVisibility(control, ScrollBarVisibility.Disabled))
            .HAlign(HorizontalAlignment.Stretch).VAlign(VerticalAlignment.Stretch);
        if (narrow) list = list.MaxHeight(180);

        var detail = TextScroller(entry is null ? Empty() : Detail(entry, store, state.IsSynthesizing))
            .Grid(column: narrow ? 0 : 1, row: narrow ? 1 : 0);
        var results = Grid(narrow ? [GridSize.Star()] : [GridSize.Px(240), GridSize.Star()],
                narrow ? [GridSize.Auto, GridSize.Star()] : [GridSize.Star()],
                list, detail)
            .Set(grid => { grid.ColumnSpacing = 16; grid.RowSpacing = 12; })
            .IsVisible(hasDictionary && state.Results.Count > 0);

        var placeholder = Border(VStack(16,
                Icon(FontIcon("\uE82D", fontSize: 40)).HAlign(HorizontalAlignment.Center),
                Subtitle(Localization.Text(hasDictionary ? "查找单词，理解每个词义" : "尚未导入词典")).TextWrapping(),
                TextBlock(Localization.Text(hasDictionary ? "输入英文单词或短语，支持完整词条和前缀查询。" : "软件不附带词库。请先在设置中导入 ECDICT 词典文件，之后即可离线查词。"))
                    .TextWrapping().Foreground(Theme.SecondaryText),
                Button(Localization.Text("词典设置"), store.OpenSettings).AutomationName(Localization.Text("词典设置"))))
            .MaxWidth(420).HAlign(HorizontalAlignment.Center).VAlign(VerticalAlignment.Center)
            .IsVisible(!hasDictionary || (state.Query.Trim().Length == 0 && state.Results.Count == 0));
        var emptyState = TextScroller(placeholder)
            .VerticalContentAlignment(VerticalAlignment.Center)
            .IsVisible(!hasDictionary || (state.Query.Trim().Length == 0 && state.Results.Count == 0));

        return Grid([GridSize.Star()], [GridSize.Auto, GridSize.Auto, GridSize.Star()],
                search,
                Grid([GridSize.Auto, GridSize.Star()], [GridSize.Auto],
                    ProgressRing().IsActive(state.IsSearching).Size(16, 16).IsVisible(state.IsSearching),
                    TextBlock(state.Status).TextWrapping().Foreground(Theme.SecondaryText).Grid(column: 1))
                    .Set(grid => grid.ColumnSpacing = 8)
                    .Margin(0, 12, 0, 12).Grid(row: 1),
                Grid([GridSize.Star()], [GridSize.Star()], results, emptyState).Grid(row: 2))
            .Margin(24, 16, 24, 16)
            .Set(grid => grid.UseLayoutRounding = true)
            .OnSizeChanged((_, args) => store.Update(s => s with { Width = args.NewSize.Width }));
    }

    // ScrollView can leave text at fractional composition offsets after scrolling or centering.
    // Keep dictionary text in a native ScrollViewer with zoom disabled.
    private static ScrollViewerElement TextScroller(Element content) => ScrollViewer(content)
        .HorizontalScrollMode(ScrollMode.Disabled)
        .VerticalScrollMode(ScrollMode.Enabled)
        .ZoomMode(Microsoft.UI.Xaml.Controls.ZoomMode.Disabled)
        .HorizontalContentAlignment(HorizontalAlignment.Stretch)
        .Set(scroll =>
        {
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.UseLayoutRounding = true;
        });

    private static Element Detail(DictionaryEntry entry, DictionaryPageStore store, bool isSynthesizing) => Border(
            VStack(20,
                VStack(6,
                    Grid([GridSize.Star(), GridSize.Auto], [GridSize.Auto],
                        Title(entry.Word).TextWrapping().IsTextSelectionEnabled().VAlign(VerticalAlignment.Center),
                        Button(Icon("Audio"), () => store.Speak(entry.Word))
                            .AutomationName(Localization.Text("朗读单词")).ToolTip(Localization.Text("朗读单词"))
                            .IsEnabled(!isSynthesizing && !string.IsNullOrWhiteSpace(entry.Word))
                            .Width(38).MinHeight(34).Padding(8, 6).VAlign(VerticalAlignment.Top).Grid(column: 1))
                        .Set(grid => grid.ColumnSpacing = 8),
                    TextBlock(entry.Phonetic).TextWrapping().IsTextSelectionEnabled().Foreground(Theme.SecondaryText)
                        .IsVisible(entry.Phonetic.Length > 0)),
                Section(Localization.Text("中文释义"), entry.Translation),
                Section(Localization.Text("英文释义"), entry.Definition),
                Section(Localization.Text("词性"), entry.PartOfSpeech),
                Section(Localization.Text("词形变化"), FormatExchange(entry.Exchange)),
                Section(Localization.Text("考试与词汇标签"), FormatTags(entry.Tags)),
                VStack(6,
                    TextBlock(Localization.Text("柯林斯星级：{0}", entry.Collins)).IsVisible(Positive(entry.Collins)),
                    TextBlock(Localization.Text("牛津 3000 核心词汇")).IsVisible(entry.Oxford == "1"),
                    TextBlock(Localization.Text("BNC 词频排名：{0}", entry.Bnc)).IsVisible(Positive(entry.Bnc)),
                    TextBlock(Localization.Text("当代语料库词频排名：{0}", entry.Frequency)).IsVisible(Positive(entry.Frequency)))
                    .Foreground(Theme.SecondaryText)))
        .Padding(20).Background(Theme.Ref("WindCardBackgroundBrush"))
        .WithBorder(Theme.Ref("WindCardStrokeBrush"), 1).CornerRadius(8);

    private static bool Positive(string value) => int.TryParse(value, out var number) && number > 0;
    private static Element Section(string title, string content) => VStack(8,
        BodyStrong(title), TextBlock(content).TextWrapping().IsTextSelectionEnabled()).IsVisible(!string.IsNullOrWhiteSpace(content));

    private static string FormatExchange(string value) => string.Join(Environment.NewLine,
        value.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(part =>
        {
            var fields = part.Split(':', 2);
            if (fields.Length != 2) return part;
            var label = fields[0] switch
            {
                "p" => Localization.Text("过去式"), "d" => Localization.Text("过去分词"),
                "i" => Localization.Text("现在分词"), "3" => Localization.Text("第三人称单数"),
                "r" => Localization.Text("比较级"), "t" => Localization.Text("最高级"),
                "s" => Localization.Text("复数"), "0" => Localization.Text("原形"),
                "1" => Localization.Text("原形变换类型"), _ => fields[0],
            };
            return $"{label}: {fields[1]}";
        }));

    private static string FormatTags(string value) => string.Join(" · ", value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(tag => tag switch
    {
        "zk" => Localization.Text("中考"), "gk" => Localization.Text("高考"),
        "cet4" => Localization.Text("四级"), "cet6" => Localization.Text("六级"),
        "ky" => Localization.Text("考研"), "ielts" => "IELTS", "toefl" => "TOEFL", "gre" => "GRE", _ => tag,
    }));
}
