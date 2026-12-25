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
            // Встроенные языковые файлы принадлежат exe: после выпуска новой версии
            // их нужно обновить, иначе в папке старой программы останутся старые
            // переводы без новых ключей (кнопка покажет buttons.update_all).
            // Пользовательские темы не перезаписываем; служебные ru/en/zh обновляем
            // один раз на версию по отметке .embedded-version.
            var langDir = Path.Combine(root, "lang_SiaUpdater");
            var stampPath = Path.Combine(langDir, ".embedded-version");
            var oldStamp = "";
            try { if (File.Exists(stampPath)) oldStamp = File.ReadAllText(stampPath, Encoding.UTF8).Trim(); } catch { }
            var version = Upd.Version;
            var refreshLang = !oldStamp.Equals(version, StringComparison.Ordinal);
            var wroteLang = false;
            foreach (var pair in Files)
            {
                var folder = pair[0];
                var file = pair[1];
                var dir = Path.Combine(root, folder);
                var path = Path.Combine(dir, file);
                var isLang = folder == "lang_SiaUpdater";
                if (File.Exists(path) && !(isLang && refreshLang)) continue;
                var name = "SiaUpdater.Embedded." + folder + "." + file;
                using var stream = asm.GetManifestResourceStream(name);
                if (stream is null)
                {
                    Log.Write("ресурс не встроен: " + name);
                    continue;
                }
                Directory.CreateDirectory(dir);
                // Пишем во временный файл и заменяем: оборванный запуск не оставит
                // полузаписанный словарь. Для языков это обновление, темы — только досоздание.
                var temp = path + ".sia-new";
                using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.CopyTo(output);
                }
                File.Move(temp, path, true);
                if (isLang) wroteLang = true;
                Log.Write((File.Exists(path) ? "обновлён или восстановлен встроенный ресурс: " : "восстановлен встроенный ресурс: ") + folder + "/" + file);
            }
            if (refreshLang && (wroteLang || Directory.Exists(langDir)))
            {
                Directory.CreateDirectory(langDir);
                File.WriteAllText(stampPath, version, new UTF8Encoding(false));
            }
        }
        catch (Exception ex)
        {
            Log.Write("восстановление ресурсов: " + ex.Message);
        }
    }
}
