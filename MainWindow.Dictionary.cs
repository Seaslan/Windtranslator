using Microsoft.UI.Xaml;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage.Pickers;
using Windtranslator.Models;
using Windtranslator.Services;
using WinRT.Interop;

namespace Windtranslator;

public sealed partial class MainWindow
{
    private readonly DictionaryService _dictionaryService = new();
    private DictionaryPageStore? _dictionaryStore;
    private DictionaryInfo? _dictionaryInfo;
    private bool _dictionaryInfoLoaded;
    private bool _dictionaryInfoLoading;
    private CancellationTokenSource? _dictionarySearchCts;
    private CancellationTokenSource? _dictionaryImportCts;
    private readonly CancellationTokenSource _dictionaryLifetime = new();

    private void EnsureDictionaryPage()
    {
        if (_dictionaryStore is not null) return;
        _dictionaryStore = new DictionaryPageStore
        {
            QueryChanged = DictionaryQueryChanged,
            Search = () => _ = SearchDictionaryAsync(immediate: true),
            Speak = word => _ = SpeakDictionaryWordAsync(word),
            OpenSettings = () =>
            {
                _settingsStore!.Expand("dictionary", true);
                NavigateTo("Settings");
            },
        };
        _dictionaryStore.Update(s => s with { Dictionary = _dictionaryInfo, IsImporting = SettingsState.DictionaryBusy });
        var host = CreateReactorHost();
        DictionaryPageHost.Content = host;
        host.Mount(new DictionaryPageView(_dictionaryStore));
    }

    private async Task SpeakDictionaryWordAsync(string word)
    {
        if (_isWindowClosed || _dictionaryStore is null || _dictionaryStore.State.IsSynthesizing
            || HomeState.IsSynthesizing || string.IsNullOrWhiteSpace(word)) return;
        _dictionaryStore.Update(s => s with { IsSynthesizing = true });
        _homeStore!.Update(s => s with { IsSynthesizing = true });
        try
        {
            ShowInfo(Localization.Text("正在合成语音..."), Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational);
            await _speechOutput.SpeakAsync(word.Trim(), "en-US");
            if (_isWindowClosed) { _speechOutput.Stop(); return; }
            SetSpeakingState(true);
            ShowInfo(Localization.Text("正在朗读单词。"), Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            if (_isWindowClosed) return;
            SetSpeakingState(false);
            ShowInfo(Localization.Text("无法播放语音：") + ex.Message, Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error);
        }
        finally
        {
            if (!_isWindowClosed) _dictionaryStore.Update(s => s with { IsSynthesizing = false });
        }
    }

    private async Task LoadDictionaryInfoAsync()
    {
        if (_dictionaryInfoLoaded || _dictionaryInfoLoading || SettingsState.DictionaryBusy) return;
        _dictionaryInfoLoading = true;
        try
        {
            var info = await _dictionaryService.GetInfoAsync(_dictionaryLifetime.Token);
            if (_isWindowClosed) return;
            _dictionaryInfoLoaded = true;
            UpdateDictionaryInfo(info);
            if (_currentPageTag == "Dictionary") _ = SearchDictionaryAsync(immediate: true);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!_isWindowClosed)
            {
                _dictionaryInfoLoaded = true;
                SetDictionaryStatus(Localization.Text("无法读取词典，请在设置中重新导入。"));
            }
        }
        finally { _dictionaryInfoLoading = false; }
    }

    private void SetDictionaryStatus(string text)
    {
        _settingsStore!.Update(s => s with { DictionaryStatus = text });
        _dictionaryStore?.Update(s => s with { Status = text });
    }

    private void UpdateDictionaryInfo(DictionaryInfo? info)
    {
        _dictionaryInfo = info;
        _settingsStore!.Update(s => s with { Dictionary = info });
        _dictionaryStore?.Update(s => s with
        {
            Dictionary = info, Results = Array.Empty<DictionaryEntry>(), SelectedIndex = -1, Status = string.Empty,
        });
    }

    private async void HandleDictionaryAction(string action)
    {
        if (_isWindowClosed) return;
        if (action == "cancel") { _dictionaryImportCts?.Cancel(); return; }
        if (action == "cancel-remove") { _settingsStore!.Update(s => s with { DictionaryConfirmRemove = false }); return; }
        if (SettingsState.DictionaryBusy) return;
        if (action == "remove")
        {
            _settingsStore!.Update(s => s with { DictionaryConfirmRemove = true });
            return;
        }
        if (action == "confirm-remove")
        {
            _settingsStore!.Update(s => s with { DictionaryConfirmRemove = false, DictionaryBusy = true });
            CancelDictionarySearch();
            try
            {
                await _dictionaryService.RemoveAsync(_dictionaryLifetime.Token);
                if (_isWindowClosed) return;
                _dictionaryInfoLoaded = true;
                UpdateDictionaryInfo(null);
                SetDictionaryStatus(Localization.Text("已移除词典。"));
            }
            catch (OperationCanceledException) { }
            catch (Exception) { if (!_isWindowClosed) SetDictionaryStatus(Localization.Text("无法移除词典，请稍后重试。")); }
            finally { if (!_isWindowClosed) _settingsStore!.Update(s => s with { DictionaryBusy = false }); }
            return;
        }
        if (action != "import") return;

        _settingsStore!.Update(s => s with { DictionaryBusy = true, DictionaryStatus = string.Empty });
        _dictionaryStore?.Update(s => s with { IsImporting = true });
        CancelDictionarySearch();
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
            foreach (var extension in new[] { ".ifo", ".csv", ".db", ".sqlite", ".sqlite3" }) picker.FileTypeFilter.Add(extension);
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync();
            if (file is null || _isWindowClosed) return;
            _dictionaryImportCts = CancellationTokenSource.CreateLinkedTokenSource(_dictionaryLifetime.Token);
            _settingsStore.Update(s => s with { DictionaryCanCancel = true });
            SetDictionaryStatus(Localization.Text("正在导入词典…"));
            var operation = _dictionaryImportCts;
            var progress = new Progress<long>(count =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (!_isWindowClosed && ReferenceEquals(_dictionaryImportCts, operation) && !operation.IsCancellationRequested)
                        _settingsStore.Update(s => s with { DictionaryStatus = Localization.Text("正在导入：已处理 {0:N0} 个词条…", count) });
                });
            });
            var info = await _dictionaryService.ImportAsync(file.Path, progress, operation.Token);
            if (_isWindowClosed) return;
            _dictionaryInfoLoaded = true;
            UpdateDictionaryInfo(info);
            SetDictionaryStatus(Localization.Text("词典导入完成，共 {0:N0} 个词条。", info.EntryCount));
        }
        catch (OperationCanceledException)
        {
            if (!_isWindowClosed) SetDictionaryStatus(Localization.Text("导入已取消，原有词典已保留。"));
        }
        catch (Exception)
        {
            if (!_isWindowClosed) SetDictionaryStatus(Localization.Text("导入失败。请确认词典格式有效且磁盘空间充足。导入 StarDict 时请选择 .ifo，并将同名 .idx（或 .idx.gz）及 .dict（或 .dict.dz）文件保留在同一目录。原有词典已保留。"));
        }
        finally
        {
            _dictionaryImportCts?.Dispose();
            _dictionaryImportCts = null;
            if (!_isWindowClosed)
            {
                _settingsStore.Update(s => s with { DictionaryBusy = false, DictionaryCanCancel = false });
                _dictionaryStore?.Update(s => s with { IsImporting = false });
                // A first visit's metadata read may have been deferred while the picker was open.
                await LoadDictionaryInfoAsync();
                if (_currentPageTag == "Dictionary") _ = SearchDictionaryAsync(immediate: true);
            }
        }
    }

    private void DictionaryQueryChanged(string value)
    {
        if (_dictionaryStore is null || value == _dictionaryStore.State.Query) return;
        _dictionaryStore.Update(s => s with
        {
            Query = value, Results = Array.Empty<DictionaryEntry>(), SelectedIndex = -1, Status = string.Empty,
        });
        _ = SearchDictionaryAsync(immediate: false);
    }

    private async Task SearchDictionaryAsync(bool immediate)
    {
        CancelDictionarySearch();
        if (_dictionaryStore is null || _dictionaryInfo is null || SettingsState.DictionaryBusy || _isWindowClosed || _currentPageTag != "Dictionary") return;
        var text = _dictionaryStore.State.Query.Trim();
        if (text.Length == 0) return;
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(_dictionaryLifetime.Token);
        _dictionarySearchCts = operation;
        _dictionaryStore.Update(s => s with { IsSearching = true, Status = Localization.Text("正在查词…") });
        try
        {
            if (!immediate) await Task.Delay(250, operation.Token);
            var results = await _dictionaryService.SearchAsync(text, operation.Token);
            if (_isWindowClosed || operation.IsCancellationRequested || !ReferenceEquals(_dictionarySearchCts, operation)) return;
            _dictionaryStore.Update(s => s with
            {
                Results = results.ToArray(), SelectedIndex = results.Count > 0 ? 0 : -1,
                Status = results.Count == 0 ? Localization.Text("未找到匹配的词条，请检查拼写或尝试较短的前缀。")
                    : results.Count == 50 ? Localization.Text("显示前 50 个匹配词条，请继续输入以缩小范围。")
                    : Localization.Text("找到 {0} 个词条", results.Count),
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!_isWindowClosed && ReferenceEquals(_dictionarySearchCts, operation))
                _dictionaryStore.Update(s => s with { Results = Array.Empty<DictionaryEntry>(), SelectedIndex = -1,
                    Status = Localization.Text("查词失败，请在设置中检查或重新导入词典。") });
        }
        finally
        {
            if (ReferenceEquals(_dictionarySearchCts, operation))
            {
                _dictionarySearchCts = null;
                if (!_isWindowClosed) _dictionaryStore.Update(s => s with { IsSearching = false });
            }
        }
    }

    private void CancelDictionarySearch()
    {
        var operation = _dictionarySearchCts;
        _dictionarySearchCts = null;
        operation?.Cancel();
        if (!_isWindowClosed) _dictionaryStore?.Update(s => s with { IsSearching = false });
    }

    private void CancelDictionaryOperations()
    {
        CancelDictionarySearch();
        _dictionaryLifetime.Cancel();
    }
}
