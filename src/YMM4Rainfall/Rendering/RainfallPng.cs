// SPDX-License-Identifier: MPL-2.0
using System.IO;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using YMM4Rainfall.Simulation;

namespace YMM4Rainfall.Rendering;

/// <summary>検証済みPNGから、自分が所有する画素と色付きビットマップを生成します。</summary>
internal sealed class RainfallPng : IDisposable
{
    private string? key;
    private byte[]? pixels;
    private int width, height;
    private (double R, double G, double B)? tint;
    private ID2D1Bitmap1? bitmap;
    internal int DecodeCount { get; private set; }
    private RainfallImageVerification? verification;
    internal RainfallImageVerification? Verification => pixels is not null && bitmap is not null ? verification : null;
    public string Status { get; private set; } = "PNG画像を選択してください。";
    public float WidthRatio => (float)width / Math.Max(width, height);
    public float HeightRatio => (float)height / Math.Max(width, height);

    public ID2D1Bitmap1? Update(ID2D1DeviceContext context, RainfallImageSnapshot? image, RainfallParameters parameters,
        RainfallImageVerification? nextVerification = null)
    {
        try
        {
            if (image is null && nextVerification is null) { Reset(null); Status = "PNG画像を選択してください。"; return null; }
            if (image is null && (!ReferenceEquals(Verification, nextVerification) || key is null))
                throw new InvalidDataException("検証済みの描画画像がありません。画像を取得し直してください。");
            if (image is not null && nextVerification is not null && image.Entry != nextVerification.Entry)
                throw new InvalidDataException("検証情報と描画画像が一致しません。画像を取得し直してください。");
            var next = image?.Key ?? key!;
            if (key != next)
            {
                Reset(next);
                DecodeCount++;
                var data = image!.Decode();
                width = data.Width;
                height = data.Height;
                pixels = data.Pixels;
                Status = $"{width} × {height} px";
            }
            if (pixels is null) return null;
            var nextTint = (parameters.Red, parameters.Green, parameters.Blue);
            if (bitmap is null || tint != nextTint)
            {
                var colored = (byte[])pixels.Clone();
                for (var i = 0; i < colored.Length; i += 4)
                {
                    colored[i] = (byte)Math.Round(colored[i] * parameters.Blue);
                    colored[i + 1] = (byte)Math.Round(colored[i + 1] * parameters.Green);
                    colored[i + 2] = (byte)Math.Round(colored[i + 2] * parameters.Red);
                }
                var pin = GCHandle.Alloc(colored, GCHandleType.Pinned);
                ID2D1Bitmap1 candidate;
                try
                {
                    candidate = context.CreateBitmap(new SizeI(width, height), pin.AddrOfPinnedObject(), (width * 4),
                        new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96));
                }
                finally { pin.Free(); }
                bitmap?.Dispose();
                bitmap = candidate;
                tint = nextTint;
            }
            verification = nextVerification;
            return bitmap;
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Runtime.InteropServices.COMException or System.IO.FileFormatException)
        {
            key = null;
            pixels = null;
            bitmap?.Dispose();
            bitmap = null;
            verification = null;
            Status = exception is InvalidDataException ? exception.Message : "画像を読み込めません。PNGファイルを確認してください。";
            return null;
        }
    }

    private void Reset(string? next)
    {
        bitmap?.Dispose();
        bitmap = null;
        pixels = null;
        tint = null;
        key = next;
        verification = null;
    }
    public void Dispose() => Reset(null);
}
