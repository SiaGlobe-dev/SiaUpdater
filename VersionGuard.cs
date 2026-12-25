/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;

namespace SiaUpdater;

/// <summary>Сравнение версий из каталога, тега GitHub и ресурса установленного exe.</summary>
public static class VersionGuard
{
    public static string Normalize(string? value)
    {
        var text = (value ?? "").Trim();
        var plus = text.IndexOf('+');
        if (plus >= 0) text = text.Substring(0, plus);
        return text.Trim().TrimStart('v', 'V').Trim();
    }

    public static bool Same(string? left, string? right)
    {
        var a = Normalize(left);
        var b = Normalize(right);
        return a.Length > 0 && b.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Версия внутри ZIP или установленного exe не совпала с версией выбранного источника.</summary>
public sealed class VersionMismatchException : Exception
{
    public bool AfterInstall { get; }
    public VersionMismatchException(string message, bool afterInstall) : base(message) => AfterInstall = afterInstall;
}
