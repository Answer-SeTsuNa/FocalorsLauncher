namespace FufuLauncher.Constants;

/// <summary>Project-owned code hosts. User-facing links always go to the public launcher.</summary>
internal static class ProjectRepositories
{
    public const string Owner = "Answer-SeTsuNa";
    public const string Launcher = Owner + "/FocalorsLauncher";
    public const string Distribution = Owner + "/FocalorsLauncher-Plugins";
    public const string MainPlugin = Owner + "/FocalorsLauncher.UnlockerIsland";
    public const string LitePlugin = Owner + "/YuanShen-UnlockerLite";
    public const string Web = "https://github.com";
    public const string Api = "https://api.github.com";
    public const string Home = Web + "/" + Launcher;
    public const string Raw = "https://raw.githubusercontent.com/" + Launcher;

    // Both clients use the same immutable public file for mirror checks.
    public const string ProbeUrl = Raw + "/5d2fe45fd716eccbd1be380b399e87aca67c3769/LICENSE";
    public const string ProbeSha256 = "FF29476DA24BE99D21CD9A3508B61CEBBABBD3096DD099F408D293DF0998AC59";
}
