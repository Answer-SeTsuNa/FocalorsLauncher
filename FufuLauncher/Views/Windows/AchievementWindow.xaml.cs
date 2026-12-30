/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using FufuLauncher.Data.Repositories;
using FufuLauncher.Helpers;
using FufuLauncher.Models;
using Microsoft.UI.Xaml;

namespace FufuLauncher.Views;

public sealed partial class AchievementWindow : Window, INotifyPropertyChanged
{
    private const string AchievementDataFileName = "achievements.json";

    public AchievementViewModel ViewModel
    {
        get;
    } = new();

    private readonly string _workFilePath;
    private readonly string _assetsFilePath;
    private readonly AchievementRepository _achievementRepo;
    private bool _isDataLoaded;
    private Dictionary<AchievementItem, int> _itemUids = new();
    private HttpListener? _listener;
    private volatile bool _keepRunning = true;
    private volatile bool _isBatchProcessing;
    private readonly string _archivesDir;
    private readonly string _profileRecordPath;
    private string _currentProfileName = "AchievementWindow_DefaultProfile".GetLocalized();
    private ElementTheme WindowTheme => (Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string CurrentProfileName
    {
        get => _currentProfileName;
        set
        {
            if (_currentProfileName != value)
            {
                _currentProfileName = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentProfileName)));
                Bindings.Update();
            }
        }
    }

    public AchievementWindow()
    {
        InitializeComponent();
        if (Content is FrameworkElement root && App.MainWindow?.Content is FrameworkElement owner)
            root.RequestedTheme = owner.ActualTheme;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        string docPath = Helpers.AppPaths.DataDir;

        _archivesDir = Path.Combine(docPath, "archives");
        _profileRecordPath = Path.Combine(docPath, "current_profile.txt");
        bool archiveReady = TryReadArchiveProfile();

        _workFilePath = Path.Combine(docPath, "achievements.db");
        _assetsFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets",
            AchievementDataFileName);
        _achievementRepo = App.GetService<AchievementRepository>();

        LoadData();
        if (!archiveReady) ViewModel.StatusMessage = "AchievementWindow_ArchiveUnavailable".GetLocalized();
        if (!LocalProfile.Preview) StartLocalServer();
        Closed += (s, e) =>
        {
            _keepRunning = false;
            _listener?.Close();
        };
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
    }

    private bool TryReadArchiveProfile()
    {
        try
        {
            Directory.CreateDirectory(_archivesDir);
            if (File.GetAttributes(_archivesDir).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException();
            string name;
            try { name = File.ReadAllText(_profileRecordPath).Trim(); }
            catch (FileNotFoundException)
            {
                CurrentProfileName = "AchievementWindow_UnnamedProfile".GetLocalized();
                return true;
            }
            if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException();
            CurrentProfileName = name;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            LocalDiagnostics.Remember(ex);
            CurrentProfileName = "AchievementWindow_ArchiveUnknown".GetLocalized();
            return false;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowText(IntPtr hWnd, string text);
}
