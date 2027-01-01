using System.Text;
using System.Text.Json;
using FufuLauncher.Helpers;
using FufuLauncher.Models;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class ImportRegressionTests
{
    private static InventoryItemModel Item(int id, int stock, int goal = 0) =>
        new() { Id = id, Name = "test", OwnedCount = stock, TargetCount = goal };

    [Fact]
    public void MissingStockAndZeroAreDistinctAndNeitherResetsTheGoal()
    {
        var before = Item(1001, 10, 100);
        Assert.Throws<InvalidDataException>(() => InventoryCache.Merge([before], []));
        var missing = InventoryCache.Merge([before], [Item(1002, 8)]);
        var kept = missing.Single(item => item.Id == before.Id);
        Assert.True(kept.StockUnknown);
        Assert.Equal("— / 100", kept.ProgressText);
        Assert.Equal(10, before.OwnedCount);
        var zero = Assert.Single(InventoryCache.Merge(missing, [Item(1001, 0)]));
        Assert.False(zero.StockUnknown);
        Assert.Equal("0 / 100", zero.ProgressText);
        var restored = Assert.Single(InventoryCache.Merge([zero], [Item(1001, 150)]));
        Assert.True(restored.IsTargetMet);
        Assert.Equal(100, restored.TargetCount);
    }

    [Fact]
    public void CorruptOrAmbiguousInventoryIsNotAccepted()
    {
        Assert.Throws<InvalidDataException>(() => InventoryCache.Parse("""{"Items":null}"""));
        Assert.Throws<InvalidDataException>(() => InventoryCache.Merge([], [Item(1, 3), Item(1, 0)]));
        Assert.Throws<InvalidDataException>(() => InventoryCache.Merge([], [Item(1, -1)]));
    }

    [Fact]
    public void EditPreservesSyncTimeAndFailedReplacementPreservesLastGoodCopy()
    {
        using var temp = new TemporaryData();
        var path = Path.Combine(temp.Directory, "cache.json");
        InventoryCache.Save(path, [Item(1001, 1, 10)], 123);
        InventoryCache.Save(path, [Item(1001, 1, 20)], 123);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Record.Exception(() => InventoryCache.Save(path, [Item(1001, 2, 30)], 456));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }
        var saved = InventoryCache.Parse(File.ReadAllText(path));
        Assert.Equal(123, saved.LastUpdateTime);
        Assert.Equal(20, Assert.Single(saved.Items).TargetCount);
        Assert.Single(System.IO.Directory.GetFiles(temp.Directory));
    }

    private sealed class TemporaryData : IDisposable
    {
        private readonly DirectoryInfo _root = System.IO.Directory.CreateTempSubdirectory("inventory-cache-");
        internal string Directory => _root.FullName;
        public void Dispose() => _root.Delete(true);
    }

    [Theory]
    [InlineData("Completed", true)]
    [InlineData("已完成", true)]
    [InlineData("未完成", false)]
    [InlineData("Incomplete", false)]
    public void FullProgressRespectsExplicitCompletionAcrossFormats(string status, bool complete)
    {
        var batch = new AchievementImportBatch(new Dictionary<int, AchievementProgress> { [1] = new(0, 1, false, 0) }, 100);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes($"1,{status},Test,Group,5,1,1"));
        batch.ReadDelimited(input);
        var parsed = Assert.Single(batch.Changes).Value;
        Assert.Equal(complete, parsed.Completed);
        Assert.Equal(complete ? 3 : 1, AchievementProgress.UiafStatus(parsed.Completed));
    }

    private static object Wish(string id, string pool = "301") =>
        new { id, item_id = "11500", gacha_type = pool, time = "2026-08-08 01:17:33" };

    private static object Group(string uid, params object[] rows) => new { uid, lang = "zh-cn", timezone = 8, list = rows };

    private static JsonElement FileV4(params object[] groups) =>
        JsonSerializer.SerializeToElement(new { info = new { version = "v4.2" }, hk4e = groups });

    [Fact]
    public void MultiRoleWishesAreIndependentOfOrderAndIgnoreEmptyGroups()
    {
        var a = Group("100000001", Wish("1"));
        var b = Group("100000002", Wish("1"), Wish("2", "302"));
        var incoming = UigfImport.Read(FileV4(a, b));
        var otherOrder = UigfImport.Read(FileV4(Group("100000003"), b, a));
        Assert.Equal(3, UigfImport.NewRows([], incoming).Count);
        Assert.Empty(UigfImport.NewRows(incoming, otherOrder));
        Assert.Equal(2, UigfImport.Read(FileV4(Group("100000001"), b)).Count);
    }

    [Theory]
    [InlineData("v2.2")]
    [InlineData("v2.3")]
    [InlineData("v2.4")]
    [InlineData("v3.0")]
    [InlineData("v4.0")]
    [InlineData("v4.1")]
    [InlineData("v4.2")]
    public void SupportedFormatsKeepUnknownPoolsSeparate(string version)
    {
        var list = new[] { Wish("1"), Wish("2", "400"), Wish("3", "901") };
        var json = version.StartsWith("v4", StringComparison.Ordinal)
            ? JsonSerializer.SerializeToElement(new { info = new { version }, hk4e = new[] { Group("100000001", list) } })
            : JsonSerializer.SerializeToElement(new { info = new { uigf_version = version, uid = "100000001" }, list });
        var rows = UigfImport.Read(json);
        Assert.Equal(3, rows.Count);
        Assert.True(UigfImport.KnownPool(rows[1].GachaType));
        Assert.False(UigfImport.KnownPool(rows[2].GachaType));
        Assert.Equal("901", rows[2].GachaType);
    }

    [Fact]
    public void ImportRejectsMissingRolesAndConflictsWithoutMutatingPriorData()
    {
        Assert.Throws<InvalidDataException>(() => UigfImport.Read(FileV4(Group("", Wish("1")))));
        var first = UigfImport.Read(FileV4(Group("100000001", Wish("1"))));
        var conflict = UigfImport.Read(FileV4(Group("100000001", Wish("2"), Wish("1", "302"))));
        Assert.Throws<InvalidDataException>(() => UigfImport.NewRows(first, conflict));
        Assert.Equal("301", Assert.Single(first).GachaType);
        Assert.Single(UigfImport.NewRows([], first.Concat(first)));
    }

    [Fact]
    public void RestoringTargetsKeepsCurrentStockAndOmitsRemoteCacheFromBackup()
    {
        using var temp = new TemporaryData();
        var path = Path.Combine(temp.Directory, "cache.json");
        var original = Item(101, 4, 80);
        original.IconUrl = "https://example.invalid/no-export";
        InventoryCache.Save(path, [original, Item(102, 5), Item(103, 99, 40)], 1000);
        using var targets = new MemoryStream(InventoryCache.ReadTargets(path, false)!);
        var contents = Encoding.UTF8.GetString(targets.ToArray());
        Assert.DoesNotContain("OwnedCount", contents);
        Assert.DoesNotContain("LastUpdateTime", contents);
        Assert.DoesNotContain("example.invalid", contents);
        Assert.DoesNotContain("102", contents);

        InventoryCache.Save(path, [Item(101, 75, 10), Item(102, 10, 5)], 3000);
        targets.Position = 0;
        using var restored = new MemoryStream();
        InventoryCache.RestoreTargets(path, targets, restored);
        var parsed = InventoryCache.Parse(Encoding.UTF8.GetString(restored.ToArray()));
        Assert.Equal(3000, parsed.LastUpdateTime);
        Assert.Equal(75, parsed.Items[0].OwnedCount);
        Assert.Equal(80, parsed.Items[0].TargetCount);
        Assert.Equal(0, parsed.Items[1].TargetCount);
        Assert.Equal(40, parsed.Items[2].TargetCount);
        Assert.Equal("—", parsed.Items[2].DisplayCount);
        Assert.False(parsed.Items[2].IsTargetMet);
    }

    [Fact]
    public void LegacyNamesAndSharedCharacterBannerTypesAreRetained()
    {
        var previous = UigfImport.Read(FileV4(Group("100000001", Wish("11", "400"))));
        var regular = UigfImport.Read(FileV4(Group("100000001", Wish("11", "301"))));
        Assert.Empty(UigfImport.NewRows(previous, regular));
        Assert.Equal("400", previous[0].GachaType);
        var row = new { id = "12", name = "Test", gacha_type = "100", time = "2026-08-08 01:17:33" };
        var legacy = JsonSerializer.SerializeToElement(new
        {
            info = new { uid = "100000001", uigf_version = "v2.2" }, list = new[] { row }
        });
        Assert.Equal("Test", Assert.Single(UigfImport.Read(legacy)).Name);
    }

    [Fact]
    public void DifferentWishAtSameTimeWithSameIdFailsClosed()
    {
        var previous = UigfImport.Read(FileV4(Group("100000001", Wish("1"))));
        var conflict = UigfImport.Read(FileV4(Group("100000001", Wish("1"))));
        conflict[0].ItemId = "11501";
        Assert.Throws<InvalidDataException>(() => UigfImport.NewRows(previous, conflict));
        Assert.Equal("11500", previous[0].ItemId);
    }

    private sealed class ResponseHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(response);
    }

    [Theory]
    [InlineData(403, true)]
    [InlineData(403, false)]
    [InlineData(429, true)]
    [InlineData(500, false)]
    public async Task RateLimitsAndOtherFailuresAreDistinguished(int status, bool limited)
    {
        var response = new HttpResponseMessage((System.Net.HttpStatusCode)status);
        if (limited && status == 403)
        {
            response.Headers.Add("X-RateLimit-Remaining", "0");
            response.Headers.Add("X-RateLimit-Reset", DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds().ToString());
        }
        if (limited && status == 429)
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(5));
        using var client = new HttpClient(new ResponseHandler(response));
        var failure = await Assert.ThrowsAnyAsync<HttpRequestException>(() =>
            AchievementCatalog.DownloadAsync(client, new Uri("https://example.invalid/catalog")));
        Assert.Equal(limited, failure is AchievementCatalog.RateLimit);
        if (failure is AchievementCatalog.RateLimit retry)
            Assert.True(retry.RetryAfter > DateTimeOffset.UtcNow);
    }

    [Fact]
    public void FailedCatalogUpdatesDoNotReplacePreviousFiles()
    {
        using var temp = new TemporaryData();
        var path = Path.Combine(temp.Directory, "achievements.json");
        static System.Text.Json.Nodes.JsonArray Catalog(params int[] ids) =>
            JsonSerializer.SerializeToNode(new[] { new { achievements = ids.Select(id => new { id, title = "Test" }) } })!.AsArray();
        AchievementCatalog.Save(path, Catalog(1, 2), 2);
        var original = File.ReadAllBytes(path);
        foreach (var bad in new[] { Catalog(), Catalog(1), Catalog(1, 3), Catalog(1, 1), Catalog(1, -2) })
        {
            Assert.Throws<InvalidDataException>(() => AchievementCatalog.Save(path, bad, 2));
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        AchievementCatalog.Save(path, Catalog(1, 2, 3), 2);
        Assert.Contains("3", File.ReadAllText(path));
    }
}
