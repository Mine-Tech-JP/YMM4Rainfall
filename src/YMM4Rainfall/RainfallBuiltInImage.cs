// SPDX-License-Identifier: MPL-2.0
using System.IO;
using YMM4Rainfall.Rendering;

namespace YMM4Rainfall;

/// <summary>利用者の画像ライブラリへ登録・書き込みをせず、DLL内の標準画像を読みます。</summary>
internal static class RainfallBuiltInImage
{
    internal static readonly Guid PigId = new("b512c68a-572c-46d0-84c9-b2138377ab7d");
    private static readonly Lazy<RainfallImageSnapshot> Pig = new(LoadPig);
    internal static RainfallImageSnapshot PigSnapshot => Pig.Value;
    internal static RainfallImageEntry PigEntry => PigSnapshot.Entry;

    private static RainfallImageSnapshot LoadPig()
    {
        using var stream = typeof(RainfallBuiltInImage).Assembly.GetManifestResourceStream("YMM4Rainfall.BuiltIn.Pig.png")
            ?? throw new InvalidDataException("標準画像のブタを読み込めません。プラグインを再配置してください。");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var bytes = buffer.ToArray();
        var data = RainfallPngData.Decode(bytes);
        var entry = new RainfallImageEntry(PigId, "ブタ（標準画像）", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)),
            1, data.Width, data.Height);
        return RainfallImageSnapshot.Create(entry, bytes);
    }
}
