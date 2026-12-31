using System.Security.Cryptography;
using System.Text;
using FufuLauncher.Helpers;
using FufuLauncher.Services;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class PluginTrustTests : IClassFixture<PluginTrustTests.SignedFiles>, IDisposable
{
    // Deliberately identical test bytes: a signature for one role must not work for another.
    public sealed class SignedFiles
    {
        public const string Payload = "test data, not executable";
        public byte[] PublicKey { get; }
        public Dictionary<string, byte[]> Signatures { get; } = new();

        public SignedFiles()
        {
            using var rsa = RSA.Create(3072);
            PublicKey = rsa.ExportSubjectPublicKeyInfo();
            foreach (var role in new[] { PluginTrustService.MainRole, PluginTrustService.LiteRole, PluginTrustService.LoaderRole, PluginTrustService.HelperRole })
            {
                var data = Encoding.UTF8.GetBytes($"FocalorsLauncher.Plugin.v1\n{role}\n{Payload}");
                Signatures.Add(role, rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
            }
        }
    }

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("FocalorsPluginTrust_");
    private readonly SignedFiles _signed;
    private readonly PluginTrustService _service;
    private string Settings => UnderRoot("Settings");
    private string Main => UnderRoot(PluginTrustService.MainRole);
    private string UnderRoot(string relative) => Path.GetFullPath(Path.Combine(_root.FullName, relative));

    public PluginTrustTests(SignedFiles signed)
    {
        _signed = signed;
        _service = new PluginTrustService(_root.FullName, Settings, signed.PublicKey);
        foreach (var (role, signature) in signed.Signatures)
        {
            if (role == PluginTrustService.LiteRole) continue;
            var path = Write(role, SignedFiles.Payload);
            File.WriteAllBytes(path + ".sig", signature);
        }
    }

    public void Dispose() => _root.Delete(recursive: true);

    private string InstallLite(string suffix = "")
    {
        var role = PluginTrustService.LiteRole;
        File.WriteAllBytes(Write(role + ".sig"), _signed.Signatures[role]);
        return Write(role + suffix, SignedFiles.Payload);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".disabled")]
    public void SignedLiteRetainsItsIdentityWhenToggled(string suffix)
    {
        var path = InstallLite(suffix);
        var review = _service.Inspect(path);
        Assert.Equal(PluginTrustState.Official, review.State);
        Assert.Equal("轻量插件", review.OfficialName);
        Assert.False(_service.Approve(review));
        Assert.False(_service.Revoke(review));
        var active = _service.SetEnabled(path, true);
        using (var lease = _service.CheckActive(active, true))
            Assert.Null(lease.Blocked);
        var disabled = _service.SetEnabled(active, false);
        Assert.Equal(PluginTrustState.Official, _service.Inspect(disabled).State);
        var legacy = Path.ChangeExtension(active, "disabled");
        File.Move(disabled, legacy);
        Assert.Equal(PluginTrustState.Official, _service.Inspect(legacy).State);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("wrong-role")]
    [InlineData("modified")]
    [InlineData("extra")]
    [InlineData("loader")]
    [InlineData("helper")]
    public void LiteCannotFallBackToManualTrust(string fault)
    {
        var path = InstallLite();
        switch (fault)
        {
            case "missing": File.Delete(path + ".sig"); break;
            case "wrong-role": File.Copy(Main + ".sig", path + ".sig", true); break;
            case "modified": File.AppendAllText(path, "!"); break;
            case "extra": Write("Plugins/YuanShen-UnlockerLite/extra.dll"); break;
            case "loader": File.Delete(UnderRoot(PluginTrustService.LoaderRole) + ".sig"); break;
            case "helper": File.Delete(UnderRoot(PluginTrustService.HelperRole) + ".sig"); break;
        }
        var review = _service.Inspect(path);
        Assert.Equal(PluginTrustState.InvalidOfficial, review.State);
        Assert.False(_service.Approve(review));
        using (var lease = _service.CheckActive(path))
            Assert.NotNull(lease.Blocked);
        var disabled = _service.SetEnabled(path, false);
        Assert.Throws<IOException>(() => _service.SetEnabled(disabled, true));
    }

    private string Write(string relative, string content = "test plugin")
    {
        var path = UnderRoot(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void VerifiedMainUsesOnlyTheOfflineKey()
    {
        var review = _service.Inspect(Main);
        Assert.Equal(PluginTrustState.Official, review.State);
        Assert.True(review.Allowed);
        Assert.False(_service.Approve(review));
        Assert.False(_service.Revoke(review));

        var withoutKey = new PluginTrustService(_root.FullName, Settings, null);
        Assert.Equal(PluginTrustState.InvalidOfficial, withoutKey.Inspect(Main).State);
        using var lease = _service.CheckActive(Main, useExe: true);
        Assert.Null(lease.Blocked);
        Assert.Equal(review, Assert.Single(lease.Reviews));
    }

    [Theory]
    [InlineData(PluginTrustService.MainRole)]
    [InlineData(PluginTrustService.LoaderRole)]
    [InlineData(PluginTrustService.HelperRole)]
    public void MissingSignatureOrModifiedFileBlocksMainEvenWithUserApproval(string role)
    {
        var path = UnderRoot(role);
        File.Delete(path + ".sig");
        AssertRejectedMain();
        File.WriteAllBytes(path + ".sig", _signed.Signatures[role]);
        File.WriteAllText(path, SignedFiles.Payload.ToUpperInvariant());
        AssertRejectedMain();
    }

    [Fact]
    public void SignatureFromAnotherRoleIsRejectedForIdenticalBytes()
    {
        File.WriteAllBytes(Main + ".sig", _signed.Signatures[PluginTrustService.LoaderRole]);
        AssertRejectedMain();
    }

    [Fact]
    public void CodeAddedInsideTheMainFolderIsNotThirdParty()
    {
        var path = Write($"Plugins/{PluginInjectionResolver.MainPluginFolderName}/nested/extra.dll");
        AssertRejectedMain();
        Assert.Equal(PluginTrustState.InvalidOfficial, _service.Inspect(path).State);
    }

    private void AssertRejectedMain()
    {
        var review = _service.Inspect(Main);
        Assert.Equal(PluginTrustState.InvalidOfficial, review.State);
        Assert.False(review.Allowed);
        Assert.False(_service.Approve(review));
        Assert.False(_service.Approve(review with { State = PluginTrustState.Untrusted }));
        using var lease = _service.CheckActive(Main);
        Assert.Equal(PluginTrustState.InvalidOfficial, lease.Blocked?.State);
    }

    [Theory]
    [InlineData(PluginInjectionResolver.MainPluginDllName)]
    [InlineData(PluginInjectionResolver.LitePluginDllName)]
    [InlineData(PluginTrustService.LoaderRole)]
    [InlineData(PluginTrustService.HelperRole)]
    public void ReservedNamesInThirdPartyFoldersCannotBeApproved(string fileName)
    {
        var path = Write("Plugins/Example/" + fileName);
        var review = _service.Inspect(path);
        Assert.Equal(PluginTrustState.InvalidOfficial, review.State);
        Assert.False(_service.Approve(review with { State = PluginTrustState.Untrusted }));
    }

    [Theory]
    [InlineData(".dll.disabled")]
    [InlineData(".disabled")]
    public void BothDisabledNamesPreserveSignatureAndExplicitThirdPartyTrust(string extension)
    {
        var mainDisabled = Path.ChangeExtension(Main, extension);
        File.Move(Main, mainDisabled);
        Assert.Equal(PluginTrustState.Official, _service.Inspect(mainDisabled).State);

        var path = Write($"Plugins/Example/Example{extension}");
        var review = _service.Inspect(path);
        Assert.Equal(PluginTrustState.Untrusted, review.State);
        Assert.True(_service.Approve(review));
        var active = UnderRoot("Plugins/Example/Example.dll");
        File.Move(path, active);
        Assert.Equal(PluginTrustState.Trusted, _service.Inspect(active).State);
        Assert.Equal(review.Fingerprint, _service.Inspect(active).Fingerprint);
        using var lease = _service.CheckActive(active);
        Assert.Null(lease.Blocked);
        Assert.Equal(active, Assert.Single(lease.Reviews).FilePath);
    }

    [Fact]
    public void ThirdPartyApprovalPersistsAcrossRestartButChangesAndRevocationBlockLoading()
    {
        var path = Write("Plugins/Example/Example.dll");
        var initial = _service.Inspect(path);
        Assert.Equal(PluginTrustState.Untrusted, initial.State);
        Assert.False(initial.Allowed);
        Assert.True(_service.Approve(initial));
        var restarted = new PluginTrustService(_root.FullName, Settings, _signed.PublicKey);
        Write("Plugins/Example/config.ini", "Name=Example");
        Assert.Equal(PluginTrustState.Trusted, restarted.Inspect(path).State);

        Write("Plugins/Example/lib/helper.lua");
        var changed = restarted.Inspect(path);
        Assert.Equal(PluginTrustState.Changed, changed.State);
        Assert.NotEqual(initial.Fingerprint, changed.Fingerprint);
        Assert.False(changed.Allowed);
        Assert.True(restarted.Approve(changed));
        var trusted = restarted.Inspect(path);
        Assert.True(trusted.Allowed);
        Assert.True(restarted.Revoke(trusted));
        Assert.Equal(PluginTrustState.Untrusted, _service.Inspect(path).State);
        using var lease = _service.CheckActive(Main);
        Assert.Equal(path, lease.Blocked?.FilePath);
    }

    [Fact]
    public void DamagedDpapiRecordDoesNotAuthorizeUnchangedPlugin()
    {
        var path = Write("Plugins/Example/Example.dll");
        Assert.True(_service.Approve(_service.Inspect(path)));
        var record = Assert.Single(Directory.EnumerateFiles(Settings, "*.dpapi", SearchOption.AllDirectories));
        File.WriteAllText(record, "damaged");
        var review = _service.Inspect(path);
        Assert.False(review.Allowed);
        Assert.Equal(PluginTrustState.Changed, review.State);
        Assert.True(_service.Approve(review));
        Assert.True(_service.Inspect(path).Allowed);
    }

    [Theory]
    [InlineData("Plugins/Example/Example.dll")]
    [InlineData("Plugins/Example/lib/extra.dll")]
    public void ChangingCodeDuringConfirmationInvalidatesTheDisplayedReview(string changedFile)
    {
        var path = Write("Plugins/Example/Example.dll");
        var displayed = _service.Inspect(path);
        Write(changedFile, "replacement");
        Assert.False(_service.Approve(displayed));
        Assert.False(_service.Inspect(path).Allowed);
    }

    [Fact]
    public void AdditionalActivePluginIsCheckedEvenWhenTargetIsSignedMain()
    {
        var path = Write("Plugins/ThirdParty/nested/extra.dll");
        Write("Plugins/Disabled/other.dll.disabled");
        using var lease = _service.CheckActive(Main);
        Assert.Equal(2, lease.Reviews.Count);
        Assert.Equal(PluginTrustState.Untrusted, lease.Blocked?.State);
        Assert.Equal(path, lease.Blocked?.FilePath);
    }

    [Fact]
    public void AmbiguousDisabledAndActiveFilesCannotShareOneApproval()
    {
        var path = Write("Plugins/Example/Example.dll");
        Write("Plugins/Example/Example.dll.disabled");
        var review = _service.Inspect(path);
        Assert.Equal(PluginTrustState.Invalid, review.State);
        Assert.False(_service.Approve(review));
    }

    [Fact]
    public void LaunchLeaseAllowsReadersAndHoldsEveryVerifiedFileUntilDisposed()
    {
        var path = Write("Plugins/Example/Example.dll");
        var sibling = Write("Plugins/Example/lib/helper.dll");
        Assert.True(_service.Approve(_service.Inspect(path)));
        var files = new[] { Main, UnderRoot(PluginTrustService.LoaderRole), UnderRoot(PluginTrustService.HelperRole), path, sibling };
        using (var lease = _service.CheckActive(Main, useExe: true))
        {
            Assert.Null(lease.Blocked);
            foreach (var file in files)
            {
                Assert.NotEmpty(File.ReadAllBytes(file));
                Assert.Throws<IOException>(() => File.WriteAllText(file, "replacement"));
            }
        }
        foreach (var file in files) File.WriteAllText(file, "replacement");
    }

    [Fact]
    public void TraversalAndSiblingDirectoryCannotBeReviewedOrSelected()
    {
        var outside = Write("Plugins-neighbor/Example/Example.dll");
        var viaParent = Path.Combine(_root.FullName, "Plugins", "..", "Plugins-neighbor", "Example", "Example.dll");
        foreach (var path in new[] { outside, viaParent })
        {
            var review = _service.Inspect(path);
            Assert.Equal(PluginTrustState.Invalid, review.State);
            Assert.False(_service.Approve(review with { State = PluginTrustState.Untrusted }));
            using var lease = _service.CheckActive(path);
            Assert.Equal(PluginTrustState.Invalid, lease.Blocked?.State);
        }
    }

    [Fact]
    public void RevokingMultiFilePluginParksOnlyPreviouslyEnabledCompanions()
    {
        var path = Write("Plugins/Sample/Sample.dll");
        var helper = Write("Plugins/Sample/runtime/Helper.dll");
        var manual = Write("Plugins/Sample/LeaveMe.dll.disabled");
        var config = Write("Plugins/Sample/config.ini", "setting=1");
        Assert.True(_service.Approve(_service.Inspect(path)));
        var reviewed = _service.Inspect(path);
        Assert.True(_service.Revoke(reviewed));
        var off = _service.SetEnabled(path, false);
        Assert.False(File.Exists(helper));
        Assert.True(File.Exists(manual));
        using (var lease = _service.CheckActive(Main)) Assert.Null(lease.Blocked);
        Assert.Throws<IOException>(() => _service.SetEnabled(off, true));
        Assert.Equal(reviewed.Fingerprint, _service.Inspect(off).Fingerprint);
        Assert.True(_service.Approve(_service.Inspect(off)));
        Assert.Equal(path, _service.SetEnabled(off, true));
        Assert.True(File.Exists(helper));
        Assert.True(File.Exists(manual));
        Assert.Equal("setting=1", File.ReadAllText(config));
        using var final = _service.CheckActive(Main);
        Assert.Null(final.Blocked);
    }

    [Fact]
    public void ToggleRejectsUntrustedChangesAndDoesNotOverwriteManuallyDisabledFiles()
    {
        var path = Write("Plugins/Sample/Sample.dll");
        var helper = Write("Plugins/Sample/Helper.dll");
        var existing = Write("Plugins/Sample/Sample.dll.disabled", "leave alone");
        Assert.Throws<IOException>(() => _service.SetEnabled(path, false));
        Assert.True(File.Exists(helper));
        Assert.Equal("leave alone", File.ReadAllText(existing));
        File.Delete(existing);
        Assert.True(_service.Approve(_service.Inspect(path)));
        var off = _service.SetEnabled(path, false);
        Write("Plugins/Sample/Another.js");
        Assert.Throws<IOException>(() => _service.SetEnabled(off, true));
        Assert.True(File.Exists(off));
        Assert.False(File.Exists(helper));
    }
}
