/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using FufuLauncher.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views;

public sealed partial class AchievementWindow
{
    private async void OnArchiveManageClick(object sender, RoutedEventArgs e)
    {
        if (!_keepRunning || _isBatchProcessing) return;
        try
        {
            if (_isDataLoaded && TryReadArchiveProfile())
            {
                await ManageArchivesAsync();
                return;
            }
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Remember(ex);
        }
        await ShowImportResultAsync("AchievementWindow_ReadFailed".GetLocalized(),
            "AchievementWindow_ArchiveUnavailable".GetLocalized());
    }

    private async Task ManageArchivesAsync()
    {
        if (!File.Exists(_profileRecordPath) || CurrentProfileName == "AchievementWindow_UnnamedProfile".GetLocalized())
        {
            var nameResult = await ShowInputAsync("AchievementWindow_SaveCurrent".GetLocalized(), "AchievementWindow_UnnamedSavePrompt".GetLocalized());
            if (string.IsNullOrWhiteSpace(nameResult)) return;

            if (!SaveData()) return;

            _achievementRepo.ChangeDatabase(_workFilePath);

            string targetPath = Path.Combine(_archivesDir, $"{nameResult}.db");
            if (File.Exists(targetPath))
            {
                await ShowDialogAsync("ErrorTitle".GetLocalized(), "AchievementWindow_DuplicateName".GetLocalized());
                return;
            }
            LocalSnapshots.SaveAchievementArchive(_workFilePath, targetPath, _profileRecordPath);
            CurrentProfileName = nameResult;
            await ShowDialogAsync("AchievementWindow_SaveSuccess".GetLocalized(), string.Format("AchievementWindow_SavedAs_Format".GetLocalized(), nameResult));
        }
        else
        {
            if (!SaveData()) return;

            _achievementRepo.ChangeDatabase(_workFilePath);

            string currentBackupPath = Path.Combine(_archivesDir, $"{CurrentProfileName}.db");
            LocalSnapshots.SaveAchievementArchive(_workFilePath, currentBackupPath);
        }

        var rootPanel = new StackPanel { Spacing = 12, MinWidth = 340 };

        var btnContent = new StackPanel
            { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        btnContent.Children.Add(new FontIcon
        {
            Glyph = "\uE710", FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe Fluent Icons"), FontSize = 12
        });
        btnContent.Children.Add(new TextBlock { Text = "AchievementWindow_NewBlank".GetLocalized() });
        var createBtn = new Button { Content = btnContent, HorizontalAlignment = HorizontalAlignment.Stretch };

        var listHeader = new TextBlock
        {
            Text = "AchievementWindow_ExistingProfiles".GetLocalized(), Opacity = 0.7, FontSize = 12,
            Margin = new Thickness(0, 10, 0, 0)
        };

        var listContainer = new StackPanel { Spacing = 8 };
        var scrollViewer = new ScrollViewer
            { Content = listContainer, MaxHeight = 250, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        rootPanel.Children.Add(createBtn);
        rootPanel.Children.Add(listHeader);
        rootPanel.Children.Add(scrollViewer);

        var dialog = new ContentDialog
        {
            Title = "AchievementWindow_ArchiveManagement".GetLocalized(),
            Content = rootPanel,
            CloseButtonText = "CloseBtn".GetLocalized(),
            RequestedTheme = WindowTheme, XamlRoot = Content.XamlRoot
        };

        string? selected = null;
        bool create = false;
        void RefreshList()
        {
            listContainer.Children.Clear();

            var files = Directory.GetFiles(_archivesDir, "*.db")
                .Select(Path.GetFileNameWithoutExtension)
                .OfType<string>()
                .OrderBy(x => x)
                .ToList();

            if (files.Count == 0)
            {
                listContainer.Children.Add(new TextBlock
                {
                    Text = "AchievementWindow_NoBackup".GetLocalized(),
                    Opacity = 0.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 20, 0, 0)
                });
            }

            foreach (var file in files)
            {
                var itemGrid = new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                        new ColumnDefinition { Width = GridLength.Auto }
                    },
                    Margin = new Thickness(0, 0, 0, 4)
                };

                var switchBtn = new Button
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background =
                        new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(10, 255, 255, 255)),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(10, 8, 10, 8)
                };

                bool isCurrent = string.Equals(file, CurrentProfileName, StringComparison.OrdinalIgnoreCase);
                string displayText = isCurrent ? $"{file}{"AchievementWindow_CurrentSuffix".GetLocalized()}" : file;

                var txtBlock = new TextBlock { Text = displayText, VerticalAlignment = VerticalAlignment.Center };
                if (isCurrent)
                {
                    txtBlock.Foreground =
                        new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 100, 255, 100));
                    txtBlock.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                }

                switchBtn.Content = txtBlock;
                switchBtn.Click += (_, _) =>
                {
                    if (isCurrent) return;
                    selected = file;
                    dialog.Hide();
                };

                var deleteBtn = new Button
                {
                    Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(8, 5, 8, 5),
                    Margin = new Thickness(4, 0, 0, 0)
                };

                ToolTipService.SetToolTip(deleteBtn, "AchievementWindow_DeleteArchiveTooltip".GetLocalized());

                deleteBtn.Content = new FontIcon
                {
                    Glyph = "\uE74D",
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe Fluent Icons"),
                    FontSize = 14,
                    Foreground =
                        new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 80, 80))
                };

                if (isCurrent)
                {
                    deleteBtn.IsEnabled = false;
                    deleteBtn.Opacity = 0.3;
                }
                else
                {
                    var confirmPanel = new StackPanel { Spacing = 10, Padding = new Thickness(10) };
                    confirmPanel.Children.Add(new TextBlock
                        { Text = "AchievementWindow_ConfirmDeleteMsg".GetLocalized(), FontSize = 12 });

                    var confirmDeleteBtn = new Button
                    {
                        Content = "AchievementWindow_ConfirmDelete".GetLocalized(),
                        Background =
                            new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 200, 50, 50)),
                        Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        FontSize = 12
                    };

                    confirmPanel.Children.Add(confirmDeleteBtn);

                    var flyout = new Flyout { Content = confirmPanel };
                    deleteBtn.Flyout = flyout;

                    confirmDeleteBtn.Click += (_, _) =>
                    {
                        try
                        {
                            string pathToDelete = Path.Combine(_archivesDir, $"{file}.db");
                            if (File.Exists(pathToDelete))
                            {
                                File.Delete(pathToDelete);
                            }

                            flyout.Hide();
                            RefreshList();
                        }
                        catch (Exception)
                        {
                            flyout.Hide();
                        }
                    };
                }

                Grid.SetColumn(switchBtn, 0);
                Grid.SetColumn(deleteBtn, 1);
                itemGrid.Children.Add(switchBtn);
                itemGrid.Children.Add(deleteBtn);

                listContainer.Children.Add(itemGrid);
            }
        }

        RefreshList();

        createBtn.Click += (_, _) =>
        {
            create = true;
            dialog.Hide();
        };
        await dialog.ShowAsync();
        if (!_keepRunning) return;
        if (create)
        {
            var newName = await ShowInputAsync("AchievementWindow_NewProfile".GetLocalized(), "AchievementWindow_EnterNewProfilePrompt".GetLocalized());
            if (string.IsNullOrWhiteSpace(newName)) return;

            if (File.Exists(Path.Combine(_archivesDir, $"{newName}.db")))
            {
                await ShowDialogAsync("ErrorTitle".GetLocalized(), "AchievementWindow_DuplicateName".GetLocalized());
                return;
            }

            await SwitchToArchive(newName, true);
        }
        else if (selected != null) await SwitchToArchive(selected, false);
    }

    private async Task SwitchToArchive(string profileName, bool isNew)
    {
        if (!_keepRunning || _isBatchProcessing) return;
        _isBatchProcessing = true;
        try
        {
            ViewModel.IsLoading = true;
            ViewModel.StatusMessage = "AchievementWindow_SwitchingProfile".GetLocalized();
            string archive = Path.Combine(_archivesDir, $"{profileName}.db");
            if (!isNew && !File.Exists(archive))
            {
                await ShowDialogAsync("ErrorTitle".GetLocalized(), "AchievementWindow_ProfileNotFound".GetLocalized());
                return;
            }

            void Initialize(string file)
            {
                try { ImportJsonToDb(_assetsFilePath, file); }
                finally
                {
                    _achievementRepo.ChangeDatabase(_workFilePath);
                    _achievementRepo.InvalidateMigrationCache(file);
                }
            }

            LocalSnapshots.SwitchAchievementArchive(_workFilePath, archive, _profileRecordPath,
                isNew ? Initialize : null, () =>
                {
                    _achievementRepo.InvalidateMigrationCache(_workFilePath);
                    LoadData();
                    if (!_isDataLoaded) throw new InvalidDataException();
                });

            CurrentProfileName = profileName;
            ViewModel.StatusMessage = string.Format("AchievementWindow_SwitchedTo_Format".GetLocalized(), profileName);
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Remember(ex);
            _achievementRepo.InvalidateMigrationCache(_workFilePath);
            LoadData();
            await ShowImportResultAsync("AchievementWindow_SwitchFailed".GetLocalized(),
                "AchievementWindow_ArchiveUnavailable".GetLocalized());
        }
        finally
        {
            ViewModel.IsLoading = false;
            _isBatchProcessing = false;
        }
    }
}
