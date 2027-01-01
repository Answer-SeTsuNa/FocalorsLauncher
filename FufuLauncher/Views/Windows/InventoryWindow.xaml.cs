/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Net.Http.Json;
using System.Text.Json;
using FufuLauncher.Constants;
using FufuLauncher.Helpers;
using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Messages;
using FufuLauncher.Models;
using FufuLauncher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views
{
    public sealed partial class InventoryWindow : Window
    {
        private string _cachePath = "";
        private readonly GameRoleService _roles = App.GetService<GameRoleService>();

        public GameRoleScope RoleSelection
        {
            get;
        } = new();

        private SelectedGameRole? _loadedRole;
        private int _loadVersion;
        private bool _closed;
        private List<InventoryItemModel> _currentItems = new();

        private static readonly HttpClient _httpClient = new(new HttpClientHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
        });

        public InventoryWindow()
        {
            InitializeComponent();

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            WeakReferenceMessenger.Default.Register<GameRoleChangedMessage>(this, (r, m) =>
            {
                if (!RoleSelection.HasOverride) DispatcherQueue.TryEnqueue(async () => await LoadInitialDataAsync());
            });
            WeakReferenceMessenger.Default.Register<FeatureGameRoleChangedMessage>(this, (r, m) =>
            {
                if (ReferenceEquals(m.Scope, RoleSelection))
                    DispatcherQueue.TryEnqueue(async () => await LoadInitialDataAsync());
            });
            WeakReferenceMessenger.Default.Register<GameRolesUpdatedMessage>(this, (r, m) =>
            {
                var account = App.GetService<AccountManager>().GetActiveAccountEntry();
                if (account?.Id == m.AccountId && RoleSelection.Current(account) == null)
                    DispatcherQueue.TryEnqueue(async () => await LoadInitialDataAsync());
            });
            WeakReferenceMessenger.Default.Register<AccountChangedMessage>(this, (r, m) =>
            {
                RoleSelection.Reset();
                DispatcherQueue.TryEnqueue(async () => await LoadInitialDataAsync());
            });
            Closed += (_, _) =>
            {
                _closed = true;
                ++_loadVersion;
                WeakReferenceMessenger.Default.UnregisterAll(this);
            };

            if (_httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
            {
                _httpClient.DefaultRequestHeaders.Add("User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
                _httpClient.DefaultRequestHeaders.Add("Referer", ApiEndpoints.WebstaticRefererUrl);
            }

            _ = LoadInitialDataAsync();
        }

        private long _lastUpdateTime;
        private sealed class InventoryException(string key) : Exception(key.GetLocalized())
        {
            internal string Code { get; } = key;
        }

        private static string FailureCode(Exception error) => error switch
        {
            InventoryException known => known.Code switch
            {
                "Inventory_LoginRequired" => "未登录",
                "Inventory_CnOnly" => "非国服",
                "Inventory_EmptyResponse" => "未返回材料",
                "Inventory_CacheError" => "本地记录读取失败",
                "Inventory_SaveFailed" => "本地写入失败",
                "Inventory_InvalidResponse" => "材料数据异常",
                "Account_InvalidLoginRelogin" => "登录已失效",
                _ => "米游社暂不可用"
            },
            InvalidOperationException when error.Message == "Account_RoleNotBoundPrompt".GetLocalized() => "未绑定角色",
            InvalidOperationException when error.Message == "Account_InvalidLoginRelogin".GetLocalized() => "登录已失效",
            OperationCanceledException => "超时",
            JsonException or InvalidDataException or KeyNotFoundException => "数据格式",
            HttpRequestException { StatusCode: { } code } => $"HTTP {(int)code}",
            _ => LocalDiagnostics.Identify(error).ToString()
        };

        private static string Explain(Exception error) => error switch
        {
            InventoryException => error.Message,
            InvalidOperationException when error.Message == "Account_RoleNotBoundPrompt".GetLocalized()
                || error.Message == "Account_InvalidLoginRelogin".GetLocalized() => error.Message,
            OperationCanceledException => "Inventory_Timeout".GetLocalized(),
            HttpRequestException { StatusCode: null } => "Inventory_Offline".GetLocalized(),
            HttpRequestException => "Inventory_Busy".GetLocalized(),
            IOException or UnauthorizedAccessException => "Inventory_CacheError".GetLocalized(),
            _ => "Inventory_InvalidResponse".GetLocalized()
        };

        private async Task LoadInitialDataAsync()
        {
            if (_closed) return;
            var version = ++_loadVersion;
            _loadedRole = null;
            _cachePath = "";
            _lastUpdateTime = 0;
            StatusText.Text = "Inventory_FetchingData".GetLocalized();
            RefreshButton.IsEnabled = false;
            _currentItems = new();
            RefreshUiBindings();
            try
            {
                var selected = await _roles.GetCurrentAsync(RoleSelection);
                if (version != _loadVersion || _closed) return;
                if (selected == null) throw new InventoryException("Inventory_LoginRequired");
                if (selected.ServerType != "cn") throw new InventoryException("Inventory_CnOnly");
                var path = GetCachePath(selected);
                if (File.Exists(path))
                {
                    var data = InventoryCache.Parse(await File.ReadAllTextAsync(path));
                    if (version != _loadVersion || _closed || !_roles.IsCurrent(selected, RoleSelection)) return;
                    LocalDiagnostics.RecordInventory("已读取本地记录");
                    _cachePath = path;
                    _loadedRole = selected;
                    _currentItems = data.Items;
                    _lastUpdateTime = data.LastUpdateTime;
                    RefreshUiBindings();
                    ShowCachedStatus();
                    return;
                }

                await LoadInventoryDataAsync(false);
            }
            catch (Exception ex)
            {
                if (version != _loadVersion || _closed) return;
                LocalDiagnostics.RecordInventory($"读取失败（{FailureCode(ex)}）");
                StatusText.Text = ex is JsonException or InvalidDataException or ArgumentOutOfRangeException
                        ? "Inventory_CacheError".GetLocalized() : Explain(ex);
            }
            finally
            {
                if (version == _loadVersion && !_closed) RefreshButton.IsEnabled = true;
            }
        }

        private static string GetCachePath(SelectedGameRole selected) => Path.Combine(
            Helpers.AppPaths.DataDir, $"inventory_{selected.Role.region}_{selected.Role.game_uid}.json");

        private void RefreshUiBindings()
        {
            var sortedList = _currentItems.OrderByDescending(x => x.OwnedCount).ToList();
            InventoryGridView.ItemsSource = sortedList;
            TargetListView.ItemsSource = sortedList;
        }

        private async void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            await LoadInventoryDataAsync(true);
        }

        private void OnTargetValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_closed || _loadedRole == null || sender.DataContext is not InventoryItemModel item ||
                !_currentItems.Contains(item) || !_roles.IsCurrent(_loadedRole, RoleSelection) ||
                item.TargetCount == args.NewValue) return;
            if (!double.IsFinite(args.NewValue) || args.NewValue < 0 || args.NewValue > int.MaxValue ||
                args.NewValue != Math.Truncate(args.NewValue))
            {
                sender.Value = item.TargetCount;
                return;
            }

            // Commit only the edit; the timestamp always describes the last server response.
            var oldTarget = item.TargetCount;
            item.TargetCount = (int)args.NewValue;
            try
            {
                InventoryCache.Save(_cachePath, _currentItems, _lastUpdateTime);
            }
            catch (Exception)
            {
                LocalDiagnostics.RecordInventory("目标保存失败，检查空间和目录权限");
                item.TargetCount = oldTarget;
                sender.Value = oldTarget;
                StatusText.Text = "Inventory_SaveFailed".GetLocalized();
                return;
            }
            LocalDiagnostics.RecordInventory("目标已保存");
            InventoryGridView.ItemsSource = _currentItems.OrderByDescending(x => x.OwnedCount).ToList();
            ShowCachedStatus();
        }

        private void ShowCachedStatus()
        {
            StatusText.Text = _lastUpdateTime <= 0 || _currentItems.Any(item => item.StockUnknown)
                ? "Inventory_Partial".GetLocalized()
                : string.Format("Inventory_LastUpdated_Format".GetLocalized(),
                    DateTimeOffset.FromUnixTimeSeconds(_lastUpdateTime).LocalDateTime.ToString("MM-dd HH:mm"));
        }

        private async Task LoadInventoryDataAsync(bool isManualRefresh)
        {
            if (_closed) return;
            var version = ++_loadVersion;
            RefreshButton.IsEnabled = false;
            try
            {
                StatusText.Text = isManualRefresh ? "Inventory_RequestingMiyoushe".GetLocalized() : "Inventory_FetchingData".GetLocalized();
                var selected = await _roles.GetCurrentAsync(RoleSelection);
                if (version != _loadVersion || _closed) return;
                if (selected == null) throw new InventoryException("Inventory_LoginRequired");
                if (selected.ServerType != "cn") throw new InventoryException("Inventory_CnOnly");
                var path = GetCachePath(selected);
                var cookie = string.Join("; ", selected.Cookies.Select(x => $"{x.Key}={x.Value}"));
                var newItems = await SyncInventoryFromApiAsync(cookie, selected.Role.game_uid, selected.Role.region);
                if (version != _loadVersion || _closed || !_roles.IsCurrent(selected, RoleSelection)) return;
                if (newItems.Count == 0) throw new InventoryException("Inventory_EmptyResponse");

                // Never mix roles, or replace a cache we could not read with a blank set of targets.
                var existing = path == _cachePath ? _currentItems : new List<InventoryItemModel>();
                if (path != _cachePath && File.Exists(path))
                {
                    try { existing = InventoryCache.Parse(File.ReadAllText(path)).Items; }
                    catch (Exception) { throw new InventoryException("Inventory_CacheError"); }
                }
                var merged = InventoryCache.Merge(existing, newItems);
                var now = DateTimeOffset.Now;
                try { InventoryCache.Save(path, merged, now.ToUnixTimeSeconds()); }
                catch (Exception) { throw new InventoryException("Inventory_SaveFailed"); }

                _loadedRole = selected;
                _cachePath = path;
                _currentItems = merged;
                _lastUpdateTime = now.ToUnixTimeSeconds();
                RefreshUiBindings();
                LocalDiagnostics.RecordInventory($"刷新已保存，数量未知 {merged.Count(x => x.StockUnknown)} 项");
                StatusText.Text = merged.Any(x => x.StockUnknown)
                    ? "Inventory_Partial".GetLocalized()
                    : string.Format("Inventory_SyncSuccess_Format".GetLocalized(), now.ToString("HH:mm:ss"));
            }
            catch (Exception ex)
            {
                if (version != _loadVersion || _closed) return;
                LocalDiagnostics.RecordInventory($"刷新失败（{FailureCode(ex)}）");
                StatusText.Text = Explain(ex);
            }
            finally
            {
                if (version == _loadVersion && !_closed) RefreshButton.IsEnabled = true;
            }
        }

        private async Task<List<InventoryItemModel>> SyncInventoryFromApiAsync(string cookie, string uid, string region)
        {
            var avatarPayload = new { page = 1, size = 1000, is_all = true };
            var avatarResp = await PostWithCookieAsync(ApiEndpoints.CalculateAvatarListUrl, avatarPayload, cookie);
            using var avatarDoc = JsonDocument.Parse(avatarResp);

            var avatars = new List<(int Id, List<int> SkillIds, int WeaponCatId)>();
            foreach (var avatar in avatarDoc.RootElement.GetProperty("data").GetProperty("list").EnumerateArray())
            {
                if (avatar.GetProperty("name").GetString() == "旅行者") continue;
                var skillIds = avatar.GetProperty("skill_list").EnumerateArray()
                    .Where(s => s.GetProperty("max_level").GetInt32() > 1)
                    .Select(s => s.GetProperty("group_id").GetInt32()).ToList();
                if (skillIds.Count > 0)
                    avatars.Add((avatar.GetProperty("id").GetInt32(), skillIds,
                        avatar.GetProperty("weapon_cat_id").GetInt32()));
            }

            var weaponPayload = new { page = 1, size = 1000, weapon_levels = new[] { 1, 2, 3, 4, 5 } };
            var weaponResp = await PostWithCookieAsync(ApiEndpoints.CalculateWeaponListUrl, weaponPayload, cookie);
            using var weaponDoc = JsonDocument.Parse(weaponResp);
            var weaponDict = weaponDoc.RootElement.GetProperty("data").GetProperty("list").EnumerateArray()
                .GroupBy(w => w.GetProperty("weapon_cat_id").GetInt32()).ToDictionary(g => g.Key, g => g.First());

            if (avatars.Count == 0 || avatars.Any(a => !weaponDict.ContainsKey(a.WeaponCatId)))
                throw new InventoryException("Inventory_InvalidResponse");

            var deltas = avatars.Select(a => new
            {
                avatar_id = a.Id,
                avatar_level_current = 1,
                avatar_level_target = 90,
                skill_list = a.SkillIds.Select(sid => new { id = sid, level_current = 1, level_target = 10 }).ToArray(),
                weapon = new
                {
                    id = weaponDict[a.WeaponCatId].GetProperty("id").GetInt32(),
                    level_current = 1,
                    level_target = 90
                }
            }).ToList();

            var computePayload = new { items = deltas, region, uid };
            var computeResp = await PostWithCookieAsync(ApiEndpoints.CalculateBatchComputeUrl, computePayload, cookie);
            using var computeDoc = JsonDocument.Parse(computeResp);

            var items = new List<InventoryItemModel>();
            var overallConsume = computeDoc.RootElement.GetProperty("data").GetProperty("overall_consume");
            foreach (var item in overallConsume.EnumerateArray())
            {
                var total = item.GetProperty("num").GetInt32();
                var missing = item.GetProperty("lack_num").GetInt32();
                if (missing < 0 || total < missing) throw new InventoryException("Inventory_InvalidResponse");
                var owned = total - missing;
                items.Add(new InventoryItemModel
                {
                    Id = item.GetProperty("id").GetInt32(),
                    Name = item.GetProperty("name").GetString() ?? "Common_Unknown".GetLocalized(),
                    OwnedCount = owned,
                    IconUrl = item.TryGetProperty("icon", out var icon) ? icon.GetString() : ""
                });
            }

            return items;
        }

        private async Task<string> PostWithCookieAsync(string url, object payload, string cookie)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.Add("Cookie", cookie);
            request.Content = JsonContent.Create(payload);
            using var response = await _httpClient.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("retcode", out var code))
                throw new InventoryException("Inventory_InvalidResponse");
            if (code.GetInt32() == -100) throw new InventoryException("Account_InvalidLoginRelogin");
            if (code.GetInt32() != 0) throw new InventoryException("Inventory_Busy");
            return json;
        }
    }
}