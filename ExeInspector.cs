/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace SiaUpdater;

/// Смотрим внутрь чужого exe: какая там сборка — debug или release.
/// Читаем только метаданные (PEReader), файл не блокируем — его потом нужно заменять.
public static class ExeInspector
{
    /// DisableOptimizations в DebuggableAttribute.DebuggingModes (0x0100).
    /// Не путать с Default (0x0001): в отладочной сборке стоят оба, но именно этот флаг — признак.
    private const int DisableOptimizations = 0x0100;

    /// true — отладочная сборка, false — оптимизированная, null — узнать нельзя.
    /// null бывает у сборки в один файл: во внешней оболочке exe управляемых метаданных нет,
    /// сам код лежит внутри пакета, и DebuggableAttribute оттуда стандартным PEReader не достать.
    public static bool? IsDebugBuild(string exePath)
    {
        try
        {
            if (!File.Exists(exePath)) return null;

            using var stream = new FileStream(exePath, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var pe = new PEReader(stream);

            // Сборка в один файл: метаданных нет — честно говорим «неизвестно»,
            // а не «release» (иначе любая debug-программа выглядит release-версией).
            if (!pe.HasMetadata) return null;

            var md = pe.GetMetadataReader();

            foreach (var handle in md.CustomAttributes)
            {
                var attribute = md.GetCustomAttribute(handle);
                if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;

                var member = md.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
                if (member.Parent.Kind != HandleKind.TypeReference) continue;

                var type = md.GetTypeReference((TypeReferenceHandle)member.Parent);
                if (md.GetString(type.Name) != "DebuggableAttribute") continue;

                var blob = md.GetBlobReader(attribute.Value);
                if (blob.RemainingBytes < 4) continue;

                blob.ReadUInt16();          // пролог 0x0001
                var modes = blob.ReadUInt16(); // DebuggingModes

                return (modes & DisableOptimizations) != 0;
            }

            // Атрибута нет — значит код оптимизирован, это release.
            return false;
        }
        catch (Exception e)
        {
            Log.Write("осмотр exe: " + e.Message);
            return null;
        }
    }

    /// Режим из ресурса версии: «0.1.89+debug». Так помечает сборку общий
    /// Directory.Build.props, поэтому режим виден и у сборки «в один файл»,
    /// где управляемых метаданных снаружи нет.
    public static string ModeFromVersion(string exePath)
    {
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath);
            var text = info.ProductVersion ?? info.FileVersion ?? "";

            var plus = text.IndexOf('+');
            if (plus < 0 || plus + 1 >= text.Length) return "";

            var tail = text.Substring(plus + 1).Trim().ToLowerInvariant();
            if (tail.Contains("debug")) return "debug";
            if (tail.Contains("release")) return "release";
            return "";
        }
        catch
        {
            return "";
        }
    }

    /// Слово для показа человеку: debug, release — или пусто, если из файла не понять.
    /// Порядок: метаданные сборки (точнее всего) → ресурс версии → пусто.
    public static string ModeOf(string exePath)
    {
        if (IsDebugBuild(exePath) is bool known) return known ? "debug" : "release";
        return ModeFromVersion(exePath);
    }

    /// Версия из exe (ProductVersion), иначе FileVersion.
    public static string VersionOf(string exePath)
    {
        try
        {
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath);
            var version = info.ProductVersion ?? info.FileVersion ?? "0.0.0";
            return version.Split('+')[0];
        }
        catch
        {
            return "0.0.0";
        }
    }

    /// Дата и время сборки файла.
    public static string BuildOf(string exePath)
    {
        try { return File.GetLastWriteTime(exePath).ToString("dd.MM.yyyy HH:mm"); }
        catch { return "неизвестно"; }
    }
}
