// SPDX-License-Identifier: MPL-2.0
using System.Numerics;
using YMM4Rainfall.Simulation;
using YukkuriMovieMaker.Commons;

namespace YMM4Rainfall;

/// <summary>定数と証明できる倍率だけを固定倍率と揃え、それ以外の配置上限は維持します。</summary>
internal static class RainfallPngScale
{
    // 実DLLで評価契約を確認した方式だけを対象にし、新しい方式は従来の上限へ戻します。
    private static readonly HashSet<AnimationType> SupportedTypes =
    [
        AnimationType.直線移動, AnimationType.瞬間移動, AnimationType.移動量指定, AnimationType.ランダム移動,
        AnimationType.反復移動, AnimationType.補間移動, AnimationType.加減速移動, AnimationType.Quad_In,
        AnimationType.Quad_Out, AnimationType.Quad_InOut, AnimationType.Quad_OutIn, AnimationType.Quad_In_Int,
        AnimationType.Quad_Out_Int, AnimationType.Quad_InOut_Int, AnimationType.Quad_OutIn_Int, AnimationType.Cubic_In,
        AnimationType.Cubic_Out, AnimationType.Cubic_InOut, AnimationType.Cubic_OutIn, AnimationType.Cubic_In_Int,
        AnimationType.Cubic_Out_Int, AnimationType.Cubic_InOut_Int, AnimationType.Cubic_OutIn_Int, AnimationType.Quart_In,
        AnimationType.Quart_Out, AnimationType.Quart_InOut, AnimationType.Quart_OutIn, AnimationType.Quart_In_Int,
        AnimationType.Quart_Out_Int, AnimationType.Quart_InOut_Int, AnimationType.Quart_OutIn_Int, AnimationType.Quint_In,
        AnimationType.Quint_Out, AnimationType.Quint_InOut, AnimationType.Quint_OutIn, AnimationType.Quint_In_Int,
        AnimationType.Quint_Out_Int, AnimationType.Quint_InOut_Int, AnimationType.Quint_OutIn_Int, AnimationType.Sine_In,
        AnimationType.Sine_Out, AnimationType.Sine_InOut, AnimationType.Sine_OutIn, AnimationType.Sine_In_Int,
        AnimationType.Sine_Out_Int, AnimationType.Sine_InOut_Int, AnimationType.Sine_OutIn_Int, AnimationType.Circ_In,
        AnimationType.Circ_Out, AnimationType.Circ_InOut, AnimationType.Circ_OutIn, AnimationType.Circ_In_Int,
        AnimationType.Circ_Out_Int, AnimationType.Circ_InOut_Int, AnimationType.Circ_OutIn_Int, AnimationType.Expo_In,
        AnimationType.Expo_Out, AnimationType.Expo_InOut, AnimationType.Expo_OutIn, AnimationType.Expo_In_Int,
        AnimationType.Expo_Out_Int, AnimationType.Expo_InOut_Int, AnimationType.Expo_OutIn_Int, AnimationType.Back_In,
        AnimationType.Back_Out, AnimationType.Back_InOut, AnimationType.Back_OutIn, AnimationType.Back_In_Int,
        AnimationType.Back_Out_Int, AnimationType.Back_InOut_Int, AnimationType.Back_OutIn_Int, AnimationType.Elastic_In,
        AnimationType.Elastic_Out, AnimationType.Elastic_InOut, AnimationType.Elastic_OutIn, AnimationType.Elastic_In_Int,
        AnimationType.Elastic_Out_Int, AnimationType.Elastic_InOut_Int, AnimationType.Elastic_OutIn_Int, AnimationType.Bounce_In,
        AnimationType.Bounce_Out, AnimationType.Bounce_InOut, AnimationType.Bounce_OutIn, AnimationType.Bounce_In_Int,
        AnimationType.Bounce_Out_Int, AnimationType.Bounce_InOut_Int, AnimationType.Bounce_OutIn_Int, AnimationType.Linear_Bezier,
        AnimationType.Interpolation_Bezier,
    ];

    internal static (double Value, double Maximum) Evaluate(Animation animation, long frame, long duration, int fps)
    {
        if (animation.AnimationType == AnimationType.なし)
            return (animation.GetValue(frame, duration, fps), RainfallParameters.NormalizePngScale(animation.GetFirstValue()));

        if (duration > 0 && fps > 0 && IsConstant(animation))
        {
            // 定数性は構造から判定し、ループ・範囲制限の適用結果はホストの評価に合わせます。
            var value = animation.GetValue(0, duration, fps);
            if (double.IsFinite(value)) return (value, RainfallParameters.NormalizePngScale(value));
        }
        return (animation.GetValue(frame, duration, fps), RainfallParameters.MaximumPngScale);
    }

    private static bool IsConstant(Animation animation)
    {
        if (!SupportedTypes.Contains(animation.AnimationType) || !double.IsFinite(animation.Span) || !double.IsFinite(animation.Loop))
            return false;
        var values = animation.ActiveValues;
        var first = animation.GetFirstValue();
        if (!double.IsFinite(first)) return false;
        // 移動量指定の第2値は終点ではなく1フレーム当たりの増分です。
        if (animation.AnimationType == AnimationType.移動量指定)
            return animation.Values.Count < 2 || animation.Values[1].Value == 0;
        foreach (var value in values)
            if (!double.IsFinite(value.Value) || value.Value != first) return false;
        if (animation.AnimationType is AnimationType.Linear_Bezier or AnimationType.Interpolation_Bezier)
            return HasUsableBezier(animation.Bezier);
        return true;
    }

    private static bool HasUsableBezier(BezierAnimation bezier)
    {
        // 値が等しければ進行率のオーバーシュートも値を変えません。
        // 未定義な進行率を定数へ置き換えないよう、通常の単調な時間軸だけを対象にします。
        var points = bezier.Points;
        if (points.Count < 2) return true;
        if (points[0].Point.X != 0 || points[^1].Point.X != 1) return false;
        for (var index = 0; index < points.Count; index++)
        {
            var point = points[index];
            if (!Usable(point.Point) || !Usable(point.ControlPoint1) || !Usable(point.ControlPoint2)) return false;
            if (index == 0) continue;
            var previous = points[index - 1];
            var x1 = previous.Point.X + previous.ControlPoint2.X;
            var x2 = point.Point.X + point.ControlPoint1.X;
            if (previous.Point.X >= point.Point.X || x1 < previous.Point.X || x2 < x1 || x2 > point.Point.X) return false;
        }
        return true;
        static bool Usable(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y) &&
            Math.Abs(value.X) <= 1_000_000 && Math.Abs(value.Y) <= 1_000_000;
    }
}
