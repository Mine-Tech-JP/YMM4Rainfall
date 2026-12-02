// SPDX-License-Identifier: MPL-2.0
using System.Numerics;
using YMM4Rainfall.Simulation;
using YukkuriMovieMaker.Commons;
using YmmJson = YukkuriMovieMaker.Json.Json;

namespace YMM4Rainfall.Verification;

internal static class PngScaleChecks
{
    private static readonly RainfallBounds Bounds = new(0, 0, 1920, 1080);
    private const int Duration = 120, Fps = 30;

    public static void Run(Action<string, Action> check, Action<bool> require)
    {
        check("PNG倍率: 雪/カスタム・256/2048px・10/100%の定数Animationは固定と一致", () =>
        {
            foreach (var kind in new[] { WeatherKind.Snow, WeatherKind.CustomPng })
            foreach (var size in new[] { 256, 2048 })
            foreach (var scale in new[] { 10.0, 100 })
            {
                var fixedEffect = Create(kind, scale);
                var animated = Create(kind, scale);
                FeatureChecks.SetLinear(animated.PngScale, scale, scale);
                EqualFrames(fixedEffect, animated, size, require);
            }
        });
        check("PNG倍率: 全既知方式の定数値・途中点・非ゼロSpanは固定と同じ上限", () =>
        {
            var samples = 0;
            foreach (var duration in new[] { 120, 241 })
            foreach (var fps in new[] { 30, 60 })
            foreach (var span in new[] { 0.0, 0.75, 1.5 })
            foreach (var type in Enum.GetValues<AnimationType>())
            {
                var effect = Create(WeatherKind.CustomPng, 100);
                FeatureChecks.SetLinear(effect.PngScale, 100, 100);
                effect.PngScale.AnimationType = type;
                effect.SetAnimationParameters(duration, fps);
                var keys = new KeyFrames(); effect.SetKeyFrames(keys); keys.Insert(duration / 3); keys.Insert(duration * 2 / 3);
                foreach (var value in effect.PngScale.Values) value.Value = 100;
                if (type == AnimationType.移動量指定) effect.PngScale.Values[1].Value = 0;
                effect.PngScale.Span = span;
                foreach (var frame in new[] { 0, 1, duration / 3 - 1, duration / 3, duration / 3 + 1,
                    duration / 2, duration * 2 / 3 - 1, duration * 2 / 3, duration * 2 / 3 + 1, duration - 1, duration })
                {
                    RequireRawConstant(effect.PngScale, 100, frame, duration, fps);
                    samples++;
                    var parameters = effect.GetParameters(frame, duration, fps, 256);
                    if (parameters.PngScale != 100 || parameters.PngMaximumScale != 100)
                        throw new InvalidOperationException($"定数判定不一致: {type} / {frame} / {parameters.PngScale:R} / {parameters.PngMaximumScale:R}");
                }
            }
            Console.WriteLine($"PNG倍率の独立ホスト評価: {samples}条件（GetValueを直接評価）");
        });
        check("PNG倍率: 途中点だけが異なる場合は定数と見なさず、編集で配置を再計算", () =>
        {
            var effect = Create(WeatherKind.CustomPng, 100);
            FeatureChecks.SetLinear(effect.PngScale, 100, 100);
            effect.SetAnimationParameters(Duration, Fps);
            var keys = new KeyFrames(); effect.SetKeyFrames(keys); keys.Insert(60);
            foreach (var value in effect.PngScale.Values) value.Value = 100;
            var signature = effect.MotionSignature(Duration, Fps);
            var source = new WeatherFrameSource();
            var before = Frame(effect, source, 0, 256);
            effect.PngScale.Values[1].Value = 200;
            require(effect.GetParameters(0, Duration, Fps, 256).PngMaximumScale == 1000);
            require(effect.GetParameters(60, Duration, Fps, 256).PngScale == 200);
            require(signature != effect.MotionSignature(Duration, Fps));
            var after = Frame(effect, source, 0, 256);
            require(!before.SequenceEqual(after));
            require(after.SequenceEqual(Frame(effect, new(), 0, 256)));
        });
        check("PNG倍率: Bezierの制御点による進行率の突出と二次形式も定数を保持", () =>
        {
            foreach (var type in new[] { AnimationType.Linear_Bezier, AnimationType.Interpolation_Bezier })
            foreach (var quadratic in new[] { false, true })
            {
                var effect = Create(WeatherKind.Snow, 100);
                FeatureChecks.SetLinear(effect.PngScale, 100, 100);
                effect.PngScale.AnimationType = type;
                effect.PngScale.Bezier.IsQuadratic = quadratic;
                effect.PngScale.Bezier.Points[0].ControlPoint2 = new Vector2(0.3f, 5);
                effect.PngScale.Bezier.Points[1].ControlPoint1 = new Vector2(-0.3f, -4);
                EqualFrames(Create(WeatherKind.Snow, 100), effect, 256, require);
                effect.PngScale.Values[1].Value = 200;
                foreach (var frame in new[] { 0, 30, 60, 120 })
                    require(effect.GetParameters(frame, Duration, Fps, 256).PngMaximumScale == 1000);
                effect.PngScale.Values[1].Value = 100;
                effect.PngScale.Bezier.Points[0].ControlPoint2 = new Vector2(2, 0);
                require(effect.GetParameters(0, Duration, Fps, 256).PngMaximumScale == 1000);
                require(RainfallPngScale.Evaluate(effect.PngScale, 30, Duration, Fps).Value.Equals(effect.PngScale.GetValue(30, Duration, Fps)));
                effect.PngScale.Bezier.Points[0].ControlPoint2 = new Vector2(float.NaN, 0);
                require(effect.GetParameters(0, Duration, Fps, 256).PngMaximumScale == 1000);
            }
        });
        check("PNG倍率: 移動量指定の同値は変化として扱い、増分0とループ付き定数は保持", () =>
        {
            var effect = Create(WeatherKind.CustomPng, 100);
            FeatureChecks.SetLinear(effect.PngScale, 100, 100);
            effect.PngScale.AnimationType = AnimationType.移動量指定;
            require(effect.GetParameters(0, Duration, Fps, 256).PngMaximumScale == 1000);
            require(effect.GetParameters(1, Duration, Fps, 256).PngScale != 100);
            effect.PngScale.Values[1].Value = 0;
            EqualFrames(Create(WeatherKind.CustomPng, 100), effect, 256, require);
            var looped = new Animation(100, 1, 1000, 90);
            FeatureChecks.SetLinear(looped, 100, 100);
            var expected = looped.GetValue(0, Duration, Fps);
            foreach (var frame in new[] { 0, 1, 30, 119, 120 })
            {
                var actual = RainfallPngScale.Evaluate(looped, frame, Duration, Fps);
                RequireRawConstant(looped, expected, frame, Duration, Fps);
                require(actual.Value == expected && actual.Maximum == RainfallParameters.NormalizePngScale(expected));
            }
        });
        check("PNG倍率: ループ・Bezier二次形式を未加工ホスト値と比較し、非有限値・未知方式は縮約しない", () =>
        {
            foreach (var type in Enum.GetValues<AnimationType>().Where(t => t != AnimationType.なし))
            foreach (var span in new[] { 0.0, 0.75 })
            foreach (var quadratic in new[] { false, true })
            {
                var animation = new Animation(100, 1, 1000, 90);
                FeatureChecks.SetLinear(animation, 100, 100); animation.AnimationType = type; animation.Span = span;
                animation.Bezier.IsQuadratic = quadratic;
                if (type == AnimationType.移動量指定) animation.Values[1].Value = 0;
                var expected = animation.GetValue(0, 241, 60);
                foreach (var frame in new[] { 0, 1, 79, 80, 81, 120, 159, 160, 161, 240, 241 })
                {
                    RequireRawConstant(animation, expected, frame, 241, 60);
                    var actual = RainfallPngScale.Evaluate(animation, frame, 241, 60);
                    require(Math.Abs(actual.Value - animation.GetValue(frame, 241, 60)) < 1e-9);
                }
            }
            var effect = Create(WeatherKind.CustomPng, 100);
            FeatureChecks.SetLinear(effect.PngScale, 100, 200);
            foreach (var invalid in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                effect.PngScale.Values[1].Value = invalid;
                var raw = effect.PngScale.GetValue(30, Duration, Fps);
                var result = RainfallPngScale.Evaluate(effect.PngScale, 30, Duration, Fps);
                require(result.Maximum == 1000 && (double.IsNaN(raw) ? double.IsNaN(result.Value) : raw == result.Value));
            }
            effect.PngScale.Values[1].Value = 100;
            effect.PngScale.AnimationType = AnimationType.反復移動;
            effect.PngScale.Span = double.NaN;
            var retainedSpan = effect.PngScale.Span;
            Console.WriteLine($"SpanへNaN設定後のホスト値: {retainedSpan:R}");
            var spanResult = RainfallPngScale.Evaluate(effect.PngScale, 0, Duration, Fps);
            // ホストが設定値を正規化する場合と、非有限のまま保持する場合を区別します。
            require(spanResult.Maximum == (double.IsFinite(retainedSpan) ? 100 : 1000));
            if (double.IsFinite(retainedSpan)) RequireRawConstant(effect.PngScale, 100, 30, Duration, Fps);
            var invalidLoop = new Animation(100, 1, 1000, double.NaN);
            FeatureChecks.SetLinear(invalidLoop, 100, 100);
            var loopResult = RainfallPngScale.Evaluate(invalidLoop, 30, Duration, Fps);
            require(loopResult.Maximum == (double.IsFinite(invalidLoop.Loop) ? 100 : 1000));
            require(loopResult.Value.Equals(invalidLoop.GetValue(30, Duration, Fps)));
            effect.PngScale.Span = 0;
            var unknownType = (AnimationType)int.MaxValue;
            effect.PngScale.AnimationType = unknownType;
            require(effect.PngScale.AnimationType == unknownType);
            double unknownRawValue;
            try { unknownRawValue = effect.PngScale.GetValue(30, Duration, Fps); }
            catch (Exception hostError)
            {
                // 4.57.0.1 では未知方式の評価が例外になります。
                Exception? productError = null;
                try { _ = RainfallPngScale.Evaluate(effect.PngScale, 30, Duration, Fps); }
                catch (Exception error) { productError = error; }
                require(productError?.GetType() == hostError.GetType());
                Console.WriteLine($"未知方式のホスト評価例外: {hostError.GetType().Name}");
                return;
            }

            var unknownResult = RainfallPngScale.Evaluate(effect.PngScale, 30, Duration, Fps);
            require(unknownResult.Value.Equals(unknownRawValue));
            require(unknownResult.Maximum == RainfallParameters.MaximumPngScale);
            Console.WriteLine($"未知方式のホスト評価値: {unknownRawValue:R}、配置上限: {unknownResult.Maximum:R}");
        });
        check("PNG倍率: 保存再読込後も固定相当で、通常の倍率変化の上限は全フレームで一定", () =>
        {
            var effect = Create(WeatherKind.CustomPng, 10);
            FeatureChecks.SetLinear(effect.PngScale, 10, 10);
            effect.SetAnimationParameters(Duration, Fps);
            var keys = new KeyFrames(); effect.SetKeyFrames(keys); keys.Insert(60);
            foreach (var value in effect.PngScale.Values) value.Value = 10;
            var restored = YmmJson.LoadFromText<RainfallEffect>(YmmJson.GetJsonText(effect))!;
            var restoredKeys = new KeyFrames(); restoredKeys.Insert(60); restored.SetKeyFrames(restoredKeys);
            EqualFrames(Create(WeatherKind.CustomPng, 10), restored, 2048, require);
            restored.PngScale.Values[1].Value = 40;
            foreach (var frame in new[] { 0, 30, 60, 90, 120 })
                require(restored.GetParameters(frame, Duration, Fps, 2048).PngMaximumScale == 1000);
            var frames = new[] { 0, 1, 30, 60, 90, 120 };
            var source = new WeatherFrameSource();
            var expected = frames.Select(frame => Frame(restored, source, frame, 2048)).ToArray();
            foreach (var index in new[] { 5, 4, 3, 2, 1, 0, 3, 5, 1 })
                require(expected[index].SequenceEqual(Frame(restored, source, frames[index], 2048)));
        });
        check("PNG倍率: 定数Animationの循環は粒が画面外に出てからで有限・4000粒以下", () =>
        {
            var effect = Create(WeatherKind.CustomPng, 100);
            FeatureChecks.SetLinear(effect.PngScale, 100, 100);
            effect.SpeedAnimation.SetFirstValue(4000); effect.AngleAnimation.SetFirstValue(0);
            var source = new WeatherFrameSource();
            var previous = Frame(effect, source, 0, 256);
            var wrapped = 0;
            for (var frame = 1; frame <= Duration; frame++)
            {
                var current = Frame(effect, source, frame, 256);
                require(current.Length <= 4000 && current.All(s => float.IsFinite(s.Head.X) && float.IsFinite(s.Head.Y)));
                for (var index = 0; index < current.Length; index++)
                    if (Vector2.Distance(previous[index].Head, current[index].Head) > 1000)
                    {
                        wrapped++;
                        require(Outside(previous[index]) && Outside(current[index]));
                    }
                previous = current;
            }
            require(wrapped > 0);
            static bool Outside(RainfallStroke stroke) => stroke.Head.X + stroke.Size / 2 < 0 ||
                stroke.Head.X - stroke.Size / 2 > 1920 || stroke.Head.Y + stroke.Size / 2 < 0 || stroke.Head.Y - stroke.Size / 2 > 1080;
        });
    }

    internal static RainfallEffect Create(WeatherKind kind, double scale)
    {
        var effect = new RainfallEffect(useNewItemDefaults: false)
        {
            Kind = kind, Shape = RainfallShape.Png, Seed = 1, OnsetEnabled = false,
            SwayEnabled = false, DriftEnabled = false, WindEnabled = false, MotionBlurEnabled = false,
            RotationSpeed = 0, InitialRotationVariation = 0,
        };
        effect.PngScale.SetFirstValue(scale); effect.AmountAnimation.SetFirstValue(30);
        effect.ThicknessVariation.SetFirstValue(0); effect.SpeedVariation.SetFirstValue(0);
        effect.RotationAngle.SetFirstValue(0);
        return effect;
    }
    private static RainfallStroke[] Frame(RainfallEffect effect, WeatherFrameSource source, int frame, int size) =>
        source.Evaluate(Bounds, frame, Duration, Fps, effect.MotionSignature(Duration, Fps),
            f => effect.GetParameters(f, Duration, Fps, size));

    private static void EqualFrames(RainfallEffect fixedEffect, RainfallEffect animated, int size, Action<bool> require)
    {
        var frames = new[] { 0, 1, 30, 60, 90, 119, 120 };
        var source = new WeatherFrameSource();
        var expected = frames.Select(frame => Frame(fixedEffect, new(), frame, size)).ToArray();
        foreach (var index in new[] { 0, 1, 2, 3, 4, 5, 6, 5, 4, 3, 2, 1, 0, 4, 1, 6 })
        {
            RequireRawConstant(animated.PngScale, fixedEffect.PngScale.GetValue(frames[index], Duration, Fps), frames[index], Duration, Fps);
            require(fixedEffect.GetParameters(frames[index], Duration, Fps, size).Normalize() ==
                animated.GetParameters(frames[index], Duration, Fps, size).Normalize());
            require(expected[index].SequenceEqual(Frame(animated, source, frames[index], size)));
        }
    }

    private static void RequireRawConstant(Animation animation, double expected, int frame, int duration, int fps)
    {
        var raw = animation.GetValue(frame, duration, fps);
        if (!double.IsFinite(raw) || Math.Abs(raw - expected) > 1e-9)
            throw new InvalidOperationException($"未加工ホスト値は定数ではありません: {animation.AnimationType}, {frame}/{duration}@{fps}, Span={animation.Span:R}, Loop={animation.Loop:R}, raw={raw:R}, expected={expected:R}");
    }
}
