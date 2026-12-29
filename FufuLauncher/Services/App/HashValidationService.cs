/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Security.Cryptography;
using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Helpers;
using FufuLauncher.Messages;

namespace FufuLauncher.Services;

public class HashValidationService
{
    public static string CapturePath => Path.Combine(AppContext.BaseDirectory, "CaptureApp.exe");

    public static async Task<bool> ValidateFilesAsync()
    {
        try
        {
            string baseDirectory = AppContext.BaseDirectory;
            string hashFilePath = Path.Combine(baseDirectory, "Assets", "Launcher", "hash.txt");

            if (!File.Exists(hashFilePath))
            {
                SendNotification("HashCheck_Failed".GetLocalized(), "HashCheck_FileNotFound".GetLocalized(),
                    NotificationType.Error);
                return false;
            }

            string[] hashLines = await File.ReadAllLinesAsync(hashFilePath);
            if (hashLines.Length < 2 || hashLines[1].Trim().Length != 128 || !hashLines[1].Trim().All(Uri.IsHexDigit))
            {
                SendNotification("HashCheck_Failed".GetLocalized(), "HashCheck_FormatError".GetLocalized(),
                    NotificationType.Error);
                return false;
            }

            string expectedCaptureAppHash = hashLines[1].Trim();

            string captureAppPath = CapturePath;

            bool captureAppValid = await VerifyFileHashAsync(captureAppPath, expectedCaptureAppHash);

            if (!captureAppValid)
            {
                string errorMessage = "HashCheck_ComponentModified".GetLocalized();
                SendNotification("HashCheck_NotPassed".GetLocalized(), errorMessage.TrimEnd(),
                    NotificationType.Warning);
            }
            return captureAppValid;
        }
        catch (Exception ex)
        {
            SendNotification("HashCheck_Exception".GetLocalized(),
                LocalDiagnostics.Advice(LocalDiagnostics.Remember(ex, Probe.校验组件)).Action, NotificationType.Error);
            return false;
        }
    }

    private static async Task<bool> VerifyFileHashAsync(string filePath, string expectedHash)
    {
        if (!File.Exists(filePath)) return false;

        using var sha512 = SHA512.Create();
        using var stream = File.OpenRead(filePath);

        byte[] hashBytes = await sha512.ComputeHashAsync(stream);
        string actualHash = BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();

        return actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase);
    }

    private static void SendNotification(string title, string message, NotificationType type)
    {
        WeakReferenceMessenger.Default.Send(new NotificationMessage(title, message, type, 8000));
    }
}