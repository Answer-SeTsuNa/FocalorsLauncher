using System.Text.Json;
using FufuLauncher.Services.Mcp;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class McpPluginCatalogTests
{
    [Fact]
    public void ToolboxKeepsMiyousheWithoutRetiredForum()
    {
        using var schema = JsonDocument.Parse(McpToolCatalog.Find("open_tool_window")!.InputSchemaJson);
        var tools = schema.RootElement.GetProperty("properties").GetProperty("tool").GetProperty("enum")
            .EnumerateArray().Select(tool => tool.GetString()).ToArray();
        Assert.Contains("bbs", tools);
        Assert.Contains("miyoushe", tools);
        Assert.DoesNotContain("community", tools);
    }

    [Fact]
    public void LocalPluginToolsRemainAvailableWithoutStore()
    {
        Assert.Null(McpToolCatalog.Find("search_plugin_store"));
        foreach (var id in new[] { "list_plugins", "set_plugin_enabled", "get_plugin_config", "set_plugin_config",
                     "get_install_status", "cancel_install" })
            Assert.NotNull(McpToolCatalog.Find(id));

        using var install = JsonDocument.Parse(McpToolCatalog.Find("install_plugin")!.InputSchemaJson);
        var options = install.RootElement.GetProperty("properties");
        Assert.True(options.TryGetProperty("path", out _));
        Assert.True(options.TryGetProperty("url", out _));
        Assert.True(options.TryGetProperty("overwrite", out _));
        Assert.False(options.TryGetProperty("pluginId", out _));
        Assert.False(options.TryGetProperty("accessKey", out _));
    }

    [Fact]
    public void PageListIncludesPluginManagementAndSettingsWithoutStore()
    {
        using var schema = JsonDocument.Parse(McpToolCatalog.Find("open_page")!.InputSchemaJson);
        var pages = schema.RootElement.GetProperty("properties").GetProperty("page").GetProperty("enum")
            .EnumerateArray().Select(page => page.GetString()).ToArray();
        Assert.Contains("plugins", pages);
        Assert.Contains("plugin_settings", pages);
        Assert.DoesNotContain("plugin_store", pages);
    }
}
