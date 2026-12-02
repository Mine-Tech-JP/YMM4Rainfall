// SPDX-License-Identifier: MPL-2.0
using System.IO;
using System.Security.Cryptography;
using YMM4Rainfall.Rendering;

namespace YMM4Rainfall;

/// <summary>検証済み描画資源の継続利用に必要な小さな情報。PNGバイト列や画素は保持しません。</summary>
internal sealed record RainfallImageVerification(RainfallImageEntry Entry, string Stamp, object Generation);
internal sealed record RainfallImageResolution(RainfallImageSnapshot? Snapshot, RainfallImageVerification Verification);

/// <summary>登録情報と、それに一致する不変のPNGを保持します。原本バイト列は外へ公開しません。</summary>
internal sealed class RainfallImageSnapshot
{
    private readonly byte[] bytes;
    internal RainfallImageEntry Entry { get; }
    internal int ByteLength => bytes.Length;
    internal string Key { get; }

    private RainfallImageSnapshot(RainfallImageEntry entry, byte[] bytes)
    {
        Entry = entry;
        this.bytes = bytes;
        Key = $"{entry.Id:N}|{entry.Revision}|{entry.Hash.ToUpperInvariant()}|{entry.Width}|{entry.Height}";
    }

    internal static RainfallImageSnapshot Create(RainfallImageEntry entry, byte[] source)
    {
        if (source.Length > RainfallPngData.MaximumBytes) throw new InvalidDataException("画像は16 MB以下にしてください。");
        var bytes = (byte[])source.Clone();
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), entry.Hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("登録画像が変更・破損しています。「置換」で登録し直してください。");
        var data = RainfallPngData.Decode(bytes);
        if (data.Width != entry.Width || data.Height != entry.Height)
            throw new InvalidDataException("登録画像の寸法が管理情報と一致しません。「置換」で登録し直してください。");
        return new(entry, bytes);
    }

    /// <summary>検証した同じPNGを復号し、呼出元が所有する画素だけを返します。</summary>
    internal (byte[] Pixels, int Width, int Height) Decode()
    {
        var data = RainfallPngData.Decode(bytes);
        return (data.Pixels, data.Width, data.Height);
    }
}
