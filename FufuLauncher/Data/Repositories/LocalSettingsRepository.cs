/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using Microsoft.EntityFrameworkCore;
using FufuLauncher.Data.Entities;
using FufuLauncher.Helpers;

namespace FufuLauncher.Data.Repositories;

public class LocalSettingsRepository
{
    private string DbPath => AppPaths.LocalSettingsDb;

    public LocalSettingsRepository()
    {
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, LocalSettingsTable> Tables =
        new(StringComparer.OrdinalIgnoreCase);
    private LocalSettingsTable Table => Tables.GetOrAdd(DbPath, static path => new LocalSettingsTable(path));

    private LocalSettingsDbContext CreateContext()
    {
        var path = DbPath;
        Tables.GetOrAdd(path, static p => new LocalSettingsTable(p)).EnsureReady();
        return new LocalSettingsDbContext(path);
    }

    public Dictionary<string, string> GetAllSettings()
    {
        try { return Table.ReadAll(); }
        catch (Exception ex)
        {
            DebugLog.Info("LocalSettingsRepository", $"Settings unavailable: {LocalDiagnostics.Remember(ex)}");
            return new();
        }
    }

    public Task<(bool Success, bool Found, string Value)> TryGetSettingAsync(string key)
    {
        try
        {
            var value = Table.Read(key);
            return Task.FromResult((true, value != null, value ?? string.Empty));
        }
        catch (Exception ex)
        {
            DebugLog.Info("LocalSettingsRepository", $"Read failed: {LocalDiagnostics.Remember(ex)}");
            return Task.FromResult((false, false, string.Empty));
        }
    }

    public Task<(bool Success, Dictionary<string, string> Values)> TryGetAllSettingsAsync()
    {
        try { return Task.FromResult((true, Table.ReadAll())); }
        catch (Exception ex)
        {
            DebugLog.Info("LocalSettingsRepository", $"Load failed: {LocalDiagnostics.Remember(ex)}");
            return Task.FromResult((false, new Dictionary<string, string>()));
        }
    }

    public Task UpsertSettingAsync(string key, string value)
    {
        Table.Write(key, value);
        return Task.CompletedTask;
    }

    public Task<bool> DeleteSettingAsync(string key)
    {
        try
        {
            Table.Remove(key);
            return Task.FromResult(true);
        }
        catch (Exception ex)
        {
            DebugLog.Info("LocalSettingsRepository", $"Remove failed: {LocalDiagnostics.Remember(ex)}");
            return Task.FromResult(false);
        }
    }

    public async Task<List<SettingEntity>> GetAllSettingEntitiesAsync()
    {
        try
        {
            using var context = CreateContext();
            return await context.Settings.ToListAsync();
        }
        catch (Exception ex)
        {
            DebugLog.Info("LocalSettingsRepository",
                $"LocalSettingsRepository: Failed to load entities - {ex.Message}");
            return new List<SettingEntity>();
        }
    }

    public async Task ReplaceAllSettingsAsync(List<SettingEntity> settings)
    {
        using var context = CreateContext();
        context.Settings.RemoveRange(context.Settings);
        foreach (var setting in settings)
        {
            if (!string.IsNullOrWhiteSpace(setting.Key))
                context.Settings.Add(setting);
        }

        await context.SaveChangesAsync();
    }
}