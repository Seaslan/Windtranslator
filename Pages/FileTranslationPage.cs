using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using Windtranslator.Services;
using static Microsoft.UI.Reactor.Factories;

namespace Windtranslator;

public sealed record FileTranslationModeOption(string Name, bool IsVisible, bool IsEnabled);

public sealed record FileTranslationPageState
{
    public string FilePath { get; init; } = Localization.Get("Sa96f374e86bc73e4");
    public string FileSize { get; init; } = string.Empty;
    public string SourcePreview { get; init; } = string.Empty;
    public bool IsPreviewTruncated { get; init; }
    public bool IsImporting { get; init; }
    public bool HasFile { get; init; }
    public IReadOnlyList<string> SourceLanguageNames { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> TargetLanguageNames { get; init; } = Array.Empty<string>();
    public int SourceLanguageIndex { get; init; } = -1;
    public int TargetLanguageIndex { get; init; } = -1;
    public int ModeIndex { get; init; }
    public IReadOnlyList<FileTranslationModeOption> Modes { get; init; } = Array.Empty<FileTranslationModeOption>();
    public string ModeHint { get; init; } = string.Empty;
    public bool IsTranslating { get; init; }
    public string ProgressText { get; init; } = string.Empty;
    public string Output { get; init; } = string.Empty;
    public bool IsClearConfirmationOpen { get; init; }

    public bool IsBusy => IsTranslating || IsImporting;
    public bool CanTranslate => !IsBusy && HasFile && ModeIndex >= 0
        && ModeIndex < Modes.Count && Modes[ModeIndex].IsEnabled;
    public bool CanClear => !IsBusy && HasFile;
    public bool CanCopy => !IsBusy && Output.Length > 0;
    public bool CanExport => CanCopy && HasFile;
}

public sealed class FileTranslationPageStore
{
    private event Action? Changed;
    public FileTranslationPageState State { get; private set; } = new();
    public Action PickFile { get; init; } = () => { };
    public Action<DragEventArgs> DragOver { get; init; } = _ => { };
    public Action<DragEventArgs> Drop { get; init; } = _ => { };
    public Action Translate { get; init; } = () => { };
    public Action Clear { get; init; } = () => { };
    public Action<bool> ConfirmClear { get; init; } = _ => { };
    public Action Copy { get; init; } = () => { };
    public Action Export { get; init; } = () => { };
    public Action<int> SourceLanguageChanged { get; init; } = _ => { };
    public Action<int> TargetLanguageChanged { get; init; } = _ => { };
    public Action<int> ModeChanged { get; init; } = _ => { };

    public Action Subscribe(Action onChanged)
    {
        Changed += onChanged;
        return () => Changed -= onChanged;
    }

    public void Update(Func<FileTranslationPageState, FileTranslationPageState> change)
    {
        var next = change(State);
        if (next == State) return;
        State = next;
        Changed?.Invoke();
    }
}

public sealed class FileTranslationPageView : Component
{
    private readonly FileTranslationPageStore _store;
    public FileTranslationPageView(FileTranslationPageStore store) => _store = store;

    public override Element Render()
    {
        var state = UseExternalStore(_store.Subscribe, () => _store.State);
        var sourceNames = UseMemo(() => state.SourceLanguageNames.ToArray(), state.SourceLanguageNames);
        var targetNames = UseMemo(() => state.TargetLanguageNames.ToArray(), state.TargetLanguageNames);
        var modeNames = UseMemo(() => state.Modes.Select(mode => mode.Name).ToArray(), state.Modes);
        var modeStyle = UseMemo(() => new FileModeStyleSelector(state.Modes), state.Modes);

        var input = CardSurface(
            ScrollViewer(Grid(
                [GridSize.Star()], [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                [
                    VStack(10,
                        Button(HStack(8, Icon("OpenFile"), TextBlock(Localization.Text("选择文件"))), _store.PickFile)
                            .AutomationName(Localization.Text("选择文件"))
                            .IsEnabled(!state.IsBusy)
                            .HAlign(HorizontalAlignment.Left),
                        TextBlock(Localization.Text("将文件拖到此页面以导入文本，或点击“选择文件”。最大 5 MB。"))
                            .TextWrapping().Foreground(Theme.SecondaryText),
                        TextBlock(Localization.Text("支持 TXT、Markdown、CSV/TSV、JSON/XML、HTML、日志与配置、SRT/VTT 字幕、DOCX 和 ODT。"))
                            .TextWrapping().Foreground(Theme.SecondaryText),
                        TextBlock(state.FilePath).TextWrapping().Foreground(Theme.SecondaryText),
                        TextBlock(state.FileSize).Foreground(Theme.SecondaryText),
                        ComboBox(modeNames, state.ModeIndex, _store.ModeChanged)
                            .Header(Localization.Get("Sd37804040d141ab0"))
                            .Set(combo => combo.ItemContainerStyleSelector = modeStyle)
                            .AutomationName(Localization.Get("Sd37804040d141ab0"))
                            .IsEnabled(!state.IsBusy),
                        TextBlock(state.ModeHint).TextWrapping().Foreground(Theme.SecondaryText)),
                    Grid([GridSize.Star()], [GridSize.Auto, GridSize.Star()],
                        TextBlock(state.IsPreviewTruncated ? Localization.Text("源文本预览（仅显示前 6,000 字，翻译使用完整文本）")
                            : Localization.Text("源文本预览")).TextWrapping().Foreground(Theme.SecondaryText),
                        TextBox(state.SourcePreview, placeholderText: Localization.Text("导入后在此预览提取的文本"))
                            .IsReadOnly().AcceptsReturn().TextWrapping().FontFamily("Segoe UI").FontSize(16)
                            .AutomationName(Localization.Text("源文本预览"))
                            .Set(box =>
                            {
                                Microsoft.UI.Xaml.Controls.ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Disabled);
                                Microsoft.UI.Xaml.Controls.ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
                            })
                            .Margin(0, 6, 0, 0).MinHeight(80).Grid(row: 1))
                        .Grid(row: 1),
                    Grid(
                        [GridSize.Star(), GridSize.Auto, GridSize.Auto], [GridSize.Auto],
                        [
                            HStack(8,
                                ProgressRing().IsActive(state.IsBusy).Width(22).Height(22),
                                TextBlock(state.IsImporting ? Localization.Text("正在导入文件…") : state.ProgressText)
                                    .Foreground(Theme.SecondaryText)
                                    .VAlign(VerticalAlignment.Center))
                                .VAlign(VerticalAlignment.Center),
                            Button(HStack(8, Icon("Delete"), TextBlock(Localization.Get("Sbce2377283c2455a"))), _store.Clear)
                                .AutomationName(Localization.Get("Sbce2377283c2455a"))
                                .IsEnabled(state.CanClear)
                                .Grid(column: 1),
                            Button(HStack(8, Icon("Forward"), TextBlock(Localization.Get("Sb7986efeed2532ee"))), _store.Translate)
                                .AccentButton()
                                .AutomationName(Localization.Get("Sb7986efeed2532ee"))
                                .IsEnabled(state.CanTranslate)
                                .HAlign(HorizontalAlignment.Right)
                                .Grid(column: 2),
                        ])
                        .Set(grid => grid.ColumnSpacing = 8)
                        .Grid(row: 2),
                ])
                .Set(grid => grid.RowSpacing = 12))
                .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .HorizontalScrollMode(ScrollMode.Disabled).ZoomMode(ZoomMode.Disabled)
                .Set(scroll =>
                {
                    scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                }));

        var output = CardSurface(
                Grid(
                    [GridSize.Star()], [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                    [
                        BodyStrong(Localization.Get("S80461c2decc549dc")),
                        TextBox(state.Output, placeholderText: Localization.Get("Sd83fdf18df41c98d"))
                            .IsReadOnly()
                            .AcceptsReturn()
                            .TextWrapping()
                            .FontFamily("Segoe UI")
                            .FontSize(16)
                            .AutomationName(Localization.Get("S80461c2decc549dc"))
                            .Set(box =>
                            {
                                Microsoft.UI.Xaml.Controls.ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Disabled);
                                Microsoft.UI.Xaml.Controls.ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
                            })
                            .MinHeight(340)
                            .Margin(0, 8, 0, 8)
                            .Grid(row: 1),
                        HStack(8,
                            Button(Localization.Get("S63d90d977348ab1f"), _store.Copy)
                                .AutomationName(Localization.Get("S63d90d977348ab1f"))
                                .IsEnabled(state.CanCopy),
                            Button(Localization.Get("S76420433f22d1c80"), _store.Export)
                                .AutomationName(Localization.Get("S76420433f22d1c80"))
                                .IsEnabled(state.CanExport))
                            .HAlign(HorizontalAlignment.Right)
                            .Grid(row: 2),
                    ]))
            .Grid(column: 1);

        var confirmation = ContentDialog(
            Localization.Text("清除已选文件"),
            TextBlock(Localization.Text("将清除已选文件和当前译文。")).TextWrapping(),
            Localization.Text("清除")) with
        {
            IsOpen = state.IsClearConfirmationOpen,
            CloseButtonText = Localization.Text("取消"),
            DefaultButton = ContentDialogButton.Close,
            OnClosed = result => _store.ConfirmClear(result == ContentDialogResult.Primary),
        };

        return Grid([GridSize.Star(), GridSize.Star()], [GridSize.Auto, GridSize.Star()],
                TranslationLanguageBar.Create(sourceNames, state.SourceLanguageIndex, _store.SourceLanguageChanged,
                    targetNames, state.TargetLanguageIndex, _store.TargetLanguageChanged, !state.IsBusy).Grid(columnSpan: 2),
                input.Grid(row: 1), output.Grid(column: 1, row: 1), confirmation)
            .Set(grid => { grid.ColumnSpacing = 16; grid.RowSpacing = 16; grid.AllowDrop = true; })
            .OnMountAdd(AttachDropHandlers).OnUnmountAdd(DetachDropHandlers)
            .Margin(16, 24, 16, 16);
    }

    private void AttachDropHandlers(FrameworkElement element)
    {
        element.AddHandler(UIElement.DragOverEvent, new DragEventHandler(DragOver), true);
        element.AddHandler(UIElement.DropEvent, new DragEventHandler(Drop), true);
    }

    private void DetachDropHandlers(FrameworkElement element)
    {
        element.RemoveHandler(UIElement.DragOverEvent, new DragEventHandler(DragOver));
        element.RemoveHandler(UIElement.DropEvent, new DragEventHandler(Drop));
    }

    private void DragOver(object sender, DragEventArgs args) => _store.DragOver(args);
    private void Drop(object sender, DragEventArgs args) => _store.Drop(args);

    private static Element CardSurface(Element content) => Border(content)
        .Padding(16)
        .Background(Theme.Ref("WindCardBackgroundBrush"))
        .WithBorder(Theme.Ref("WindCardStrokeBrush"), 1)
        .CornerRadius(8);

    // Reactor preview.16 exposes no per-item enabled/visibility properties for
    // ComboBox. Keep its native containers and keyboard selection behavior.
    internal sealed class FileModeStyleSelector : StyleSelector
    {
        private readonly IReadOnlyList<FileTranslationModeOption> _modes;
        private readonly Style[] _styles;

        public FileModeStyleSelector(IReadOnlyList<FileTranslationModeOption> modes)
        {
            _modes = modes;
            _styles = modes.Select(mode => new Style(typeof(ComboBoxItem))
            {
                Setters =
                {
                    new Setter(Control.IsEnabledProperty, mode.IsEnabled),
                    new Setter(UIElement.VisibilityProperty, mode.IsVisible ? Visibility.Visible : Visibility.Collapsed),
                },
            }).ToArray();
        }

        protected override Style SelectStyleCore(object item, DependencyObject container)
        {
            for (var index = 0; index < _modes.Count; index++)
                if (Equals(item, _modes[index].Name)) return _styles[index];
            return base.SelectStyleCore(item, container);
        }
    }
}
