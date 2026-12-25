/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace SiaUpdater;

/// <summary>
/// Страховка после самообновления: встроенные копии тем и словарей восстанавливают
/// themes_SiaUpdater/ и lang_SiaUpdater/, если старая версия обновила только EXE.
/// Существующие файлы пользователя и его оформления не перезаписываются.
/// </summary>
internal static class ResourceBootstrap
{
    private static readonly string[][] Files =
    {
        new[] { "themes_SiaUpdater", "luma-1.json" },
        new[] { "themes_SiaUpdater", "vectra-9.json" },
        new[] { "themes_SiaUpdater", "kiber-7.json" },
        new[] { "lang_SiaUpdater", "ru.json" },
        new[] { "lang_SiaUpdater", "en.json" },
        new[] { "lang_SiaUpdater", "zh.json" }
    };

    public static void Ensure()
    {
        try
        {
            var root = AppContext.BaseDirectory;
            var asm = Assembly.GetExecutingAssembly();
            foreach (var pair in Files)
            {
                var folder = pair[0];
                var file = pair[1];
                var dir = Path.Combine(root, folder);
                var path = Path.Combine(dir, file);
                if (File.Exists(path)) continue;
                var name = "SiaUpdater.Embedded." + folder + "." + file;
                using var stream = asm.GetManifestResourceStream(name);
                if (stream is null)
                {
                    Log.Write("ресурс не встроен: " + name);
                    continue;
                }
                Directory.CreateDirectory(dir);
                using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.CopyTo(output);
                }
                Log.Write("восстановлен встроенный ресурс: " + folder + "/" + file);
            }
        }
        catch (Exception ex)
        {
            Log.Write("восстановление ресурсов: " + ex.Message);
        }
    }
}
