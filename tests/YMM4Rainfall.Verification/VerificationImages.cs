// SPDX-License-Identifier: MPL-2.0
using System.IO;
using System.Security.Cryptography;
using YMM4Rainfall.Rendering;

namespace YMM4Rainfall.Verification;

/// <summary>試験専用のPNGを検証済み描画入力へ変換します。製品の描画側はパスを読みません。</summary>
internal static class VerificationImages
{
    internal static RainfallImageSnapshot? LoadOptional(string path) => string.IsNullOrWhiteSpace(path) ? null : Load(path);
    internal static RainfallImageSnapshot Load(string path)
    {
        var data = RainfallPngData.Load(path);
        var entry = new RainfallImageEntry(Guid.Empty, "検証画像", Convert.ToHexString(SHA256.HashData(data.Bytes)), 1, data.Width, data.Height);
        return RainfallImageSnapshot.Create(entry, data.Bytes);
    }

    internal static RainfallImageSnapshot? TryLoad(string path, out string? status)
    {
        status = null;
        if (!string.IsNullOrWhiteSpace(path) && !File.Exists(path))
        {
            status = "画像が見つかりません。選び直してください。";
            return null;
        }
        try { return LoadOptional(path); }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException or System.IO.FileFormatException)
        {
            status = exception is InvalidDataException ? exception.Message
                : exception is FileNotFoundException ? "画像が見つかりません。選び直してください。"
                : "画像を読み込めません。PNGファイルを確認してください。";
            return null;
        }
    }

    internal static string RegisteredPath(RainfallImageLibrary library, RainfallImageEntry entry) =>
        Path.Combine(library.Root, $"{entry.Id:N}-{entry.Hash.ToUpperInvariant()}.png");
}
