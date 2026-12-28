/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FufuLauncher.Helpers;
using FufuLauncher.Models;
using FufuLauncher.Services;

namespace FufuLauncher.ViewModels;

public partial class HelpViewModel : ObservableObject
{
    private static string NormalizeMarkdownForWinUi(string text, string title)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        if (text.Length > 0 && text[0] == '\uFEFF')
            text = text[1..];

        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        // The help viewer already displays the topic title above the document.
        var heading = $"# {title}\n";
        return text.StartsWith(heading, StringComparison.Ordinal)
            ? text[heading.Length..].TrimStart('\n')
            : text;
    }

    private static readonly string ContentBaseUrl = new Uri(LocalFiles.Resolve("Help") + Path.DirectorySeparatorChar).AbsoluteUri.TrimEnd('/');

    private static string DocFile(string name)
    {
        if (name != Path.GetFileName(name) || !Regex.IsMatch(name, @"^[a-z0-9-]+[.]md$"))
            throw new InvalidDataException("无效的本地帮助文件名。");
        return LocalFiles.Resolve(Path.Combine("Help", name));
    }

    public ObservableCollection<DocCategory> AllCategories
    {
        get;
    } = new();

    public ObservableCollection<DocSearchHit> SearchHits
    {
        get;
    } = new();

    public readonly Dictionary<DocItem, string> PreloadedContents = new();

    private static readonly Regex s_whitespaceCollapse = new(@"\s+", RegexOptions.Compiled);

    private string _originalContent = string.Empty;
    private string _translatedContent = string.Empty;
    private CancellationTokenSource? _translationCts;

    [ObservableProperty] private bool _isTranslating;

    [ObservableProperty] private bool _isTranslated;

    [ObservableProperty] private string _translationProgress = string.Empty;

    [ObservableProperty] private bool _showTranslateButton;

    [ObservableProperty] private string _translateButtonText = string.Empty;

    private static string CollapseForPreview(string text, int maxLen)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        var one = s_whitespaceCollapse.Replace(text.Trim(), " ");
        if (one.Length <= maxLen)
            return one;
        return one[..maxLen].TrimEnd() + "…";
    }

    private static string SnippetAroundMatch(string content, string lowerFilter)
    {
        var lower = content.ToLowerInvariant();
        var idx = lower.IndexOf(lowerFilter, StringComparison.Ordinal);
        if (idx < 0)
            return CollapseForPreview(content, 200);

        const int radius = 96;
        var start = Math.Max(0, idx - radius);
        var end = Math.Min(content.Length, idx + lowerFilter.Length + radius);
        var slice = content[start..end];
        var collapsed = s_whitespaceCollapse.Replace(slice.Replace("\r", "").Replace("\n", " "), " ").Trim();
        if (start > 0)
            collapsed = "…" + collapsed;
        if (end < content.Length)
            collapsed += "…";
        return collapsed;
    }

    public void UpdateSearchHits(string? filter)
    {
        SearchHits.Clear();
        var f = filter?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(f))
            return;

        var lowerFilter = f.ToLowerInvariant();

        foreach (var cat in AllCategories)
        {
            foreach (var item in cat.Items)
            {
                var titleMatch = item.Title.ToLowerInvariant().Contains(lowerFilter);
                var fileMatch = item.File.ToLowerInvariant().Contains(lowerFilter);
                PreloadedContents.TryGetValue(item, out var body);
                var contentMatch = !string.IsNullOrEmpty(body) &&
                                   body.ToLowerInvariant().Contains(lowerFilter);

                if (!titleMatch && !fileMatch && !contentMatch)
                    continue;

                string preview;
                if (contentMatch && body != null)
                    preview = SnippetAroundMatch(body, lowerFilter);
                else if (!string.IsNullOrEmpty(body))
                    preview = CollapseForPreview(body, 220);
                else
                    preview = "Help_DocPreloadingSnippet".GetLocalized();

                SearchHits.Add(new DocSearchHit
                {
                    Item = item,
                    CategoryName = cat.CategoryName,
                    Preview = preview
                });
            }
        }
    }

    [ObservableProperty] private string _markdownContent = "Help_SelectTopicHint".GetLocalized();

    [ObservableProperty] private string _currentTitle = "Help_NoDocumentSelected".GetLocalized();

    [ObservableProperty] private string _currentCategory = string.Empty;

    [ObservableProperty] private string _currentAuthor = string.Empty;

    [ObservableProperty] private string _currentDate = string.Empty;

    [ObservableProperty] private bool _isLoading;

    [ObservableProperty] private bool _helpLoadFailed;

    private DocItem? _failedDocument;

    public Task RetryLoadAsync() =>
        _failedDocument is { } item ? LoadDocumentAsync(item) : InitializeAsync();

    private void ShowReadFailure(Exception error, DocItem? item = null)
    {
        DebugLog.Info("Help", $"Local document unavailable: {error.GetType().Name}");
        _failedDocument = item;
        HelpLoadFailed = true;
        CurrentDate = string.Empty;
        MarkdownContent = _originalContent = string.Empty;
        ShowTranslateButton = false;
    }

    [ObservableProperty] private string _markdownUriPrefix = $"{ContentBaseUrl}/";

    private static string GetMarkdownDirectoryPrefix(string relativeFilePath)
    {
        var normalized = relativeFilePath.Replace('\\', '/').Trim('/');
        if (string.IsNullOrEmpty(normalized))
            return $"{ContentBaseUrl}/";

        var lastSlash = normalized.LastIndexOf('/');
        var dirPart = lastSlash >= 0 ? normalized[..lastSlash] : "";
        if (string.IsNullOrEmpty(dirPart))
            return $"{ContentBaseUrl}/";

        var encoded = string.Join("/", dirPart.Split('/').Select(Uri.EscapeDataString));
        return $"{ContentBaseUrl}/{encoded}/";
    }

    private static bool NeedsTranslation()
    {
        var culture = ResourceExtensions.CurrentCulture;
        if (string.IsNullOrEmpty(culture))
            return false;
        return culture != "zh-CN" && culture != "zh-TW";
    }

    private void UpdateTranslateButtonState()
    {
        ShowTranslateButton = NeedsTranslation();
        TranslateButtonText = IsTranslated
            ? "HelpPage_ShowOriginalBtn".GetLocalized()
            : "HelpPage_TranslateBtn".GetLocalized();
    }

    public async Task InitializeAsync()
    {
        IsLoading = true;
        HelpLoadFailed = false;
        _failedDocument = null;
        PreloadedContents.Clear();
        AllCategories.Clear();
        CurrentTitle = "Help_NoDocumentSelected".GetLocalized();
        CurrentCategory = CurrentAuthor = CurrentDate = string.Empty;
        MarkdownContent = "Help_SelectTopicHint".GetLocalized();
        UpdateTranslateButtonState();
        try
        {
            var json = await LocalFiles.ReadAsync("Help/docs.json");
            var categories = JsonSerializer.Deserialize<List<DocCategory>>(json);

            if (categories == null || !categories.Any(c => c.Items.Count > 0))
                throw new InvalidDataException("Empty local help index");

            foreach (var category in categories)
            {
                foreach (var item in category.Items)
                {
                    item.Category = category.CategoryName;
                }

                AllCategories.Add(category);
            }

            await PreloadAllDocumentsAsync();
        }
        catch (Exception ex)
        {
            AllCategories.Clear();
            CurrentTitle = "Help_InitFailed".GetLocalized();
            ShowReadFailure(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task PreloadAllDocumentsAsync()
    {
        foreach (var category in AllCategories)
        {
            foreach (var item in category.Items)
            {
                try
                {
                    var raw = await File.ReadAllTextAsync(DocFile(item.File));
                    PreloadedContents[item] = NormalizeMarkdownForWinUi(raw, item.Title);
                }
                catch
                {
                }
            }
        }
    }

    public async Task LoadDocumentAsync(DocItem item)
    {
        CancelTranslation();
        IsTranslated = false;
        _translatedContent = string.Empty;
        TranslationProgress = string.Empty;

        IsLoading = true;
        HelpLoadFailed = false;
        _failedDocument = null;
        CurrentTitle = item.Title;
        CurrentCategory = item.Category;
        CurrentAuthor = item.Author;
        CurrentDate = string.Empty;
        MarkdownContent = "Help_LoadingDoc".GetLocalized();

        try
        {
            var path = DocFile(item.File);
            MarkdownUriPrefix = GetMarkdownDirectoryPrefix(item.File);
            var content = NormalizeMarkdownForWinUi(await File.ReadAllTextAsync(path), item.Title);
            if (string.IsNullOrWhiteSpace(content))
                throw new InvalidDataException("Empty local help document");

            MarkdownContent = _originalContent = PreloadedContents[item] = content;
            CurrentDate = File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm");
            UpdateTranslateButtonState();
        }
        catch (Exception ex)
        {
            ShowReadFailure(ex, item);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task TranslateDocumentAsync()
    {
        if (string.IsNullOrEmpty(_originalContent))
            return;

        var culture = ResourceExtensions.CurrentCulture;
        if (string.IsNullOrEmpty(culture))
            return;

        CancelTranslation();
        _translationCts = new CancellationTokenSource();
        var ct = _translationCts.Token;

        IsTranslating = true;
        TranslationProgress = string.Format("HelpPage_Translating".GetLocalized(), 0, "...");

        try
        {
            var result = await TranslationService.Instance.TranslateMarkdownAsync(
                _originalContent,
                culture,
                onProgress: (completed, total, currentText) =>
                {
                    App.MainWindow?.DispatcherQueue?.TryEnqueue(() =>
                    {
                        TranslationProgress = string.Format("HelpPage_Translating".GetLocalized(), completed, total);
                        MarkdownContent = currentText;
                    });
                },
                ct: ct);

            if (!ct.IsCancellationRequested)
            {
                _translatedContent = result;
                MarkdownContent = result;
                IsTranslated = true;
                TranslationProgress = "HelpPage_TranslateComplete".GetLocalized();
                UpdateTranslateButtonState();
            }
        }
        catch (OperationCanceledException)
        {
            TranslationProgress = string.Empty;
        }
        catch (Exception)
        {
            TranslationProgress = "HelpPage_TranslateFailed".GetLocalized();
        }
        finally
        {
            IsTranslating = false;
        }
    }

    [RelayCommand]
    private async Task ToggleTranslationAsync()
    {
        if (IsTranslating)
        {
            CancelTranslation();
            MarkdownContent = _originalContent;
            IsTranslated = false;
            IsTranslating = false;
            TranslationProgress = string.Empty;
            UpdateTranslateButtonState();
            return;
        }

        if (IsTranslated)
        {
            MarkdownContent = _originalContent;
            IsTranslated = false;
            UpdateTranslateButtonState();
        }
        else
        {
            if (!string.IsNullOrEmpty(_translatedContent))
            {
                MarkdownContent = _translatedContent;
                IsTranslated = true;
                UpdateTranslateButtonState();
            }
            else
            {
                await TranslateDocumentAsync();
            }
        }
    }

    private void CancelTranslation()
    {
        if (_translationCts != null)
        {
            _translationCts.Cancel();
            _translationCts.Dispose();
            _translationCts = null;
        }
    }
}