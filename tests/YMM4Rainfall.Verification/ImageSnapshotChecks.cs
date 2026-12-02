// SPDX-License-Identifier: MPL-2.0
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using YMM4Rainfall.Rendering;
using YMM4Rainfall.Simulation;

namespace YMM4Rainfall.Verification;

internal static class ImageSnapshotChecks
{
    public static void Run(Action<string, Action> check, Action<bool> require)
    {
        var root = NewRoot();
        check("PNG検証: 同一長・同一時刻の改変は旧実体だけを再利用し、再取得で拒否", () =>
        {
            var red = Source(root, "same-red.png", 255, 0);
            var blue = Source(root, "same-blue.png", 0, 255);
            require(new FileInfo(red).Length == 73 && new FileInfo(blue).Length == 73);
            var library = new RainfallImageLibrary(Path.Combine(root, "same"));
            var entry = library.Add("画像", red);
            var first = library.Resolve(entry.Id);
            var path = VerificationImages.RegisteredPath(library, entry);
            var stamp = File.GetLastWriteTimeUtc(path);
            File.Copy(blue, path, true); File.SetLastWriteTimeUtc(path, stamp);
            require(ReferenceEquals(first, library.Resolve(entry.Id)));
            require(first.Decode().Pixels[2] == 255 && first.Decode().Pixels[0] == 0);
            Fails(() => new RainfallImageLibrary(library.Root).Resolve(entry.Id), require);
            library.ClearCache();
            require(library.CachedSnapshotBytes == 0);
            Fails(() => library.Resolve(entry.Id), require);
        });
        check("PNG検証: 受渡し後のファイル差替えと呼出元の配列変更が実体を変更しない", () =>
        {
            var source = Source(root, "immutable.png", 255, 0);
            var library = new RainfallImageLibrary(Path.Combine(root, "immutable"));
            var entry = library.Add("画像", source);
            var bytes = File.ReadAllBytes(source);
            var snapshot = RainfallImageSnapshot.Create(entry, bytes);
            Array.Fill(bytes, (byte)0);
            var decoded = snapshot.Decode();
            Array.Fill(decoded.Pixels, (byte)0);
            require(snapshot.Decode().Pixels[2] == 255);
            var resolved = library.Resolve(entry.Id);
            File.Copy(Source(root, "immutable-blue.png", 0, 255), VerificationImages.RegisteredPath(library, entry), true);
            require(resolved.Entry == entry && resolved.Decode().Pixels[2] == 255);
            Fails(() => new RainfallImageLibrary(library.Root).Resolve(entry.Id), require);
        });
        check("PNG検証: LRUの容量上限・追出し後の再検証・明示解放・上限超の非保持", () =>
        {
            var writer = new RainfallImageLibrary(Path.Combine(root, "lru"));
            var entries = Enumerable.Range(0, 3).Select(i => writer.Add($"画像{i}", Source(root, $"lru-{i}.png", (byte)(100 + i), 0))).ToArray();
            var reader = new RainfallImageLibrary(writer.Root, maximumCacheBytes: 146);
            var first = reader.Resolve(entries[0].Id);
            _ = reader.Resolve(entries[1].Id);
            require(reader.CachedSnapshotBytes == 146);
            require(ReferenceEquals(first, reader.Resolve(entries[0].Id)));
            _ = reader.Resolve(entries[2].Id);
            require(reader.CachedSnapshotBytes == 146);
            var path = VerificationImages.RegisteredPath(writer, entries[1]);
            var stamp = File.GetLastWriteTimeUtc(path);
            File.Copy(Source(root, "lru-altered.png", 0, 255), path, true); File.SetLastWriteTimeUtc(path, stamp);
            Fails(() => reader.Resolve(entries[1].Id), require);
            require(reader.CachedSnapshotBytes <= 146);
            reader.ClearCache(); require(reader.CachedSnapshotBytes == 0);
            var tiny = new RainfallImageLibrary(writer.Root, maximumCacheBytes: 1);
            require(tiny.Resolve(entries[0].Id).ByteLength == 73 && tiny.CachedSnapshotBytes == 0);
            require(RainfallImageLibrary.MaximumSnapshotCacheBytes == 64L * 1024 * 1024);
        });
        check("PNG検証: 同じIDの置換・削除と一覧再読込で旧キャッシュを失効", () =>
        {
            var library = new RainfallImageLibrary(Path.Combine(root, "replace"));
            var red = Source(root, "replace-red.png", 255, 0);
            var blue = Source(root, "replace-blue.png", 0, 255, 2, 3);
            var entry = library.Add("画像", red);
            var reader = new RainfallImageLibrary(library.Root);
            var first = reader.Resolve(entry.Id);
            var next = library.Replace(entry.Id, blue);
            require(library.CachedSnapshotBytes == 0);
            var second = reader.Resolve(entry.Id);
            require(first.Entry.Revision == 1 && first.Decode().Width == 1 && first.Decode().Pixels[2] == 255);
            require(second.Entry == next && second.Entry.Revision == 2 && second.Decode().Width == 2 && second.Decode().Height == 3);
            require(second.Decode().Pixels[0] == 255 && second.Entry.Hash != first.Entry.Hash);
            reader.Delete(entry.Id); require(reader.CachedSnapshotBytes == 0);
            Fails(() => library.Resolve(entry.Id), require);
            require(File.Exists(red) && File.Exists(blue));
        });
        check("PNG検証: 登録取得後とバイト取得後に置換を交差させ、混在を拒否して最新へ到達", () =>
        {
            var red = Source(root, "concurrent-red.png", 255, 0);
            var blue = Source(root, "concurrent-blue.png", 0, 255, 2, 3);
            foreach (var intersection in Enum.GetValues<RainfallImageReadStage>())
            {
                var writer = new RainfallImageLibrary(Path.Combine(root, "concurrent-" + intersection));
                var entry = writer.Add("画像", red);
                using var entered = new ManualResetEventSlim(false);
                using var completed = new ManualResetEventSlim(false);
                var trace = new System.Collections.Concurrent.ConcurrentQueue<string>();
                var crossed = 0;
                var reader = new RainfallImageLibrary(writer.Root)
                {
                    ReadObserver = (stage, observed) =>
                    {
                        if (stage != intersection || Interlocked.CompareExchange(ref crossed, 1, 0) != 0) return;
                        require(observed.Revision == 1);
                        trace.Enqueue("reader-enter"); entered.Set();
                        if (!completed.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("置換側が交差点へ到達しませんでした。");
                        trace.Enqueue("reader-resume");
                    },
                };
                var task = Task.Run(() =>
                {
                    try
                    {
                        if (!entered.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("読取側が交差点へ到達しませんでした。");
                        trace.Enqueue("writer-enter"); writer.Replace(entry.Id, blue);
                        require(!File.Exists(VerificationImages.RegisteredPath(writer, entry)));
                        trace.Enqueue("writer-complete");
                    }
                    finally { completed.Set(); }
                });
                try
                {
                    if (intersection == RainfallImageReadStage.BeforeFileRead) Fails(() => reader.Resolve(entry.Id), require);
                    else
                    {
                        var old = reader.Resolve(entry.Id);
                        require(old.Entry == entry && old.Decode().Width == 1 && old.Decode().Pixels[2] == 255);
                    }
                }
                finally { entered.Set(); task.GetAwaiter().GetResult(); }
                require(crossed == 1 && trace.SequenceEqual(new[] { "reader-enter", "writer-enter", "writer-complete", "reader-resume" }));
                var latest = reader.Resolve(entry.Id);
                require(latest.Entry.Revision == 2 && latest.Entry.Width == 2 && latest.Entry.Height == 3 && latest.Decode().Pixels[0] == 255);
                Console.WriteLine($"置換の交差証跡 {intersection}: {string.Join(" -> ", trace)} -> revision {latest.Entry.Revision}");
            }
        });
        check("PNG検証: 寸法不一致・最大画像・破損・容量制限と100件上限を維持", () =>
        {
            var library = new RainfallImageLibrary(Path.Combine(root, "limits"));
            var source = Source(root, "limits-small.png", 255, 0);
            var entry = library.Add("画像", source);
            var invalid = entry with { Width = 2 };
            File.WriteAllText(library.RegistryPath, JsonSerializer.Serialize(new { Version = 1, Images = new[] { invalid } }));
            Fails(() => library.Resolve(entry.Id), require);
            var maximum = Source(root, "maximum.png", 255, 0, 2048, 2048, CompressionLevel.SmallestSize);
            var valid = RainfallPngData.Load(maximum);
            require(valid.Width == 2048 && valid.Height == 2048);
            var large = Path.Combine(root, "large.png");
            using (var stream = File.Create(large)) stream.SetLength(RainfallPngData.MaximumBytes + 1L);
            Fails(() => RainfallPngData.ReadBytes(large), require);
            var many = new RainfallImageLibrary(Path.Combine(root, "many"));
            for (var i = 0; i < 100; i++) many.Add($"画像{i}", source);
            Fails(() => many.Add("101件目", source), require);
            require(many.Load().Count == 100);
        });
    }

    public static void RunGraphics(ID2D1DeviceContext context, Action<string, Action> check, Action<bool> require)
    {
        var root = NewRoot();
        var red = Source(root, "red.png", 255, 0);
        var blue = Source(root, "blue.png", 0, 255);
        var library = new RainfallImageLibrary(Path.Combine(root, "library"));
        var entry = library.Add("画像", red);
        var snapshot = library.Resolve(entry.Id);
        var path = VerificationImages.RegisteredPath(library, entry);
        var stamp = File.GetLastWriteTimeUtc(path);
        File.Copy(blue, path, true); File.SetLastWriteTimeUtc(path, stamp);
        check("描画: 新規PNGインスタンスも検証済み旧画素を使い、検証後差替えを読み込まない", () =>
        {
            foreach (var image in new[] { snapshot, library.Resolve(entry.Id) })
            {
                using var png = new RainfallPng();
                var bitmap = png.Update(context, image, RainfallParameters.Default)!;
                var pixels = Read(context, bitmap);
                require(pixels.SequenceEqual(new byte[] { 0, 0, 255, 255 }));
            }
        });
        check("描画: 新規Processor・雪/カスタム独立選択・同じIDの置換・不一致と欠落の復帰", () =>
        {
            using var input = context.CreateBitmap(new SizeI(128, 128), Properties(BitmapOptions.Target));
            using var target = context.CreateBitmap(new SizeI(128, 128), Properties(BitmapOptions.Target));
            context.Target = input; context.BeginDraw(); context.Clear(new Color4(0, 0, 0, 0)); context.EndDraw().CheckError(); context.Target = null;
            var effect = PngScaleChecks.Create(WeatherKind.CustomPng, 1000);
            effect.AmountAnimation.SetFirstValue(100); effect.Opacity.SetFirstValue(100); effect.OpacityVariation.SetFirstValue(0);
            effect.PngImageId = entry.Id;
            effect.Kind = WeatherKind.Snow; effect.Shape = RainfallShape.Png;
            effect.PngImageId = RainfallBuiltInImage.PigId;
            effect.Kind = WeatherKind.CustomPng;
            using var first = new RainfallEffectProcessor(context, effect, library);
            using var second = new RainfallEffectProcessor(context, effect, library);
            first.SetInput(input); second.SetInput(input);
            byte[] Frame(RainfallEffectProcessor processor)
            {
                processor.UpdateFrame(0, 120, 30);
                context.Target = target; context.BeginDraw(); context.Clear(new Color4(0, 0, 0, 0));
                context.DrawImage(processor.Output); context.EndDraw().CheckError(); context.Target = null;
                return Read(context, target);
            }
            var original = Frame(first);
            require(original.Any(v => v > 0) && original.SequenceEqual(Frame(second)));
            require(Enumerable.Range(0, 128 * 128).All(i => original[i * 4] == 0));
            var replaced = library.Replace(entry.Id, blue);
            var updated = Frame(first);
            require(!original.SequenceEqual(updated) && updated.SequenceEqual(Frame(second)));
            require(Enumerable.Range(0, 128 * 128).All(i => updated[i * 4 + 2] == 0));
            effect.Kind = WeatherKind.Snow; require(effect.PngImageId == RainfallBuiltInImage.PigId);
            effect.Kind = WeatherKind.CustomPng; require(effect.PngImageId == entry.Id);
            var registered = VerificationImages.RegisteredPath(library, replaced);
            File.WriteAllText(registered, "corrupt");
            require(Frame(first).All(v => v == 0) && effect.PngStatus.Contains("変更・破損"));
            library.Replace(entry.Id, blue);
            require(Frame(first).SequenceEqual(updated));
            // 専用ライブラリの登録コピーを欠落させ、原本を保持したまま復旧します。
            File.Move(registered, registered + ".missing");
            require(Frame(first).All(v => v == 0) && effect.PngStatus.Contains("見つかりません"));
            library.Replace(entry.Id, blue);
            require(Frame(first).SequenceEqual(updated));
            require(Read(context, input).All(v => v == 0));
        });
        check("描画: 資源の継続利用は共有LRUと独立し、新規資源・明示失効・変更時は再検証", () =>
        {
            var tiny = new RainfallImageLibrary(Path.Combine(root, "tiny"), maximumCacheBytes: 1);
            var selected = tiny.Add("画像", red);
            var effect = PngScaleChecks.Create(WeatherKind.CustomPng, 1000);
            effect.PngImageId = selected.Id;
            using var input = context.CreateBitmap(new SizeI(128, 128), Properties(BitmapOptions.Target));
            context.Target = input; context.BeginDraw(); context.Clear(new Color4(0, 0, 0, 0)); context.EndDraw().CheckError(); context.Target = null;
            using var processor = new RainfallEffectProcessor(context, effect, tiny);
            processor.SetInput(input); processor.UpdateFrame(0, 120, 30); processor.UpdateFrame(1, 120, 30);
            require(tiny.SnapshotCreationCount == 1 && tiny.CachedSnapshotBytes == 0 && processor.PngDecodeCount == 1);
            tiny.ClearCache(); processor.UpdateFrame(2, 120, 30); processor.UpdateFrame(3, 120, 30);
            require(tiny.SnapshotCreationCount == 2 && processor.PngDecodeCount == 1);
            var file = VerificationImages.RegisteredPath(tiny, selected);
            var time = File.GetLastWriteTimeUtc(file);
            File.Copy(blue, file, true); File.SetLastWriteTimeUtc(file, time);
            processor.UpdateFrame(4, 120, 30);
            require(tiny.SnapshotCreationCount == 2);
            using (var fresh = new RainfallEffectProcessor(context, effect, tiny))
            {
                fresh.SetInput(input); fresh.UpdateFrame(0, 120, 30);
                require(fresh.PngDecodeCount == 0 && effect.PngStatus.Contains("変更・破損"));
            }
            File.WriteAllText(file, "corrupt"); processor.UpdateFrame(5, 120, 30);
            require(effect.PngStatus.Contains("変更・破損"));
            tiny.Replace(selected.Id, blue); processor.UpdateFrame(6, 120, 30);
            require(tiny.SnapshotCreationCount == 3 && processor.PngDecodeCount == 2 && effect.PngStatus == "1 × 1 px");
            var resolution = tiny.ResolveForDrawing(selected.Id, null);
            using var noPixels = new RainfallPng();
            var reuse = tiny.ResolveForDrawing(selected.Id, resolution.Verification);
            require(reuse.Snapshot is null && noPixels.Update(context, null, RainfallParameters.Default, reuse.Verification) is null);
            var other = new RainfallImageLibrary(tiny.Root, maximumCacheBytes: 1);
            require(other.ResolveForDrawing(selected.Id, resolution.Verification).Snapshot is not null);
        });
        check("描画: 64MiBの前後を跨ぐ4/5 Processorは定常時に再検証・再復号しない", () =>
        {
            foreach (var count in new[] { 4, 5 })
            {
                var measured = MeasureWorkingSet(context, count);
                Console.WriteLine("PNG作業集合のC#実測: " + JsonSerializer.Serialize(measured));
                require(measured.WarmSnapshots == count && measured.SteadySnapshots == 0 && measured.SteadyDrawingDecodes == 0);
                require(measured.WarmDrawingDecodes == count && measured.ActiveFrames == count * (measured.Frames + 1) && measured.VisibleOutputs == count);
                require(measured.CachedBytes <= RainfallImageLibrary.MaximumSnapshotCacheBytes && measured.AllocatedBytes < 10L * 1024 * 1024);
            }
        });
        check("描画: 作業集合の性能検査は準備後の入力フォールバックを合格させない", () =>
        {
            var injected = false;
            var rejected = false;
            try
            {
                MeasureWorkingSet(context, 1, beforeSteady: processor =>
                {
                    // 製品に注入口を増やさず、試験内だけで描画停止状態を作ります。
                    typeof(RainfallEffectProcessor).GetField("drawingFailed",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(processor, true);
                    injected = true;
                });
            }
            catch (InvalidOperationException exception) when (exception.Message == WorkingSetFallbackMessage)
            {
                rejected = true;
            }
            require(injected && rejected);
            Console.WriteLine("作業集合の故障注入: 準備後の入力フォールバックを検出して拒否しました。");
        });
    }

    private const string WorkingSetFallbackMessage = "PNG作業集合の描画が入力へフォールバックしました。";

    internal sealed record WorkingSetResult(int Identities, long PngBytes, int Frames,
        long WarmSnapshots, long SteadySnapshots, int SteadyDrawingDecodes, long AllocatedBytes, double Milliseconds, long CachedBytes,
        int WarmDrawingDecodes, int ActiveFrames, int VisibleOutputs);

    internal static WorkingSetResult MeasureWorkingSet(ID2D1DeviceContext context, int identities, int frames = 3,
        Action<RainfallEffectProcessor>? beforeSteady = null)
    {
        var root = NewRoot();
        var source = Source(root, "large.png", 114, 170, 2048, 1920);
        var pngBytes = new FileInfo(source).Length;
        if (pngBytes * 4 > RainfallImageLibrary.MaximumSnapshotCacheBytes || pngBytes * 5 <= RainfallImageLibrary.MaximumSnapshotCacheBytes)
            throw new InvalidOperationException("試験画像が64MiB境界を作れていません。");
        var library = new RainfallImageLibrary(Path.Combine(root, "library"));
        var entries = Enumerable.Range(0, identities).Select(i => library.Add($"画像{i}", source)).ToArray();
        using var input = context.CreateBitmap(new SizeI(128, 128), Properties(BitmapOptions.Target));
        context.Target = input; context.BeginDraw(); context.Clear(new Color4(0, 0, 0, 0)); context.EndDraw().CheckError(); context.Target = null;
        var processors = new List<(RainfallEffectProcessor Processor, RainfallEffect Effect)>();
        var activeFrames = 0;
        try
        {
            foreach (var entry in entries)
            {
                var effect = PngScaleChecks.Create(WeatherKind.CustomPng, 1);
                effect.PngImageId = entry.Id; effect.AmountAnimation.SetFirstValue(1);
                var processor = new RainfallEffectProcessor(context, effect, library);
                processors.Add((processor, effect)); processor.SetInput(input); processor.UpdateFrame(0, 120, 30);
                RequireActiveDrawing(processor, effect); activeFrames++;
            }
            var warm = library.SnapshotCreationCount;
            var decodes = processors.Sum(p => p.Processor.PngDecodeCount);
            foreach (var (processor, _) in processors) beforeSteady?.Invoke(processor);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            for (var frame = 1; frame <= frames; frame++)
                foreach (var (processor, effect) in processors)
                {
                    processor.UpdateFrame(frame, 120, 30);
                    RequireActiveDrawing(processor, effect); activeFrames++;
                }
            timer.Stop();
            var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            var steadySnapshots = library.SnapshotCreationCount - warm;
            var steadyDecodes = processors.Sum(p => p.Processor.PngDecodeCount) - decodes;
            var cachedBytes = library.CachedSnapshotBytes;
            // 低密度の計測区間に可視粒を要求せず、区間外で同じ資源の実描画を確認します。
            var visibleOutputs = 0;
            using var target = context.CreateBitmap(new SizeI(128, 128), Properties(BitmapOptions.Target));
            foreach (var (processor, effect) in processors)
            {
                effect.AmountAnimation.SetFirstValue(100); effect.PngScale.SetFirstValue(10);
                effect.Opacity.SetFirstValue(100); effect.OpacityVariation.SetFirstValue(0);
                effect.SpeedAnimation.SetFirstValue(0);
                processor.UpdateFrame(frames + 1, 120, 30); RequireActiveDrawing(processor, effect);
                context.Target = target;
                try
                {
                    context.BeginDraw(); context.Clear(new Color4(0, 0, 0, 0));
                    context.DrawImage(processor.Output); context.EndDraw().CheckError();
                }
                finally { context.Target = null; }
                var pixels = Read(context, target);
                if (!Enumerable.Range(0, 128 * 128).Any(i => pixels[i * 4 + 3] > 0))
                    throw new InvalidOperationException("PNG作業集合の可視出力を確認できませんでした。");
                visibleOutputs++;
            }
            return new(identities, pngBytes, frames, warm, steadySnapshots,
                steadyDecodes, allocatedBytes, timer.Elapsed.TotalMilliseconds, cachedBytes, decodes, activeFrames, visibleOutputs);
        }
        finally { foreach (var (processor, _) in processors) processor.Dispose(); }

        void RequireActiveDrawing(RainfallEffectProcessor processor, RainfallEffect effect)
        {
            if (processor.Output.NativePointer == input.NativePointer) throw new InvalidOperationException(WorkingSetFallbackMessage);
            if (processor.PngDecodeCount != 1 || effect.PngStatus != "2048 × 1920 px")
                throw new InvalidOperationException("PNG作業集合の検証済み描画資源が正常ではありません。");
        }
    }

    private static string NewRoot()
    {
        var root = Path.GetFullPath(Path.Combine("tmp", "image-snapshot-checks", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(root); return root;
    }
    private static void Fails(Action action, Action<bool> require)
    {
        var failed = false;
        try { action(); }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { failed = true; }
        require(failed);
    }
    private static BitmapProperties1 Properties(BitmapOptions options) => new(
        new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96, 96, options);
    private static byte[] Read(ID2D1DeviceContext context, ID2D1Bitmap1 bitmap)
    {
        var size = bitmap.PixelSize;
        using var read = context.CreateBitmap(new SizeI(size.Width, size.Height), Properties(BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        read.CopyFromBitmap(bitmap); var mapped = read.Map(MapOptions.Read);
        try
        {
            var result = new byte[size.Width * size.Height * 4];
            for (var row = 0; row < size.Height; row++)
                Marshal.Copy(IntPtr.Add(mapped.Bits, checked(row * (int)mapped.Pitch)), result, row * size.Width * 4, size.Width * 4);
            return result;
        }
        finally { read.Unmap(); }
    }
    private static string Source(string root, string name, byte red, byte blue, int width = 1, int height = 1,
        CompressionLevel level = CompressionLevel.NoCompression)
    {
        using var result = new MemoryStream();
        result.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width); BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; header[9] = 6; Chunk("IHDR"u8, header);
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, level, leaveOpen: true))
        {
            var row = new byte[width * 4 + 1];
            for (var x = 0; x < width; x++) { row[x * 4 + 1] = red; row[x * 4 + 3] = blue; row[x * 4 + 4] = 255; }
            for (var y = 0; y < height; y++) z.Write(row);
        }
        Chunk("IDAT"u8, compressed.ToArray()); Chunk("IEND"u8, []);
        var path = Path.Combine(root, name); File.WriteAllBytes(path, result.ToArray()); return path;
        void Chunk(ReadOnlySpan<byte> type, byte[] data)
        {
            Span<byte> value = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(value, data.Length); result.Write(value);
            result.Write(type); result.Write(data); uint crc = uint.MaxValue;
            foreach (var b in type.ToArray().Concat(data))
            {
                crc ^= b;
                for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320u);
            }
            BinaryPrimitives.WriteUInt32BigEndian(value, ~crc); result.Write(value);
        }
    }
}
