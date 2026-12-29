using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using NtePlanner.Core.Capture;

namespace NtePlanner.App.Scan;

/// <summary>Finds the installed game through Windows' list of programs and starts it the way its shortcut does: the publisher's launcher, or Steam.</summary>
public static partial class GameStart
{
    public static bool Running => Game.ProcessIds().Length > 0;

    /// <summary>False if the game was not found; then the player starts it.</summary>
    public static bool Start()
    {
        if (Find() is not { } target) return false;
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = File.Exists(target) ? Path.GetDirectoryName(target)! : "" })?.Dispose();
            return true;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException) { return false; }
    }

    static string? Find()
    {
        string? steam = null;
        foreach (var (root, view) in ((RegistryHive, RegistryView)[])[(RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32)])
        {
            using var hive = RegistryKey.OpenBaseKey(root, view);
            using var list = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            foreach (var name in list?.GetSubKeyNames() ?? [])
            {
                // One broken or locked entry must not hide the others.
                try
                {
                using var entry = list!.OpenSubKey(name);
                if (entry?.GetValue("DisplayName") is not string title || !Title().IsMatch(title)) continue;
                if (SteamApp().Match(name) is { Success: true } app) { steam ??= "steam://rungameid/" + app.Groups[1].Value; continue; }
                // The entry's icon is the launcher itself, sometimes with ",0" behind it.
                var icon = (entry.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim('"', ' ');
                if (icon is not null && icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !icon.Contains("unins", StringComparison.OrdinalIgnoreCase) && File.Exists(icon)) return icon;
                if ((entry.GetValue("InstallLocation") as string)?.Trim('"', ' ') is { Length: > 0 } folder && Directory.Exists(folder)
                    && Directory.EnumerateFiles(folder, "*Launcher.exe").FirstOrDefault() is { } launcher) return launcher;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or ArgumentException) { }
            }
        }
        return steam;
    }

    [GeneratedRegex(@"never\s*ness\s*to\s*ever\s*ness", RegexOptions.IgnoreCase)] private static partial Regex Title();
    [GeneratedRegex(@"^Steam App (\d+)$", RegexOptions.IgnoreCase)] private static partial Regex SteamApp();
}
