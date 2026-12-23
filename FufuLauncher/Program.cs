/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using System.Runtime.InteropServices;
using FufuLauncher.Services;
using FufuLauncher.Services.CodeSigning;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using FufuLauncher.Helpers;


namespace FufuLauncher
{
    public static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Any(x => x.StartsWith("--", StringComparison.Ordinal) &&
                x.Contains("inject", StringComparison.OrdinalIgnoreCase))) return;
            if (TrustCertCli.IsTrustCertCommand(args))
            {
                InitializeSubprocessLanguage(args);
                Environment.Exit(TrustCertCli.Run(StripLanguageArgs(args)));
                return;
            }

            if (TrustCertCli.IsTrustDiagCommand(args))
            {
                InitializeSubprocessLanguage(args);
                Environment.Exit(TrustCertCli.RunDiagnostics(StripLanguageArgs(args)));
                return;
            }

            HttpClient.DefaultProxy = new LocalNetworkPolicy(HttpClient.DefaultProxy);

            var key = LocalProfile.Name;

            if (args.Length > 0 && string.Equals(args[0], "restart", StringComparison.OrdinalIgnoreCase))
            {
                const int maxRetries = 50;
                const int retryDelayMs = 100;
                for (int i = 0; i < maxRetries; i++)
                {
                    var instance = AppInstance.FindOrRegisterForKey(key);
                    if (instance.IsCurrent)
                    {
                        goto startApp;
                    }

                    instance.UnregisterKey();
                    Thread.Sleep(retryDelayMs);
                }
            }

            var mainInstance = AppInstance.FindOrRegisterForKey(key);

            if (!mainInstance.IsCurrent)
            {
                var activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                var task = mainInstance.RedirectActivationToAsync(activationArgs).AsTask();
                task.Wait();
                return;
            }

            startApp:
            Application.Start((p) =>
            {
                var context = new DispatcherQueueSynchronizationContext(
                    DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                new App();
            });
        }

        private static void InitializeSubprocessLanguage(string[] args)
        {
            try
            {
                for (var i = 0; i < args.Length - 1; i++)
                {
                    if (string.Equals(args[i], "--lang", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        var candidate = args[i + 1].Trim();
                        if (candidate.Length >= 2)
                        {
                            ResourceExtensions.SetLanguage(candidate);
                            return;
                        }
                    }
                }

                var language = ViewModels.AppLanguage.Default;
                var dbPath = AppPaths.LocalSettingsDb;
                if (File.Exists(dbPath))
                {
                    using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                        new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                        {
                            DataSource = dbPath,
                            Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly
                        }.ToString());
                    connection.Open();
                    using var cmd = connection.CreateCommand();
                    cmd.CommandText = "SELECT \"Value\" FROM \"Settings\" WHERE \"Key\" = 'AppLanguage' LIMIT 1;";
                    if (cmd.ExecuteScalar() is string raw)
                    {
                        var trimmed = raw.Trim().Trim('"');
                        if (int.TryParse(trimmed, out var code))
                        {
                            language = (ViewModels.AppLanguage)code;
                        }
                    }
                }

                var culture = LanguagePreferenceResolver.Resolve(
                    language,
                    Windows.System.UserProfile.GlobalizationPreferences.Languages);
                ResourceExtensions.SetLanguage(culture);
            }
            catch
            {
            }
        }

        private static string[] StripLanguageArgs(string[] args)
        {
            var filtered = new List<string>(args.Length);
            for (var i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--lang", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 < args.Length) i++;
                    continue;
                }
                filtered.Add(args[i]);
            }
            return filtered.ToArray();
        }
    }
}