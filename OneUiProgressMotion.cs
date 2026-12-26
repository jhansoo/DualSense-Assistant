// Adapted from the SESL progress resources in OneUIProject/oneui-core, commit
// 8c7734aeb9c89cdd74f814e96952709515370142 (appcompat/src/main/res).
// Copyright (C) 2022 The Android Open Source Project. Original code by Samsung.
// Licensed under Apache-2.0. See Licenses/OneUI-PROGRESS-NOTICE.txt.
using System.Diagnostics;
using System.Threading.Tasks;

namespace DS5Dongle
{
    internal static class OneUiProgressMotion
    {
        internal const double Viewport = 96;
        internal const double Diameter = 18;
        internal const double DurationMilliseconds = 983;
        internal const int Blue = unchecked((int)0xFF0381FE);
        internal const int Green = unchecked((int)0xFF00D694);

        // Start alongside the work, so slow operations have no extra wait at the end.
        internal static async Task MinimumDisplayAsync()
        {
            const int minimumMilliseconds = 600;
            var elapsed = Stopwatch.StartNew();
            long remaining;
            while ((remaining = minimumMilliseconds - elapsed.ElapsedMilliseconds) > 0)
                await Task.Delay((int)remaining).ConfigureAwait(false);
        }

        // Keep this shared implementation compatible with the launcher compiler.
        internal static void At(double milliseconds, out double radius, out double rotation)
        {
            const double contraction = 500;
            double time = System.Math.Max(0, System.Math.Min(milliseconds, DurationMilliseconds));
            radius = time <= contraction
                ? Lerp(35, 15, Ease(time / contraction, .33, .30, 1))
                : Lerp(15, 34.989353, Ease((time - contraction) / (DurationMilliseconds - contraction), .34, .31, .97));
            rotation = 353.99997 * time / DurationMilliseconds;
        }

        private static double Lerp(double from, double to, double fraction)
        {
            return from + (to - from) * fraction;
        }

        private static double Ease(double fraction, double firstX, double secondX, double secondY)
        {
            if (fraction <= 0 || fraction >= 1)
                return fraction;
            double lower = 0;
            double upper = 1;
            for (int step = 0; step < 24; step++)
            {
                double parameter = (lower + upper) / 2;
                if (Bezier(parameter, firstX, secondX) < fraction)
                    lower = parameter;
                else
                    upper = parameter;
            }
            return Bezier((lower + upper) / 2, 0, secondY);
        }

        private static double Bezier(double parameter, double first, double second)
        {
            double inverse = 1 - parameter;
            return parameter * (3 * inverse * inverse * first + 3 * inverse * parameter * second + parameter * parameter);
        }
    }
}
