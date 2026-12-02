// SPDX-License-Identifier: MPL-2.0
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.Direct2D1.Effects;
using Vortice.DXGI;
using Vortice.Mathematics;
using YMM4Rainfall.Rendering;
using YMM4Rainfall.Simulation;

namespace YMM4Rainfall.Verification;

internal static class BackgroundSnapshotChecks
{
    public static void Run(Action<string, Action> check, Action<bool> require)
    {
        check("映り込み寸法: 境界値・縦横・短辺1px・非整数でも入力全体が上限内", () =>
        {
            foreach (var length in new[] { 4096.0, 4097, 8193, 32768, 4096.25 })
            foreach (var shortSide in new[] { 1.0, 137.25, length })
            foreach (var portrait in new[] { false, true })
            foreach (var deviceLimit in new[] { 1, 1024, 4096, 16384 })
            {
                var width = portrait ? shortSide : length;
                var height = portrait ? length : shortSide;
                var bounds = new RainfallBounds(-70.25, 30.5, width - 70.25, height + 30.5);
                var (size, scale) = RainfallBackgroundSnapshot.GetLayout(bounds, deviceLimit);
                var limit = Math.Min(4096, deviceLimit);
                require(size.Width >= 1 && size.Width <= limit && size.Height >= 1 && size.Height <= limit);
                require(scale > 0 && scale <= 1 && bounds.Width * scale <= size.Width && bounds.Height * scale <= size.Height);
                // 端数の透明余白は1px未満で、縦横同じ倍率を使います。
                require(size.Width - bounds.Width * scale < 1.01 && size.Height - bounds.Height * scale < 1.01);
            }
        });
        check("映り込み寸法: 縮小不要の入力は倍率と整数寸法を維持", () =>
        {
            var (size, scale) = RainfallBackgroundSnapshot.GetLayout(new(-70, -30, 890, 510), 16384);
            require(size.Width == 960 && size.Height == 540 && scale == 1);
        });
    }

    public static void RunGraphics(ID2D1DeviceContext context, Action<string, Action> check, Action<bool> require)
    {
        check("描画: 上限付近の映り込みは端部・縦横比・元位置を保持", () =>
        {
            using var input = context.CreateBitmap(new SizeI(2, 2), Properties(BitmapOptions.Target));
            context.Target = input;
            context.BeginDraw();
            context.Clear(new Color4(0.2f, 0.4f, 0.8f, 1));
            context.EndDraw().CheckError();
            context.Target = null;
            foreach (var (width, height) in new[] { (4096.0, 31.0), (4097.0, 31.0), (31.0, 4097.0),
                (8193.0, 32.0), (32.0, 32768.0), (8193.0, 1.0), (1.0, 32768.0), (4096.25, 137.25) })
            {
                var bounds = new RainfallBounds(-70.25, 30.5, width - 70.25, height + 30.5);
                using var moved = new AffineTransform2D(context)
                {
                    TransformMatrix = Matrix3x2.CreateScale((float)(width / 2), (float)(height / 2)) *
                        Matrix3x2.CreateTranslation((float)bounds.Left, (float)bounds.Top),
                    BorderMode = BorderMode.Hard,
                };
                moved.SetInput(0, input, true);
                using var image = moved.Output;
                using var snapshot = RainfallBackgroundSnapshot.Capture(context, image, bounds);
                var size = snapshot.Bitmap.PixelSize;
                var (_, scale) = RainfallBackgroundSnapshot.GetLayout(bounds, context.MaximumBitmapSize);
                require(size.Width <= 4096 && size.Height <= 4096);
                require(snapshot.ToWorld.M11 == snapshot.ToWorld.M22);
                require(snapshot.ToWorld.M31 == (float)bounds.Left && snapshot.ToWorld.M32 == (float)bounds.Top);
                var lastInput = new Vector2((float)(width * scale), (float)(height * scale));
                var world = Vector2.Transform(lastInput, snapshot.ToWorld);
                require(Math.Abs(world.X - bounds.Right) < 0.01 && Math.Abs(world.Y - bounds.Bottom) < 0.01);
                using var read = context.CreateBitmap(new SizeI(size.Width, size.Height), Properties(BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
                read.CopyFromBitmap(snapshot.Bitmap);
                var mapped = read.Map(MapOptions.Read);
                try
                {
                    var first = Marshal.ReadByte(mapped.Bits, 3);
                    var x = Math.Clamp((int)Math.Floor(width * scale) - 1, 0, size.Width - 1);
                    var y = Math.Clamp((int)Math.Floor(height * scale) - 1, 0, size.Height - 1);
                    var last = Marshal.ReadByte(mapped.Bits, checked(y * (int)mapped.Pitch + x * 4 + 3));
                    Console.WriteLine($"映り込み端部: {width}x{height} -> {size.Width}x{size.Height}, 倍率={scale:R}, アルファ={first}/{last}");
                    // 短辺が縮小後1px未満なら画素中心を通らない場合があり、可視性は保証しません。
                    // その場合も上の寸法・同一倍率・元位置の検査とGPUでの割当を行います。
                    if (width * scale >= 1 && height * scale >= 1) require(first > 0 && last > 0);
                }
                finally { read.Unmap(); }
            }
        });
    }

    private static BitmapProperties1 Properties(BitmapOptions options) => new(
        new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, options);
}
