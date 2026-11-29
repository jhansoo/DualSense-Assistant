namespace DS5Dongle
{
    internal static class LoadingDotPattern
    {
        internal const double CycleSeconds = 1.4;
        internal const double MinimumScale = .73;
        internal static readonly Dot[] Dots =
        {
            new Dot(.50, .16, .22, 1),
            new Dot(.82, .47, .18, .7),
            new Dot(.50, .84, .22, 1),
            new Dot(.18, .53, .18, .7)
        };

        internal struct Dot
        {
            internal readonly double X, Y, Diameter, Opacity;

            internal Dot(double x, double y, double diameter, double opacity)
            {
                X = x;
                Y = y;
                Diameter = diameter;
                Opacity = opacity;
            }
        }
    }
}
