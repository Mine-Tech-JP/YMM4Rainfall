// SPDX-License-Identifier: MPL-2.0
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using YMM4Rainfall.Simulation;

namespace YMM4Rainfall.Rendering;

/// <summary>入力のエフェクトグラフを映り込みの描画コマンドから切り離します。</summary>
internal sealed class RainfallBackgroundSnapshot : IDisposable
{
    public ID2D1Bitmap1 Bitmap { get; }
    public Matrix3x2 ToWorld { get; }
    private RainfallBackgroundSnapshot(ID2D1Bitmap1 bitmap, Matrix3x2 toWorld)
    { Bitmap = bitmap; ToWorld = toWorld; }

    public static RainfallBackgroundSnapshot Capture(ID2D1DeviceContext context, ID2D1Image input, RainfallBounds bounds)
    {
        var (size, scale) = GetLayout(bounds, context.MaximumBitmapSize);
        var bitmap = context.CreateBitmap(size,
            new BitmapProperties1(new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
                96, 96, BitmapOptions.Target));
        try
        {
            context.Target = bitmap;
            context.Transform = Matrix3x2.CreateTranslation(-(float)bounds.Left, -(float)bounds.Top) * Matrix3x2.CreateScale(scale);
            context.BeginDraw();
            try
            {
                context.Clear(new Color4(0, 0, 0, 0));
                context.DrawImage(input);
            }
            finally { context.EndDraw().CheckError(); }
            return new(bitmap, Matrix3x2.CreateScale(1 / scale) * Matrix3x2.CreateTranslation((float)bounds.Left, (float)bounds.Top));
        }
        catch { bitmap.Dispose(); throw; }
        finally { context.Target = null; context.Transform = Matrix3x2.Identity; }
    }

    /// <summary>寸法と描画倍率を同時に決め、入力全体を縦横同じ倍率で上限内へ収めます。</summary>
    internal static (SizeI Size, float Scale) GetLayout(RainfallBounds bounds, double maximumBitmapSize)
    {
        if (!bounds.IsValid) throw new ArgumentOutOfRangeException(nameof(bounds));
        if (!double.IsFinite(maximumBitmapSize) || maximumBitmapSize < 1)
            throw new ArgumentOutOfRangeException(nameof(maximumBitmapSize));
        var limit = (int)Math.Min(4096, Math.Floor(maximumBitmapSize));
        var exactScale = Math.Min(1.0, limit / Math.Max(bounds.Width, bounds.Height));
        var size = new SizeI(
            Math.Clamp((int)Math.Ceiling(bounds.Width * exactScale), 1, limit),
            Math.Clamp((int)Math.Ceiling(bounds.Height * exactScale), 1, limit));
        // floatへの丸めで拡大側にずれる場合は倍率も下げ、上限で入力端を切り落としません。
        var scale = (float)exactScale;
        if (scale > exactScale) scale = MathF.BitDecrement(scale);
        return (size, scale);
    }
    public void Dispose() => Bitmap.Dispose();
}
