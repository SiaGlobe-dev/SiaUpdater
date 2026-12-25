/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiaUpdater;

/// Ключ доступа к debug-архивам — тот же «ключ устройства», который создаётся в SiaDesk
/// («Ключ показывается один раз»). SiaDeskService кладёт в реестр магазина только соль
/// и хеш, поэтому сайт узнаёт ключ, а на диске у человека он лежит шифром DPAPI
/// с энтропией программы: открытого ключа нет ни в config.json, ни в журнале.
public static class UpdateKey
{
    private const string ConfigKey = "debug_key";
    private const string DpapiPrefix = "dpapi:";

    /// Энтропия программы (OptionalEntropy): без неё файл не прочитает ни дампер,
    /// ни другая программа того же пользователя. После выпуска не менять — ключи
    /// перестанут расшифровываться.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SiaUpdater/update-key/v1");

    private static string _plain = "";

    /// Ключ задан и расшифрован.
    public static bool IsSet => _plain.Length > 0;

    /// Ключ в открытом виде — только для заголовка X-Sia-Key, никуда больше.
    public static string Value => _plain;

    /// Что показать в окне: ключ целиком не светим.
    public static string Mask => _plain.Length == 0
        ? "ключ не задан"
        : "ключ задан ····" + _plain[Math.Max(0, _plain.Length - 4)..];

    /// Прочитать и расшифровать ключ из config.json (при старте и после смены).
    public static void Load()
    {
        _plain = "";

        var stored = LanStore.ReadSetting(ConfigKey);
        if (stored.Length == 0)
        {
            Log.Write("ключ доступа: не задан — debug-архивы только из своей сети");
            return;
        }

        if (!stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
        {
            // Ключ лежит открытым (старый конфиг или правка руками) — шифруем сразу.
            _plain = stored.Trim();
            if (_plain.Length > 0) Save(_plain);
            return;
        }

        try
        {
            var blob = Convert.FromHexString(stored[DpapiPrefix.Length..]);
            var raw = Unprotect(blob);
            _plain = Encoding.UTF8.GetString(raw).Trim();
            Log.Write("ключ доступа: " + Mask);
        }
        catch (Exception e)
        {
            Log.Write("ключ доступа: не расшифровал — " + e.Message);
            _plain = "";
        }
    }

    /// Запомнить ключ (пусто — снять). Возвращает текст для окна; ошибка начинается с «Ошибка».
    public static string Save(string value)
    {
        var key = Normalize(value);

        if (key.Length == 0)
        {
            LanStore.WriteSetting(ConfigKey, "");
            _plain = "";
            Log.Write("ключ доступа: снят");
            return "";
        }

        if (key.Length < 4)
            return "Ошибка: ключ слишком короткий — введите ключ устройства из SiaDesk";

        try
        {
            var blob = Protect(Encoding.UTF8.GetBytes(key));
            LanStore.WriteSetting(ConfigKey, DpapiPrefix + Convert.ToHexString(blob).ToLowerInvariant());
            _plain = key;
            Log.Write("ключ доступа: сохранён (DPAPI, длина " + key.Length + ")");
            return "";
        }
        catch (Exception e)
        {
            Log.Write("ключ доступа: не сохранил — " + e.Message);
            return "Ошибка: не удалось сохранить ключ — " + e.Message;
        }
    }

    /// Пробелы и переводы строк из письма/блокнота не мешают: ключ — это символы подряд.
    private static string Normalize(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0) return "";

        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (!char.IsWhiteSpace(ch)) sb.Append(ch);
        }

        return sb.ToString();
    }

    // ─────────────────────────── DPAPI (crypt32) ───────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    private const int CryptProtectUiForbidden = 0x1;

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn, string? description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn, IntPtr description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private static byte[] Protect(byte[] plain)
    {
        var input = ToBlob(plain);
        var entropy = ToBlob(Entropy);
        try
        {
            if (!CryptProtectData(ref input, null, ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out var output))
                throw new InvalidOperationException("DPAPI не зашифровал: код " + Marshal.GetLastWin32Error());

            try { return FromBlob(output); }
            finally { LocalFree(output.Data); }
        }
        finally
        {
            FreeBlob(input);
            FreeBlob(entropy);
        }
    }

    private static byte[] Unprotect(byte[] blob)
    {
        var input = ToBlob(blob);
        var entropy = ToBlob(Entropy);
        try
        {
            if (!CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out var output))
                throw new InvalidOperationException("DPAPI не расшифровал: код " + Marshal.GetLastWin32Error());

            try { return FromBlob(output); }
            finally { LocalFree(output.Data); }
        }
        finally
        {
            FreeBlob(input);
            FreeBlob(entropy);
        }
    }

    private static DataBlob ToBlob(byte[] bytes)
    {
        var blob = new DataBlob { Size = bytes.Length, Data = Marshal.AllocHGlobal(Math.Max(1, bytes.Length)) };
        Marshal.Copy(bytes, 0, blob.Data, bytes.Length);
        return blob;
    }

    private static byte[] FromBlob(DataBlob blob)
    {
        var bytes = new byte[blob.Size];
        Marshal.Copy(blob.Data, bytes, 0, blob.Size);
        return bytes;
    }

    private static void FreeBlob(DataBlob blob)
    {
        if (blob.Data != IntPtr.Zero) LocalFree(blob.Data);
    }
}
